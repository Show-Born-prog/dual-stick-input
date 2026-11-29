using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DualStick.Core;

namespace DualStick.Runtime;

public enum ActionKind { Keys, SmallTransform, VoicingTransform, CombinedTransform, Text, ToggleInputLayer, SetLatinLayer, SetKanaLayer, ToggleHud, ToggleInput }
public enum InputLayer { Kana, Latin }
public sealed record ActionBinding(string Label, string[] Keys, ActionKind Kind = ActionKind.Keys, string? Text = null)
{
    [JsonIgnore]
    public bool PhysicalButtonOnly => Kind is ActionKind.ToggleHud or ActionKind.ToggleInput;
}
public sealed class LayerControls
{
    public LayerControls Copy() => (LayerControls)MemberwiseClone();

    internal static LayerControls FromOptions(EngineOptions options) => new()
    {
        CenterButton = options.CenterButton,
        CancelButton = options.CancelButton,
        OnReturnRightOnlyGroup = options.OnReturnRightOnlyGroup,
        OnReturnLeftCenter = options.OnReturnLeftCenter,
        OnReturnGroupButtonCenter = options.OnReturnGroupButtonCenter
    };

    public EngineOptions ApplyTo(EngineOptions options) => options with
    {
        CenterButton = CenterButton,
        CancelButton = CancelButton,
        OnReturnRightOnlyGroup = OnReturnRightOnlyGroup,
        OnReturnLeftCenter = OnReturnLeftCenter,
        OnReturnGroupButtonCenter = OnReturnGroupButtonCenter
    };

    public string? CenterButton { get; set; }="LS";
    public string? CancelButton { get; set; }="Minus";
    public string? OnReturnRightOnlyGroup { get; set; }
    public bool OnReturnLeftCenter { get; set; }
    public bool OnReturnGroupButtonCenter { get; set; }
}
public sealed class HudSettings
{
    // Older window-style profiles omit DialsOnly. Use an explicit preset for new profiles and reset.
    public static HudSettings DefaultDisplay() => new() { DialsOnly = true };
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool DialsOnly { get; set; }
    public double Opacity { get; set; } = 0.92;
    public double? Left { get; set; }
    public double? Top { get; set; }
}
public sealed partial class Profile
{
    private const string HudToggleActionId = "hud:toggle";
    public int Version { get; set; } = 4;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ControllerModel { get; set; }
    public string Name { get; set; } = "日本語・暫定配列";
    public EngineOptions Options { get; set; } = new()
    {
        CenterButton = "LS", CancelButton = "Minus"
    };
    public Dictionary<Direction, string> Left { get; set; } = [];
    public List<GroupBinding> Groups { get; set; } = [];
    public List<LayerButton> Layers { get; set; } = [];
    public Dictionary<string, string> Buttons { get; set; } = [];
    public Dictionary<string, ActionBinding> Actions { get; set; } = [];
    public Dictionary<string, string> GroupNames { get; set; } = [];
    public Dictionary<Direction, string> LatinLeft { get; set; } = [];
    public List<GroupBinding> LatinGroups { get; set; } = [];
    public Dictionary<string, string> LatinGroupNames { get; set; } = [];
    public List<LayerButton> LatinLayers { get; set; } = [];
    public Dictionary<string,string> LatinButtons { get; set; } = [];
    public LayerControls LatinControls { get; set; } = new();
    // Retain the source's assignments while standalone input is disabled.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<InputLayer, string>? DisabledRightOnlyGroups { get; set; }
    public HudSettings Hud { get; set; } = new();

