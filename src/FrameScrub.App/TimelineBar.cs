// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace FrameScrub.App;

/// <summary>
/// Compact custom scrub bar displaying the In/Out range band and playhead marker.
/// Raises <see cref="SeekRequested"/> on a press and on every new target of a drag, and
/// <see cref="ScrubEnded"/> when a drag is let go.
/// </summary>
public sealed class TimelineBar : global::Avalonia.Controls.Control
{
    private TimeSpan _duration;
    private TimeSpan _position;
    private TimeSpan? _rangeIn;
    private TimeSpan? _rangeOut;
    private bool _dragging;
    private bool _moved;
    private TimeSpan _target;

    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler<TimeSpan>? ScrubEnded;

    public TimelineBar()
    {
        Height = 24;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public void Update(TimeSpan duration, TimeSpan position, TimeSpan? rangeIn, TimeSpan? rangeOut)
    {
        _duration = duration;
        _position = position;
        _rangeIn = rangeIn;
        _rangeOut = rangeOut;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 8 || h <= 4)
            return;

        double padX = 6;
        double trackW = w - padX * 2;
        double trackH = 6;
        double trackY = (h - trackH) / 2.0;

        var trackBg = ResolveBrush("SurfaceField", Brushes.Black);
        var edge = ResolveBrush("LineEdge", Brushes.Gray);
        var accent = ResolveBrush("AccentDefault", Brushes.DeepSkyBlue);
        var rangeFill = ResolveBrush("RangeFill", Brushes.SteelBlue);
        var rangeMarker = ResolveBrush("RangeMarker", Brushes.LimeGreen);

        var trackRect = new Rect(padX, trackY, trackW, trackH);
        context.DrawRectangle(trackBg, new Pen(edge, 1), trackRect, 3, 3);

        if (_duration > TimeSpan.Zero)
        {
            double inFrac = _rangeIn is { } ri ? Math.Clamp(ri.TotalSeconds / _duration.TotalSeconds, 0, 1) : 0;
            double outFrac = _rangeOut is { } ro ? Math.Clamp(ro.TotalSeconds / _duration.TotalSeconds, 0, 1) : 1;
            if (_rangeIn is not null || _rangeOut is not null)
            {
                double rx = padX + inFrac * trackW;
                double rw = Math.Max(2, (outFrac - inFrac) * trackW);
                context.FillRectangle(rangeFill, new Rect(rx, trackY - 2, rw, trackH + 4));
                if (_rangeIn is not null)
                    context.FillRectangle(rangeMarker, new Rect(rx - 1, trackY - 5, 2, trackH + 10));
                if (_rangeOut is not null)
                    context.FillRectangle(rangeMarker, new Rect(rx + rw - 1, trackY - 5, 2, trackH + 10));
            }

            double posFrac = Math.Clamp(_position.TotalSeconds / _duration.TotalSeconds, 0, 1);
            double px = padX + posFrac * trackW;

            // Filled progress up to playhead.
            context.FillRectangle(accent, new Rect(padX, trackY, Math.Max(0, px - padX), trackH));

            // Playhead thumb.
            context.FillRectangle(accent, new Rect(px - 2, trackY - 5, 4, trackH + 10), 2);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_duration <= TimeSpan.Zero)
            return;
        _dragging = true;
        _moved = false;
        e.Pointer.Capture(this);
        _target = TargetAt(e.GetPosition(this).X);
        SeekRequested?.Invoke(this, _target);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging || _duration <= TimeSpan.Zero)
            return;
        var target = TargetAt(e.GetPosition(this).X);
        if (target != _target)
        {
            _target = target;
            _moved = true;
            SeekRequested?.Invoke(this, target);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging)
        {
            EndDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        if (!_dragging)
            return;
        _dragging = false;
        if (_moved)
            ScrubEnded?.Invoke(this, _target);
    }

    private TimeSpan TargetAt(double x)
    {
        double padX = 6;
        double trackW = Math.Max(1, Bounds.Width - padX * 2);
        double frac = Math.Clamp((x - padX) / trackW, 0, 1);
        return TimeSpan.FromSeconds(_duration.TotalSeconds * frac);
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var val) && val is IBrush brush)
            return brush;
        return fallback;
    }
}
