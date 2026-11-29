using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed record Choice(string Id,string Label)
{
    public string MenuLabel { get; init; } = Label;
}
internal sealed record SlotRow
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
internal sealed class BindingRow(string name,string value,PadModel? model=null)
{
    public string Name { get; set; }=name;
    public string Value { get; set; }=value;
    public string Label=>model?.Label(Name) is {} physical && physical!=Name ? physical : Name switch
    {
        "East"=>"→ 右", "SouthEast"=>"↘ 右下", "South"=>"↓ 下", "SouthWest"=>"↙ 左下",
        "West"=>"← 左", "NorthWest"=>"↖ 左上", "North"=>"↑ 上", "NorthEast"=>"↗ 右上",
        "LS"=>"LS（左押し込み）", "RS"=>"RS（右押し込み）", "Plus"=>"＋", "Minus"=>"−",
        "Up"=>"十字 ↑", "Down"=>"十字 ↓", "Left"=>"十字 ←", "Right"=>"十字 →", _=>Name
    };
}

public partial class MainWindow : Window
{
    public static readonly DependencyProperty SystemNoticeProperty =
        DependencyProperty.Register(nameof(SystemNotice), typeof(string), typeof(MainWindow), new PropertyMetadata(""));
    public string SystemNotice => (string)GetValue(SystemNoticeProperty);
    public static readonly DependencyProperty SystemNoticeIsErrorProperty =
        DependencyProperty.Register(nameof(SystemNoticeIsError), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public bool SystemNoticeIsError => (bool)GetValue(SystemNoticeIsErrorProperty);

    public static readonly DependencyProperty SystemNoticeOpacityProperty =
        DependencyProperty.Register(nameof(SystemNoticeOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(1d));
    public double SystemNoticeOpacity => (double)GetValue(SystemNoticeOpacityProperty);

    private readonly ControllerHost host;
    private Profile editing;
    private readonly HudWindow hud=new();
    private readonly DispatcherTimer timer;
    private readonly Dictionary<InputLayer,List<SlotRow>> layerSlots=[];
    private readonly Dictionary<InputLayer,List<BindingRow>> layerLeft=[];
    private readonly Dictionary<InputLayer,List<BindingRow>> layerButtonRows=[];
    private readonly Dictionary<InputLayer,LayerControls> layerControls=[];
    private Choice[] actionChoices=[];
    private InputLayer editingLayer=InputLayer.Kana;
    private InputLayer behaviorLayer=InputLayer.Kana;
    private bool loadingEditor;
    private Dictionary<InputLayer,string> disabledRightOnly = [];
    private bool refreshingRightOnly;
    private string note="";
    private bool noteIsError;
    private long? noticeStart;
    private long? jsonNoticeStart;

    private void SetNotice(string message, bool isError = false)
    {
        note = message;
        noteIsError = isError;
        noticeStart = message.Length > 0 && !isError ? Environment.TickCount64 : null;
    }

    private static double NoticeOpacity(long? start, long now)
    {
        if (start is null) return 1;
        const int holdMs = 3000, fadeMs = 400;
        long fadeElapsed = now - start.Value - holdMs;
        if (fadeElapsed <= 0) return 1;
        if (fadeElapsed >= fadeMs || !SystemParameters.ClientAreaAnimation) return 0;
        double t = (double)fadeElapsed / fadeMs;
        return 1 - t * t * (3 - 2 * t);
    }
    private bool usbBlinking;
    private static readonly Direction[] directions=Enum.GetValues<Direction>().Where(d=>d!=Direction.Center).ToArray();
    internal MainWindow(ControllerHost host)
    {
        this.host=host; editing=host.GetProfile(); InitializeComponent();
        VisualEditor.LayerRequested += SelectEditingLayer;
        VisualEditor.RightOnlyGroupAssigned += id =>
        {
            if (disabledRightOnly.ContainsKey(editingLayer)) disabledRightOnly[editingLayer]=id;
            else layerControls[editingLayer].OnReturnRightOnlyGroup=id;
            ConfigureRightOnlyControls();
        };
        RightOnlyCheck.Checked+=RightOnly_Changed;
        RightOnlyCheck.Unchecked+=RightOnly_Changed;

        HoldCombo.ItemsSource=new[] { "操作中だけ有効", "中央へ戻しても保持" };
        MonitorDiagram.BuildButtonDiagram(trackAxes:true);
        SetModelArtwork(host.Model);
        hud.PositionCommitted+=(x,y)=>SaveHudPosition(x,y);
        hud.OpenSettingsItem.Click+=(_,_)=>OpenSettings();
        hud.SwitchModeItem.Click+=(_,_)=>SaveHudDisplay(!host.DisplayProfile.Hud.DialsOnly,hud.Opacity);
        hud.HideHudItem.Click+=(_,_)=>SetHudVisible(false);
        InitializeDetails();
        VisualEditor.DraftChanged += RecordLayoutEdit;
        VisualEditor.NameInputChanged += UpdateLayoutToolbar;
        LeftOnlyCheck.Click += (_,_) => RecordBehaviorEdit();
        GroupButtonCenterCheck.Click += (_,_) => RecordBehaviorEdit();
        LoadEditor(editing);
        LoadCalibration(host.DisplayProfile.Options);
        DisplayHudSettings(host.DisplayProfile.Hud);
        timer=new DispatcherTimer(TimeSpan.FromMilliseconds(50),DispatcherPriority.Background,(_,_)=>Refresh(),Dispatcher);
        Loaded+=(_,_)=>Refresh();
        Closing+=(_,_)=> { timer.Stop(); host.Stop(); hud.Close(); };
    }
    private void LoadEditor(Profile profile)
    {
        PopulateEditor(profile);
        ResetLayoutHistory();
    }
    private void PopulateEditor(Profile profile)
    {
        loadingEditor=true;
        VisualEditor.ResetDraftNavigation();
        editing=profile.Copy();
        disabledRightOnly = new(profile.DisabledRightOnlyGroups ?? []);
        editingLayer=InputLayer.Kana;
        BehaviorLayerCombo.ItemsSource=new[]{"かな","英字"};BehaviorLayerCombo.SelectedIndex=0;behaviorLayer=InputLayer.Kana;
        HoldCombo.SelectedIndex=(int)editing.Options.GroupMode;
        var profileFile = new FileInfo(host.ProfilePath);
        ProfileFileLabel.Text = string.IsNullOrEmpty(profileFile.Directory?.Name) ? profileFile.Name : $"{profileFile.Directory.Name}/{profileFile.Name}";
        PathText.ToolTip = profileFile.FullName;
        AutomationProperties.SetHelpText(PathText,profileFile.FullName);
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
            string Role(string button)=>button==controls.CenterButton ? "role:Center" : button==controls.CancelButton ? "role:Cancel"
                : editing.LayersFor(inputLayer).FirstOrDefault(binding=>binding.Button==button) is {} group ? "group:"+group.GroupId
                : editing.ButtonsFor(inputLayer).GetValueOrDefault(button,"");
            layerButtonRows[inputLayer]=host.Model.Buttons.Select(button=>new BindingRow(button,Role(button),host.Model)).ToList();
        }
        ConfigureAssignmentEditor();
        ConfigureBehaviorControls();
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
            .Where(item=>!item.Action.Value.PhysicalButtonOnly)
            .OrderBy(item=>item.Category)
            .ThenBy(item=>SortKey(item.Action,item.Category),StringComparer.Ordinal)
            .ThenBy(item=>WidthOrder(item.Action.Key,item.Action.Value.Label))
            .ThenBy(item=>item.Index)
            .Select(item=>new Choice(item.Action.Key,item.Action.Value.Label));
        return new[]{new Choice("","") { MenuLabel="割当てを解除" }}.Concat(ordered).ToArray();
    }
    private static string CombinedGroupLabel(Profile profile,string id)
    {
        var kana=profile.GroupLabel(id,InputLayer.Kana);var latin=profile.GroupLabel(id,InputLayer.Latin);
        return kana==latin ? kana : $"{kana} / {latin}";
    }
    private static LayerControls CopyControls(LayerControls controls)=>new()
    {
        CenterButton=controls.CenterButton,CancelButton=controls.CancelButton,
        OnReturnRightOnlyGroup=controls.OnReturnRightOnlyGroup,OnReturnLeftCenter=controls.OnReturnLeftCenter,
        OnReturnGroupButtonCenter=controls.OnReturnGroupButtonCenter
    };
    private void ConfigureAssignmentEditor()
    {
        var roles=new[] {new Choice("role:Center","中央の文字"),new Choice("role:Cancel","選択キャンセル")};
        var buttonActions=editing.Actions.Where(action=>action.Value.PhysicalButtonOnly)
            .Select(action=>new Choice(action.Key,action.Value.Label));
        var directChoices=actionChoices.Concat(roles).Concat(buttonActions).ToArray();
        VisualEditor.SetDraft(layerSlots[editingLayer],layerLeft[editingLayer],layerButtonRows[editingLayer],actionChoices,directChoices,
            () => RightOnlyGroupId(editingLayer),CreateDraftGroup,editingLayer);
    }
    private SlotRow CreateDraftGroup(string sourceName, SlotRow? original)
    {
        var id = "input-" + Guid.NewGuid().ToString("N");
        SlotRow? selected = null;
        // v3 shares group IDs across layers; only the edited layer receives a binding or copied slots.
        foreach (var (layer, rows) in layerSlots)
        {
            var name = sourceName;
            for (int n = 2; rows.Any(row => row.Name == name); n++) name = $"{sourceName} ({n})";
            var next = new SlotRow { Id = id, Name = name };
            if (layer == editingLayer)
            {
                selected = next;
                if (original != null)
                    foreach (var direction in Enum.GetValues<Direction>()) next.Set(direction, original.Get(direction));
            }
            rows.Add(next);
        }
        return selected!;
    }
    private void SelectEditingLayer(InputLayer requested)
    {
        if (editingLayer == requested) return;
        editingLayer = requested;
        ConfigureAssignmentEditor();
    }
    private void CaptureBehaviorControls()
    {
        var controls=layerControls[behaviorLayer];
        controls.OnReturnLeftCenter=LeftOnlyCheck.IsChecked==true;
        controls.OnReturnGroupButtonCenter=GroupButtonCenterCheck.IsChecked==true;
    }
    private string? RightOnlyGroupId(InputLayer inputLayer) =>
        layerControls[inputLayer].OnReturnRightOnlyGroup ?? disabledRightOnly.GetValueOrDefault(inputLayer);

    private void RightOnly_Changed(object sender,RoutedEventArgs e)
    {
        if (loadingEditor || refreshingRightOnly) return;
        if (RightOnlyGroupId(behaviorLayer) is not {} id) return;
        var enabled = RightOnlyCheck.IsChecked == true;
        layerControls[behaviorLayer].OnReturnRightOnlyGroup = enabled ? id : null;
        if (enabled) disabledRightOnly.Remove(behaviorLayer);
        else disabledRightOnly[behaviorLayer]=id;
        if (behaviorLayer==editingLayer) VisualEditor.RefreshBehaviorDraft();
        RecordBehaviorEdit();
    }
    private void ConfigureRightOnlyControls()
    {
        refreshingRightOnly=true;
        try
        {
            RightOnlyCheck.IsEnabled=RightOnlyGroupId(behaviorLayer)!=null;
            RightOnlyCheck.IsChecked=layerControls[behaviorLayer].OnReturnRightOnlyGroup!=null;
        }
        finally {refreshingRightOnly=false;}
    }
    private void ConfigureBehaviorControls()
    {
        ConfigureRightOnlyControls();
        var controls=layerControls[behaviorLayer];LeftOnlyCheck.IsChecked=controls.OnReturnLeftCenter;
        GroupButtonCenterCheck.IsChecked=controls.OnReturnGroupButtonCenter;
    }
    private void BehaviorLayer_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(loadingEditor || BehaviorLayerCombo.SelectedIndex<0) return;
        CaptureBehaviorControls();behaviorLayer=(InputLayer)BehaviorLayerCombo.SelectedIndex;ConfigureBehaviorControls();
    }
    private Profile ReadEditor()
    {
        CaptureBehaviorControls();var p=editing.Copy();
        var active=host.DisplayProfile;
        p.Name=active.Name;
        p.Options=p.Options with { EngageRadius=active.Options.EngageRadius, ReleaseRadius=active.Options.ReleaseRadius,
            AngularHysteresisDegrees=active.Options.AngularHysteresisDegrees };
        p.Hud=active.Hud;
        void ApplyLayout(InputLayer inputLayer)
        {
            var rows=layerSlots[inputLayer];var leftRows=layerLeft[inputLayer];
            var groups=rows.Select(row=>new GroupBinding(row.Id,directions.Where(direction=>row.Get(direction)!="").ToDictionary(direction=>direction,row.Get),row.Center==""?null:row.Center)).ToList();
            var names=rows.ToDictionary(row=>row.Id,row=>row.Name,StringComparer.Ordinal);
            var mappings=leftRows.Where(row=>row.Value!="").ToDictionary(row=>Enum.Parse<Direction>(row.Name),row=>row.Value);
            var buttonRows=layerButtonRows[inputLayer];
            var centers=buttonRows.Where(row=>row.Value=="role:Center").ToArray();
            var cancels=buttonRows.Where(row=>row.Value=="role:Cancel").ToArray();
            if(centers.Length>1) throw new ArgumentException("「中央の文字」は各レイヤーで1ボタンまで割り当てられます。");
            if(cancels.Length>1) throw new ArgumentException("「選択キャンセル」は各レイヤーで1ボタンまで割り当てられます。");
            var controls=CopyControls(layerControls[inputLayer]);
            controls.CenterButton=centers.SingleOrDefault()?.Name;
            controls.CancelButton=cancels.SingleOrDefault()?.Name;
            var direct=buttonRows.Where(row=>row.Value!="" && !row.Value.StartsWith("role:",StringComparison.Ordinal) && !row.Value.StartsWith("group:",StringComparison.Ordinal)).ToDictionary(row=>row.Name,row=>row.Value);
            // The first held group button wins. Preserve saved priority, then append new bindings.
            var groupAssignments=buttonRows.Where(row=>row.Value.StartsWith("group:",StringComparison.Ordinal))
                .ToDictionary(row=>row.Name,row=>row.Value[6..],StringComparer.Ordinal);
            var groupButtons=p.LayersFor(inputLayer).Select(binding=>binding.Button).Concat(groupAssignments.Keys)
                .Distinct(StringComparer.Ordinal).Where(groupAssignments.ContainsKey)
                .Select(button=>new LayerButton(button,groupAssignments[button])).ToList();
            if(inputLayer==InputLayer.Kana)
            {
                p.Groups=groups;p.GroupNames=names;p.Left=mappings;p.Buttons=direct;p.Layers=groupButtons;
                p.Options=p.Options with {CenterButton=controls.CenterButton,CancelButton=controls.CancelButton,
                    OnReturnRightOnlyGroup=controls.OnReturnRightOnlyGroup,OnReturnLeftCenter=controls.OnReturnLeftCenter,
                    OnReturnGroupButtonCenter=controls.OnReturnGroupButtonCenter};
            }
            else
            {
                p.LatinGroups=groups;p.LatinGroupNames=names;p.LatinLeft=mappings;p.LatinButtons=direct;p.LatinLayers=groupButtons;p.LatinControls=controls;
            }
        }
        p.DisabledRightOnlyGroups=disabledRightOnly.Count==0 ? null : new(disabledRightOnly);
        ApplyLayout(InputLayer.Kana);ApplyLayout(InputLayer.Latin);
        _=p.CreateEngine();return p;
    }
    private bool Attempt(Action action)
    {
        bool succeeded=false;
        try { action(); succeeded=true;SetNotice("適用しました。"); } catch(Exception ex) { SetNotice("適用できません："+ex.Message, isError:true); }
        RefreshJsonBaseline();
        Refresh();
        return succeeded;
    }
    private void InputToggle_Click(object sender,RoutedEventArgs e) { SetNotice("");host.ToggleInput();Refresh(); }