    public static readonly string[] PhysicalButtons =
        ["A", "B", "X", "Y", "L", "R", "ZL", "ZR", "LS", "RS", "Plus", "Minus", "Up", "Down", "Left", "Right", "Home", "Capture"];
    private static readonly string[] HoldableDirectActions=["key:Backspace","key:Shift"];
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public InputEngine CreateEngine(InputLayer inputLayer = InputLayer.Kana)
    {
        if (Version != 4) throw new ArgumentException("未対応のプロファイル形式です。");
        if(!Enum.IsDefined(inputLayer)) throw new ArgumentException("未対応の入力レイヤーです。");
        if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("配列名が空です。");
        if (Groups is null || Left is null || Layers is null || Buttons is null || Actions is null || Options is null
            || GroupNames is null || LatinGroups is null || LatinLeft is null || LatinGroupNames is null
            || LatinLayers is null || LatinButtons is null || LatinControls is null || Hud is null)
            throw new ArgumentException("設定の必須項目がありません。");
        if (!double.IsFinite(Hud.Opacity) || Hud.Opacity is < 0.25 or > 1
            || Hud.Left is { } hudLeft && !double.IsFinite(hudLeft)
            || Hud.Top is { } hudTop && !double.IsFinite(hudTop))
            throw new ArgumentException("HUDの透明度または位置が不正です。");
        ValidateLayout("かな",Groups,Left,GroupNames);
        ValidateLayout("英字",LatinGroups,LatinLeft,LatinGroupNames);
        if(!Groups.Select(group=>group.Id).ToHashSet(StringComparer.Ordinal)
            .SetEquals(LatinGroups.Select(group=>group.Id)))
            throw new ArgumentException("かな・英字レイヤーのグループIDを一致させてください。");
        if (DisabledRightOnlyGroups?.Any(entry => !Enum.IsDefined(entry.Key)
            || ControlsFor(entry.Key).OnReturnRightOnlyGroup != null
            || !GroupsFor(entry.Key).Any(group => group.Id == entry.Value)) == true)
            throw new ArgumentException("無効にした右スティック単独入力の割当が不正です。");
        var assignedButtons = AssignedPhysicalButtons(InputLayer.Kana).Concat(AssignedPhysicalButtons(InputLayer.Latin)).ToArray();
        static bool KnownButton(string id)=>PhysicalButtons.Contains(id) || id is "Touchpad" or "FnLeft" or "FnRight";
        if (assignedButtons.Any(button => !KnownButton(button)))
            throw new ArgumentException("未対応の物理ボタンです。");
        foreach (var action in Actions)
        {
            if (string.IsNullOrWhiteSpace(action.Key) || action.Value is null || string.IsNullOrWhiteSpace(action.Value.Label)
                || action.Value.Keys is null || action.Value.Keys.Length > 16
                || !Enum.IsDefined(action.Value.Kind)
                || action.Value.Kind == ActionKind.Keys && (action.Value.Keys.Length == 0 || action.Value.Text is not null)
                || action.Value.Kind == ActionKind.Text && (action.Value.Keys.Length != 0 || string.IsNullOrEmpty(action.Value.Text) || action.Value.Text.Length > 16)
                || action.Value.Kind is not ActionKind.Keys and not ActionKind.Text
                    && (action.Value.Keys.Length != 0 || action.Value.Text is not null))
                throw new ArgumentException("アクションの表示名・種類・単発キーが不正です。");
            foreach (var key in action.Value.Keys) _ = KeyCatalog.Resolve(key);
        }
        var slotActions = Groups.Concat(LatinGroups).SelectMany(g => g.Slots.Values.Concat(g.CenterAction is { } c ? [c] : []));
        foreach (var id in slotActions)
        {
            if (!Actions.TryGetValue(id,out var action)) throw new ArgumentException($"未定義アクション：{id}");
            if (action.PhysicalButtonOnly) throw new ArgumentException($"{action.Label}は物理ボタンに割り当ててください。");
        }
        foreach (var id in Buttons.Values.Concat(LatinButtons.Values))
            if (!Actions.ContainsKey(id)) throw new ArgumentException($"未定義アクション：{id}");
        var kana=new InputEngine(OptionsFor(InputLayer.Kana),Groups,Left,Layers,Buttons,HoldableDirectActions);
        var latin=new InputEngine(OptionsFor(InputLayer.Latin),LatinGroups,LatinLeft,LatinLayers,LatinButtons,HoldableDirectActions);
        return inputLayer==InputLayer.Kana ? kana : latin;
    }

    public IEnumerable<string> AssignedPhysicalButtons(InputLayer inputLayer)
    {
        var controls=ControlsFor(inputLayer);
        var buttons = LayersFor(inputLayer).Select(binding=>binding.Button).Concat(ButtonsFor(inputLayer).Keys);
        if (controls.CenterButton is {} center) buttons = buttons.Append(center);
        return controls.CancelButton is {} cancel ? buttons.Append(cancel) : buttons;
    }

