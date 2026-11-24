namespace DualStick.Core;

// Normalized coordinates: +X right, +Y down (SDL convention).
public enum Direction { Center = -1, East, SouthEast, South, SouthWest, West, NorthWest, North, NorthEast }
public enum CommitMode { OnDeflect, OnReturn, OnButton }
public enum GroupMode { WhileHeld, Latched }
public enum InputStatus { Ready, AwaitNeutral, Paused, Disconnected, InvalidSample }

public sealed record GroupBinding(string Id, IReadOnlyDictionary<Direction, string> Slots, string? CenterAction = null);
// Earlier entries win when several layer buttons are held.
public sealed record LayerButton(string Button, string GroupId);
public sealed record EngineOptions
{
    public CommitMode CommitMode { get; init; } = CommitMode.OnReturn;
    public GroupMode GroupMode { get; init; } = GroupMode.WhileHeld;
    public double EngageRadius { get; init; } = 0.55;
    public double ReleaseRadius { get; init; } = 0.30;
    public double AngularHysteresisDegrees { get; init; } = 7;
    public string ConfirmButton { get; init; } = "confirm";
    public string CenterButton { get; init; } = "left-stick-click";
    public string CancelButton { get; init; } = "cancel";
    // B-mode-only optional gestures. Null disables right-stick-only input.
    public string? OnReturnRightOnlyGroup { get; init; }
    public bool OnReturnLeftCenter { get; init; }
    public bool OnReturnGroupButtonCenter { get; init; }
}

public sealed record InputFrame(double LeftX, double LeftY, double RightX, double RightY,
    IReadOnlySet<string> Buttons, bool Connected = true, bool Enabled = true, long ContextId = 0);
public sealed record Emission(string ActionId, string Cause);
public sealed record EngineResult(InputStatus Status, string? GroupId, Direction RightDirection,
    string? Candidate, IReadOnlyList<Emission> Emissions, IReadOnlySet<string> HeldActions);

/// <summary>
/// Pure state machine. Emits action IDs only; never sends OS input or accesses a controller.
/// Single caller, one coherent device snapshot per Step. Configuration is copied at construction.
/// ContextId must change when the output target/profile changes, preventing delayed commits.
/// This checkpoint implements one-shot actions only, not held keys or repeat.
/// </summary>
public sealed class InputEngine
{
    private readonly EngineOptions options;
    private readonly Dictionary<string, GroupBinding> groups;
    private readonly Dictionary<Direction, string> leftBindings;
    private readonly LayerButton[] layerButtons;
    private readonly Dictionary<string, string> directButtons;
    private readonly HashSet<string> holdableDirectActions;
    private readonly StickQuantizer left;
    private readonly StickQuantizer right;
    private HashSet<string> previousButtons = new(StringComparer.Ordinal);
    private bool armed;
    private long? context;
    private string? latchedGroup;
    private string? displayedGroup;
    private string? gestureGroup;
    private string? candidate;
    private string? leftOnlyGroup;
    private bool leftOnlyBlockedUntilNeutral;
    private string? groupButtonTapButton;
    private string? groupButtonTapGroup;
    private bool groupButtonTapBlocked;
    private HashSet<string> currentHeldActions=[];

