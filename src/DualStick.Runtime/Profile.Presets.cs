using DualStick.Core;

namespace DualStick.Runtime;

public sealed partial class Profile
{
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
        p.LatinControls = p.ControlsFor(InputLayer.Kana);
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