    private static void ValidateLayout(string label,List<GroupBinding> groups,Dictionary<Direction,string> left,
        Dictionary<string,string> names)
    {
        if(groups.Select(group=>group.Id).Distinct(StringComparer.Ordinal).Count()!=groups.Count)
            throw new ArgumentException($"{label}レイヤーのグループIDが重複しています。");
        foreach(var group in groups)
            if(!names.TryGetValue(group.Id,out var name) || string.IsNullOrWhiteSpace(name))
                throw new ArgumentException($"{label}レイヤーのグループ表示名がありません：{group.Id}");
        if(!names.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(groups.Select(group=>group.Id))
            || names.Values.Any(string.IsNullOrWhiteSpace)
            || names.Values.Distinct(StringComparer.Ordinal).Count()!=names.Count)
            throw new ArgumentException($"{label}レイヤーのグループ表示名は不足・余分・空欄・重複にできません。");
        if(left.Values.Any(groupId=>groups.All(group=>group.Id!=groupId)))
            throw new ArgumentException($"{label}レイヤーの左方向に未定義グループがあります。");
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public Profile Copy() => FromJson(ToJson());
    public static Profile FromJson(string json)
    {
        var node = JsonNode.Parse(json);
        string? legacyHudButton = null;
        string? legacyPauseButton = null;
        // Older profiles stored the experimental commit mode and the C-mode button.
        if (node is JsonObject root)
        {
            if ((root["Version"]?.GetValue<int>() ?? 3) is 1 or 2 or 3)
            {
                legacyPauseButton = root.ContainsKey("PauseButton")
                    ? root["PauseButton"]?.GetValue<string>() ?? throw new ArgumentException("停止ボタンが空です。")
                    : "Plus";
                root.Remove("PauseButton");
            }
            if (root["Options"] is JsonObject options)
            {
                options.Remove("CommitMode");
                options.Remove("ConfirmButton");
            }
            if (root["LatinControls"] is JsonObject latinControls)
                latinControls.Remove("ConfirmButton");
            legacyHudButton = root["HudToggleButton"]?.GetValue<string>();
            root.Remove("HudToggleButton");
        }
        var profile = node.Deserialize<Profile>(JsonOptions) ?? throw new ArgumentException("設定が空です。");
        profile.Upgrade(legacyPauseButton);
        if (legacyHudButton is not null)
        {
            profile.Buttons.TryAdd(legacyHudButton,HudToggleActionId);
            profile.LatinButtons.TryAdd(legacyHudButton,HudToggleActionId);
        }
        _ = profile.CreateEngine();
        return profile;
    }
    public string Label(string? id) => id is not null && Actions.TryGetValue(id, out var a) ? a.Label : "—";
    public IReadOnlyList<GroupBinding> GroupsFor(InputLayer inputLayer)=>inputLayer==InputLayer.Kana ? Groups : LatinGroups;
    public IReadOnlyDictionary<Direction,string> LeftFor(InputLayer inputLayer)=>inputLayer==InputLayer.Kana ? Left : LatinLeft;
    public IReadOnlyList<LayerButton> LayersFor(InputLayer inputLayer)=>inputLayer==InputLayer.Kana ? Layers : LatinLayers;
    public IReadOnlyDictionary<string,string> ButtonsFor(InputLayer inputLayer)=>inputLayer==InputLayer.Kana ? Buttons : LatinButtons;
    public LayerControls ControlsFor(InputLayer inputLayer) =>
        inputLayer == InputLayer.Kana ? LayerControls.FromOptions(Options) : LatinControls;
    public EngineOptions OptionsFor(InputLayer inputLayer) => ControlsFor(inputLayer).ApplyTo(Options);
    public string GroupLabel(string? id,InputLayer inputLayer=InputLayer.Kana)
    {
        var names=inputLayer==InputLayer.Kana ? GroupNames : LatinGroupNames;
        return id is not null && names.TryGetValue(id,out var name) ? name : "—";
    }

    private void Upgrade(string? legacyPauseButton)
    {
        var previousVersion=Version;
        Hud ??= new();
        GroupNames ??= [];
        foreach (var group in Groups ?? []) GroupNames.TryAdd(group.Id, group.Id);
        if (Groups is null || Actions is null) return;
        AddTransformActions(this);
        AddExtendedKanaActions(this);
        AddSymbolActions(this);
        AddKeyActions(this);
        AddExtraGroups(this);
        AddLatinActions(this);
        AddNumberActions(this);
        AddInputLayerActions(this);
        AddHudToggleAction(this);
        if(previousVersion==1) AddLatinLayout(this);
        if(previousVersion is 1 or 2) InitializeLatinInput(this);
        var toggleId = EnsureInputToggleAction();
        if (legacyPauseButton != null)
        {
            if (!Buttons.TryAdd(legacyPauseButton,toggleId) || !LatinButtons.TryAdd(legacyPauseButton,toggleId))
                throw new ArgumentException("旧設定の停止ボタンが他の割当てと重複しています。");
            Version=4;
        }
    }

}
