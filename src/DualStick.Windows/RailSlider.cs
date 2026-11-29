using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DualStick.Windows;

// The settings sliders have uniform ticks. Let the native thumb keep its grab offset;
// a press elsewhere on the rail follows the absolute pointer position until release.
public sealed class RailSlider : Slider
{
    private Track? track;
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        track = GetTemplateChild("PART_Track") as Track;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (IsMoveToPointEnabled && track?.Thumb is { IsMouseOver: false } && CaptureMouse())
        {
            Focus();
            FollowPointer(e);
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) FollowPointer(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured)
        {
            FollowPointer(e);
            ReleaseMouseCapture();
            e.Handled = true;
        }
        base.OnMouseLeftButtonUp(e);
    }

    private void FollowPointer(MouseEventArgs e)
    {
        if (track?.Thumb is not { } thumb) return;
        // ValueFromPoint combines the current Value with the last arranged thumb position.
        // Between layout passes those can describe different frames. Use the rail alone.
        var point = e.GetPosition(track);
        bool horizontal = track.Orientation == Orientation.Horizontal;
        double thumbSize = horizontal ? thumb.ActualWidth : thumb.ActualHeight;
        double travel = (horizontal ? track.ActualWidth : track.ActualHeight) - thumbSize;
        if (travel <= 0) return;
        double fraction = Math.Clamp(((horizontal ? point.X : point.Y) - thumbSize / 2) / travel, 0, 1);
        bool startsAtMaximum = horizontal ? track.IsDirectionReversed : !track.IsDirectionReversed;
        if (startsAtMaximum) fraction = 1 - fraction;
        var value = Minimum + fraction * (Maximum - Minimum);
        if (IsSnapToTickEnabled && TickFrequency > 0 && value > Minimum && value < Maximum)
            value = Minimum + Math.Round((value - Minimum) / TickFrequency, MidpointRounding.AwayFromZero) * TickFrequency;
        SetCurrentValue(ValueProperty, Math.Clamp(value, Minimum, Maximum));
    }
}
