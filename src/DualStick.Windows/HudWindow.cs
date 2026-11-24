using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed class DirectionGrid : Grid
{
    private readonly Dictionary<Direction,Border> cells=[];
    public DirectionGrid()
    {
        for(int i=0;i<3;i++) { RowDefinitions.Add(new()); ColumnDefinitions.Add(new()); }
        Direction[,] positions = {{Direction.NorthWest,Direction.North,Direction.NorthEast},{Direction.West,Direction.Center,Direction.East},{Direction.SouthWest,Direction.South,Direction.SouthEast}};
        for(int r=0;r<3;r++) for(int c=0;c<3;c++)
        {
            var border=new Border { Margin=new Thickness(2),CornerRadius=new CornerRadius(7),Background=Brushes.WhiteSmoke,
                Child=new TextBlock { Text="—",TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,FontSize=15 } };
            cells[positions[r,c]]=border; SetRow(border,r); SetColumn(border,c); Children.Add(border);
        }
    }
    public void Update(Func<Direction,string> label,Direction? active)
    {
        foreach(var (direction,border) in cells)
        {
            ((TextBlock)border.Child).Text=label(direction);
            border.Background=active is { } selected && direction==selected ? new SolidColorBrush(Color.FromRgb(179,235,220)) : Brushes.WhiteSmoke;
        }
    }
}

internal sealed class HudWindow : Window
{
    private readonly TextBlock state=new() { FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap };
    private readonly TextBlock candidate=new() { FontSize=19,FontWeight=FontWeights.Bold,Margin=new Thickness(0,6,0,6) };
    private readonly TextBlock output=new() { FontSize=11,TextWrapping=TextWrapping.Wrap };
    private readonly DirectionGrid left=new(),right=new();
    private readonly Dictionary<string,Border> buttonCells=[];
    public event Action<double,double>? PositionCommitted;