    private void Behavior_Click(object sender,RoutedEventArgs e)
    {
        if (ApplyBehaviorSettings()) CloseMonitorSheet(sender,e);
        else BehaviorError.Text=note;
    }
    internal bool ApplyBehaviorSettings()=>Attempt(()=>
    {
        CaptureBehaviorControls();var p=host.GetProfile();var kana=layerControls[InputLayer.Kana];var latin=layerControls[InputLayer.Latin];
        foreach(var inputLayer in Enum.GetValues<InputLayer>())
            if(RightOnlyGroupId(inputLayer) is {} id && !p.GroupsFor(inputLayer).Any(g=>g.Id==id))
                throw new ArgumentException("新しい単独入力グループを使用するには、「配列を適用して保存」を押してください。");
        p.DisabledRightOnlyGroups=disabledRightOnly.Count==0 ? null : new(disabledRightOnly);
        p.Options=p.Options with {GroupMode=(GroupMode)HoldCombo.SelectedIndex,
            OnReturnRightOnlyGroup=kana.OnReturnRightOnlyGroup,OnReturnLeftCenter=kana.OnReturnLeftCenter,
            OnReturnGroupButtonCenter=kana.OnReturnGroupButtonCenter};
        p.LatinControls.OnReturnRightOnlyGroup=latin.OnReturnRightOnlyGroup;p.LatinControls.OnReturnLeftCenter=latin.OnReturnLeftCenter;
        p.LatinControls.OnReturnGroupButtonCenter=latin.OnReturnGroupButtonCenter;
        host.Apply(p,true);editing.Options=p.Options;editing.LatinControls=CopyControls(p.LatinControls);
        editing.DisabledRightOnlyGroups=p.DisabledRightOnlyGroups;
        layoutHistory.RemoveAll(edit => edit.BehaviorLayer != null);
        currentLayout=CaptureLayout();
        UpdateLayoutToolbar();
    });
    private void Save_Click(object sender,RoutedEventArgs e)
    {
        if (VisualEditor.CommitGroupName())
            Attempt(()=> { var p=ReadEditor();host.Apply(p,true);editing=p;ResetLayoutHistory(); });
    }
    private void LayoutMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = LayoutMenuButton.ContextMenu!;
        menu.PlacementTarget = LayoutMenuButton;
        menu.IsOpen = true;
        LoadPresetButton.Focus();
    }
    private void Revert_Click(object sender,RoutedEventArgs e) { LoadEditor(host.GetProfile());SetNotice("未適用の変更を取り消しました。"); }
    private void Default_Click(object sender,RoutedEventArgs e)
    {
        if (!VisualEditor.CommitGroupName()) return;
        currentLayout = CaptureLayout();
        PopulateEditor(Profile.Japanese());
        RecordLayoutEdit();
        SetNotice("暫定配列を編集欄へ読み込みました。保存するまで現在の設定は変わりません。");
    }
    private void OpenSettings()
    {
        if (!IsVisible) Show();
        if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
    }
    private void Hud_Click(object sender,RoutedEventArgs e)=>SetHudVisible(((CheckBox)sender).IsChecked==true);
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.RequestRoundedCorners(hwnd);
        // Expose the custom maximize button to Windows Snap Layouts.
        HwndSource.FromHwnd(hwnd)?.AddHook(MainWindowMessage);
    }
    private void Viewport_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        double scale=Math.Min(e.NewSize.Width/MinWidth,e.NewSize.Height/MinHeight);
        WindowChrome.GetWindowChrome(this).CaptionHeight=(e.NewSize.Height-MinHeight*scale)/2+38*scale;
        Resources["DetachedPopupScale"]=new ScaleTransform(scale,scale);
    }

    private enum SizingEdge { Left=1, Right, Top, TopLeft, TopRight, Bottom, BottomLeft, BottomRight }

    private nint MainWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmSizing = 0x0214, wmNcHitTest = 0x84, htMaxButton = 9;
        if (message==wmSizing && WindowState==WindowState.Normal)
        {
            var edge=(SizingEdge)(int)wParam;
            var rect=Marshal.PtrToStructure<Native.WindowRect>(lParam);
            var dpi=VisualTreeHelper.GetDpi(this);
            double baseWidth=MinWidth*dpi.DpiScaleX, baseHeight=MinHeight*dpi.DpiScaleY;
            int width=rect.Right-rect.Left, height=rect.Bottom-rect.Top;
            // For corners, project the dragged point onto the aspect-ratio diagonal.
            double scale=edge switch
            {
                SizingEdge.Left or SizingEdge.Right => width/baseWidth,
                SizingEdge.Top or SizingEdge.Bottom => height/baseHeight,
                _ => (width*baseWidth+height*baseHeight)/(baseWidth*baseWidth+baseHeight*baseHeight)
            };
            scale=Math.Max(1,scale);
            width=(int)Math.Round(baseWidth*scale); height=(int)Math.Round(baseHeight*scale);
            if (edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft) rect.Left=rect.Right-width;
            else rect.Right=rect.Left+width;
            if (edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight) rect.Top=rect.Bottom-height;
            else rect.Bottom=rect.Top+height;
            Marshal.StructureToPtr(rect,lParam,false);
            handled=true;
            return 1;
        }
        const int wmNcLeftDown = 0xA1, wmNcLeftDoubleClick = 0xA3;
        if (message is wmNcLeftDown or wmNcLeftDoubleClick && wParam == htMaxButton)
        {
            // HTMAXBUTTON enables Snap Layouts, but the visible button belongs to WPF.
            // Route the press to it so it captures the mouse and handles release/cancellation.
            var point = new System.Drawing.Point((short)(int)lParam, (short)((int)lParam >> 16));
            if (!Native.ScreenToClient(hwnd, ref point)) return 0;
            nint clientPoint = (point.X & 0xffff) | (point.Y << 16);
            const int wmMouseMove = 0x200, wmLeftDown = 0x201, mkLeftButton = 1;
            Native.SendMessage(hwnd, wmMouseMove, 0, clientPoint);
            Native.SendMessage(hwnd, wmLeftDown, mkLeftButton, clientPoint);
            handled = true;
            return 0;
        }
        if (message != wmNcHitTest || !MaximizeButton.IsVisible) return 0;
        var position = MaximizeButton.PointFromScreen(new Point((short)(int)lParam, (short)((int)lParam >> 16)));
        if (!new Rect(MaximizeButton.RenderSize).Contains(position)) return 0;
        handled = true;
        return htMaxButton;
    }
    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
    private void SetHudVisible(bool visible)
    {
        host.SetHudVisible(visible);
        Refresh();
    }
    internal void Refresh()
    {
        var s=host.Snapshot;var p=host.DisplayProfile;
        if(s.Sample?.Active is {} active && active.Model!=host.Model && SdlInput.Now>=nextModelRetry && !profileDialogOpen)
        {
            SwitchEditorModel(active.Model);
            s=host.Snapshot;p=host.DisplayProfile;
        }
        DetailsHudCheck.IsChecked=s.HudVisible;
        if (s.HudVisible && !hud.IsVisible) hud.Show();
        else if (!s.HudVisible && hud.IsVisible) hud.Hide();
        if (InputToggleButton.DataContext is not bool running || running != s.Running) InputToggleButton.DataContext=s.Running;
        AutomationProperties.SetHelpText(InputToggleButton,s.State);
        bool connected=s.Sample?.Frame.Connected == true;
        if (UsbStatus.DataContext is not bool previous || previous != connected)
        {
            UsbStatus.DataContext=connected;
            UsbStatus.ToolTip=connected ? "USB接続中" : "USB未接続";
        }
        bool blink = !connected && SystemParameters.ClientAreaAnimation;
        if (blink != usbBlinking)
        {
            usbBlinking = blink;
            UsbGlyph.BeginAnimation(OpacityProperty, blink ? new DoubleAnimation(.98, .35, TimeSpan.FromSeconds(1.2))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            } : null);
        }
        long now = Environment.TickCount64;
        double opacity = NoticeOpacity(noticeStart, now);
        if (opacity == 0) SetNotice("");
        if (s.Error.Length > 0) opacity = 1;
        if (SystemNoticeOpacity != opacity) SetValue(SystemNoticeOpacityProperty, opacity);
        if (jsonNoticeStart.HasValue)
        {
            double jsonOpacity = NoticeOpacity(jsonNoticeStart, now);
            if (jsonOpacity == 0) UpdateJsonStatus();
            else JsonStatus.Opacity = jsonOpacity;
        }
        var notice=s.Error!="" ? s.Error : note;
        var isError=s.Error!="" || noteIsError;
        if (SystemNotice!=notice) SetValue(SystemNoticeProperty,notice);
        if (SystemNoticeIsError!=isError) SetValue(SystemNoticeIsErrorProperty,isError);
        if (DiagnosticTab.IsSelected) RefreshMonitor(s,p);
        hud.Update(s,p);
    }
    internal HudWindow Hud=>hud;
}
