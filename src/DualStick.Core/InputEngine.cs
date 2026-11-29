namespace DualStick.Core;

// Normalized coordinates: +X right, +Y down (SDL convention).
public enum Direction { Center = -1, East, SouthEast, South, SouthWest, West, NorthWest, North, NorthEast }
public enum GroupMode { WhileHeld, Latched }
public enum InputStatus { Ready, AwaitNeutral, Paused, Disconnected, InvalidSample }

public sealed record GroupBinding(string Id, IReadOnlyDictionary<Direction, string> Slots, string? CenterAction = null);
// Earlier entries win when several layer buttons are held.
public sealed record LayerButton(string Button, string GroupId);
public sealed record EngineOptions
{
    public GroupMode GroupMode { get; init; } = GroupMode.WhileHeld;
    public double EngageRadius { get; init; } = 0.55;
    public double ReleaseRadius { get; init; } = 0.30;
    public double AngularHysteresisDegrees { get; init; } = 7;
    public string? CenterButton { get; init; } = "left-stick-click";
    public string? CancelButton { get; init; } = "cancel";
    // Optional gestures. Null disables right-stick-only input.
    public string? OnReturnRightOnlyGroup { get; init; }
    public bool OnReturnLeftCenter { get; init; }
    public bool OnReturnGroupButtonCenter { get; init; }
}

public sealed record InputFrame(double LeftX, double LeftY, double RightX, double RightY,
    IReadOnlySet<string> Buttons, bool Connected = true, bool Enabled = true, long ContextId = 0);
public static class EmissionCause
{
    public const string CenterButton = "center-button";
    public const string LeftReturn = "left-return";
    public const string GroupButtonReturn = "group-button-return";
    public const string RightReturn = "right-return";
    public const string DirectButton = "direct-button";
    public const string HoldButton = "hold-button";
}

