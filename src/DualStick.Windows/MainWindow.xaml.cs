using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed record Choice(string Id,string Label);
internal sealed class SlotRow
{
    public string Id { get; set; }="";
    public string Name { get; set; }="";
    public string Center { get; set; }="";
    public string East { get; set; }="";
    public string SouthEast { get; set; }="";
    public string South { get; set; }="";
    public string SouthWest { get; set; }="";
    public string West { get; set; }="";
    public string NorthWest { get; set; }="";
    public string North { get; set; }="";
    public string NorthEast { get; set; }="";
    public string Get(Direction d)=>(string)typeof(SlotRow).GetProperty(d.ToString())!.GetValue(this)!;
    public void Set(Direction d,string value)=>typeof(SlotRow).GetProperty(d.ToString())!.SetValue(this,value);
}
internal sealed class BindingRow(string name,string value)
{
    public string Name { get; set; }=name;
    public string Value { get; set; }=value;
    public string Label=>Name switch
    {
        "East"=>"→ 右", "SouthEast"=>"↘ 右下", "South"=>"↓ 下", "SouthWest"=>"↙ 左下",
        "West"=>"← 左", "NorthWest"=>"↖ 左上", "North"=>"↑ 上", "NorthEast"=>"↗ 右上",
        "LS"=>"LS（左押し込み）", "RS"=>"RS（右押し込み）", "Plus"=>"＋", "Minus"=>"−", _=>Name
    };
}

