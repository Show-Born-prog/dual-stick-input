using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public partial class AssignmentEditor : UserControl
{
    private enum SheetKind { Closed, Stick, RightOnly, Button }
    private enum PressView { None, Assignment, Group }
    private SheetKind sheetKind;
    private PressView pressView;
    private InputLayer layer;
    private readonly Dictionary<InputLayer, Direction> lastDirections = [];
    internal Dictionary<(InputLayer Layer, string Button), string> RememberedGroups { get; set; } = [];
    private readonly Dictionary<string, Button> mapButtons = [];
    private Direction leftDirection => lastDirections.GetValueOrDefault(layer, Direction.North);
    private Direction slot = Direction.West;
    private string? selectedButton;
    private Func<string?> rightOnlyGroupId = () => null;
    private bool drawing;
    private SlotRow? nameTarget;
    private Button? opener;
    private Point sheetOrigin, pressGroupOrigin;
    private bool returning;
    private List<SlotRow> groups = [];
    private List<BindingRow> directions = [], buttons = [];
    private Choice[] actions = [], directChoices = [];
    private readonly Choice groupChoice = new("", "グループ割当て");
    private Func<string, SlotRow?, SlotRow>? createGroup;
    internal event Action<InputLayer>? LayerRequested;
    internal event Action<string>? RightOnlyGroupAssigned;
    internal event Action? DraftChanged;
    internal event Action? NameInputChanged;
    internal bool HasNameInput => nameTarget != null && GroupNameBox.Text != nameTarget.Name;
    internal (string? Button, Direction? Left) NameSource =>
        (pressView == PressView.Group ? PressRow.Name : sheetKind == SheetKind.Button ? selectedButton : null,
            IsStick ? leftDirection : null);
    internal void UndoNameInput()
    {
        if (nameTarget != null) GroupNameBox.Text = nameTarget.Name;
    }
    private static readonly SolidColorBrush Accent = Brush("#C4F483"), Ink = Brush("#192321"), Outline = Brush("#D8DDDF");
    private static readonly SolidColorBrush Ring = Brush("#647269"), Cell = Brush("#27342D");
    private static readonly (Direction Direction, string Arrow, string Label, int X, int Y)[] Compass =
    [
        (Direction.NorthWest,"↖","左上",59,59), (Direction.North,"↑","上",122,32),
        (Direction.NorthEast,"↗","右上",185,59), (Direction.West,"←","左",32,122),
        (Direction.Center,"中央","中央",122,122), (Direction.East,"→","右",212,122),
        (Direction.SouthWest,"↙","左下",59,185), (Direction.South,"↓","下",122,212),
        (Direction.SouthEast,"↘","右下",185,185)
    ];

    public AssignmentEditor()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (!IsVisible && returning) FinishReturn(false); };
        _ = new AssignmentSearch(AssignmentPicker);
        _ = new AssignmentSearch(ActionPicker);
        foreach (var (id, text, x, y, width, height) in ControllerDiagram.Parts)
            AddMapButton(id, text, x, y, width, height);
    }

    internal void SetModel(PadModel model)
    {
        if(model==Controller.Model) return;
        ResetDraftNavigation();
        foreach(var button in mapButtons.Values) Controller.Children.Remove(button);
        mapButtons.Clear();
        Controller.SetModel(model);
        if(model.Family==PadFamily.SwitchPro)
            foreach(var (id,text,x,y,w,h) in ControllerDiagram.Parts) AddMapButton(id,text,x,y,w,h);
        else
            foreach(var (id,region) in Controller.Regions)
                AddMapButton(id,"",Canvas.GetLeft(region)+region.Width/2+320,Canvas.GetTop(region)+region.Height/2+60,region.Width,region.Height);
    }

    private void AddMapButton(string id, string text, double x, double y, double width, double height)
    {
        bool face = Controller.Model.Family==PadFamily.SwitchPro && id is ("X" or "Y" or "A" or "B");
        string title = id switch { "LS"=>"左スティックの割り当て", "RS"=>"右スティック単独入力", _=>new BindingRow(id,"",Controller.Model).Label };
        var button = new Button { Content=text, Width=width, Height=height, FontSize=face ? 21 : 18,
            Style=(Style)FindResource(face ? "DiagramButton" : "MapHit"), ToolTip=title, Cursor=Cursors.Hand };
        if (face) { button.BorderBrush=Outline; button.BorderThickness=new Thickness(2.8); }
        AutomationProperties.SetName(button,title);
        Place(Controller, button, x-320-width/2.0, y-60-height/2.0);
        mapButtons[id]=button;
        button.Click += (_,_) =>
        {
            if (id == "LS") OpenSheet(SheetKind.Stick, button);
            else if (id=="RS") OpenSheet(SheetKind.RightOnly,button);
            else SelectButton(id);
        };
    }

    internal void ResetDraftNavigation()
    {
        if (sheetKind != SheetKind.Closed) CloseOverlay(false);
        selectedButton=null;
        RememberedGroups.Clear();
    }

    internal Action CaptureModelNavigation()
    {
        var kind=sheetKind;var press=pressView;var selected=selectedButton;
        var direction=leftDirection;var right=slot;
        var text=HasNameInput?GroupNameBox.Text:null;
        return ()=>
        {
            lastDirections[layer]=direction;slot=right;SelectButton(selected);
            if(kind==SheetKind.Closed) return;
            var from=kind==SheetKind.Stick?mapButtons["LS"]:kind==SheetKind.RightOnly?mapButtons["RS"]:EditGroup;
            sheetKind=kind;pressView=press;opener=from;
            Overlay.Visibility=Visibility.Visible;DevicePage.IsEnabled=false;
            DevicePage.Effect=new BlurEffect {Radius=8};
            RefreshSheet();
            if(text!=null) GroupNameBox.Text=text;
        };
    }

    internal void SetDraft(List<SlotRow> groupRows, List<BindingRow> leftRows, List<BindingRow> physicalRows,
        Choice[] actionChoices, Choice[] direct, Func<string?> rightOnlyGroup, Func<string, SlotRow?, SlotRow> addGroup, InputLayer inputLayer)
    {
        if (sheetKind != SheetKind.Closed && layer != inputLayer) CloseOverlay(false);
        layer=inputLayer; groups=groupRows; directions=leftRows; buttons=physicalRows;
        actions=actionChoices; directChoices=direct; rightOnlyGroupId=rightOnlyGroup; createGroup=addGroup;
        drawing=true;
        try
        {
            AssignmentPicker.ItemsSource=direct.Take(1).Append(groupChoice).Concat(direct.Skip(1)).ToArray();
        }
        finally { drawing=false; }
        if (sheetKind==SheetKind.Button && (ButtonRow==null || BoundGroup(ButtonRow,false)==null))
            CloseOverlay(false);
        if (pressView==PressView.Group && BoundGroup(PressRow,false)==null)
        {
            ResetSheetMotion();
            PressParentPreview.Source=null;
            pressView=PressView.Assignment;
        }
        RefreshDevice();
        if (sheetKind!=SheetKind.Closed) RefreshSheet();
    }

    private BindingRow? ButtonRow => buttons.FirstOrDefault(b=>b.Name==selectedButton);
    private BindingRow PressRow => buttons.First(b=>b.Name==(sheetKind==SheetKind.Stick ? "LS" : "RS"));
    private bool IsStick => sheetKind==SheetKind.Stick && pressView!=PressView.Group;
    private bool IsRightOnly => sheetKind==SheetKind.RightOnly && pressView!=PressView.Group;
    private BindingRow LeftRow(Direction direction) => directions.First(r=>r.Name==direction.ToString());
    private BindingRow? SheetRow => pressView==PressView.Group ? PressRow : IsStick ? LeftRow(leftDirection) : sheetKind==SheetKind.Button ? ButtonRow : null;
    private SlotRow? SheetGroup => IsRightOnly ? groups.FirstOrDefault(g=>g.Id==rightOnlyGroupId())
        : SheetRow is {} row ? BoundGroup(row,IsStick) : null;
    private SlotRow? BoundGroup(BindingRow row, bool direction)
    {
        if (!direction && !row.Value.StartsWith("group:",StringComparison.Ordinal)) return null;
        var id=direction ? row.Value : row.Value[6..];
        return groups.FirstOrDefault(g=>g.Id==id);
    }
    private SlotRow AddGroup(BindingRow row, bool direction, SlotRow? original)
    {
        var label=direction ? "左スティック "+row.Label : row.Label+" ボタン";
        var group=createGroup!(label,original);
        row.Value=direction ? group.Id : "group:"+group.Id;
        if (!direction) RememberedGroups[(layer,row.Name)]=group.Id;
        return group;
    }
    private void Layer_Click(object sender,RoutedEventArgs e) => LayerRequested?.Invoke(sender==Kana ? InputLayer.Kana : InputLayer.Latin);
    private void SelectButton(string? id)
    {
        selectedButton=id;
        RefreshDevice();
    }
    private void RefreshDevice()
    {
        drawing=true;
        try
        {
            var row=ButtonRow;
            var group=row==null ? null : BoundGroup(row,false);
            SelectedButtonName.Text=row?.Label ?? "図から選択";
            SelectedButtonName.Opacity=row==null ? .72 : 1;
            AssignmentPicker.IsEnabled=row!=null;
            AssignmentPicker.Tag=GroupCaption(group);
            AssignmentPicker.SelectedItem=ButtonChoice(row);
            EditGroup.Visibility=group!=null ? Visibility.Visible : Visibility.Hidden;
            Back.Visibility=row!=null ? Visibility.Visible : Visibility.Hidden;
            MarkLayer(Kana,layer==InputLayer.Kana);MarkLayer(Latin,layer==InputLayer.Latin);
            foreach (var (id,b) in mapButtons)
            {
                bool active=id==selectedButton;
                AutomationProperties.SetItemStatus(b,active ? "選択中" : "");
                if(Controller.Regions.ContainsKey(id))
                {
                    b.BorderBrush=active?Accent:Brushes.Transparent;
                    continue;
                }
                if (active) { b.Foreground=Accent; b.BorderBrush=Accent; }
                else { b.ClearValue(ForegroundProperty); b.BorderBrush=id is "A" or "B" or "X" or "Y" ? Outline : Brushes.Transparent; }
                if (id is "L" or "R" or "ZL" or "ZR")
                {
                    Controller.SetShoulderStroke(id,active ? Accent : Outline);
                    b.BorderBrush=Brushes.Transparent;
                }
            }
        }
        finally { drawing=false; }
    }
    private void Assignment_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (drawing || ButtonRow is not {} row || AssignmentPicker.SelectedItem is not Choice choice) return;
        ApplyButtonChoice(row,choice);
    }
    private Choice? ButtonChoice(BindingRow? row) => row!=null && BoundGroup(row,false)!=null
        ? groupChoice : directChoices.FirstOrDefault(a=>a.Id==(row?.Value??""));
    private static string? GroupCaption(SlotRow? group) => string.IsNullOrWhiteSpace(group?.Name) ? null : group.Name;
    private void ApplyButtonChoice(BindingRow row, Choice choice)
    {
        var oldGroup=BoundGroup(row,false);
        string before = row.Value;
        if (oldGroup!=null) RememberedGroups[(layer,row.Name)]=oldGroup.Id;
        if (ReferenceEquals(choice,groupChoice))
        {
            if (oldGroup==null)
            {
                if (RememberedGroups.TryGetValue((layer,row.Name),out var id) && groups.Any(g=>g.Id==id)) row.Value="group:"+id;
                else AddGroup(row,false,null);
            }
        }
        else row.Value=choice.Id;
        RefreshDevice();
        if (pressView==PressView.Assignment) RefreshSheet();
        if (row.Value != before) DraftChanged?.Invoke();
    }

    private void EditGroup_Click(object sender,RoutedEventArgs e)
    {
        if (ButtonRow is {} row && BoundGroup(row,false)!=null) OpenSheet(SheetKind.Button,EditGroup);
    }
    private void OpenSheet(SheetKind kind,Button from)
    {
        pressView=PressView.None;
        opener=from;sheetKind=kind;slot=Direction.West;
        ResetSheetMotion();
        PressParentPreview.Source=null;
        Overlay.Visibility=Visibility.Visible;
        DevicePage.IsEnabled=false;
        DevicePage.Effect=new BlurEffect { Radius=8 };
        RefreshSheet();UpdateLayout();
        sheetOrigin=SheetZoom.CenterOf(from,Sheet);
        AnimateSheet(sheetOrigin, opening:true);
        FocusDirection(IsStick ? LeftWheel : Wheel,IsStick ? leftDirection : slot);
    }
    private void CloseOverlay(bool restoreFocus)
    {
        if (sheetKind==SheetKind.Button && ButtonRow is {} button)
            AssignmentPicker.Tag=GroupCaption(BoundGroup(button,false));
        ResetSheetMotion();
        PressParentPreview.Source=null;
        nameTarget=null;
        pressView=PressView.None;
        sheetKind=SheetKind.Closed;
        DevicePage.IsEnabled=true;
        DevicePage.Effect=null;
        if (restoreFocus) opener?.Focus();
        Overlay.Visibility=Visibility.Collapsed;
        opener=null;
    }
    private void CloseSheet_Click(object sender,RoutedEventArgs e) => GoBack();
    private void GoBack()
    {
        if (returning || !CommitGroupName()) return;
        returning=true;
        Sheet.IsHitTestVisible=false;
        AnimateSheet(pressView==PressView.Group ? pressGroupOrigin : sheetOrigin, opening:false);
    }
    private void FinishReturn(bool restoreFocus)
    {
        if (pressView!=PressView.Group) { CloseOverlay(restoreFocus); return; }
        ResetSheetMotion();
        PressParentPreview.Source=null;
        pressView=PressView.Assignment;
        RefreshSheet();
        if (restoreFocus) EditPressGroup.Focus();
    }
    private void EditPressGroup_Click(object sender,RoutedEventArgs e)
    {
        ResetSheetMotion();
        pressGroupOrigin=SheetZoom.CenterOf(EditPressGroup,Sheet);
        if (SheetZoom.IsEnabled(Sheet)) PressParentPreview.Source=CapturePressParent();
        pressView=PressView.Group;
        slot=Direction.West;
        RefreshSheet();
        AnimateSheet(pressGroupOrigin, opening:true);
        FocusDirection(Wheel,slot);
    }
    private ImageSource CapturePressParent()
    {
        // The same controls serve both levels. Keep the parent visible behind the moving child.
        var size=Sheet.RenderSize;
        var start=Overlay.PointToScreen(new Point());
        var end=Overlay.PointToScreen(new Point(size.Width,size.Height));
        int width=Math.Max(1,(int)Math.Ceiling(end.X-start.X)), height=Math.Max(1,(int)Math.Ceiling(end.Y-start.Y));
        var bitmap=new RenderTargetBitmap(width,height,96*width/size.Width,96*height/size.Height,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using (var context=drawing.RenderOpen())
            context.DrawRectangle(new VisualBrush(Sheet),null,new Rect(size));
        bitmap.Render(drawing);
        bitmap.Freeze();
        return bitmap;
    }

    private void ResetSheetMotion()
    {
        Sheet.RenderTransform=Transform.Identity;
        returning=false;
        Sheet.IsHitTestVisible=true;
    }

    private void AnimateSheet(Point origin,bool opening)
    {
        var focusAtStart=Keyboard.FocusedElement;
        PressParentPreview.Visibility=Visibility.Visible;
        SheetZoom.Play(Sheet,origin,opening,()=>{
            if (opening) PressParentPreview.Visibility=Visibility.Hidden;
            else if (returning)
                FinishReturn(IsVisible && Window.GetWindow(this)?.IsActive==true &&
                    (Sheet.IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window || Keyboard.FocusedElement==focusAtStart));
        });
    }
    private void Editor_KeyDown(object sender,KeyEventArgs e)
    {
        if (returning) { e.Handled=true; return; }
        if (e.Key==Key.Escape && sheetKind!=SheetKind.Closed && !ActionPicker.IsDropDownOpen)
        {
            if (nameTarget!=null && GroupNameBox.IsKeyboardFocusWithin && GroupNameBox.Text!=nameTarget.Name)
                GroupNameBox.Text=nameTarget.Name;
            else GoBack();
            e.Handled=true;
        }
    }
    private void Back_Click(object sender,RoutedEventArgs e)
    {
        if (selectedButton is {} id) mapButtons[id].Focus();
        SelectButton(null);
    }
    internal void RefreshBehaviorDraft()
    {
        if (sheetKind!=SheetKind.Closed) RefreshSheet();
    }
    private void Action_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (drawing || sheetKind==SheetKind.Closed || ActionPicker.SelectedItem is not Choice choice) return;
        if (pressView==PressView.Assignment) { ApplyButtonChoice(PressRow,choice); return; }
        var id=choice.Id;
        if (!CommitGroupName()) { RefreshSheet(); return; }
        var group=SheetGroup;
        if ((group?.Get(slot) ?? "") == id) return;
        EditableGroup(group).Set(slot,id);
        RefreshSheet();
        DraftChanged?.Invoke();
    }
    private SlotRow EditableGroup(SlotRow? group)
    {
        var row = SheetRow;
        if (group == null || directions.Any(r => r != row && r.Value == group.Id)
            || buttons.Any(r => r != row && r.Value == "group:" + group.Id)
            || (!IsRightOnly && group.Id == rightOnlyGroupId()))
        {
            if (IsRightOnly)
            {
                group = createGroup!("右スティック単独入力", group);
                RightOnlyGroupAssigned?.Invoke(group.Id);
            }
            else group = AddGroup(row!, IsStick, group);
        }
        return group;
    }
    private void GroupName_Changed(object sender,TextChangedEventArgs e)
    {
        if (drawing || nameTarget==null) return;
        string value=GroupNameBox.Text.Trim();
        string error=GroupNameBox.Text==nameTarget.Name ? ""
            : value.Length==0 ? "グループ名を入力してください。"
            : groups.Any(g=>g!=nameTarget && g.Name==value) ? "このレイヤーには同じグループ名があります。" : "";
        NameError.Text=error;
        NameError.Visibility=Visible(error.Length>0);
        NameInputChanged?.Invoke();
    }
    internal bool CommitGroupName()
    {
        if (nameTarget==null || GroupNameBox.Text==nameTarget.Name) return true;
        if (NameError.Text.Length>0) { GroupNameBox.Focus(); return false; }
        string value=GroupNameBox.Text.Trim();
        if (value!=nameTarget.Name)
        {
            nameTarget=EditableGroup(nameTarget);
            nameTarget.Name=value;
            if (IsStick) DrawWheel(LeftWheel,false,null);
            DraftChanged?.Invoke();
        }
        GroupNameBox.Text=value;
        return true;
    }
    private void RefreshSheet()
    {
        drawing=true;
        try
        {
            Heading.Text=IsRightOnly ? "右スティック単独入力" : IsStick ? "スティックの割り当て" : SheetRow!.Label+" のグループを編集";
            LeftPane.Visibility=Visible(IsStick);
            LeftColumn.Width=IsStick ? new GridLength(1,GridUnitType.Star) : new GridLength(0);
            RightStickLabel.Margin=new Thickness(IsRightOnly ? 201 : 0,0,0,0);
            var group=SheetGroup;
            bool press=pressView==PressView.Assignment;
            var namedGroup=press ? null : group;
            NamePanel.Visibility=namedGroup==null ? Visibility.Hidden : Visibility.Visible;
            EditPressGroup.Visibility=Visible(press && BoundGroup(PressRow,false)!=null);
            if (!ReferenceEquals(nameTarget,namedGroup))
            {
                nameTarget=namedGroup;
                GroupNameBox.Text=namedGroup?.Name??"";
                NameError.Text="";
                NameError.Visibility=Visibility.Collapsed;
            }
            if (IsStick) DrawWheel(LeftWheel,false,null);
            DrawWheel(Wheel,true,group);
            var leftPrefix=IsStick ? "左"+Compass.First(c=>c.Direction==leftDirection).Arrow+" " : "";
            ActionCaption.Content=press ? PressRow.Name+"押し込み" : leftPrefix+"右"+Compass.First(c=>c.Direction==slot).Arrow;
            ActionCaption.Visibility=press ? Visibility.Visible : Visibility.Hidden;
            AutomationProperties.SetName(ActionPicker, $"{ActionCaption.Content}の割当て");
            ActionPicker.Tag=press ? GroupCaption(BoundGroup(PressRow,false)) : null;
            ActionPicker.ItemsSource=press ? AssignmentPicker.ItemsSource : actions;
            if (press) ActionPicker.SelectedItem=ButtonChoice(PressRow);
            else ActionPicker.SelectedValue=group?.Get(slot)??"";
        }
        finally { drawing=false; }
    }
    private void DrawWheel(Canvas canvas,bool right,SlotRow? group)
    {
        canvas.Children.Clear();
        void Circle(int diameter,Brush border,Brush fill)
        {
            Place(canvas,new Ellipse { Width=diameter,Height=diameter,Stroke=border,Fill=fill },(244-diameter)/2.0,(244-diameter)/2.0);
        }
        Circle(244,Ring,Brush("#202D27"));Circle(91,Ring,Brushes.Transparent);
        foreach (var (_,_,_,x,y) in Compass)
            canvas.Children.Add(new Line { X1=122,Y1=122,X2=x,Y2=y,Stroke=Ring,StrokeThickness=1 });
        foreach (var (dir,_,label,x,y) in Compass)
        {
            bool stickPress = dir==Direction.Center && (!right || IsRightOnly);
            string value;
            if (stickPress)
            {
                var row=PressRow;
                value=BoundGroup(row,false)?.Name ?? ButtonChoice(row)?.Label ?? row.Value;
            }
            else if (right)
            {
                var id=group?.Get(dir);
                value=string.IsNullOrEmpty(id) ? "" : actions.FirstOrDefault(a=>a.Id==id)?.Label??id;
            }
            else value=BoundGroup(LeftRow(dir),true)?.Name ?? "";
            var active=pressView==PressView.Assignment ? stickPress : right ? slot==dir : leftDirection==dir;
            var filled=active && (right || stickPress);
            var b=new Button { Width=60,Height=60,Tag=dir,Style=(Style)FindResource("DiagramButton"),
                BorderBrush=active ? Accent : Ring,BorderThickness=new Thickness(active?2:1),
                Background=filled ? Accent : Cell, Foreground=filled ? Ink : Brushes.White,
                Content=new TextBlock { Text=value,MaxWidth=51,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=value.Length>3?12:16 } };
            var title=stickPress ? PressRow.Label : (right?"右 ":"左 ")+label;
            if (value.Length>0) title+="　"+value;
            AutomationProperties.SetName(b,title);b.ToolTip=title;
            AutomationProperties.SetItemStatus(b,active ? "選択中" : "");
            b.Click+=(_,_)=>{
                if (!CommitGroupName()) return;
                if (stickPress)
                {
                    pressView=PressView.Assignment;
                    RefreshSheet();
                    ActionPicker.Focus();
                    return;
                }
                if (pressView==PressView.Assignment) pressView=PressView.None;
                if (right) slot=dir;else lastDirections[layer]=dir;
                RefreshSheet();
                if (right) ActionPicker.Focus();else FocusDirection(LeftWheel,dir);
            };
            Place(canvas,b,x-30,y-30);
        }
    }
    private static void FocusDirection(Canvas wheel,Direction direction) =>
        wheel.Children.OfType<Button>().FirstOrDefault(b=>Equals(b.Tag,direction))?.Focus();
    private static void MarkLayer(Button b,bool active)
    {
        if (active) { b.Background=Accent;b.Foreground=Ink; }
        else { b.ClearValue(BackgroundProperty);b.ClearValue(ForegroundProperty); }
    }
    private static SolidColorBrush Brush(string color)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;
    }
    private static void Place(Canvas c,UIElement element,double x,double y)
    { Canvas.SetLeft(element,x);Canvas.SetTop(element,y);c.Children.Add(element); }
    private static Visibility Visible(bool on)=>on?Visibility.Visible:Visibility.Collapsed;
}
