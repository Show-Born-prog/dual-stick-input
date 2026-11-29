using DualStick.Core;

// Dependency-free behavioral checks. Exit nonzero on any failure; requires .NET 10 SDK.
// Fixtures deliberately use a small layout. They are not the product's default layout.
static InputFrame F(double lx = 0, double ly = 0, double rx = 0, double ry = 0,
    string[]? buttons = null, bool connected = true, bool enabled = true, long context = 0) =>
    new(lx, ly, rx, ry, (buttons ?? []).ToHashSet(StringComparer.Ordinal), connected, enabled, context);

static InputEngine Engine(GroupMode hold = GroupMode.WhileHeld,
    string? center = "left-stick-click", string? rightOnly = null, bool leftCenter = false, bool groupButtonCenter = false,
    bool holdableErase = false, string? cancel = "cancel")
{
    var e = new InputEngine(new() { GroupMode = hold, CenterButton = center, CancelButton = cancel,
        OnReturnRightOnlyGroup = rightOnly, OnReturnLeftCenter = leftCenter,OnReturnGroupButtonCenter=groupButtonCenter },
        [new("a", new Dictionary<Direction, string> { [Direction.East] = "e", [Direction.North] = "u" }, "a"),
         new("ka", new Dictionary<Direction, string> { [Direction.East] = "ke" }, "ka")],
        new Dictionary<Direction, string> { [Direction.NorthWest] = "a", [Direction.West] = "ka" },
        [new("layer-ka", "ka")], new Dictionary<string, string> { ["erase"] = "Backspace" },holdableErase?["Backspace"]:null);
    e.Step(F());
    return e;
}

static string[] Run(InputEngine engine, params InputFrame[] frames) =>
    frames.SelectMany(f => engine.Step(f).Emissions).Select(x => x.ActionId).ToArray();

