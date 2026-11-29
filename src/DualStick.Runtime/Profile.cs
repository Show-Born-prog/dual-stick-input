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
public sealed class Profile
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
    public LayerControls ControlsFor(InputLayer inputLayer)=>inputLayer==InputLayer.Kana ? new()
    {
        CenterButton=Options.CenterButton,CancelButton=Options.CancelButton,
        OnReturnRightOnlyGroup=Options.OnReturnRightOnlyGroup,OnReturnLeftCenter=Options.OnReturnLeftCenter,
        OnReturnGroupButtonCenter=Options.OnReturnGroupButtonCenter
    } : LatinControls;
    public EngineOptions OptionsFor(InputLayer inputLayer)
    {
        var controls=ControlsFor(inputLayer);
        return Options with {CenterButton=controls.CenterButton,CancelButton=controls.CancelButton,
            OnReturnRightOnlyGroup=controls.OnReturnRightOnlyGroup,OnReturnLeftCenter=controls.OnReturnLeftCenter,
            OnReturnGroupButtonCenter=controls.OnReturnGroupButtonCenter};
    }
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

    public static Profile Japanese()
    {
        var p = new Profile { Hud = HudSettings.DefaultDisplay() };
        void Kana(string text, string keys) => p.Actions.Add(text, new(text, keys.Select(c => c.ToString().ToUpperInvariant()).ToArray()));
        string[] rows = ["あいうえお", "かきくけこ", "さしすせそ", "たちつてと", "なにぬねの", "はひふへほ", "まみむめも", "らりるれろ",
            "がぎぐげご", "ざじずぜぞ", "だぢづでど", "ばびぶべぼ", "ぱぴぷぺぽ"];
        string[] roman = ["a i u e o", "ka ki ku ke ko", "sa shi su se so", "ta chi tsu te to", "na ni nu ne no", "ha hi fu he ho", "ma mi mu me mo", "ra ri ru re ro",
            "ga gi gu ge go", "za ji zu ze zo", "da di du de do", "ba bi bu be bo", "pa pi pu pe po"];
        for (int i = 0; i < rows.Length; i++)
        {
            var keys = roman[i].Split(' ');
            for (int j = 0; j < 5; j++) Kana(rows[i][j].ToString(), keys[j]);
        }
        foreach (var entry in new[] { ("や","ya"),("ゆ","yu"),("よ","yo"),("わ","wa"),("を","wo"),("ん","nn"),
            ("ぁ","xa"),("ぃ","xi"),("ぅ","xu"),("ぇ","xe"),("ぉ","xo"),("っ","xtsu"),("ゃ","xya"),("ゅ","xyu"),("ょ","xyo") })
            Kana(entry.Item1, entry.Item2);
        AddExtendedKanaActions(p);
        foreach (var entry in new[] { ("ー","Minus"),("、","Comma"),("。","Period"),("「","OpenBracket"),("」","CloseBracket") })
            p.Actions.Add(entry.Item1, new(entry.Item1, [entry.Item2]));
        AddKeyActions(p);
        AddSymbolActions(p);
        Direction[] cardinal = [Direction.West, Direction.North, Direction.East, Direction.South];
        Direction[] diagonal = [Direction.NorthWest, Direction.NorthEast, Direction.SouthEast, Direction.SouthWest];
        string[] extra = ["ぁぃぅぇ", "がぎぐげ", "ざじずぜ", "だぢづで", "やゆよん", "ばびぶべ", "ぱぴぷぺ", "わをー、"];
        Direction[] left = [Direction.NorthWest,Direction.North,Direction.NorthEast,Direction.East,Direction.SouthEast,Direction.South,Direction.SouthWest,Direction.West];
        for (int i = 0; i < 8; i++)
        {
            var slots = new Dictionary<Direction, string>();
            for (int j = 0; j < 4; j++) { slots[cardinal[j]] = rows[i][j + 1].ToString(); slots[diagonal[j]] = extra[i][j].ToString(); }
            var name = rows[i][0] + "行";
            p.Groups.Add(new(name, slots, rows[i][0].ToString()));
            p.GroupNames[name] = name;
            p.Left.Add(left[i], name);
        }
        p.Groups.Add(new("補助", new Dictionary<Direction, string>
        {
            [Direction.West]="ぞ",[Direction.North]="ど",[Direction.East]="ぼ",[Direction.South]="ぽ",
            [Direction.NorthWest]="。",[Direction.NorthEast]="「",[Direction.SouthEast]="」",[Direction.SouthWest]="key:ImeToggle"
        }, "ご"));
        p.GroupNames["補助"] = "補助";
        p.Groups.Add(new("小文字", new Dictionary<Direction, string>
        {
            [Direction.West]="ゃ",[Direction.North]="ゅ",[Direction.East]="ょ",[Direction.South]="ぉ",
            [Direction.NorthWest]="ぁ",[Direction.NorthEast]="ぃ",[Direction.SouthEast]="ぅ",[Direction.SouthWest]="ぇ"
        }, "っ"));
        p.GroupNames["小文字"] = "小文字";
        AddTransformActions(p);
        AddExtraGroups(p);
        AddLatinActions(p);
        AddNumberActions(p);
        AddInputLayerActions(p);
        AddHudToggleAction(p);
        AddLatinLayout(p);
        p.Layers = [new("L", "補助"), new("R", "小文字")];
        p.Buttons = new() { ["A"]="key:Enter",["B"]="key:Backspace",["X"]="key:Escape",["Y"]="key:Space",
            ["ZL"]="key:F6",["RS"]="key:F7",["Up"]="key:Up",["Down"]="key:Down",["Left"]="key:Left",["Right"]="key:Right",
            ["Home"]="layer:toggle" };
        p.Buttons["Plus"]=p.EnsureInputToggleAction();
        InitializeLatinInput(p);
        _ = p.CreateEngine();
        return p;
    }

    private static void AddTransformActions(Profile p)
    {
        p.Actions.TryAdd("transform:small", new("直前文字を小文字化", [], ActionKind.SmallTransform));
        p.Actions.TryAdd("transform:voicing", new("直前文字の濁点・半濁点", [], ActionKind.VoicingTransform));
        p.Actions.TryAdd("transform:combined", new("直前文字の小文字・濁点・半濁点", [], ActionKind.CombinedTransform));
    }

    private static void AddExtendedKanaActions(Profile p)
    {
        p.Actions.TryAdd("ゎ",new("ゎ",["X","W","A"]));
        p.Actions.TryAdd("ゔ",new("ゔ",["V","U"]));
        p.Actions.TryAdd("ヴ",new("ヴ",[],ActionKind.Text,"ヴ"));
    }

    private static void AddInputLayerActions(Profile p)
    {
        p.Actions.TryAdd("layer:toggle",new("英字 / かな切替",[],ActionKind.ToggleInputLayer));
        p.Actions.TryAdd("layer:latin",new("英字",[],ActionKind.SetLatinLayer));
        p.Actions.TryAdd("layer:kana",new("かな",[],ActionKind.SetKanaLayer));
    }

    private static void AddHudToggleAction(Profile p) =>
        p.Actions.TryAdd(HudToggleActionId,new("HUDの表示 / 非表示",[],ActionKind.ToggleHud));

    private string EnsureInputToggleAction()
    {
        // An imported profile may already use the new built-in ID for a custom action.
        var id="input:toggle";
        for (int suffix=2; Actions.TryGetValue(id,out var existing); suffix++)
        {
            if (existing.Kind==ActionKind.ToggleInput) return id;
            id=$"input:toggle:{suffix}";
        }
        Actions.Add(id,new("入力の有効 / 無効",[],ActionKind.ToggleInput));
        return id;
    }

    private static void AddKeyActions(Profile p)
    {
        foreach(var key in KeyCatalog.Names)
            p.Actions.TryAdd("key:"+key,new("キー "+key,[key]));
    }

    private static void AddLatinActions(Profile p)
    {
        for(char letter='a';letter<='z';letter++)
        {
            var lower=letter.ToString();var upper=char.ToUpperInvariant(letter).ToString();
            p.Actions.TryAdd("latin:lower:"+lower,new(lower,[],ActionKind.Text,lower));
            p.Actions.TryAdd("latin:upper:"+upper,new(upper,[],ActionKind.Text,upper));
        }
    }

    private static void AddNumberActions(Profile p)
    {
        for(char digit='0';digit<='9';digit++)
        {
            var text=digit.ToString();
            p.Actions.TryAdd("number:"+text,new(text,[],ActionKind.Text,text));
        }
    }

    private static void AddLatinLayout(Profile p)
    {
        string[] rows=["abc","def","ghi","jkl","mno","pqrs","tuv","wxyz"];
        string[] names=["ABC","DEF","GHI","JKL","MNO","PQRS","TUV","WXYZ","数字","記号","補助","予備"];
        var directions=new[]{Direction.West,Direction.North,Direction.East};
        p.LatinGroups=[];p.LatinGroupNames=[];
        for(var index=0;index<p.Groups.Count;index++)
        {
            var source=p.Groups[index];var slots=new Dictionary<Direction,string>();string? center=null;
            if(index<rows.Length)
            {
                center="latin:lower:"+rows[index][0];
                for(var letter=1;letter<rows[index].Length;letter++) slots[directions[letter-1]]="latin:lower:"+rows[index][letter];
            }
            p.LatinGroups.Add(new(source.Id,slots,center));
            p.LatinGroupNames[source.Id]=index<names.Length ? names[index] : "英字"+(index+1);
        }
        p.LatinLeft=new(p.Left);
    }

    private static void InitializeLatinInput(Profile p)
    {
        p.LatinLayers=p.Layers.Select(binding=>new LayerButton(binding.Button,binding.GroupId)).ToList();
        p.LatinButtons=new(p.Buttons,StringComparer.Ordinal);
        p.LatinControls=new()
        {
            CenterButton=p.Options.CenterButton,CancelButton=p.Options.CancelButton,
            OnReturnRightOnlyGroup=p.Options.OnReturnRightOnlyGroup,OnReturnLeftCenter=p.Options.OnReturnLeftCenter,
            OnReturnGroupButtonCenter=p.Options.OnReturnGroupButtonCenter
        };
    }

    private static void AddSymbolActions(Profile p)
    {
        var managed=new Dictionary<string,ActionBinding>(StringComparer.Ordinal);
        static IEnumerable<char> AsciiPunctuation()=>Enumerable.Range(0x21,0x0f).Concat(Enumerable.Range(0x3a,0x07))
            .Concat(Enumerable.Range(0x5b,0x06)).Concat(Enumerable.Range(0x7b,0x04)).Select(code=>(char)code);
        foreach(var half in AsciiPunctuation())
        {
            var full=(char)(half+0xfee0);
            managed["symbol:"+half]=new($"{half} (半角)",[],ActionKind.Text,half.ToString());
            managed["symbol:"+full]=new($"{full} (全角)",[],ActionKind.Text,full.ToString());
        }
        managed["symbol:space"]=new("半角スペース",[],ActionKind.Text," ");
        managed["symbol:fullwidth-space"]=new("全角スペース",[],ActionKind.Text,"　");
        var japanesePairs=new (char Half,char Full,string FullId)[]
        {
            ('｡','。',"。"),('｢','「',"「"),('｣','」',"」"),('､','、',"、"),('･','・',"symbol:・"),('ｰ','ー',"ー"),('¥','￥',"symbol:￥")
        };
        foreach(var pair in japanesePairs)
        {
            managed["symbol:"+pair.Half]=new($"{pair.Half} (半角)",[],ActionKind.Text,pair.Half.ToString());
            if(pair.FullId.StartsWith("symbol:",StringComparison.Ordinal))
                managed[pair.FullId]=new($"{pair.Full} (全角)",[],ActionKind.Text,pair.Full.ToString());
            else
                p.Actions[pair.FullId]=new($"{pair.Full} (全角)",[],ActionKind.Text,pair.Full.ToString());
        }
        var allowed=managed.Keys.ToHashSet(StringComparer.Ordinal);
        var obsolete=p.Actions.Keys.Where(id=>id.StartsWith("symbol:",StringComparison.Ordinal) && !allowed.Contains(id)).ToHashSet(StringComparer.Ordinal);
        foreach(var id in obsolete) p.Actions.Remove(id);
        if(obsolete.Count>0)
        {
            static List<GroupBinding> RemoveAssignments(IEnumerable<GroupBinding> groups,HashSet<string> removed)=>groups.Select(group=>new GroupBinding(group.Id,
                group.Slots.Where(slot=>!removed.Contains(slot.Value)).ToDictionary(slot=>slot.Key,slot=>slot.Value),
                group.CenterAction is { } center && removed.Contains(center) ? null : group.CenterAction)).ToList();
            p.Groups=RemoveAssignments(p.Groups,obsolete);
            if(p.LatinGroups is not null) p.LatinGroups=RemoveAssignments(p.LatinGroups,obsolete);
            if(p.Buttons is not null)
                foreach(var button in p.Buttons.Where(binding=>obsolete.Contains(binding.Value)).Select(binding=>binding.Key).ToArray()) p.Buttons.Remove(button);
            if(p.LatinButtons is not null)
                foreach(var button in p.LatinButtons.Where(binding=>obsolete.Contains(binding.Value)).Select(binding=>binding.Key).ToArray()) p.LatinButtons.Remove(button);
        }
        foreach(var action in managed) p.Actions[action.Key]=action.Value;
    }

    private static void AddExtraGroups(Profile p)
    {
        if (p.Groups.All(g => g.Id != "記号"))
        {
            p.Groups.Add(new("記号", new Dictionary<Direction, string>
            {
                [Direction.West]="、", [Direction.North]="key:OpenBracket", [Direction.East]="。", [Direction.South]="key:CloseBracket",
                [Direction.NorthWest]="key:Comma", [Direction.NorthEast]="key:Period",
                [Direction.SouthEast]="key:Slash", [Direction.SouthWest]="key:Minus"
            }, "ー"));
            p.GroupNames["記号"]="記号";
        }
        if (p.Groups.All(g => g.Id != "文字変換"))
        {
            p.Groups.Add(new("文字変換", new Dictionary<Direction, string>
            {
                [Direction.West]="transform:small", [Direction.East]="transform:voicing", [Direction.South]="transform:combined"
            }));
            p.GroupNames["文字変換"]="文字変換";
        }
    }
}