    public HudWindow()
    {
        Title="DualStick HUD"; Width=500; Height=420; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true; Background=Brushes.Transparent; ShowInTaskbar=false; ShowActivated=false; Topmost=true;
        Left=Math.Max(0,SystemParameters.WorkArea.Right-Width-16); Top=Math.Max(0,SystemParameters.WorkArea.Bottom-Height-16);
        var stack=new StackPanel();
        var grip=new Border { Background=new SolidColorBrush(Color.FromRgb(221,235,229)),CornerRadius=new CornerRadius(8),Padding=new Thickness(8,4,8,4),
            Cursor=Cursors.SizeAll,Child=new TextBlock { Text="DualStick HUD　ドラッグで移動",FontSize=11,Foreground=new SolidColorBrush(Color.FromRgb(53,91,80)) } };
        grip.MouseLeftButtonDown+=(_,e)=>
        {
            if(e.ButtonState!=MouseButtonState.Pressed) return;
            try { DragMove(); PositionCommitted?.Invoke(Left,Top); } catch(InvalidOperationException) { }
        };
        stack.Children.Add(grip);stack.Children.Add(state);stack.Children.Add(candidate);
        var grids=new Grid { Height=172,Margin=new Thickness(0,3,0,7) };
        grids.ColumnDefinitions.Add(new());grids.ColumnDefinitions.Add(new(){Width=new GridLength(14)});grids.ColumnDefinitions.Add(new());
        grids.Children.Add(left);Grid.SetColumn(right,2);grids.Children.Add(right);stack.Children.Add(grids);
        stack.Children.Add(new TextBlock { Text="ボタン入力",FontSize=11,Foreground=new SolidColorBrush(Color.FromRgb(75,94,87)),Margin=new Thickness(0,1,0,3) });
        var buttons=new WrapPanel { Margin=new Thickness(0,0,0,5) };
        foreach(var name in Profile.PhysicalButtons)
        {
            var cell=new Border { CornerRadius=new CornerRadius(5),Margin=new Thickness(0,0,4,4),Padding=new Thickness(6,2,6,2),Background=Brushes.WhiteSmoke,
                Child=new TextBlock { Text=name,FontSize=10 } };
            buttonCells[name]=cell;buttons.Children.Add(cell);
        }
        stack.Children.Add(buttons);stack.Children.Add(output);
        Content=new Border { Background=new SolidColorBrush(Color.FromArgb(245,249,252,250)),BorderBrush=new SolidColorBrush(Color.FromRgb(117,161,148)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(14),Child=stack };
        SourceInitialized+=(_,_)=>
        {
            var hwnd=new WindowInteropHelper(this).Handle;
            var style=Native.GetWindowLongPtr(hwnd,-20).ToInt64();
            Native.SetWindowLongPtr(hwnd,-20,(nint)(style | 0x08000000L | 0x80L));
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
        };
    }
    private static nint Hook(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled)
    {
        if(msg==0x21) { handled=true; return 3; }
        return 0;
    }
    public void ApplySettings(HudSettings settings)
    {
        Opacity=settings.Opacity;
        if(settings.Left is { } x) Left=Clamp(x,SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-Width);
        if(settings.Top is { } y) Top=Clamp(y,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-Height);
    }
    public void MoveTo(double x,double y)
    {
        Left=Clamp(x,SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-Width);
        Top=Clamp(y,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-Height);
        PositionCommitted?.Invoke(Left,Top);
    }
    private static double Clamp(double value,double min,double max)=>Math.Max(min,Math.Min(value,Math.Max(min,max)));

    public void Update(HostSnapshot snapshot,Profile profile)
    {
        state.Text=snapshot.State;
        var result=snapshot.Result?.Engine;
        var inputLayer=snapshot.Result?.InputLayer??InputLayer.Kana;
        var controls=profile.ControlsFor(inputLayer);
        var recent=SdlInput.Now-snapshot.RecentActionAtMs<=650;
        var shownGroup=result?.GroupId;
        candidate.Text=recent && snapshot.RecentActionLabel is { } action
            ? $"[{InputSession.LayerLabel(inputLayer)}] 入力：{action}" : $"[{InputSession.LayerLabel(inputLayer)}] {(shownGroup is null ? "グループ未選択" : profile.GroupLabel(shownGroup,inputLayer))}  →  {(result?.Candidate is null ? "候補未選択" : profile.Label(result.Candidate))}";
        var group=profile.GroupsFor(inputLayer).FirstOrDefault(g=>g.Id==shownGroup);
        var layerLeft=profile.LeftFor(inputLayer);
        var match=layerLeft.Where(p=>p.Value==shownGroup).Select(p=>p.Key).ToArray();
        var leftDirection=match.Length==0 ? Direction.Center : match[0];
        Direction? leftActive=shownGroup is null || match.Length==0 ? null : leftDirection;
        Direction? rightActive=recent && snapshot.RecentActionCause is "center-button" or "left-return" or "group-button-return" ? Direction.Center
            : result?.RightDirection is { } current && current!=Direction.Center ? current : null;
        left.Update(d=>d==Direction.Center ? "" : layerLeft.TryGetValue(d,out var id) ? profile.GroupLabel(id,inputLayer) : "",leftActive);
        right.Update(d=>d==Direction.Center ? group?.CenterAction is { } center ? profile.Label(center) : ""
            : group?.Slots.GetValueOrDefault(d) is { } slot ? profile.Label(slot) : "",rightActive);
        var visible=snapshot.VisibleButtons ?? new HashSet<string>();
        foreach(var (name,cell) in buttonCells)
            cell.Background=visible.Contains(name) ? new SolidColorBrush(Color.FromRgb(255,220,145)) : Brushes.WhiteSmoke;
        var mode=profile.Options.CommitMode switch { CommitMode.OnDeflect=>"A：倒して確定",CommitMode.OnReturn=>"B：戻して確定",_=>"C：ボタンで確定" };
        var hold=profile.Options.GroupMode==GroupMode.WhileHeld?"行：操作中のみ":"行：保持";
        var groupCenter=controls.OnReturnGroupButtonCenter?"ON":"OFF";
        output.Text=$"入力：{InputSession.LayerLabel(inputLayer)} / {mode} / {hold} / グループボタン中央：{groupCenter}\n{snapshot.LastOutput}\n{profile.PauseButton}：停止/再開 ・ {controls.CenterButton}：中央";
    }
}
