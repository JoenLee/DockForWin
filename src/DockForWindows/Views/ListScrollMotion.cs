using System;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;

namespace DockForWindows.Views;

internal sealed class ListScrollMotion
{
    private readonly ScrollViewer _viewer;
    private readonly TranslateTransform _overscroll;
    private double _velocity, _offset;
    private long _tick;
    private bool _moving;
    internal bool Horizontal {get;set;}

    internal ListScrollMotion(ScrollViewer viewer, TranslateTransform overscroll)
    {
        _viewer = viewer;
        _overscroll = overscroll;
    }

    internal void Scroll(int delta)
    {
        _velocity = Math.Clamp(_velocity - delta * 4, -1800, 1800);
        if (_moving) return;
        _moving = true; _tick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _tick) / (double)Stopwatch.Frequency, 0, .05); _tick = now;
        Step(dt);
    }

    internal void Step(double dt)
    {
        if (!_moving) return;
        double max = Horizontal?_viewer.ScrollableWidth:Math.Max(0, _viewer.ExtentHeight - _viewer.ViewportHeight);
        double wanted = (Horizontal?_viewer.HorizontalOffset:_viewer.VerticalOffset) + _velocity * dt;
        double bounded = Math.Clamp(wanted, 0, max);
        if(Horizontal)_viewer.ScrollToHorizontalOffset(bounded);else _viewer.ScrollToVerticalOffset(bounded);
        if (wanted != bounded)
        {
            _offset = Math.Clamp(_offset + (bounded - wanted) * .35, -26, 26);
            _velocity *= -.12;
        }
        _velocity *= Math.Exp(-3.5 * dt);
        _offset *= Math.Exp(-13 * dt);
        double offset=Math.Abs(_offset)<.1?0:_offset;
        if(Horizontal)_overscroll.X=offset;else _overscroll.Y=offset;
        if (Math.Abs(_velocity) < 5 && offset == 0) Stop();
    }

    internal void Stop()
    {
        CompositionTarget.Rendering -= OnRendering;
        _moving = false; _velocity = _offset = _overscroll.Y = _overscroll.X = 0;
    }
}
