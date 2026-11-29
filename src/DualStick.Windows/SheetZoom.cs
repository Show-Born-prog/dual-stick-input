using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DualStick.Windows;

internal static class SheetZoom
{
    private const double SmallScale = .15;
    private const int DurationMilliseconds = 245;

    internal static bool IsEnabled(FrameworkElement sheet) =>
        SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
        sheet.IsVisible && sheet.ActualWidth > 0 && sheet.ActualHeight > 0;

    internal static Point CenterOf(FrameworkElement opener, FrameworkElement sheet) =>
        opener.TranslatePoint(new Point(opener.ActualWidth / 2, opener.ActualHeight / 2), sheet);

    internal static void Play(FrameworkElement sheet, Point origin, bool opening, Action? completed = null)
    {
        double from = opening ? SmallScale : (sheet.RenderTransform as ScaleTransform)?.ScaleX ?? 1;
        double to = opening ? 1 : SmallScale;
        if (!IsEnabled(sheet) || Math.Abs(to - from) < .001)
        {
            completed?.Invoke();
            return;
        }

        var zoom = new ScaleTransform(to, to, origin.X, origin.Y);
        sheet.RenderTransform = zoom;
        var duration = TimeSpan.FromMilliseconds(DurationMilliseconds * Math.Abs(to - from) / (1 - SmallScale));
        var animation = new DoubleAnimation(from, to, duration) {
            EasingFunction = new CubicEase { EasingMode = opening ? EasingMode.EaseOut : EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        var clock = animation.CreateClock();
        if (completed != null) clock.Completed += (_, _) => {
            if (ReferenceEquals(sheet.RenderTransform, zoom)) completed();
        };
        zoom.ApplyAnimationClock(ScaleTransform.ScaleXProperty, clock);
        zoom.ApplyAnimationClock(ScaleTransform.ScaleYProperty, clock);
    }
}
