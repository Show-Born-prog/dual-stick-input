using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DualStick.Core;

namespace DualStick.Windows;

internal sealed class OrbitDial : Canvas
{
    private const double Diameter = 172, Center = Diameter / 2, CellSize = 42;
    internal static readonly Brush Signal = Frozen("#C4FA78");
    private static readonly Brush Face = Frozen("#22312F"), Ink = Frozen("#F0F7F2");
    private static readonly Brush CenterFace = Frozen("#304C40"), CenterRim = Frozen("#ACD694");
    private static readonly Pen Ring = new(Frozen("#536360"), 1), Rim = new(Frozen("#74827E"), 1);
    private static readonly Pen FocusRim = new(Frozen("#ADCD9B"),1.5);
    private static readonly RadialGradientBrush RevealFace = CreateRevealFace();
    internal static readonly DependencyProperty ExpansionProperty = DependencyProperty.Register(nameof(Expansion),typeof(double),typeof(OrbitDial),
        new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsRender,(dial,_)=>((OrbitDial)dial).PositionCandidates()));
    internal double Expansion => (double)GetValue(ExpansionProperty);
    private Geometry? outsideBackDial;
    internal Vector? RevealOffset { get; private set; }
    private readonly Dictionary<Direction,Border> cells = [];
    internal Direction? ActiveDirection { get; private set; }
    public bool EmphasizeCenter { get; init; }

    public OrbitDial()
    {
        Width = Height = Diameter;
        foreach (var direction in Enum.GetValues<Direction>())
        {
            var point = new Point(Center,Center) + SlotOffset(direction);
            var text = new TextBlock { Foreground=Ink, FontSize=16, FontWeight=FontWeights.SemiBold,
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                MaxWidth=CellSize-4, TextTrimming=TextTrimming.CharacterEllipsis };
            var cell = new Border { Width=CellSize, Height=CellSize, CornerRadius=new(CellSize/2), Child=text };
            if (direction==Direction.Center) SetZIndex(cell,1);
            SetLeft(cell, point.X-CellSize/2); SetTop(cell, point.Y-CellSize/2);
            cells.Add(direction,cell); Children.Add(cell);
        }
    }

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush CreateRevealFace()
    {
        var tint=((SolidColorBrush)Face).Color;
        var translucent=Color.FromArgb(158,tint.R,tint.G,tint.B);
        var brush=new RadialGradientBrush {GradientStops=new()
        {
            new GradientStop(translucent,0),new GradientStop(translucent,.42),
            new GradientStop(tint,.78),new GradientStop(tint,1)
        }};
        brush.Freeze();
        return brush;
    }

    internal void SetRevealOrigin(Vector? offset)
    {
        if (RevealOffset==offset) return;
        RevealOffset=offset;
        outsideBackDial=null;
        if (offset is {} displacement)
        {
            var back=new EllipseGeometry(new Point(Center,Center)-displacement,Center-1,Center-1);
            outsideBackDial=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,Diameter,Diameter)),back);
            outsideBackDial.Freeze();
        }
        InvalidateVisual();
    }

    private static double EaseOut(double p)=>1-Math.Pow(1-Math.Clamp(p,0,1),3);

    private void PositionCandidates()
    {
        double growth=EaseOut(Expansion);
        double opacity=EaseOut((Expansion-.22)/.62);
        foreach (var (direction,cell) in cells)
        {
            if (direction==Direction.Center) continue;
            var offset=SlotOffset(direction);
            SetLeft(cell,Center+offset.X*growth-CellSize/2);
            SetTop(cell,Center+offset.Y*growth-CellSize/2);
            cell.Opacity=opacity;
        }
    }

    private static Point Position(Direction direction, double radius)
    {
        if (direction==Direction.Center) return new(Center, Center);
        double angle = (int)direction * Math.PI / 4;
        return new(Center + radius * Math.Cos(angle), Center + radius * Math.Sin(angle));
    }

    internal static Vector SlotOffset(Direction direction) => Position(direction, Diameter * .37) - new Point(Center,Center);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var origin = new Point(Center,Center);
        double radius=(Center-1)*(.2+.8*EaseOut(Expansion));
        dc.DrawEllipse(outsideBackDial==null ? Face : RevealFace,null,origin,radius,radius);
        if (outsideBackDial!=null)
        {
            dc.PushClip(outsideBackDial);
            dc.DrawEllipse(Face,null,origin,radius,radius);
            dc.Pop();
        }
        dc.DrawEllipse(null,EmphasizeCenter ? FocusRim : Rim,origin,radius,radius);
        dc.DrawEllipse(null,Ring,origin,radius*.43,radius*.43);
        dc.DrawEllipse(null,Ring,origin,radius*.76,radius*.76);
        foreach (var direction in cells.Keys)
            if (direction!=Direction.Center) dc.DrawLine(Ring,origin,Position(direction,radius));
    }

    internal void Update(Func<Direction,string> label, Direction? active, bool abbreviateKanaRows=false,bool hideSelected=false)
    {
        foreach (var (direction,cell) in cells)
        {
            var text=(TextBlock)cell.Child;
            string value=label(direction);
            if (!Equals(cell.ToolTip,value.Length==0 ? null : value))
            {
                bool shortName=abbreviateKanaRows && value.Length==2 && value[1]=='行' && value[0] is >= 'ぁ' and <= 'ゖ';
                text.Text=abbreviateKanaRows ? (shortName ? value[..1] : value) : HudLabels.Short(value);
                text.FontSize=text.Text.Length>3 || (!abbreviateKanaRows && text.Text.Length==3 && text.Text.Any(c=>c>127)) ? 12 : 16;
                cell.ToolTip=value.Length==0 ? null : value;
                AutomationProperties.SetName(cell,value);
            }
            bool selected=direction==active;
            if (abbreviateKanaRows) cell.Visibility=hideSelected && selected ? Visibility.Hidden : Visibility.Visible;
            if (EmphasizeCenter && direction==Direction.Center)
            {
                bool assigned=value.Length!=0;
                cell.Background=assigned ? (selected ? Signal : CenterFace) : null;
                cell.BorderThickness=new Thickness(1);
                cell.BorderBrush=assigned ? CenterRim : null;
                text.Foreground=selected ? Face : Ink;
                continue;
            }
            cell.Background=selected ? Signal : value.Length!=0 ? Face : null;
            text.Foreground=selected ? Face : Ink;
        }
        ActiveDirection=active;
    }
}
