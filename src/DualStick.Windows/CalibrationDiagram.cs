using System.Windows;
using System.Windows.Media;

namespace DualStick.Windows;

public sealed class CalibrationDiagram : FrameworkElement
{
    private static readonly Pen Rim = new(Brushes.SlateGray, 1);
    private static readonly Pen Guide = new(new SolidColorBrush(Color.FromRgb(82, 94, 91)), 1);
    private static readonly Pen Engage = new(new SolidColorBrush(Color.FromRgb(169, 198, 255)), 2);
    private static readonly Pen Release = new(new SolidColorBrush(Color.FromRgb(128, 225, 202)), 2) { DashStyle = DashStyles.Dash };
    private static readonly Brush MarginFill = new SolidColorBrush(Color.FromArgb(92, 255, 202, 134));
    private static readonly Pen MarginEdge = new(new SolidColorBrush(Color.FromRgb(255, 202, 134)), 1);
    private double engage, release, margin;

    public void SetValues(double engageRadius, double releaseRadius, double degrees)
    {
        (engage, release, margin) = (engageRadius, releaseRadius, degrees);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var radius = Math.Max(0, Math.Min(ActualWidth, ActualHeight) / 2 - 3);
        if (radius == 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        Point At(double degrees, double scale = 1)
        {
            var radians = degrees * Math.PI / 180;
            return new(center.X + radius * scale * Math.Cos(radians), center.Y + radius * scale * Math.Sin(radians));
        }
        dc.DrawEllipse(null, Rim, center, radius, radius);
        for (int i = 0; i < 8; i++) dc.DrawLine(Guide, center, At(22.5 + 45 * i));
        foreach (int side in new[] { -1, 1 })
        {
            if (margin <= 0) break;
            var start = side * 22.5;
            var end = side * (22.5 + margin);
            var sweep = side > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
            var sector = new StreamGeometry();
            using (var g = sector.Open())
            {
                g.BeginFigure(At(start), true, true);
                g.ArcTo(At(end), new Size(radius, radius), 0, false, sweep, false, false);
                g.LineTo(At(end, release), false, false);
                if (release > 0)
                    g.ArcTo(At(start, release), new Size(radius * release, radius * release), 0, false,
                        side > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, false, false);
            }
            dc.DrawGeometry(MarginFill, null, sector);
            dc.DrawLine(MarginEdge, At(end, release), At(end));
        }
        dc.DrawEllipse(null, Engage, center, radius * engage, radius * engage);
        dc.DrawEllipse(null, Release, center, radius * release, radius * release);
        var tip = At(0, .8);
        var arrow = new Pen(Brushes.WhiteSmoke, 1.5);
        dc.DrawLine(arrow, center, tip);
        dc.DrawLine(arrow, tip, new Point(tip.X - 5, tip.Y - 3));
        dc.DrawLine(arrow, tip, new Point(tip.X - 5, tip.Y + 3));
        dc.DrawEllipse(Brushes.WhiteSmoke, null, center, 2, 2);
    }
}
