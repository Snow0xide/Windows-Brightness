using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WBrightness;

/// <summary>
/// Slider that can be grabbed anywhere on the track: the thumb jumps to the pointer and follows it.
/// The stock one needs the thumb itself to be grabbed.
/// </summary>
internal sealed class DragSlider : Slider
{
    private Track? _track;
    private double _grabOffset;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _track = GetTemplateChild("PART_Track") as Track;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_track?.Thumb is not { } thumb || !CaptureMouse()) return;
        Focus();
        double x = e.GetPosition(_track).X;
        double travel = _track.ActualWidth - thumb.ActualWidth;
        double center = thumb.ActualWidth / 2 + travel * (Value - Minimum) / (Maximum - Minimum);
        bool onThumb = Math.Abs(x - center) <= thumb.ActualWidth / 2;
        _grabOffset = onThumb ? x - center : 0;
        if (!onThumb) MoveTo(x);
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        MoveTo(e.GetPosition(_track).X - _grabOffset);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    private void MoveTo(double x)
    {
        if (_track?.Thumb is not { } thumb) return;
        double travel = _track.ActualWidth - thumb.ActualWidth;
        if (travel <= 0) return;
        double ratio = Math.Max(0, Math.Min(1, (x - thumb.ActualWidth / 2) / travel));
        SetCurrentValue(ValueProperty, Math.Round(Minimum + ratio * (Maximum - Minimum)));
    }
}