public sealed record Emission(string ActionId, string Cause);
public sealed record EngineResult(InputStatus Status, string? GroupId, Direction RightDirection,
    string? Candidate, IReadOnlyList<Emission> Emissions, IReadOnlySet<string> HeldActions)
{
    public Direction? GroupDirection { get; init; }
    public Direction LeftDirection { get; init; } = Direction.Center;
    public string? GroupButton { get; init; }
}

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
    private readonly KeyValuePair<string, string>[] heldBindings;
    private readonly KeyValuePair<string, string>[] pressBindings;
    private readonly StickQuantizer left;
    private readonly StickQuantizer right;
    private HashSet<string> previousButtons = new(StringComparer.Ordinal);
    private HashSet<string> sampleButtons = new(StringComparer.Ordinal);
    private bool armed;
    private long? context;
    private readonly record struct GroupSelection(string Id, Direction? Direction = null, string? Button = null);
    private GroupSelection? latchedGroup;
    private GroupSelection? displayedGroup;
    private GroupSelection? gestureGroup;
    private string? candidate;
    private string? leftOnlyGroup;
    private bool leftOnlyBlockedUntilNeutral;
    private LayerButton? groupButtonTap;
    private bool groupButtonTapBlocked;
    private readonly HashSet<string> currentHeldActions = new(StringComparer.Ordinal);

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
        var bindings = directButtons is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new(directButtons, StringComparer.Ordinal);
        var holdable = holdableDirectActions?.ToHashSet(StringComparer.Ordinal) ?? [];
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
        var assigned = this.layerButtons.Select(b => b.Button).Concat(bindings.Keys);
        if (options.CenterButton is {} center) assigned = assigned.Append(center);
        if (options.CancelButton is {} cancel) assigned = assigned.Append(cancel);
        foreach (var b in assigned)
            if (string.IsNullOrWhiteSpace(b) || !used.Add(b))
                throw new ArgumentException("Each physical button must have one unambiguous role.");
        if (bindings.Values.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Direct action is empty.");
        heldBindings = bindings.Where(binding => holdable.Contains(binding.Value)).ToArray();
        pressBindings = bindings.Where(binding => !holdable.Contains(binding.Value))
            .OrderBy(binding => binding.Key, StringComparer.Ordinal).ToArray();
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
            previousButtons.Clear();
            previousButtons.UnionWith(frame.Buttons);
            return Result(armed ? InputStatus.Ready : InputStatus.AwaitNeutral, []);
        }

        // Keep our own ordinal snapshots: callers can reuse the same mutable button set across frames.
        var prior = previousButtons;
        var current = sampleButtons;
        current.Clear();
        current.UnionWith(frame.Buttons);
        bool Pressed(string button) => current.Contains(button) && !prior.Contains(button);
        currentHeldActions.Clear();
        foreach (var binding in heldBindings)
            if (frame.Buttons.Contains(binding.Key)) currentHeldActions.Add(binding.Value);
        bool cancelPressed = options.CancelButton is {} cancel && Pressed(cancel);
        bool centerPressed = options.CenterButton is {} center && Pressed(center);
        var stableGroup = gestureGroup ?? displayedGroup;
        var previousRight = right.Current;
        var previousLeft = left.Current;
        var l = left.Update(frame.LeftX, frame.LeftY);
        var r = right.Update(frame.RightX, frame.RightY);
        var active = ResolveGroup(l, frame.Buttons);
        List<Emission> emitted = [];
        var groupButtonCenter = TrackGroupButtonTap(frame.Buttons, l, r);
        previousButtons = current;
        sampleButtons = prior;

        if (cancelPressed)
        {
            Reset();
            return Result(InputStatus.AwaitNeutral, emitted);
        }

        if (centerPressed)
        {
            // Prefer the established group: clicking a stick may move its axis in this sample.
            var group = stableGroup ?? active;
            if (group is {} selected && groups[selected.Id].CenterAction is { } action)
                emitted.Add(new(action, EmissionCause.CenterButton));
            gestureGroup = null;
            leftOnlyGroup = null;
            if(options.OnReturnLeftCenter)
                leftOnlyBlockedUntilNeutral=true;
            candidate = null;
            displayedGroup = group;
            // Keep right's current direction, so an in-flight gesture cannot re-arm until neutral.
            return Result(InputStatus.Ready, emitted);
        }

        if (options.OnReturnLeftCenter)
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
                    emitted.Add(new(centerAction, EmissionCause.LeftReturn));
                leftOnlyGroup = null;
            }
        }

        if(groupButtonCenter is not null) emitted.Add(new(groupButtonCenter,EmissionCause.GroupButtonReturn));

        var startGroup = active ?? (options.OnReturnRightOnlyGroup is {} fallback ? new GroupSelection(fallback) : (GroupSelection?)null);
        if (r != Direction.Center && previousRight == Direction.Center && startGroup is {} start)
        {
            leftOnlyGroup = null;
            gestureGroup = startGroup;
            candidate = Slot(start.Id, r);
        }
        else if (r != Direction.Center && gestureGroup is {} gesture)
            candidate = Slot(gesture.Id, r);

        if (r == Direction.Center && previousRight != Direction.Center)
        {
            if (candidate is { } action)
                emitted.Add(new(action, EmissionCause.RightReturn));
            gestureGroup = null;
            candidate = null;
        }

        displayedGroup = gestureGroup ?? active;
        foreach (var b in pressBindings)
            if (Pressed(b.Key))
                emitted.Add(new(b.Value, EmissionCause.DirectButton));
        return Result(InputStatus.Ready, emitted);
    }

    /// <summary>Discard a pending gesture and require all controls to return to rest.</summary>
    public void Reset()
    {
        armed = false; leftOnlyBlockedUntilNeutral = false;
        latchedGroup = displayedGroup = gestureGroup = null;
        candidate = leftOnlyGroup = null;
        groupButtonTap = null;
        groupButtonTapBlocked = false;
        currentHeldActions.Clear();
        previousButtons.Clear();
        sampleButtons.Clear();
        left.Reset();
        right.Reset();
    }

    private string? TrackGroupButtonTap(IReadOnlySet<string> buttons, Direction leftDirection, Direction rightDirection)
    {
        if (!options.OnReturnGroupButtonCenter) return null;

        if (groupButtonTap is null)
        {
            var active = layerButtons.FirstOrDefault(binding => buttons.Contains(binding.Button));
            if (active is null || previousButtons.Contains(active.Button)) return null;
            groupButtonTap = active;
        }

        var tap = groupButtonTap;
        if (leftDirection != Direction.Center || rightDirection != Direction.Center || buttons.Any(button => button != tap.Button))
            groupButtonTapBlocked = true;
        if (buttons.Contains(tap.Button)) return null;

        var action = !groupButtonTapBlocked && previousButtons.Contains(tap.Button) ? groups[tap.GroupId].CenterAction : null;
        groupButtonTap = null;
        groupButtonTapBlocked = false;
        return action;
    }

    private GroupSelection? ResolveGroup(Direction l, IReadOnlySet<string> buttons)
    {
        GroupSelection? selected = layerButtons.FirstOrDefault(b => buttons.Contains(b.Button)) is {} binding
            ? new(binding.GroupId, Button: binding.Button)
            : leftBindings.TryGetValue(l, out var id) ? new(id, Direction: l) : null;
        if (options.GroupMode == GroupMode.WhileHeld) return selected;
        if (selected is not null) latchedGroup = selected;
        return latchedGroup;
    }

    private EngineResult Result(InputStatus status, IReadOnlyList<Emission> emitted) =>
        new(status, displayedGroup?.Id, right.Current,
            candidate ?? (right.Current == Direction.Center && displayedGroup is {} shown
                ? groups[shown.Id].CenterAction : null), emitted,new HashSet<string>(currentHeldActions,StringComparer.Ordinal))
        { GroupDirection=displayedGroup?.Direction, GroupButton=displayedGroup?.Button, LeftDirection=left.Current };

    private string? Slot(string group, Direction direction) => groups[group].Slots.GetValueOrDefault(direction);
    private static bool IsDirection(Direction d) => (int)d >= 0 && (int)d < 8;
    private static double Radius(double x, double y) => Math.Sqrt(x * x + y * y);
    private static bool ValidAxes(InputFrame f) =>
        f.LeftX is >= -1 and <= 1 && f.LeftY is >= -1 and <= 1 &&
        f.RightX is >= -1 and <= 1 && f.RightY is >= -1 and <= 1;

    private static void ValidateOptions(EngineOptions o)
    {
        if (!Enum.IsDefined(o.GroupMode)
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