public partial class MainWindow : Window
{
    private readonly ControllerHost host;
    private Profile editing;
    private readonly HudWindow hud=new();
    private readonly DispatcherTimer timer;
    private readonly Dictionary<InputLayer,List<SlotRow>> layerSlots=[];
    private readonly Dictionary<InputLayer,List<BindingRow>> layerLeft=[];
    private readonly Dictionary<InputLayer,List<BindingRow>> layerButtonRows=[];
    private readonly Dictionary<InputLayer,LayerControls> layerControls=[];
    private List<SlotRow> slots=[];
    private List<BindingRow> left=[];
    private List<BindingRow> buttons=[];
    private Choice[] actionChoices=[];
    private InputLayer editingLayer=InputLayer.Kana;
    private InputLayer behaviorLayer=InputLayer.Kana;
    private bool loadingEditor;
    private string note="";
    private static readonly Direction[] directions=Enum.GetValues<Direction>().Where(d=>d!=Direction.Center).ToArray();
    private static readonly Dictionary<Direction,string> arrows=new()
    {
        [Direction.Center]="中央",[Direction.East]="→",[Direction.SouthEast]="↘",[Direction.South]="↓",[Direction.SouthWest]="↙",
        [Direction.West]="←",[Direction.NorthWest]="↖",[Direction.North]="↑",[Direction.NorthEast]="↗"
    };
    internal MainWindow(ControllerHost host)
    {
        this.host=host; editing=host.GetProfile(); InitializeComponent();
        ModeCombo.ItemsSource=new[] { "A：倒して確定", "B：戻して確定", "C：ボタンで確定" };
        HoldCombo.ItemsSource=new[] { "行選択：操作中だけ有効", "行選択：中央へ戻しても保持" };
        hud.PositionCommitted+=(x,y)=>SaveHudPosition(x,y);
        LoadEditor(editing);
        timer=new DispatcherTimer(TimeSpan.FromMilliseconds(50),DispatcherPriority.Background,(_,_)=>Refresh(),Dispatcher);
        Loaded+=(_,_)=> { if(HudCheck.IsChecked==true) hud.Show(); Refresh(); };
        Closing+=(_,_)=> { timer.Stop(); host.Stop(); hud.Close(); };
    }
    private void LoadEditor(Profile profile)
    {
        loadingEditor=true;
        editing=profile.Copy();
        EditLayerCombo.ItemsSource=new[]{"かなレイヤー","英字レイヤー"};EditLayerCombo.SelectedIndex=0;editingLayer=InputLayer.Kana;
        BehaviorLayerCombo.ItemsSource=new[]{"かなレイヤー","英字レイヤー"};BehaviorLayerCombo.SelectedIndex=0;behaviorLayer=InputLayer.Kana;
        ModeCombo.SelectedIndex=(int)editing.Options.CommitMode; HoldCombo.SelectedIndex=(int)editing.Options.GroupMode;
        EngageBox.Text=editing.Options.EngageRadius.ToString(CultureInfo.InvariantCulture);
        ReleaseBox.Text=editing.Options.ReleaseRadius.ToString(CultureInfo.InvariantCulture);
        AngleBox.Text=editing.Options.AngularHysteresisDegrees.ToString(CultureInfo.InvariantCulture);
        HudOpacitySlider.Value=editing.Hud.Opacity*100;hud.ApplySettings(editing.Hud);
        PathText.Text=host.ProfilePath;
        actionChoices=BuildActionChoices(editing);
        layerSlots.Clear();layerLeft.Clear();layerButtonRows.Clear();layerControls.Clear();
        foreach(var inputLayer in Enum.GetValues<InputLayer>())
        {
            layerSlots[inputLayer]=editing.GroupsFor(inputLayer).Select(group=>
            {
                var row=new SlotRow { Id=group.Id,Name=editing.GroupLabel(group.Id,inputLayer),Center=group.CenterAction??"" };
                foreach(var direction in directions) row.Set(direction,group.Slots.GetValueOrDefault(direction,""));return row;
            }).ToList();
            layerLeft[inputLayer]=directions.Select(direction=>new BindingRow(direction.ToString(),editing.LeftFor(inputLayer).GetValueOrDefault(direction,""))).ToList();
            var controls=editing.ControlsFor(inputLayer);layerControls[inputLayer]=CopyControls(controls);
            string Role(string button)=>button==editing.PauseButton ? "role:Pause" : button==controls.ConfirmButton ? "role:Confirm"
                : button==controls.CenterButton ? "role:Center" : button==controls.CancelButton ? "role:Cancel"
                : editing.LayersFor(inputLayer).FirstOrDefault(binding=>binding.Button==button) is {} group ? "group:"+group.GroupId
                : editing.ButtonsFor(inputLayer).GetValueOrDefault(button,"");
            layerButtonRows[inputLayer]=Profile.PhysicalButtons.Select(button=>new BindingRow(button,Role(button))).ToList();
        }
        ConfigureLayerGrids();
        ConfigureBehaviorControls();
        JsonBox.Text=editing.ToJson();
        loadingEditor=false;
    }
    internal static Choice[] BuildActionChoices(Profile profile)
    {
        static bool IsLegacyFullWidthSymbol(string id)=>id is "。" or "「" or "」" or "、" or "ー";
        static int Category(string id)=>id switch
        {
            _ when IsLegacyFullWidthSymbol(id)=>5,
            _ when id.Length==1 && !id.Contains(':')=>0,
            _ when id.StartsWith("latin:lower:",StringComparison.Ordinal)=>1,
            _ when id.StartsWith("latin:upper:",StringComparison.Ordinal)=>2,
            _ when id.StartsWith("number:",StringComparison.Ordinal)=>3,
            "symbol:space" or "symbol:fullwidth-space"=>4,
            _ when id.StartsWith("symbol:",StringComparison.Ordinal)=>5,
            _ when id.StartsWith("transform:",StringComparison.Ordinal)=>6,
            _ when id.StartsWith("key:",StringComparison.Ordinal)=>7,
            _ when id.StartsWith("layer:",StringComparison.Ordinal)=>8,
            _=>9
        };
        static string SortKey(KeyValuePair<string,ActionBinding> action,int category)=>category switch
        {
            1 or 2 or 3=>action.Value.Text!,
            4 or 5=>(action.Value.Text??action.Value.Label).Normalize(System.Text.NormalizationForm.FormKC),
            6=>action.Key switch {"transform:small"=>"0","transform:voicing"=>"1","transform:combined"=>"2",_=>action.Key},
            8=>action.Key switch {"layer:toggle"=>"0","layer:latin"=>"1","layer:kana"=>"2",_=>action.Key},
            _=>""
        };
        static int WidthOrder(string id,string label)=>id=="symbol:space" || label.EndsWith("(半角)",StringComparison.Ordinal) ? 0
            : id=="symbol:fullwidth-space" || label.EndsWith("(全角)",StringComparison.Ordinal) ? 1 : 2;
        var ordered=profile.Actions.Select((action,index)=>new {Action=action,Index=index,Category=Category(action.Key)})
            .OrderBy(item=>item.Category)
            .ThenBy(item=>SortKey(item.Action,item.Category),StringComparer.Ordinal)
            .ThenBy(item=>WidthOrder(item.Action.Key,item.Action.Value.Label))
            .ThenBy(item=>item.Index)
            .Select(item=>new Choice(item.Action.Key,item.Action.Value.Label));
        return new[]{new Choice("","未割当")}.Concat(ordered).ToArray();
    }
    private static string CombinedGroupLabel(Profile profile,string id)
    {
        var kana=profile.GroupLabel(id,InputLayer.Kana);var latin=profile.GroupLabel(id,InputLayer.Latin);
        return kana==latin ? kana : $"{kana} / {latin}";
    }
    private static LayerControls CopyControls(LayerControls controls)=>new()
    {
        ConfirmButton=controls.ConfirmButton,CenterButton=controls.CenterButton,CancelButton=controls.CancelButton,
        OnReturnRightOnlyGroup=controls.OnReturnRightOnlyGroup,OnReturnLeftCenter=controls.OnReturnLeftCenter,
        OnReturnGroupButtonCenter=controls.OnReturnGroupButtonCenter
    };
    private void ConfigureLayerGrids()
    {
        slots=layerSlots[editingLayer];left=layerLeft[editingLayer];
        SlotsGrid.Columns.Clear();SlotsGrid.Columns.Add(new DataGridTextColumn { Header="グループ名",Binding=new Binding("Name"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=120 });
        foreach(var direction in new[]{Direction.Center}.Concat(directions)) SlotsGrid.Columns.Add(Combo(arrows[direction],direction.ToString(),actionChoices,94));
        SlotsGrid.ItemsSource=slots;
        var groups=new[]{new Choice("","未割当")}.Concat(slots.Select(row=>new Choice(row.Id,row.Name))).ToArray();
        LeftGrid.Columns.Clear();LeftGrid.Columns.Add(new DataGridTextColumn { Header="左方向",Binding=new Binding("Label"),IsReadOnly=true,Width=160 });
        LeftGrid.Columns.Add(Combo("グループ","Value",groups,240));LeftGrid.ItemsSource=left;
        buttons=layerButtonRows[editingLayer];
        var roles=new[] {new Choice("role:Confirm","候補を確定（C方式）"),new Choice("role:Center","中央の文字"),new Choice("role:Cancel","選択キャンセル"),new Choice("role:Pause","停止 / 再開（全レイヤー共通）")};
        var buttonChoices=actionChoices.Concat(roles).Concat(slots.Select(row=>new Choice("group:"+row.Id,"グループ："+row.Name))).ToArray();
        ButtonsGrid.Columns.Clear();ButtonsGrid.Columns.Add(new DataGridTextColumn { Header="物理ボタン",Binding=new Binding("Label"),IsReadOnly=true,Width=150 });
        ButtonsGrid.Columns.Add(Combo("役割 / 単発アクション","Value",buttonChoices,390));ButtonsGrid.ItemsSource=buttons;
    }
    private void EditLayer_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(loadingEditor || EditLayerCombo.SelectedIndex<0) return;
        foreach(var grid in new[]{SlotsGrid,LeftGrid,ButtonsGrid}) {grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}
        editingLayer=(InputLayer)EditLayerCombo.SelectedIndex;ConfigureLayerGrids();
    }
    private void CaptureBehaviorControls()
    {
        var controls=layerControls[behaviorLayer];
        controls.OnReturnRightOnlyGroup=RightOnlyCheck.IsChecked==true ? (string?)RightOnlyGroupCombo.SelectedValue : null;
        controls.OnReturnLeftCenter=LeftOnlyCheck.IsChecked==true;
        controls.OnReturnGroupButtonCenter=GroupButtonCenterCheck.IsChecked==true;
    }
    private void ConfigureBehaviorControls()
    {
        var groups=layerSlots[behaviorLayer].Select(row=>new Choice(row.Id,row.Name)).ToArray();var controls=layerControls[behaviorLayer];
        RightOnlyGroupCombo.ItemsSource=groups;RightOnlyGroupCombo.SelectedValuePath="Id";RightOnlyGroupCombo.DisplayMemberPath="Label";
        RightOnlyGroupCombo.SelectedValue=controls.OnReturnRightOnlyGroup??groups.FirstOrDefault()?.Id;
        RightOnlyCheck.IsChecked=controls.OnReturnRightOnlyGroup is not null;LeftOnlyCheck.IsChecked=controls.OnReturnLeftCenter;
        GroupButtonCenterCheck.IsChecked=controls.OnReturnGroupButtonCenter;
    }
    private void BehaviorLayer_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(loadingEditor || BehaviorLayerCombo.SelectedIndex<0) return;
        CaptureBehaviorControls();behaviorLayer=(InputLayer)BehaviorLayerCombo.SelectedIndex;ConfigureBehaviorControls();
    }
    private static DataGridComboBoxColumn Combo(string header,string binding,Choice[] choices,double width)=>new()
    {
        Header=header,SelectedValueBinding=new Binding(binding){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},
        SelectedValuePath="Id",DisplayMemberPath="Label",ItemsSource=choices,Width=width
    };
    private Profile ReadEditor()
    {
        foreach(var grid in new[]{SlotsGrid,LeftGrid,ButtonsGrid}) { grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true); }
        CaptureBehaviorControls();var p=editing.Copy();var pauseButtons=new Dictionary<InputLayer,string>();
        void ApplyLayout(InputLayer inputLayer)
        {
            var rows=layerSlots[inputLayer];var leftRows=layerLeft[inputLayer];
            var groups=rows.Select(row=>new GroupBinding(row.Id,directions.Where(direction=>row.Get(direction)!="").ToDictionary(direction=>direction,row.Get),row.Center==""?null:row.Center)).ToList();
            var names=rows.ToDictionary(row=>row.Id,row=>row.Name,StringComparer.Ordinal);
            var mappings=leftRows.Where(row=>row.Value!="").ToDictionary(row=>Enum.Parse<Direction>(row.Name),row=>row.Value);
            var buttonRows=layerButtonRows[inputLayer];
            string Required(string role)
            {
                var matches=buttonRows.Where(row=>row.Value==role).ToArray();
                if(matches.Length!=1) throw new ArgumentException("候補確定・中央・キャンセル・停止は各レイヤーでそれぞれ1ボタンに割り当ててください。");
                return matches[0].Name;
            }
            var controls=CopyControls(layerControls[inputLayer]);
            controls.ConfirmButton=Required("role:Confirm");controls.CenterButton=Required("role:Center");controls.CancelButton=Required("role:Cancel");
            var direct=buttonRows.Where(row=>row.Value!="" && !row.Value.StartsWith("role:",StringComparison.Ordinal) && !row.Value.StartsWith("group:",StringComparison.Ordinal)).ToDictionary(row=>row.Name,row=>row.Value);
            var groupButtons=buttonRows.Where(row=>row.Value.StartsWith("group:",StringComparison.Ordinal)).Select(row=>new LayerButton(row.Name,row.Value[6..])).ToList();
            if(inputLayer==InputLayer.Kana)
            {
                p.Groups=groups;p.GroupNames=names;p.Left=mappings;p.Buttons=direct;p.Layers=groupButtons;
                p.Options=p.Options with {ConfirmButton=controls.ConfirmButton,CenterButton=controls.CenterButton,CancelButton=controls.CancelButton,
                    OnReturnRightOnlyGroup=controls.OnReturnRightOnlyGroup,OnReturnLeftCenter=controls.OnReturnLeftCenter,
                    OnReturnGroupButtonCenter=controls.OnReturnGroupButtonCenter};
            }
            else
            {
                p.LatinGroups=groups;p.LatinGroupNames=names;p.LatinLeft=mappings;p.LatinButtons=direct;p.LatinLayers=groupButtons;p.LatinControls=controls;
            }
            pauseButtons[inputLayer]=Required("role:Pause");
        }
        ApplyLayout(InputLayer.Kana);ApplyLayout(InputLayer.Latin);
        if(pauseButtons.Values.Distinct(StringComparer.Ordinal).Count()!=1) throw new ArgumentException("停止 / 再開ボタンはかな・英字で同じボタンにしてください。");
        p.PauseButton=pauseButtons[InputLayer.Kana];
        _=p.CreateEngine();return p;
    }
    private void Attempt(Action action)
    {
        host.Pause();
        try { action(); note="適用しました。出力は停止中です。"; } catch(Exception ex) { note="適用できません："+ex.Message; }
        Refresh();
    }
    private void Start_Click(object sender,RoutedEventArgs e) { note="";host.RequestStart(); }
    private void Pause_Click(object sender,RoutedEventArgs e) { note="";host.Pause(); }
    private void Mode_Click(object sender,RoutedEventArgs e)=>ApplyModeSettings();
    internal void ApplyModeSettings()=>Attempt(()=>
    {
        CaptureBehaviorControls();var p=host.GetProfile();var kana=layerControls[InputLayer.Kana];var latin=layerControls[InputLayer.Latin];
        p.Options=p.Options with {CommitMode=(CommitMode)ModeCombo.SelectedIndex,GroupMode=(GroupMode)HoldCombo.SelectedIndex,
            OnReturnRightOnlyGroup=kana.OnReturnRightOnlyGroup,OnReturnLeftCenter=kana.OnReturnLeftCenter,
            OnReturnGroupButtonCenter=kana.OnReturnGroupButtonCenter};
        p.LatinControls.OnReturnRightOnlyGroup=latin.OnReturnRightOnlyGroup;p.LatinControls.OnReturnLeftCenter=latin.OnReturnLeftCenter;
        p.LatinControls.OnReturnGroupButtonCenter=latin.OnReturnGroupButtonCenter;
        host.Apply(p,true);editing.Options=p.Options;editing.LatinControls=CopyControls(p.LatinControls);
    });
    private void Save_Click(object sender,RoutedEventArgs e)=>Attempt(()=> { var p=ReadEditor();host.Apply(p,true);LoadEditor(p); });
    private void Revert_Click(object sender,RoutedEventArgs e) { host.Pause();LoadEditor(host.GetProfile());note="未適用の変更を取り消しました。"; }
    private void Default_Click(object sender,RoutedEventArgs e) { host.Pause();LoadEditor(Profile.Japanese());note="暫定配列を編集欄へ読み込みました。保存するまで現在の設定は変わりません。"; }
    private void Threshold_Click(object sender,RoutedEventArgs e)=>Attempt(()=>
    {
        var p=host.GetProfile();p.Options=p.Options with
        {
            EngageRadius=double.Parse(EngageBox.Text,CultureInfo.InvariantCulture),ReleaseRadius=double.Parse(ReleaseBox.Text,CultureInfo.InvariantCulture),
            AngularHysteresisDegrees=double.Parse(AngleBox.Text,CultureInfo.InvariantCulture)
        };host.Apply(p,true);editing.Options=p.Options;
    });
    private void JsonRefresh_Click(object sender,RoutedEventArgs e)=>JsonBox.Text=host.GetProfile().ToJson();
    private void JsonApply_Click(object sender,RoutedEventArgs e)=>Attempt(()=> {var p=Profile.FromJson(JsonBox.Text);host.Apply(p,true);LoadEditor(p);});
    private void Hud_Changed(object sender,RoutedEventArgs e) { if(!IsLoaded) return; if(HudCheck.IsChecked==true) hud.Show();else hud.Hide(); }
    private void HudRight_Click(object sender,RoutedEventArgs e)=>hud.MoveTo(SystemParameters.WorkArea.Right-hud.Width-16,SystemParameters.WorkArea.Bottom-hud.Height-16);
    private void HudLeft_Click(object sender,RoutedEventArgs e)=>hud.MoveTo(SystemParameters.WorkArea.Left+16,SystemParameters.WorkArea.Bottom-hud.Height-16);
    private void HudSettings_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            var settings=new HudSettings { Opacity=HudOpacitySlider.Value/100,Left=hud.Left,Top=hud.Top };
            host.UpdateHud(settings);editing.Hud=settings;hud.ApplySettings(settings);note="HUD表示を保存しました。";
        }
        catch(Exception ex) { note="HUD表示を保存できません："+ex.Message; }
        Refresh();
    }
    private void SaveHudPosition(double x,double y)
    {
        try
        {
            var settings=new HudSettings { Opacity=hud.Opacity,Left=x,Top=y };
            host.UpdateHud(settings);editing.Hud=settings;note="HUD位置を保存しました。";
        }
        catch(Exception ex) { note="HUD位置を保存できません："+ex.Message; }
    }
    internal void Refresh()
    {
        var s=host.Snapshot;var p=host.DisplayProfile;
        StateText.Text=s.State;ErrorText.Text=s.Error!=""?s.Error:note;
        DeviceText.Text=s.Sample?.Device??"デバイスを初期化中";
        var f=s.Sample?.Frame;
        AxesText.Text=f is null?"軸：—":$"左 X {f.LeftX,6:F3}  Y {f.LeftY,6:F3}    右 X {f.RightX,6:F3}  Y {f.RightY,6:F3}";
        ButtonsText.Text="押下中："+(f is null || f.Buttons.Count==0?"なし":string.Join(" ・ ",f.Buttons));
        DeviceDetails.Text=s.Sample?.Diagnostic??"";
        var inputLayer=s.Result?.InputLayer??InputLayer.Kana;
        var controls=p.ControlsFor(inputLayer);
        CurrentText.Text=$"レイヤー：{InputSession.LayerLabel(inputLayer)}   グループ：{p.GroupLabel(s.Result?.Engine.GroupId,inputLayer)}   候補：{p.Label(s.Result?.Engine.Candidate)}";
        OutputText.Text=$"{s.LastOutput}   /   今回の送出アクション：{s.Result?.SentActions??0}";
        QuickGuide.Text=$"{p.PauseButton}：停止/再開　 {controls.CenterButton}：中央文字　 {controls.ConfirmButton}：C方式の候補確定\n"+
            string.Join("　",p.ButtonsFor(inputLayer).Select(b=>$"{b.Key}：{p.Label(b.Value)}"))+"\n"+string.Join("　",p.LayersFor(inputLayer).Select(b=>$"{b.Button}：{p.GroupLabel(b.GroupId,inputLayer)}"));
        hud.Update(s,p);
    }
    internal HudWindow Hud=>hud;
}