static void Equal(IEnumerable<string> actual, params string[] expected)
{
    if (!actual.SequenceEqual(expected))
        throw new Exception($"Expected [{string.Join(',', expected)}]; got [{string.Join(',', actual)}]");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var checks = new (string Name, Action Check)[]
{
    ("Reused button sets keep ordinal press order, edge detection and independent held results", () =>
    {
        var e = new InputEngine(new(), [new("g", new Dictionary<Direction,string>())],
            new Dictionary<Direction,string>(), directButtons: new Dictionary<string,string>
            { ["Z"]="last", ["A"]="first", ["B"]="hold" }, holdableDirectActions: ["hold"]);
        var buttons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var frame = F() with { Buttons = buttons };
        e.Step(frame);
        buttons.UnionWith(["Z","a","b"]);
        var pressed = e.Step(frame);
        Equal(pressed.Emissions.Select(x=>x.ActionId), "last");
        buttons.Clear();
        e.Step(frame);
        buttons.UnionWith(["Z","A"]);
        Equal(e.Step(frame).Emissions.Select(x=>x.ActionId), "first", "last");
        Equal(e.Step(frame).Emissions.Select(x=>x.ActionId));
        Equal(pressed.HeldActions, "hold");
    }),
    ("HUD identifies the locked group source even when inputs share an ID", () =>
    {
        var e=Engine(hold:GroupMode.Latched,rightOnly:"ka");
        Require(e.Step(F(rx:1)) is {GroupId:"ka",GroupDirection:null,GroupButton:null},"Standalone source");
        e.Step(F());
        Require(e.Step(F(lx:-1,rx:1)) is {GroupDirection:Direction.West, GroupButton:null},"Left source");
        Require(e.Step(F(rx:1,buttons:["layer-ka"])) is {GroupDirection:Direction.West,GroupButton:null},"Gesture changed source");
        Require(e.Step(F(buttons:["layer-ka"])) is {GroupDirection:null,GroupButton:"layer-ka"},"Button source");
        Require(e.Step(F()) is {GroupButton:"layer-ka"},"Latched source");
        Require(e.Step(F(connected:false)) is {GroupId:null,GroupDirection:null,GroupButton:null},"Source survived disconnect");
    }),
    ("B: no emission until return, then identical character can repeat", () =>
    {
        var e = Engine();
        Equal(Run(e, F(-1,-1,1), F(-1,-1,1)));
        Equal(Run(e, F(-1,-1), F(-1,-1,1), F(-1,-1)), "e", "e");
    }),
    ("B: direction can be corrected before returning", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(-1,-1,0,-1), F(-1,-1)), "u")),
    ("B: inward path below engage radius preserves candidate", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(-1,-1,0,-0.4), F(-1,-1)), "e")),
    ("B: optional right-only gesture uses its configured group", () =>
        Equal(Run(Engine(rightOnly:"ka"), F(rx:1), F()), "ke")),
    ("B: right-only gesture remains disabled by default", () =>
        Equal(Run(Engine(), F(rx:1), F()))),
    ("B: optional left-only return emits the selected center", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1), F(), F(-1,0), F()), "a", "ka")),
    ("B: left-only center remains disabled by default", () =>
        Equal(Run(Engine(), F(-1,-1), F()))),
    ("B: right movement cancels an apparent left-only gesture", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1), F(-1,-1,1), F()), "e")),
    ("B: right returning before left cannot re-arm left-only input", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1,1), F(-1,-1), F()), "e")),
    ("B: left-only input re-arms after both sticks become neutral", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1,1), F(-1,-1), F(), F(-1,0), F()), "e", "ka")),
    ("B: optional group-button-only return emits its center", () =>
        Equal(Run(Engine(groupButtonCenter:true),F(buttons:["layer-ka"]),F()),"ka")),
    ("B: group-button center remains disabled by default", () =>
        Equal(Run(Engine(),F(buttons:["layer-ka"]),F()))),
    ("B: stick use suppresses group-button center without suppressing the selected character", () =>
    {
        Equal(Run(Engine(groupButtonCenter:true),F(buttons:["layer-ka"]),F(rx:1,buttons:["layer-ka"]),F(buttons:["layer-ka"]),F()),"ke");
        Equal(Run(Engine(groupButtonCenter:true),F(buttons:["layer-ka"]),F(-1,-1,buttons:["layer-ka"]),F(buttons:["layer-ka"]),F()));
    }),
    ("Group is captured even if left changes during the gesture", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(-1,0,1), F(-1,0)), "e")),
    ("Simultaneous return of both sticks commits the captured group", () =>
        Equal(Run(Engine(), F(-1,-1,1), F()), "e")),
    ("Unassigned former confirm button does not commit a pending candidate", () =>
    {
        var e = Engine();
        Equal(Run(e, F(-1,-1,1), F(-1,-1,1,buttons:["confirm"]), F(-1,-1,1)));
        Equal(Run(e, F(-1,-1)), "e");
    }),
    ("Center action consumes a pending return gesture", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(-1,-1,1,buttons:["left-stick-click"]), F(-1,-1)), "a")),
    ("Center action consumes a pending left-only return gesture", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1), F(-1,-1,buttons:["left-stick-click"]), F()), "a")),
    ("Held center button cannot re-arm left-only input before neutral", () =>
        Equal(Run(Engine(leftCenter:true), F(-1,-1), F(-1,-1,buttons:["left-stick-click"]),
            F(-1,-1,buttons:["left-stick-click"]), F(-1,-1), F()), "a")),
    ("Center action uses stable group across click-induced axis movement", () =>
        Equal(Run(Engine(), F(-1,-1), F(-1,0,buttons:["left-stick-click"])), "a")),
    ("Center button can be rebound", () =>
        Equal(Run(Engine(center:"other"), F(-1,-1), F(-1,-1,buttons:["other"])), "a")),
    ("Button-only group selection and button precedence", () =>
        Equal(Run(Engine(), F(rx:1,buttons:["layer-ka"]), F(buttons:["layer-ka"]),
            F(-1,-1,1,buttons:["layer-ka"]), F(-1,-1,buttons:["layer-ka"])), "ke", "ke")),
    ("Latched group remains selected after left returns", () =>
        Equal(Run(Engine(hold:GroupMode.Latched), F(-1,-1), F(), F(rx:1), F()), "e")),
    ("Momentary group is absent after left returns", () =>
        Equal(Run(Engine(), F(-1,-1), F(), F(rx:1), F()))),
    ("Right-first movement cannot be armed by later left movement", () =>
        Equal(Run(Engine(), F(rx:1), F(-1,-1,1), F(-1,-1), F(-1,-1,1), F(-1,-1)), "e")),
    ("Unknown candidate produces no output", () =>
        Equal(Run(Engine(), F(-1,-1,-1), F(-1,-1)))),
    ("Unassigned center button preserves stick-only center on return", () =>
    {
        var engine=Engine(center:null,leftCenter:true);
        Equal(Run(engine,F(-1,-1),F(-1,-1,buttons:["left-stick-click"])));
        Equal(Run(engine,F()),"a");
    }),
    ("Cleared cancel binding lets the pending gesture commit on return", () =>
        Equal(Run(Engine(cancel:null), F(-1,-1,1), F(-1,-1,1,buttons:["cancel"]), F(-1,-1)), "e")),
    ("Cancel discards pending output and waits for neutral", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(-1,-1,1,buttons:["cancel"]), F(-1,-1),
            F(), F(-1,-1,1), F()), "e")),
    ("Disconnect discards output; reconnect while tilted is ignored", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(connected:false), F(-1,-1,1), F(), F(-1,-1,1), F()), "e")),
    ("Pause discards pending output", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(enabled:false), F()))),
    ("Focus/context change cannot deliver an old candidate", () =>
        Equal(Run(Engine(), F(-1,-1,1), F(context:1)))),
    ("NaN axes fail closed and require neutral", () =>
    {
        var e = Engine(); e.Step(F(-1,-1,1));
        Require(e.Step(F(rx:double.NaN)).Status == InputStatus.InvalidSample, "Invalid sample was accepted.");
        Equal(Run(e, F()));
    }),
    ("Small center drift cannot start a gesture", () =>
        Equal(Run(Engine(), F(-1,-1,0.2,0.2), F(-1,-1,0.1,0.1), F(-1,-1)))),
    ("Angular boundary jitter retains the selected sector", () =>
    {
        var e = Engine(); e.Step(F(-1,-1,1));
        var angle = 25 * Math.PI / 180;
        var r = e.Step(F(-1,-1,Math.Cos(angle),Math.Sin(angle)));
        Require(r.RightDirection == Direction.East, "Boundary jitter changed sector.");
        Equal(Run(e, F()), "e");
    }),
    ("Direct button emits once per press, with no automatic repeat", () =>
        Equal(Run(Engine(), F(buttons:["erase"]), F(buttons:["erase"]), F(), F(buttons:["erase"])),
            "Backspace", "Backspace")),
    ("Holdable direct action follows physical press state without one-shot emission", () =>
    {
        var engine=Engine(holdableErase:true);
        var pressed=engine.Step(F(buttons:["erase"]));var held=engine.Step(F(buttons:["erase"]));var released=engine.Step(F());
        Require(pressed.Emissions.Count==0 && pressed.HeldActions.SetEquals(["Backspace"]),"Hold did not start.");
        Require(held.Emissions.Count==0 && held.HeldActions.SetEquals(["Backspace"]),"Hold did not persist.");
        Require(released.Emissions.Count==0 && released.HeldActions.Count==0,"Hold did not release.");
    }),
    ("Conflicting button roles are rejected", () =>
    {
        bool rejected = false;
        try { Engine(center:"cancel"); } catch (ArgumentException) { rejected = true; }
        Require(rejected, "Conflicting role was accepted.");
    }),
    ("Unknown right-only group is rejected", () =>
    {
        bool rejected=false;
        try { Engine(rightOnly:"missing"); } catch(ArgumentException) { rejected=true; }
        Require(rejected,"Unknown fallback group was accepted.");
    }),
    ("All eight directions are reachable and stable", () =>
    {
        for (var i = 0; i < 8; ++i)
        {
            var e = Engine(); var angle = i * Math.PI / 4;
            var r = e.Step(F(-1,-1,Math.Cos(angle),Math.Sin(angle)));
            Require((int)r.RightDirection == i, $"Direction {i} was not reachable.");
        }
    })
};

var failures = 0;
foreach (var check in checks)
{
    try { check.Check(); Console.WriteLine($"PASS {check.Name}"); }
    catch (Exception e) { failures++; Console.Error.WriteLine($"FAIL {check.Name}: {e.Message}"); }
}
Console.WriteLine($"{checks.Length - failures}/{checks.Length} checks passed.");
return failures == 0 ? 0 : 1;