    public InputEngine(EngineOptions options, IEnumerable<GroupBinding> groups,
        IReadOnlyDictionary<Direction, string> leftBindings,
        IEnumerable<LayerButton>? layerButtons = null,
        IReadOnlyDictionary<string, string>? directButtons = null,
        IEnumerable<string>? holdableDirectActions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);
        this.options = options with { };
        this.groups = groups.ToDictionary(g => g.Id,
            g => new GroupBinding(g.Id, new Dictionary<Direction, string>(g.Slots), g.CenterAction), StringComparer.Ordinal);
        this.leftBindings = new(leftBindings);
        this.layerButtons = layerButtons?.ToArray() ?? [];
        this.directButtons = directButtons is null ? new(StringComparer.Ordinal) : new(directButtons, StringComparer.Ordinal);
        this.holdableDirectActions=holdableDirectActions?.ToHashSet(StringComparer.Ordinal) ?? [];
        if (this.groups.Count == 0) throw new ArgumentException("At least one group is required.");
        foreach (var g in this.groups.Values)
        {
            if (string.IsNullOrWhiteSpace(g.Id)) throw new ArgumentException("Group ID is empty.");
            foreach (var slot in g.Slots)
                if (!IsDirection(slot.Key) || string.IsNullOrWhiteSpace(slot.Value))
                    throw new ArgumentException("Slots require a direction and a nonempty action ID.");
            if (g.CenterAction is not null && string.IsNullOrWhiteSpace(g.CenterAction))
                throw new ArgumentException("Center action is empty.");
        }
        foreach (var b in this.leftBindings)
            if (!IsDirection(b.Key) || !this.groups.ContainsKey(b.Value))
                throw new ArgumentException("Unknown left direction or group.");
        foreach (var b in this.layerButtons)
            if (!this.groups.ContainsKey(b.GroupId)) throw new ArgumentException("Unknown button group.");
        if (options.OnReturnRightOnlyGroup is { } fallback && !this.groups.ContainsKey(fallback))
            throw new ArgumentException("Unknown right-only group.");
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in new[] { options.ConfirmButton, options.CenterButton, options.CancelButton }
            .Concat(this.layerButtons.Select(b => b.Button)).Concat(this.directButtons.Keys))
            if (string.IsNullOrWhiteSpace(b) || !used.Add(b))
                throw new ArgumentException("Each physical button must have one unambiguous role.");
        if (this.directButtons.Values.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Direct action is empty.");
        left = new(options);
        right = new(options);
    }

    public EngineResult Step(InputFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(frame.Buttons);
        if (context != frame.ContextId)
        {
            Reset();
            context = frame.ContextId;
        }
        var status = !frame.Connected ? InputStatus.Disconnected
            : !frame.Enabled ? InputStatus.Paused
            : !ValidAxes(frame) ? InputStatus.InvalidSample : InputStatus.Ready;
        if (status != InputStatus.Ready)
        {
            Reset();
            return Result(status, []);
        }
        if (!armed)
        {
            armed = Radius(frame.LeftX, frame.LeftY) <= options.ReleaseRadius
                && Radius(frame.RightX, frame.RightY) <= options.ReleaseRadius && frame.Buttons.Count == 0;
            previousButtons = new(frame.Buttons, StringComparer.Ordinal);
            return Result(armed ? InputStatus.Ready : InputStatus.AwaitNeutral, []);
        }

        var pressedButtons = frame.Buttons.Where(b => !previousButtons.Contains(b)).ToHashSet(StringComparer.Ordinal);
        currentHeldActions=directButtons.Where(binding=>frame.Buttons.Contains(binding.Key) && holdableDirectActions.Contains(binding.Value))
            .Select(binding=>binding.Value).ToHashSet(StringComparer.Ordinal);
        bool Pressed(string button) => pressedButtons.Contains(button);
        bool cancelPressed = Pressed(options.CancelButton);
        bool centerPressed = Pressed(options.CenterButton);
        bool confirmPressed = Pressed(options.ConfirmButton);
        string? stableGroup = gestureGroup ?? displayedGroup;
        var previousRight = right.Current;
        var previousLeft = left.Current;
        var l = left.Update(frame.LeftX, frame.LeftY);
        var r = right.Update(frame.RightX, frame.RightY);
        var active = ResolveGroup(l, frame.Buttons);
        List<Emission> emitted = [];
        string? groupButtonCenter=null;
        if(options.CommitMode==CommitMode.OnReturn && options.OnReturnGroupButtonCenter)
        {
            var activeButton=layerButtons.FirstOrDefault(binding=>frame.Buttons.Contains(binding.Button));
            if(groupButtonTapButton is null && activeButton is not null && !previousButtons.Contains(activeButton.Button))
            {
                groupButtonTapButton=activeButton.Button;groupButtonTapGroup=activeButton.GroupId;
                groupButtonTapBlocked=l!=Direction.Center || r!=Direction.Center
                    || frame.Buttons.Any(button=>button!=activeButton.Button);
            }
            if(groupButtonTapButton is { } trackedButton)
            {
                if(l!=Direction.Center || r!=Direction.Center || frame.Buttons.Any(button=>button!=trackedButton)) groupButtonTapBlocked=true;
                if(!frame.Buttons.Contains(trackedButton))
                {
                    if(!groupButtonTapBlocked && previousButtons.Contains(trackedButton) && groupButtonTapGroup is { } trackedGroup)
                        groupButtonCenter=groups[trackedGroup].CenterAction;
                    groupButtonTapButton=groupButtonTapGroup=null;groupButtonTapBlocked=false;
                }
            }
        }
        previousButtons = new(frame.Buttons, StringComparer.Ordinal);

        if (cancelPressed)
        {
            Reset();
            return Result(InputStatus.AwaitNeutral, emitted);
        }

        if (centerPressed)
        {
            // Prefer the established group: clicking a stick may move its axis in this sample.
            var group = stableGroup ?? active;
            if (group is not null && groups[group].CenterAction is { } action)
                emitted.Add(new(action, "center-button"));
            gestureGroup = null;
            leftOnlyGroup = null;
            if(options.CommitMode==CommitMode.OnReturn && options.OnReturnLeftCenter)
                leftOnlyBlockedUntilNeutral=true;
            candidate = null;
            displayedGroup = group;
            // Keep right's current direction, so an in-flight gesture cannot re-arm until neutral.
            return Result(InputStatus.Ready, emitted);
        }

        if (options.CommitMode == CommitMode.OnReturn && options.OnReturnLeftCenter)
        {
            if (leftOnlyBlockedUntilNeutral)
            {
                leftOnlyGroup = null;
                if (l == Direction.Center && r == Direction.Center) leftOnlyBlockedUntilNeutral = false;
            }
            else if (r != Direction.Center)
            {
                leftOnlyGroup = null;
                leftOnlyBlockedUntilNeutral = true;
            }
            else if (l != Direction.Center)
                leftOnlyGroup = leftBindings.GetValueOrDefault(l);
            else if (previousLeft != Direction.Center && leftOnlyGroup is { } leftGroup)
            {
                if (groups[leftGroup].CenterAction is { } centerAction)
                    emitted.Add(new(centerAction, "left-return"));
                leftOnlyGroup = null;
            }
        }

        if(groupButtonCenter is not null) emitted.Add(new(groupButtonCenter,"group-button-return"));

        var startGroup = active;
        if (startGroup is null && options.CommitMode == CommitMode.OnReturn)
            startGroup = options.OnReturnRightOnlyGroup;
        if (r != Direction.Center && previousRight == Direction.Center && startGroup is not null)
        {
            leftOnlyGroup = null;
            gestureGroup = startGroup;
            candidate = Slot(startGroup, r);
            if (options.CommitMode == CommitMode.OnDeflect && candidate is { } action)
                emitted.Add(new(action, "right-deflect"));
        }
        else if (r != Direction.Center && gestureGroup is not null && options.CommitMode != CommitMode.OnDeflect)
            candidate = Slot(gestureGroup, r);

        if (r == Direction.Center && previousRight != Direction.Center)
        {
            if (options.CommitMode == CommitMode.OnReturn && candidate is { } action)
                emitted.Add(new(action, "right-return"));
            gestureGroup = null;
            candidate = null;
        }

        displayedGroup = gestureGroup ?? active;
        if (options.CommitMode == CommitMode.OnButton && confirmPressed)
        {
            var chosen = r == Direction.Center && active is not null ? groups[active].CenterAction : candidate;
            if (chosen is not null) emitted.Add(new(chosen, "confirm-button"));
        }
        foreach (var b in directButtons.OrderBy(b => b.Key, StringComparer.Ordinal))
            if (Pressed(b.Key) && !holdableDirectActions.Contains(b.Value))
                emitted.Add(new(b.Value, "direct-button"));
        return Result(InputStatus.Ready, emitted);
    }

    /// <summary>Discard a pending gesture and require all controls to return to rest.</summary>
    public void Reset()
    {
        armed = false; leftOnlyBlockedUntilNeutral = false;
        latchedGroup = displayedGroup = gestureGroup = candidate = leftOnlyGroup = null;
        groupButtonTapButton=groupButtonTapGroup=null;groupButtonTapBlocked=false;
        currentHeldActions.Clear();
        previousButtons.Clear();
        left.Reset();
        right.Reset();
    }

    private string? ResolveGroup(Direction l, IReadOnlySet<string> buttons)
    {
        string? selected = layerButtons.FirstOrDefault(b => buttons.Contains(b.Button))?.GroupId;
        selected ??= leftBindings.GetValueOrDefault(l);
        if (options.GroupMode == GroupMode.WhileHeld) return selected;
        if (selected is not null) latchedGroup = selected;
        return latchedGroup;
    }

    private EngineResult Result(InputStatus status, IReadOnlyList<Emission> emitted) =>
        new(status, displayedGroup, right.Current,
            candidate ?? (right.Current == Direction.Center && displayedGroup is not null
                ? groups[displayedGroup].CenterAction : null), emitted,new HashSet<string>(currentHeldActions,StringComparer.Ordinal));

    private string? Slot(string group, Direction direction) => groups[group].Slots.GetValueOrDefault(direction);
    private static bool IsDirection(Direction d) => (int)d >= 0 && (int)d < 8;
    private static double Radius(double x, double y) => Math.Sqrt(x * x + y * y);
    private static bool ValidAxes(InputFrame f) => new[] { f.LeftX, f.LeftY, f.RightX, f.RightY }
        .All(a => double.IsFinite(a) && a >= -1 && a <= 1);

    private static void ValidateOptions(EngineOptions o)
    {
        if (!Enum.IsDefined(o.CommitMode) || !Enum.IsDefined(o.GroupMode)
            || !double.IsFinite(o.ReleaseRadius) || !double.IsFinite(o.EngageRadius)
            || o.ReleaseRadius < 0 || o.ReleaseRadius >= o.EngageRadius || o.EngageRadius > 1
            || !double.IsFinite(o.AngularHysteresisDegrees) || o.AngularHysteresisDegrees < 0
            || o.AngularHysteresisDegrees >= 22.5)
            throw new ArgumentException("Invalid engine options.");
    }

    private sealed class StickQuantizer(EngineOptions options)
    {
        public Direction Current { get; private set; } = Direction.Center;
        public void Reset() => Current = Direction.Center;
        public Direction Update(double x, double y)
        {
            var radius = Radius(x, y);
            if (radius <= options.ReleaseRadius) return Current = Direction.Center;
            // Preserve direction on the inward path; don't choose a new sector near the center.
            if (radius < options.EngageRadius) return Current;
            var angle = Math.Atan2(y, x);
            if (angle < 0) angle += Math.Tau;
            if (Current != Direction.Center)
            {
                var delta = Math.Abs(angle - (int)Current * Math.PI / 4);
                delta = Math.Min(delta, Math.Tau - delta);
                if (delta < Math.PI / 8 + options.AngularHysteresisDegrees * Math.PI / 180) return Current;
            }
            return Current = (Direction)((int)Math.Floor((angle + Math.PI / 8) / (Math.PI / 4)) % 8);
        }
    }
}