public readonly record struct KeyStroke(ushort VirtualKey, bool Extended = false, char? Unicode = null);
public static class KeyCatalog
{
    private static readonly Dictionary<string, KeyStroke> Keys = Build();
    public static IEnumerable<string> Names => Keys.Keys;
    public static KeyStroke Resolve(string name) => name is not null && Keys.TryGetValue(name, out var key)
        ? key : throw new ArgumentException($"未対応キー：{name}");
    private static Dictionary<string, KeyStroke> Build()
    {
        var keys = new Dictionary<string, KeyStroke>(StringComparer.Ordinal);
        for (char c = 'A'; c <= 'Z'; c++) keys.Add(c.ToString(), new(c));
        for (char c = '0'; c <= '9'; c++) keys.Add(c.ToString(), new(c));
        for (int i = 1; i <= 24; i++) keys.Add("F" + i, new((ushort)(0x6f + i)));
        foreach (var item in new (string, ushort)[] { ("Space",0x20),("Enter",0x0d),("Backspace",8),("Escape",0x1b),("Tab",9),("Shift",0x10),
            ("ImeToggle",0x19),("Minus",0xbd),("Comma",0xbc),("Period",0xbe),("OpenBracket",0xdb),("CloseBracket",0xdd),
            ("Slash",0xbf),("Semicolon",0xbb),("Colon",0xba) }) keys.Add(item.Item1, new(item.Item2));
        foreach (var item in new (string, ushort)[] { ("Left",0x25),("Up",0x26),("Right",0x27),("Down",0x28),
            ("Home",0x24),("End",0x23),("PageUp",0x21),("PageDown",0x22),("Delete",0x2e),("Insert",0x2d) }) keys.Add(item.Item1,new(item.Item2,true));
        return keys;
    }
}
