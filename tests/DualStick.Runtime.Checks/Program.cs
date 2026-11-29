using DualStick.Core;
using DualStick.Runtime;
using System.Text.Json.Nodes;

static void Require(bool condition,string message="Assertion failed") { if(!condition) throw new Exception(message); }
static void Reject(Action action) { bool rejected=false;try {action();}catch(ArgumentException){rejected=true;}Require(rejected,"Invalid setting accepted"); }
static InputFrame F(double rx=0,string[]? buttons=null,bool connected=true)=>new(-1,-1,rx,0,(buttons??[]).ToHashSet(),connected);
static InputFrame Neutral()=>new(0,0,0,0,new HashSet<string>());
static (InputSession Session,FakeKeyboard Keys) Session()
{
    var p=Profile.Japanese();
    var keys=new FakeKeyboard();var session=new InputSession(p,new OutputWriter(keys));
    session.Start(new(1,2,0));session.Step(Neutral(),0,0,new(1,2,0),()=>new(1,2,0));return(session,keys);
}
var checks=new (string,Action)[]
{
    ("Default profile round trip preserves all kana and configuration",()=>
    {
        var p=Profile.FromJson(Profile.Japanese().ToJson());Require(p.Version==4 && p.Groups.Count==12 && p.Left.Count==8 && p.LatinGroups.Count==12 && p.LatinLeft.Count==8);
        var assigned=p.Groups.SelectMany(g=>g.Slots.Values.Append(g.CenterAction!)).ToHashSet();
        foreach(var c in "あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよらりるれろわをんがぎぐげござじずぜぞだぢづでどばびぶべぼぱぴぷぺぽぁぃぅぇぉっゃゅょー、。") Require(assigned.Contains(c.ToString()),"Missing kana "+c);
        var latinAssigned=p.LatinGroups.SelectMany(g=>g.Slots.Values.Concat(g.CenterAction is null?[]:[g.CenterAction])).ToHashSet();
        foreach(var c in "abcdefghijklmnopqrstuvwxyz") Require(latinAssigned.Contains("latin:lower:"+c),"Missing latin "+c);
        foreach(var c in "0123456789") Require(p.Actions["number:"+c] is {Kind:ActionKind.Text,Text:var text} && text==c.ToString(),"Missing number "+c);
        Require(p.Actions["latin:upper:A"] is {Kind:ActionKind.Text,Text:"A"});
        Require(p.Actions["key:0"] is {Kind:ActionKind.Keys,Keys:["0"]});
        Require(p.Actions["key:Shift"] is {Kind:ActionKind.Keys,Keys:["Shift"]});
        Require(p.Buttons["Home"]=="layer:toggle" && p.LatinButtons["Home"]=="layer:toggle");
    }),
    ("N and small kana use self-contained roman sequences",()=>
    { var p=Profile.Japanese();Require(string.Concat(p.Actions["ん"].Keys)=="NN");Require(string.Concat(p.Actions["っ"].Keys)=="XTSU"); }),
    ("Every supported keyboard and Japanese symbol has one clearly labeled half/full-width pair",()=>
    {
        var p=Profile.Japanese();
        var ascii=Enumerable.Range(0x21,0x0f).Concat(Enumerable.Range(0x3a,0x07))
            .Concat(Enumerable.Range(0x5b,0x06)).Concat(Enumerable.Range(0x7b,0x04)).Select(code=>(char)code).ToArray();
        foreach(var half in ascii)
        {
            var full=(char)(half+0xfee0);
            Require(p.Actions["symbol:"+half] is {Label:var halfLabel,Kind:ActionKind.Text,Text:var halfText}
                && halfText==half.ToString() && halfLabel==$"{half} (半角)","Missing/unclear half-width symbol "+half);
            Require(p.Actions["symbol:"+full] is {Label:var fullLabel,Kind:ActionKind.Text,Text:var fullText}
                && fullText==full.ToString() && fullLabel==$"{full} (全角)","Missing/unclear full-width symbol "+full);
        }
        Require(p.Actions["symbol:space"] is {Label:"半角スペース",Kind:ActionKind.Text,Text:" "});
        Require(p.Actions["symbol:fullwidth-space"] is {Label:"全角スペース",Kind:ActionKind.Text,Text:"　"});
        foreach(var pair in new[]{('｡','。',"。"),('｢','「',"「"),('｣','」',"」"),('､','、',"、"),('･','・',"symbol:・"),('ｰ','ー',"ー"),('¥','￥',"symbol:￥")})
        {
            Require(p.Actions["symbol:"+pair.Item1] is {Label:var halfLabel,Kind:ActionKind.Text,Text:var halfText}
                && halfText==pair.Item1.ToString() && halfLabel==$"{pair.Item1} (半角)");
            Require(p.Actions[pair.Item3] is {Label:var fullLabel,Kind:ActionKind.Text,Text:var fullText}
                && fullText==pair.Item2.ToString() && fullLabel==$"{pair.Item2} (全角)");
        }
        foreach(var specialist in new[]{"℃","★","∞","€","『","…"}) Require(!p.Actions.ContainsKey("symbol:"+specialist),"Obscure symbol remained "+specialist);
        var symbolTexts=p.Actions.Where(action=>action.Key.StartsWith("symbol:",StringComparison.Ordinal) || action.Key is "。" or "「" or "」" or "、" or "ー")
            .Select(action=>action.Value.Text).ToArray();
        Require(symbolTexts.Length==80 && symbolTexts.All(text=>text is not null) && symbolTexts.Distinct(StringComparer.Ordinal).Count()==80,
            "Symbol outputs are missing or duplicated");
    }),
    ("Current-version saved profiles receive newly added built-in keys, kana and symbols",()=>
    {
        var p=Profile.Japanese();p.Actions.Remove("key:Shift");p.Actions.Remove("symbol:！");p.Actions.Remove("symbol:fullwidth-space");
        p.Actions.Remove("ゎ");p.Actions.Remove("ゔ");p.Actions.Remove("ヴ");
        p.Actions.Remove("symbol:｡");p.Actions.Remove("symbol:¥");p.Actions.Remove("number:0");p.Actions.Remove("number:9");
        p.Actions["symbol:;"]=p.Actions["symbol:;"] with {Label=";"};p.Actions["symbol:；"]=p.Actions["symbol:；"] with {Label="；"};
        p.Actions["。"]=p.Actions["。"] with {Label="。"};p.Buttons["Capture"]="symbol:！";
        p.Actions["custom:kept"]=new("独自",[],ActionKind.Text,"独");
        var restored=Profile.FromJson(p.ToJson());
        Require(restored.Actions["key:Shift"] is {Kind:ActionKind.Keys,Keys:["Shift"]});
        Require(restored.Actions["symbol:！"] is {Label:"！ (全角)",Kind:ActionKind.Text,Text:"！"}
            && restored.Actions["symbol:fullwidth-space"] is {Label:"全角スペース",Kind:ActionKind.Text,Text:"　"}
            && restored.Actions["symbol:｡"] is {Label:"｡ (半角)",Kind:ActionKind.Text,Text:"｡"}
            && restored.Actions["symbol:¥"] is {Label:"¥ (半角)",Kind:ActionKind.Text,Text:"¥"}
            && restored.Actions["symbol:;"] is {Label:"; (半角)"} && restored.Actions["symbol:；"] is {Label:"； (全角)"}
            && restored.Actions["。"] is {Label:"。 (全角)",Kind:ActionKind.Text,Text:"。"} && restored.Buttons["Capture"]=="symbol:！"
            && restored.Actions["number:0"] is {Kind:ActionKind.Text,Text:"0"}
            && restored.Actions["number:9"] is {Kind:ActionKind.Text,Text:"9"}
            && restored.Actions["ゎ"] is {Kind:ActionKind.Keys,Keys:["X","W","A"]}
            && restored.Actions["ゔ"] is {Kind:ActionKind.Keys,Keys:["V","U"]}
            && restored.Actions["ヴ"] is {Kind:ActionKind.Text,Text:"ヴ"}
            && restored.Actions.ContainsKey("custom:kept"));
    }),
    ("Profile upgrade removes obsolete managed symbol assignments safely",()=>
    {
        var p=Profile.Japanese();p.Actions["symbol:★"]=new("★",[],ActionKind.Text,"★");
        var first=p.Groups[0];var slots=first.Slots.ToDictionary(entry=>entry.Key,entry=>entry.Value);slots[Direction.West]="symbol:★";
        p.Groups[0]=first with { Slots=slots };
        p.Buttons["Home"]="symbol:★";p.LatinButtons["Home"]="symbol:★";
        var restored=Profile.FromJson(p.ToJson());
        Require(!restored.Actions.ContainsKey("symbol:★") && !restored.Groups[0].Slots.Values.Contains("symbol:★")
            && !restored.Buttons.ContainsKey("Home") && !restored.LatinButtons.ContainsKey("Home"));
    }),
    ("Legacy profile is upgraded with HUD, names, transforms and two groups",()=>
    {
        var node=JsonNode.Parse(Profile.Japanese().ToJson())!.AsObject();
        node["Version"]=1;node.Remove("GroupNames");node.Remove("Hud");node.Remove("LatinLeft");node.Remove("LatinGroups");node.Remove("LatinGroupNames");
        node.Remove("LatinLayers");node.Remove("LatinButtons");node.Remove("LatinControls");
        var groups=node["Groups"]!.AsArray();groups.RemoveAt(groups.Count-1);groups.RemoveAt(groups.Count-1);
        node["Buttons"]!.AsObject().Remove("Home");
        node["Buttons"]!.AsObject().Remove("Plus");
        var actions=node["Actions"]!.AsObject();
        foreach(var key in actions.Select(action=>action.Key).Where(key=>key.StartsWith("latin:") || key.StartsWith("layer:") || key.StartsWith("transform:")).ToArray()) actions.Remove(key);
        var restored=Profile.FromJson(node.ToJsonString());
        Require(restored.Version==4 && restored.Groups.Count==12 && restored.GroupNames.Count==12 && restored.Hud.Opacity==0.92);
        Require(restored.Buttons["Plus"]=="input:toggle" && restored.LatinButtons["Plus"]=="input:toggle");
        Require(restored.LatinGroups.Count==12 && restored.LatinLeft.Count==8 && restored.Actions["layer:toggle"].Kind==ActionKind.ToggleInputLayer);
        Require(!restored.Buttons.ContainsKey("Home") && !restored.LatinButtons.ContainsKey("Home"),"Migration overwrote an existing unassigned button");
        Require(restored.Actions["transform:combined"].Kind==ActionKind.CombinedTransform);
    }),
    ("Version 2 profile copies its existing button and B-mode behavior into the new English controls",()=>
    {
        var p=Profile.Japanese();p.Version=2;p.Buttons["Capture"]="か";p.Layers=[new("L","記号")];
        p.Buttons.Remove("Plus");
        p.Options=p.Options with {CenterButton="LS",CancelButton="Minus",
            OnReturnRightOnlyGroup="文字変換",OnReturnLeftCenter=true,OnReturnGroupButtonCenter=true};
        var node=JsonNode.Parse(p.ToJson())!.AsObject();
        node.Remove("LatinLayers");node.Remove("LatinButtons");node.Remove("LatinControls");
        var restored=Profile.FromJson(node.ToJsonString());
        Require(restored.Version==4 && restored.LatinButtons.OrderBy(x=>x.Key).SequenceEqual(restored.Buttons.OrderBy(x=>x.Key)));
        Require(restored.LatinLayers.SequenceEqual(restored.Layers));
        Require(restored.LatinControls is {CenterButton:"LS",CancelButton:"Minus",
            OnReturnRightOnlyGroup:"文字変換",OnReturnLeftCenter:true,OnReturnGroupButtonCenter:true});
    }),
    ("Group names, HUD settings and per-layer buttons and B-only options survive round trip",()=>
    {
        var p=Profile.Japanese();p.GroupNames["あ行"]="母音";p.Hud=new(){Opacity=0.61,Left=123,Top=-45};
        p.LatinGroupNames["あ行"]="Letters";var latin=p.LatinGroups[0];p.LatinGroups[0]=latin with {CenterAction="latin:upper:A"};
        p.Buttons["Capture"]="か";p.LatinButtons["Capture"]="latin:lower:z";p.LatinButtons.Remove("RS");
        p.Layers=[new("L","補助")];p.LatinLayers=[new("L","あ行")];
        p.Options=p.Options with {OnReturnRightOnlyGroup="記号",OnReturnLeftCenter=true,OnReturnGroupButtonCenter=true};
        p.LatinControls=new(){CenterButton="RS",CancelButton="Minus",
            OnReturnRightOnlyGroup="文字変換",OnReturnLeftCenter=false,OnReturnGroupButtonCenter=true};
        var restored=Profile.FromJson(p.ToJson());
        Require(restored.GroupLabel("あ行")=="母音" && restored.Hud.Opacity==0.61 && restored.Hud.Left==123 && restored.Hud.Top==-45);
        Require(restored.GroupLabel("あ行",InputLayer.Latin)=="Letters" && restored.LatinGroups[0].CenterAction=="latin:upper:A");
        Require(restored.Buttons["Capture"]=="か" && restored.LatinButtons["Capture"]=="latin:lower:z");
        Require(restored.Layers.Single()==new LayerButton("L","補助") && restored.LatinLayers.Single()==new LayerButton("L","あ行"));
        Require(restored.Options is {OnReturnRightOnlyGroup:"記号",OnReturnLeftCenter:true,OnReturnGroupButtonCenter:true});
        Require(restored.LatinControls is {CenterButton:"RS",OnReturnRightOnlyGroup:"文字変換",OnReturnLeftCenter:false,OnReturnGroupButtonCenter:true});
    }),
    ("Invalid or duplicate group display names and HUD opacity are rejected",()=>
    {
        var p=Profile.Japanese();p.GroupNames["あ行"]="";Reject(()=>p.CreateEngine());
        p=Profile.Japanese();p.GroupNames["あ行"]=p.GroupNames["か行"];Reject(()=>p.CreateEngine());
        p=Profile.Japanese();p.GroupNames["余分"]="余分";Reject(()=>p.CreateEngine());
        p=Profile.Japanese();p.LatinGroupNames["あ行"]="";Reject(()=>p.CreateEngine());
        p=Profile.Japanese();p.LatinGroups.RemoveAt(0);Reject(()=>p.CreateEngine());
        p=Profile.Japanese();p.Hud.Opacity=0.2;Reject(()=>p.CreateEngine());
    }),
    ("Power bindings are independent physical actions; same-layer role conflicts are rejected",()=>
    {
        var p=Profile.Japanese();
        p.Buttons.Remove("Plus");
        p.LatinButtons["Capture"]="input:toggle";
        var saved=p.Copy();
        Require(!saved.Buttons.Values.Contains("input:toggle") && saved.LatinButtons["Plus"]=="input:toggle"
            && saved.LatinButtons["Capture"]=="input:toggle");
        p.Buttons["LS"]="input:toggle";Reject(()=>p.CreateEngine());p.Buttons.Remove("LS");
        p.Groups[0]=p.Groups[0] with {CenterAction="input:toggle"};Reject(()=>p.CreateEngine());
    }),
    ("HUD actions use per-layer buttons and migrate a legacy common binding",()=>
    {
        var p=Profile.Japanese();
        var legacy=JsonNode.Parse(p.ToJson())!.AsObject();
        legacy["Actions"]!.AsObject().Remove("hud:toggle");
        legacy["HudToggleButton"]="Capture";
        p=Profile.FromJson(legacy.ToJsonString());
        Require(p.Actions["hud:toggle"].Kind==ActionKind.ToggleHud
            && p.Buttons["Capture"]=="hud:toggle" && p.LatinButtons["Capture"]=="hud:toggle"
            && !JsonNode.Parse(p.ToJson())!.AsObject().ContainsKey("HudToggleButton"));
        p.LatinButtons["Capture"]="latin:lower:a";
        p.LatinButtons["ZR"]="hud:toggle";
        var saved=p.Copy();
        Require(saved.Buttons["Capture"]=="hud:toggle" && !saved.Buttons.ContainsKey("ZR")
            && saved.LatinButtons["Capture"]=="latin:lower:a" && saved.LatinButtons["ZR"]=="hud:toggle");
        var center=p.Options.CenterButton ?? throw new Exception("Expected default center binding");
        p.Buttons[center]="hud:toggle";
        Reject(()=>p.CreateEngine());
        p.Buttons.Remove(center);
        p.Groups[0]=p.Groups[0] with {CenterAction="hud:toggle"};
        Reject(()=>p.CreateEngine());
    }),
    ("Unknown action reference is rejected",()=>{var p=Profile.Japanese();p.Buttons["B"]="missing";Reject(()=>p.CreateEngine());p=Profile.Japanese();p.LatinButtons["B"]="missing";Reject(()=>p.CreateEngine());}),
    ("Invalid keys and thresholds are rejected",()=>
    {var p=Profile.Japanese();p.Actions["bad"]=new("bad",["unsupported"]);Reject(()=>p.CreateEngine());p=Profile.Japanese();p.Options=p.Options with {EngageRadius=0.2};Reject(()=>p.CreateEngine());p=Profile.Japanese();Reject(()=>p.CreateEngine((InputLayer)99));}),
    ("Every legacy commit mode loads as return-to-commit and preserves controller assignments",()=>
    {
        foreach(var mode in new[]{"OnDeflect","OnReturn","OnButton"})
        {
            var original=Profile.Japanese();
            original.Buttons["Capture"]="input:toggle";original.LatinButtons["Capture"]="input:toggle";original.Buttons["Plus"]="か";
            original.LatinButtons["Plus"]="latin:lower:z";
            var json=JsonNode.Parse(original.ToJson())!.AsObject();
            json["Version"]=3;json["PauseButton"]="Capture";
            json["Buttons"]!.AsObject().Remove("Capture");json["LatinButtons"]!.AsObject().Remove("Capture");
            json["Options"]!["CommitMode"]=mode;
            json["Options"]!["ConfirmButton"]="ZR";
            json["LatinControls"]!["ConfirmButton"]="ZR";
            var migrated=Profile.FromJson(json.ToJsonString());
            Require(migrated.ToJson()==original.ToJson(),"Legacy mode or assignments did not migrate correctly: "+mode);
            var k=new FakeKeyboard();var s=new InputSession(migrated,new OutputWriter(k));
            var focus=new FocusToken(1,2,0);
            s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
            s.Step(F(1),1,1,focus,()=>focus);s.Step(F(1,["ZR"]),2,2,focus,()=>focus);
            Require(k.Events.Count==0,"Legacy mode sent input before return: "+mode);
            s.Step(F(),3,3,focus,()=>focus);
            Require(k.Events.SequenceEqual(new[]{new KeyEvent(new(0x45),false),new KeyEvent(new(0x45),true)}),"Expected exactly E down/up for "+mode);
        }
    }),
    ("Toggle layer emits no OS key and the provisional Latin layout outputs exact lowercase text",()=>
    {
        var(s,k)=Session();var focus=new FocusToken(1,2,0);long time=0;
        var switched=s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);
        Require(s.InputLayer==InputLayer.Latin && k.Events.Count==0 && switched.Output is {Success:true,Inserted:0});
        s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(F(-1),++time,time,focus,()=>focus);var typed=s.Step(F(),++time,time,focus,()=>focus);
        Require(typed.InputLayer==InputLayer.Latin && typed.PerformedActionId=="latin:lower:b");
        Require(k.Events.Select(e=>e.Key.Unicode).SequenceEqual(new char?[]{'b','b'}) && !k.Events[0].Up && k.Events[1].Up);
    }),
    ("Explicit Latin and kana actions select their target and require release before another action",()=>
    {
        var p=Profile.Japanese();p.Buttons["Capture"]="layer:latin";p.Buttons["Home"]="layer:kana";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,focus,()=>focus);
        Require(s.InputLayer==InputLayer.Latin);s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);
        Require(s.InputLayer==InputLayer.Kana && k.Events.Count==0);
    }),
    ("Layer change discards a pending kana gesture",()=>
    {
        var(s,k)=Session();var focus=new FocusToken(1,2,0);
        s.Step(F(1),1,1,focus,()=>focus);
        var changed=s.Step(F(1,["Home"]),2,2,focus,()=>focus);
        s.Step(F(),3,3,focus,()=>focus);
        Require(s.InputLayer==InputLayer.Latin && changed.PerformedActionId=="layer:toggle" && k.Events.Count==0);
    }),
    ("Layer switching takes priority over a simultaneous character action",()=>
    {
        var(s,k)=Session();var focus=new FocusToken(1,2,0);
        s.Step(F(1),1,1,focus,()=>focus);
        var changed=s.Step(F(buttons:["Home"]),2,2,focus,()=>focus);
        Require(s.InputLayer==InputLayer.Latin && changed.PerformedActionId=="layer:toggle" && k.Events.Count==0);
    }),
    ("Enabling without a target allows layer switching but never queues keys",()=>
    {
        var p=Profile.Japanese();p.Buttons["Capture"]="か";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));
        long time=0;
        SessionResult WithoutTarget(InputFrame frame)=>s.Step(frame,++time,time,default,()=>default);
        WithoutTarget(F(buttons:["Home"]));
        Require(!s.Running && s.InputLayer==InputLayer.Kana);
        s.Start(default);
        Require(s.Running);
        WithoutTarget(Neutral());
        Require(WithoutTarget(F(buttons:["Capture"])).Output is null && s.InputLayer==InputLayer.Kana);
        WithoutTarget(Neutral());
        var switched=WithoutTarget(F(buttons:["Home"]));
        Require(switched is {PerformedActionId:"layer:toggle",Output:{Success:true,Inserted:0}}
            && s.InputLayer==InputLayer.Latin && k.Events.Count==0);
        Require(WithoutTarget(F(buttons:["Home"])).Output is null,"Held switch repeated");
        var focus=new FocusToken(1,2,0);
        s.Step(F(buttons:["Home"]),++time,time,focus,()=>focus);
        s.Step(Neutral(),++time,time,focus,()=>focus);
        Require(s.Running && s.InputLayer==InputLayer.Latin && k.Events.Count==0,"A held action leaked to the new target");
    }),
    ("The same physical button can emit different direct actions in kana and English",()=>
    {
        var p=Profile.Japanese();p.Buttons["Capture"]="か";p.LatinButtons["Capture"]="latin:lower:z";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        void Press(string button) {s.Step(Neutral() with {Buttons=new HashSet<string>{button}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus);}
        Press("Capture");Press("Home");Press("Capture");
        Require(s.InputLayer==InputLayer.Latin && k.Events.Count==6);
        Require(k.Events.Take(4).Where(e=>!e.Up).Select(e=>e.Key.VirtualKey).SequenceEqual(new ushort[]{0x4b,0x41}));
        Require(k.Events.Skip(4).Select(e=>e.Key.Unicode).SequenceEqual(new char?[]{'z','z'}));
    }),
    ("B-mode right-only group is selected independently for kana and English",()=>
    {
        var p=Profile.Japanese();p.Options=p.Options with {OnReturnRightOnlyGroup="あ行"};p.LatinControls.OnReturnRightOnlyGroup="か行";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        s.Step(Neutral() with {RightX=-1},++time,time,focus,()=>focus);var kana=s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {RightX=-1},++time,time,focus,()=>focus);var latin=s.Step(Neutral(),++time,time,focus,()=>focus);
        Require(kana.PerformedActionId=="い" && latin.PerformedActionId=="latin:lower:e");
    }),
    ("B-mode group-button center can be enabled for kana and disabled for English",()=>
    {
        var p=Profile.Japanese();p.Options=p.Options with {OnReturnGroupButtonCenter=true};p.LatinControls.OnReturnGroupButtonCenter=false;
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"L"}},++time,time,focus,()=>focus);var kana=s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus);
        var before=k.Events.Count;s.Step(Neutral() with {Buttons=new HashSet<string>{"L"}},++time,time,focus,()=>focus);var latin=s.Step(Neutral(),++time,time,focus,()=>focus);
        Require(kana.PerformedActionId=="ご" && kana.PerformedCause=="group-button-return");
        Require(latin.PerformedActionId is null && k.Events.Count==before);
    }),
    ("Enabled English group-button center reaches the OS text writer",()=>
    {
        var p=Profile.Japanese();p.LatinControls.OnReturnGroupButtonCenter=true;
        p.LatinLayers=p.LatinLayers.Select(binding=>binding.Button=="L" ? new LayerButton("L","あ行") : binding).ToList();
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"L"}},++time,time,focus,()=>focus);var result=s.Step(Neutral(),++time,time,focus,()=>focus);
        Require(result.PerformedActionId=="latin:lower:a" && result.PerformedCause=="group-button-return" && result.Output is {Success:true});
        Require(k.Events.Select(e=>e.Key.Unicode).SequenceEqual(new char?[]{'a','a'}));
    }),
    ("Direct Backspace taps immediately, repeats on schedule, and stops on release or pause",()=>
    {
        var p=Profile.Japanese();p.Buttons["Capture"]="key:Backspace";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k),new(3,2));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        var started=s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,focus,()=>focus);
        var waiting=s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,focus,()=>focus);
        var repeated=s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},time+=2,time,focus,()=>focus);
        Require(started.PerformedActionId=="key:Backspace" && repeated.PerformedActionId=="key:Backspace" && k.Events.Count==4);
        string label=p.Actions["key:Backspace"].Label;
        Require(started.PerformedLabel==label && waiting.PerformedLabel==null && repeated.PerformedLabel==label+"（長押し）",
            "Backspace should display a hold label only once repeat starts");
        s.Step(Neutral(),++time,time,focus,()=>focus);s.Step(Neutral(),time+=10,time,focus,()=>focus);
        Require(k.Events.Count==4,"Backspace continued after release");
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,focus,()=>focus);s.Pause();
        var count=k.Events.Count;s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},time+=10,time,focus,()=>focus);
        Require(k.Events.Count==count && k.Events.Chunk(2).All(pair=>pair.SequenceEqual(new[]{new KeyEvent(new(8),false),new KeyEvent(new(8),true)})));
    }),
    ("Held Shift capitalizes English Unicode and focus change releases it",()=>
    {
        var p=Profile.Japanese();p.LatinButtons["Capture"]="key:Shift";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,focus,()=>focus);
        s.Step(new(-1,-1,-1,0,new HashSet<string>{"Capture"}),++time,time,focus,()=>focus);
        var letter=s.Step(new(-1,-1,0,0,new HashSet<string>{"Capture"}),++time,time,focus,()=>focus);
        Require(letter.PerformedActionId=="latin:upper:B" && k.Events.Select(e=>e.Key.Unicode).Where(c=>c is not null).SequenceEqual(new char?[]{'B','B'}));
        var nextFocus=new FocusToken(9,2,0);s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},++time,time,nextFocus,()=>nextFocus);
        Require(k.Events[0]==new KeyEvent(new(0x10),false) && k.Events[^1]==new KeyEvent(new(0x10),true) && s.Running);
    }),
    ("Character transform cycles replace the preceding kana with balanced key batches",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="か";p.Buttons["Capture"]="transform:voicing";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);
        s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},1,1,focus,()=>focus);s.Step(Neutral(),2,2,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},3,3,focus,()=>focus);s.Step(Neutral(),4,4,focus,()=>focus);
        var last=s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},5,5,focus,()=>focus);
        var downs=k.Events.Where(e=>!e.Up).Select(e=>e.Key.VirtualKey).ToArray();
        Require(downs.SequenceEqual(new ushort[]{0x4b,0x41,8,0x47,0x41,8,0x4b,0x41}));
        Require(last.PerformedActionId=="か" && last.PerformedCause=="direct-button" && k.Events.Count%2==0);
    }),
    ("Cursor movement can transform an earlier app-entered unconfirmed kana",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="か";p.Buttons["Capture"]="き";p.Buttons["ZL"]="transform:voicing";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        void Press(string button) { s.Step(Neutral() with {Buttons=new HashSet<string>{button}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus); }
        Press("Home");Press("Capture");Press("Left");Press("ZL");
        var downs=k.Events.Where(e=>!e.Up).Select(e=>e.Key.VirtualKey).ToArray();
        Require(downs.SequenceEqual(new ushort[]{0x4b,0x41,0x4b,0x49,0x25,8,0x47,0x41}));
    }),
    ("Small, voicing and combined transformation tables cycle as specified",()=>
    {
        Require(CharacterTransforms.Apply(ActionKind.SmallTransform,"つ")=="っ");
        Require(CharacterTransforms.Apply(ActionKind.SmallTransform,"っ")=="つ");
        Require(CharacterTransforms.Apply(ActionKind.VoicingTransform,"は")=="ば");
        Require(CharacterTransforms.Apply(ActionKind.VoicingTransform,"ば")=="ぱ");
        Require(CharacterTransforms.Apply(ActionKind.VoicingTransform,"う")=="ゔ");
        Require(CharacterTransforms.Apply(ActionKind.CombinedTransform,"つ")=="っ");
        Require(CharacterTransforms.Apply(ActionKind.CombinedTransform,"っ")=="づ");
        var p=Profile.Japanese();
        foreach(var kind in new[]{ActionKind.SmallTransform,ActionKind.VoicingTransform,ActionKind.CombinedTransform})
            foreach(var source in p.Actions.Keys)
                if(CharacterTransforms.Apply(kind,source) is { } target)
                    Require(p.Actions.ContainsKey(target),$"Transform target is not an action: {source} -> {target}");
    }),
    ("Hiragana vu transforms without stopping and katakana vu emits exact Unicode",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="う";p.Buttons["Capture"]="transform:voicing";p.Buttons["ZL"]="ヴ";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);long time=0;
        s.Start(focus);s.Step(Neutral(),time,time,focus,()=>focus);
        void Press(string button) { s.Step(Neutral() with {Buttons=new HashSet<string>{button}},++time,time,focus,()=>focus);s.Step(Neutral(),++time,time,focus,()=>focus); }
        Press("Home");Press("Capture");
        Require(s.Running && s.State=="入力中" && k.Events.Where(e=>!e.Up).Select(e=>e.Key.VirtualKey).SequenceEqual(new ushort[]{0x55,8,0x56,0x55}));
        Press("ZL");
        Require(s.Running && k.Events.Count(e=>!e.Up && e.Key.Unicode=='ヴ')==1);
    }),
    ("Transform without a tracked kana is harmless and ordinary keys clear the target",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="transform:small";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);
        s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
        var noTarget=s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},1,1,focus,()=>focus);
        Require(s.Running && k.Events.Count==0 && noTarget.Output is {Success:true,Inserted:0});
        s.Step(Neutral(),2,2,focus,()=>focus);p=Profile.Japanese();p.Buttons["Home"]="か";p.Buttons["Capture"]="transform:voicing";
        s.Configure(p);s.Start(focus);s.Step(Neutral(),3,3,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},4,4,focus,()=>focus);s.Step(Neutral(),5,5,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Y"}},6,6,focus,()=>focus);s.Step(Neutral(),7,7,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},8,8,focus,()=>focus);
        Require(k.Events.Where(e=>!e.Up).Select(e=>e.Key.VirtualKey).SequenceEqual(new ushort[]{0x4b,0x41,0x20}));
    }),
    ("Focus change discards the gesture, stays running, and requires neutral before new input",()=>
    {
        var(s,k)=Session();var oldFocus=new FocusToken(1,2,0);var nextFocus=new FocusToken(9,2,0);
        s.Step(F(1),1,1,oldFocus,()=>oldFocus);
        var changed=s.Step(F(),2,2,nextFocus,()=>nextFocus);
        Require(s.Running && k.Events.Count==0 && changed.State.Contains("中央"));
        s.Step(Neutral(),3,3,nextFocus,()=>nextFocus);s.Step(F(1),4,4,nextFocus,()=>nextFocus);s.Step(F(),5,5,nextFocus,()=>nextFocus);
        Require(s.Running && k.Events.Count==2,"New target did not recover after neutral");
    }),
    ("Same-window focus revision change discards gesture and automatically recovers",()=>
    {
        var(s,k)=Session();var oldFocus=new FocusToken(1,2,0);var nextFocus=new FocusToken(1,2,1);
        s.Step(F(1),1,1,oldFocus,()=>oldFocus);s.Step(F(),2,2,nextFocus,()=>nextFocus);
        Require(s.Running && k.Events.Count==0);
        s.Step(Neutral(),3,3,nextFocus,()=>nextFocus);s.Step(F(1),4,4,nextFocus,()=>nextFocus);s.Step(F(),5,5,nextFocus,()=>nextFocus);
        Require(k.Events.Count==2);
    }),
    ("Temporary invalid focus waits safely and automatically targets the next valid control",()=>
    {
        var(s,k)=Session();var oldFocus=new FocusToken(1,2,0);var nextFocus=new FocusToken(8,3,0);
        s.Step(F(1),1,1,oldFocus,()=>oldFocus);
        var missing=s.Step(F(),2,2,default,()=>default);
        Require(s.Running && k.Events.Count==0 && missing.State.Contains("入力先"));
        s.Step(Neutral(),3,3,nextFocus,()=>nextFocus);s.Step(F(1),4,4,nextFocus,()=>nextFocus);s.Step(F(),5,5,nextFocus,()=>nextFocus);
        Require(s.Running && k.Events.Count==2);
    }),
    ("Focus changes just before native send discard text and recover without manual restart",()=>
    {
        var(s,k)=Session();var oldFocus=new FocusToken(1,2,0);var nextFocus=new FocusToken(8,2,0);
        s.Step(F(1),1,1,oldFocus,()=>oldFocus);
        var raced=s.Step(F(),2,2,oldFocus,()=>nextFocus);
        Require(k.Events.Count==0 && s.Running && raced.Output is {Failure:OutputFailure.AuthorizationChanged});
        s.Step(Neutral(),3,3,nextFocus,()=>nextFocus);s.Step(F(1),4,4,nextFocus,()=>nextFocus);s.Step(F(),5,5,nextFocus,()=>nextFocus);
        Require(k.Events.Count==2);
    }),
    ("Disconnect and replug cannot deliver pending gesture",()=>
    {var(s,k)=Session();s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Step(F(connected:false),2,2,new(1,2,0),()=>new(1,2,0));s.Step(F(),3,3,new(1,2,0),()=>new(1,2,0));Require(!s.Running && k.Events.Count==0);}),
    ("Pause and restart while tilted require neutral",()=>
    {var(s,k)=Session();s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Pause();s.Start(new(1,2,0));s.Step(F(),2,2,new(1,2,0),()=>new(1,2,0));Require(k.Events.Count==0);}),
    ("Profile replacement preserves power, discards pending input and resumes after neutral",()=>
    {
        var(s,k)=Session();var focus=new FocusToken(1,2,0);var next=Profile.Japanese();
        s.Step(F(1),1,1,focus,()=>focus);
        next.Buttons["Capture"]="number:3";
        s.Configure(next);
        s.Step(F(buttons:["Capture"]),2,2,focus,()=>focus);
        Require(s.Running && k.Events.Count==0);
        s.Step(Neutral(),3,3,focus,()=>focus);
        s.Step(Neutral() with {Buttons=new HashSet<string>{"Capture"}},4,4,focus,()=>focus);
        Require(k.Events.Count==2 && k.Events.All(e=>e.Key.Unicode=='3'));
        s.Pause();s.Configure(next);
        Require(!s.Running);
    }),
    ("Applying settings releases held Shift, preserves English and waits for release before a remapped button",()=>
    {
        var profile=Profile.Japanese();profile.LatinButtons["Capture"]="key:Shift";
        var keys=new FakeKeyboard();var session=new InputSession(profile,new OutputWriter(keys));
        var focus=new FocusToken(1,2,0);long time=0;
        void Step(params string[] buttons) => session.Step(Neutral() with {Buttons=buttons.ToHashSet()},++time,time,focus,()=>focus);
        session.Start(focus);Step();Step("Home");Step();Step("Capture");
        profile.LatinButtons["Capture"]="number:3";session.Configure(profile);Step("Capture");
        Require(session.Running && session.InputLayer==InputLayer.Latin &&
            keys.Events.SequenceEqual(new[]{new KeyEvent(new(0x10),false),new KeyEvent(new(0x10),true)}));
        Step();Step("Capture");
        Require(keys.Events.Count==4 && keys.Events[^1].Key.Unicode=='3');
    }),
    ("Stale, backwards, future and large-gap samples stop output",()=>
    {
        foreach(var pair in new[]{(1L,200L),(-1L,2L),(4L,2L),(200L,200L)})
        {var(s,k)=Session();s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Step(F(),pair.Item1,pair.Item2,new(1,2,0),()=>new(1,2,0));Require(!s.Running && k.Events.Count==0);}
    }),
    ("Cancel blocks same-frame direct action",()=>
    {var(s,k)=Session();s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Step(F(buttons:["Minus","A"]),2,2,new(1,2,0),()=>new(1,2,0));Require(k.Events.Count==0);}),
    ("Partial send releases unmatched down without retrying text",()=>
    {
        var k=new FakeKeyboard();k.Counts.Enqueue(1);var w=new OutputWriter(k);
        var r=w.Send(new("ka",["K","A"]),()=>true);
        Require(!r.Success && r.Inserted==1 && w.HeldCount==0 && k.Calls.Count==2);
        Require(k.Calls[1].SequenceEqual(new[]{new KeyEvent(new(0x4b),true)}));
    }),
    ("Failed cleanup remains tracked and blocks new text",()=>
    {
        var k=new FakeKeyboard();k.Counts.Enqueue(1);k.Counts.Enqueue(0);var w=new OutputWriter(k);
        Require(!w.Send(new("a",["A"]),()=>true).Success && w.HeldCount==1);
        Require(!w.Send(new("b",["B"]),()=>true).Success && k.Calls.Count==2);
        Require(w.Release().Success && w.HeldCount==0);
    }),
    ("Intentional held key changes are edge-triggered and allow other output",()=>
    {
        var k=new FakeKeyboard();var w=new OutputWriter(k);var shift=new ActionBinding("Shift",["Shift"]);
        Require(w.SetHeld([shift],()=>true) is {Success:true} && w.HeldCount==1);
        Require(w.SetHeld([shift],()=>true) is null && k.Events.Count==1);
        Require(w.Send(new("a",[],ActionKind.Text,"a"),()=>true).Success && w.HeldCount==1);
        Require(w.SetHeld([],()=>true) is {Success:true} && w.HeldCount==0);
        Require(k.Events.First()==new KeyEvent(new(0x10),false) && k.Events.Last()==new KeyEvent(new(0x10),true));
    }),
    ("Zero send is failure and never counts as successful OS output",()=>
    {var(s,k)=Session();k.Counts.Enqueue(0);s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));var r=s.Step(F(),2,2,new(1,2,0),()=>new(1,2,0));Require(r.SentActions==0 && !s.Running);}),
    ("Physical modifiers and held destination key prevent injection",()=>
    {
        foreach(ushort key in new ushort[]{0x10,0x11,0x12,0x5b,0x41})
        {var k=new FakeKeyboard();k.Physical.Add(key);var w=new OutputWriter(k);Require(!w.Send(new("a",["A"]),()=>true).Success && k.Events.Count==0);}
    }),
    ("Extended key preserves down and up flags",()=>
    {var k=new FakeKeyboard();var w=new OutputWriter(k);Require(w.Send(new("down",["Down"]),()=>true).Success);Require(k.Events.All(e=>e.Key.Extended) && k.Events[1].Up);}),
    ("Unicode symbol output is exact and balanced without a keyboard-layout dependency",()=>
    {
        var k=new FakeKeyboard();var w=new OutputWriter(k);var result=w.Send(new("全角記号",[],ActionKind.Text,"（）：；"),()=>true);
        Require(result.Success && k.Events.Count==8 && w.HeldCount==0);
        Require(k.Events.Select(e=>e.Key.Unicode).SequenceEqual(new char?[]{'（','（','）','）','：','：','；','；'}));
        Require(k.Events.Chunk(2).All(pair=>!pair[0].Up && pair[1].Up));
    }),
    ("Session resolves an assigned Unicode symbol as output rather than a transform",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="symbol:（";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);
        s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
        var result=s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},1,1,focus,()=>focus);
        Require(result.Output is {Success:true} && result.PerformedActionId=="symbol:（");
        Require(k.Events.Select(e=>e.Key.Unicode).SequenceEqual(new char?[]{'（','（'}));
    }),
    ("Assignable half-width space emits exactly one U+0020 without invoking the Space key",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="symbol:space";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);
        s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
        var result=s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},1,1,focus,()=>focus);
        Require(result.Output is {Success:true,Requested:2,Inserted:2} && result.PerformedActionId=="symbol:space");
        Require(k.Events.SequenceEqual(new[]{new KeyEvent(new(0,false,' '),false),new KeyEvent(new(0,false,' '),true)}));
    }),
    ("Assignable half-width number emits Unicode rather than a layout-dependent number key",()=>
    {
        var p=Profile.Japanese();p.Buttons["Home"]="number:7";
        var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));var focus=new FocusToken(1,2,0);
        s.Start(focus);s.Step(Neutral(),0,0,focus,()=>focus);
        var result=s.Step(Neutral() with {Buttons=new HashSet<string>{"Home"}},1,1,focus,()=>focus);
        Require(result.Output is {Success:true,Requested:2,Inserted:2} && result.PerformedActionId=="number:7");
        Require(k.Events.SequenceEqual(new[]{new KeyEvent(new(0,false,'7'),false),new KeyEvent(new(0,false,'7'),true)}));
    }),
    ("Session owns its configuration snapshot",()=>
    {var p=Profile.Japanese();var k=new FakeKeyboard();var s=new InputSession(p,new OutputWriter(k));p.Actions.Clear();s.Start(new(1,2,0));s.Step(Neutral(),0,0,new(1,2,0),()=>new(1,2,0));s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Step(F(),2,2,new(1,2,0),()=>new(1,2,0));Require(k.Events.Count==2);}),
    ("Disabled frame pauses session and requires explicit restart",()=>
    {var(s,k)=Session();s.Step(F(1),1,1,new(1,2,0),()=>new(1,2,0));s.Step(F() with {Enabled=false},2,2,new(1,2,0),()=>new(1,2,0));s.Step(Neutral(),3,3,new(1,2,0),()=>new(1,2,0));Require(!s.Running && k.Events.Count==0);}),
    ("Profile disk round trip and failed replacement preserve saved settings",()=>
    {
        var directory=Path.Combine(AppContext.BaseDirectory,"profile-check");Directory.CreateDirectory(directory);
        var file=Path.Combine(directory,"profile.json");var p=Profile.Japanese();ProfileStore.Save(file,p);
        var restored=ProfileStore.Load(file);Require(restored.ToJson()==p.ToJson());
        var original=File.ReadAllText(file);p.Options=p.Options with {EngageRadius=0.1};Reject(()=>ProfileStore.Save(file,p));Require(File.ReadAllText(file)==original);
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            bool failed=false;try{ProfileStore.Save(file,Profile.Japanese());}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){failed=true;}
            Require(failed,"Locked destination replacement should fail");
        }
        Require(File.ReadAllText(file)==original);
    })
};
int failures=0;
foreach(var(name,check) in checks) {try {check();Console.WriteLine("PASS "+name);}catch(Exception ex){failures++;Console.WriteLine("FAIL "+name+": "+ex.Message);}}
Console.WriteLine($"{checks.Length-failures}/{checks.Length} checks passed.");return failures==0?0:1;

sealed class FakeKeyboard : IKeyboardBackend
{
    public List<KeyEvent> Events {get;}=[];
    public List<KeyEvent[]> Calls {get;}=[];
    public Queue<int> Counts {get;}=[];
    public HashSet<ushort> Physical {get;}=[];
    public bool IsPhysicallyDown(ushort key)=>Physical.Contains(key);
    public SendAttempt Send(IReadOnlyList<KeyEvent> events)
    {
        Calls.Add(events.ToArray());var count=Counts.Count>0?Counts.Dequeue():events.Count;
        Events.AddRange(events.Take(count));return new(count,count<events.Count?5:0);
    }
}
