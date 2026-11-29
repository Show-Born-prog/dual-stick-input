using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed partial class HudWindow : Window
{
    private double preferredTop;
    public event Action<double,double>? PositionCommitted;

    public HudWindow()
    {
        InitializeComponent();
        IsVisibleChanged+=(_,_)=> { if (!IsVisible && ContextMenu.IsOpen) ContextMenu.IsOpen=false; };
        ButtonDiagram.BuildButtonDiagram();
        var surface=(FrameworkElement)Content;
        surface.Measure(new Size(Width,double.PositiveInfinity));
        var area=SystemParameters.WorkArea;
        Left=Math.Max(area.Left,area.Right-Width-16);
        Top=preferredTop=Math.Max(area.Top,area.Bottom-surface.DesiredSize.Height-16);
        SizeChanged+=(_,e)=>Top=Clamp(preferredTop,SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-e.NewSize.Height);
        SourceInitialized+=(_,_)=>
        {
            var hwnd=new WindowInteropHelper(this).Handle;
            var style=Native.GetWindowLongPtr(hwnd,-20).ToInt64();
            Native.SetWindowLongPtr(hwnd,-20,(nint)(style | 0x08000000L | 0x80L));
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
        };
    }
    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState!=MouseButtonState.Pressed) return;
        try { DragMove(); preferredTop=Top; PositionCommitted?.Invoke(Left,Top); }
        catch (InvalidOperationException) { }
    }

    private static nint Hook(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled)
    {
        if(msg==0x21) { handled=true; return 3; }
        return 0;
    }
    public void ApplySettings(HudSettings settings)
    {
        Opacity=settings.Opacity;
        FloatingDials.Visibility=settings.DialsOnly ? Visibility.Visible : Visibility.Collapsed;
        OrbitPanel.Visibility=settings.DialsOnly ? Visibility.Collapsed : Visibility.Visible;
        Width=settings.DialsOnly ? FloatingDials.Width : 500;
        ((FrameworkElement)Content).Measure(new Size(Width,double.PositiveInfinity));
        if(settings.Left is { } x) Left=Clamp(x,SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-Width);
        if(settings.Top is { } y) SetTop(y);
    }
    internal double DisplayHeight=>((FrameworkElement)Content).DesiredSize.Height;
    public void MoveTo(double x,double y)
    {
        Left=Clamp(x,SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-Width);
        SetTop(y);
        preferredTop=Top;
        PositionCommitted?.Invoke(Left,Top);
    }
    private void SetTop(double y)
    {
        preferredTop=y;
        Top=Clamp(y,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-DisplayHeight);
    }
    private static double Clamp(double value,double min,double max)=>Math.Max(min,Math.Min(value,Math.Max(min,max)));

    public void Update(HostSnapshot snapshot,Profile profile)
    {
        var result=snapshot.Result?.Engine;
        var layer=snapshot.Result?.InputLayer ?? InputLayer.Kana;
        var group=profile.GroupsFor(layer).FirstOrDefault(g=>g.Id==result?.GroupId);
        var left=profile.LeftFor(layer);
        bool recent=snapshot.Running && result?.Status==InputStatus.Ready && snapshot.RecentActionLabel!=null
            && SdlInput.Now-snapshot.RecentActionAtMs<=650;
        Direction? active=result?.RightDirection is {} direction && direction!=Direction.Center ? direction
            : recent && snapshot.RecentActionCause is EmissionCause.CenterButton or EmissionCause.LeftReturn or EmissionCause.GroupButtonReturn ? Direction.Center : null;

        string GroupLabel(Direction d)=>left.TryGetValue(d,out var id) ? profile.GroupLabel(id,layer) : "";
        string SlotLabel(Direction d)=>(d==Direction.Center ? group?.CenterAction : group?.Slots.GetValueOrDefault(d)) is {} id
            ? HudLabels.Full(profile.Label(id)) : "";
        bool connected=snapshot.Sample?.Frame.Connected==true;
        if (FloatingDials.Visibility==Visibility.Visible)
        {
            if (!IsVisible) return;
            bool ready=connected && snapshot.Running && result?.Status==InputStatus.Ready;
            bool engaged=ready && result is {GroupId:not null} && (result.LeftDirection!=Direction.Center
                || result.RightDirection!=Direction.Center || result.GroupButton is {} buttonId && snapshot.Sample!.Frame.Buttons.Contains(buttonId));
            string directAction=ready && recent && snapshot.RecentActionCause is EmissionCause.DirectButton or EmissionCause.HoldButton or EmissionCause.GroupButtonReturn
                ? snapshot.RecentActionLabel! : "";
            FloatingDials.Update(layer,result,engaged,ready,directAction,
                GroupLabel,SlotLabel,active);
            return;
        }
        GroupDial.Update(GroupLabel,result?.GroupDirection,abbreviateKanaRows:true);
        CandidateDial.Update(SlotLabel,active);
        ConnectionLabel.Text=connected ? "USB 接続中" : snapshot.Sample is null ? "USB 確認中" : "USB 未接続";
        ConnectionDot.Fill=connected ? OrbitDial.Signal : Brushes.Gray;
        LayerLabel.Text=InputSession.LayerLabel(layer);
        StateLabel.Text=snapshot.State;
        string source=group==null ? "" : profile.GroupLabel(group.Id,layer);
        if (result?.GroupButton is {} button) source=ButtonDiagram.Model.Label(button)+" · "+source;
        else if (group!=null && result?.GroupDirection==null) source="右単独 · "+source;
        Reading.Text=!connected || !snapshot.Running || result?.Status!=InputStatus.Ready ? ""
            : recent && (active==null || active==Direction.Center)
            ? "入力："+HudLabels.Short(snapshot.RecentActionLabel!)
            : result.Candidate is {} candidate ? source+"　"+DirectionMark(result.RightDirection)+"　"+HudLabels.Short(profile.Label(candidate))
            : source;
        Reading.Visibility=Reading.Text.Length==0 ? Visibility.Hidden : Visibility.Visible;

        var visible=connected ? snapshot.VisibleButtons : null;
        ButtonFeedback.Text=visible is { Count: >0 } ? string.Join(" · ", ButtonDiagram.Model.Buttons.Where(visible.Contains).Select(ButtonDiagram.Model.Label)) : "";
        ButtonFeedback.ToolTip=ButtonFeedback.Text;
        ButtonDiagram.ShowPressedButtons(connected ? snapshot.Sample!.Frame.Buttons : null);
    }

    private static string DirectionMark(Direction d)=>d switch
    {
        Direction.NorthWest=>"↖", Direction.North=>"↑", Direction.NorthEast=>"↗", Direction.East=>"→",
        Direction.SouthEast=>"↘", Direction.South=>"↓", Direction.SouthWest=>"↙", Direction.West=>"←", _=>"中央"
    };
}
