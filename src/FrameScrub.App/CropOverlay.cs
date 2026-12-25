// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using FrameScrub.Core;

namespace FrameScrub.App;

/// <summary>
/// Interactive crop-region overlay rendered over the video viewport with letterbox-aware
/// coordinate mapping, dimmed scrim, rule-of-thirds guides, and 8 resize handles.
/// </summary>
public sealed class CropOverlay : global::Avalonia.Controls.Control
{
    private const double HandleSize = 8;
    private const double HitRadius = 10;

    private enum DragMode { None, Move, N, S, E, W, Nw, Ne, Sw, Se, Create }

    private int _videoWidth;
    private int _videoHeight;
    private CropRect? _crop;
    private bool _cropMode;
    private DragMode _drag = DragMode.None;
    private Point _dragStartView;
    private CropRect _dragStartCrop;

    public event EventHandler<CropRect>? CropChanged;

    public CropOverlay()
    {
        IsHitTestVisible = false;
    }

    public void Update(int videoWidth, int videoHeight, CropRect? crop, bool cropMode)
    {
        _videoWidth = videoWidth;
        _videoHeight = videoHeight;
        _crop = crop;
        _cropMode = cropMode;
        IsHitTestVisible = cropMode && videoWidth > 0 && videoHeight > 0;
        Cursor = IsHitTestVisible ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_videoWidth <= 0 || _videoHeight <= 0)
            return;

        // Avalonia sends the pointer only to what is drawn, so the whole picture is drawn over, invisibly.
        if (_cropMode)
            context.FillRectangle(Brushes.Transparent, GetFitRect());

        if (_crop is not { } crop)
            return;

        if (!_cropMode)
        {
            // Quiet outline when crop is defined but not actively editing.
            var subtle = VideoToView(crop);
            var subtlePen = new Pen(ResolveBrush("AccentDefault", Brushes.DeepSkyBlue), 1.5, new DashStyle([4, 3], 0));
            context.DrawRectangle(null, subtlePen, subtle);
            return;
        }

        var fit = GetFitRect();
        var rect = VideoToView(crop);
        var scrim = ResolveBrush("OverlayScrim", Brushes.Black);

        // Dim exterior around the crop box inside the fitted video rect.
        context.FillRectangle(scrim, new Rect(fit.X, fit.Y, fit.Width, Math.Max(0, rect.Y - fit.Y)));
        context.FillRectangle(scrim, new Rect(fit.X, rect.Bottom, fit.Width, Math.Max(0, fit.Bottom - rect.Bottom)));
        context.FillRectangle(scrim, new Rect(fit.X, rect.Y, Math.Max(0, rect.X - fit.X), rect.Height));
        context.FillRectangle(scrim, new Rect(rect.Right, rect.Y, Math.Max(0, fit.Right - rect.Right), rect.Height));

        // Rule-of-thirds guides.
        var guidePen = new Pen(ResolveBrush("OverlayGuide", Brushes.White), 0.75);
        for (int i = 1; i <= 2; i++)
        {
            double gx = rect.X + (rect.Width * i / 3.0);
            double gy = rect.Y + (rect.Height * i / 3.0);
            context.DrawLine(guidePen, new Point(gx, rect.Y), new Point(gx, rect.Bottom));
            context.DrawLine(guidePen, new Point(rect.X, gy), new Point(rect.Right, gy));
        }

        var accent = ResolveBrush("AccentDefault", Brushes.DeepSkyBlue);
        var textOnAccent = ResolveBrush("TextOnAccent", Brushes.White);
        context.DrawRectangle(null, new Pen(accent, 2), rect);

        var handlePen = new Pen(accent, 1.5);
        foreach (var hp in GetHandlePoints(rect))
        {
            var hr = new Rect(hp.X - HandleSize / 2, hp.Y - HandleSize / 2, HandleSize, HandleSize);
            context.FillRectangle(textOnAccent, hr);
            context.DrawRectangle(null, handlePen, hr);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!_cropMode || _videoWidth <= 0 || _videoHeight <= 0)
            return;

        var pos = e.GetPosition(this);
        var fit = GetFitRect();
        if (!fit.Contains(pos))
            return;

        _dragStartView = pos;
        if (_crop is { } existing)
        {
            var r = VideoToView(existing);
            _drag = HitTest(pos, r);
            if (_drag != DragMode.None)
            {
                _dragStartCrop = existing;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        // Start a new crop rect at the click point.
        var vPt = ViewToVideo(pos);
        _dragStartCrop = new CropRect(vPt.X, vPt.Y, 2, 2);
        _drag = DragMode.Create;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_cropMode || _drag == DragMode.None)
            return;

        var pos = e.GetPosition(this);
        var fit = GetFitRect();
        if (fit.Width <= 0 || fit.Height <= 0)
            return;

        double dxVideo = (pos.X - _dragStartView.X) * (_videoWidth / fit.Width);
        double dyVideo = (pos.Y - _dragStartView.Y) * (_videoHeight / fit.Height);
        int dx = (int)Math.Round(dxVideo);
        int dy = (int)Math.Round(dyVideo);

        CropRect next = _drag switch
        {
            DragMode.Move => new CropRect(_dragStartCrop.X + dx, _dragStartCrop.Y + dy, _dragStartCrop.Width, _dragStartCrop.Height),
            DragMode.N => Resize(_dragStartCrop, 0, dy, 0, -dy),
            DragMode.S => Resize(_dragStartCrop, 0, 0, 0, dy),
            DragMode.E => Resize(_dragStartCrop, 0, 0, dx, 0),
            DragMode.W => Resize(_dragStartCrop, dx, 0, -dx, 0),
            DragMode.Nw => Resize(_dragStartCrop, dx, dy, -dx, -dy),
            DragMode.Ne => Resize(_dragStartCrop, 0, dy, dx, -dy),
            DragMode.Sw => Resize(_dragStartCrop, dx, 0, -dx, dy),
            DragMode.Se => Resize(_dragStartCrop, 0, 0, dx, dy),
            DragMode.Create => CreateFromDrag(_dragStartView, pos),
            _ => _dragStartCrop,
        };

        var clamped = next.ClampTo(_videoWidth, _videoHeight, forceEven: true);
        if (clamped is { } valid)
        {
            _crop = valid;
            InvalidateVisual();
            CropChanged?.Invoke(this, valid);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag != DragMode.None)
        {
            _drag = DragMode.None;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private CropRect CreateFromDrag(Point a, Point b)
    {
        var va = ViewToVideo(a);
        var vb = ViewToVideo(b);
        int x = Math.Min(va.X, vb.X);
        int y = Math.Min(va.Y, vb.Y);
        int w = Math.Max(2, Math.Abs(vb.X - va.X));
        int h = Math.Max(2, Math.Abs(vb.Y - va.Y));
        return new CropRect(x, y, w, h);
    }

    private static CropRect Resize(CropRect start, int dx, int dy, int dw, int dh)
    {
        int x = start.X + dx;
        int y = start.Y + dy;
        int w = start.Width + dw;
        int h = start.Height + dh;
        if (w < 8)
        {
            if (dx != 0) x = start.X + start.Width - 8;
            w = 8;
        }
        if (h < 8)
        {
            if (dy != 0) y = start.Y + start.Height - 8;
            h = 8;
        }
        return new CropRect(x, y, w, h);
    }

    private static DragMode HitTest(Point p, Rect r)
    {
        bool nearL = Math.Abs(p.X - r.Left) <= HitRadius;
        bool nearR = Math.Abs(p.X - r.Right) <= HitRadius;
        bool nearT = Math.Abs(p.Y - r.Top) <= HitRadius;
        bool nearB = Math.Abs(p.Y - r.Bottom) <= HitRadius;

        if (nearL && nearT) return DragMode.Nw;
        if (nearR && nearT) return DragMode.Ne;
        if (nearL && nearB) return DragMode.Sw;
        if (nearR && nearB) return DragMode.Se;
        if (nearT && p.X >= r.Left && p.X <= r.Right) return DragMode.N;
        if (nearB && p.X >= r.Left && p.X <= r.Right) return DragMode.S;
        if (nearL && p.Y >= r.Top && p.Y <= r.Bottom) return DragMode.W;
        if (nearR && p.Y >= r.Top && p.Y <= r.Bottom) return DragMode.E;
        if (r.Contains(p)) return DragMode.Move;
        return DragMode.None;
    }

    private static Point[] GetHandlePoints(Rect r) =>
    [
        new(r.Left, r.Top),
        new(r.Center.X, r.Top),
        new(r.Right, r.Top),
        new(r.Right, r.Center.Y),
        new(r.Right, r.Bottom),
        new(r.Center.X, r.Bottom),
        new(r.Left, r.Bottom),
        new(r.Left, r.Center.Y),
    ];

    private Rect GetFitRect()
    {
        var (x, y, w, h) = FrameGeometry.ComputeFitRect(Bounds.Width, Bounds.Height, _videoWidth, _videoHeight);
        return new Rect(x, y, w, h);
    }

    private Rect VideoToView(CropRect c)
    {
        var fit = GetFitRect();
        if (_videoWidth <= 0 || _videoHeight <= 0 || fit.Width <= 0 || fit.Height <= 0)
            return default;

        double sx = fit.Width / _videoWidth;
        double sy = fit.Height / _videoHeight;
        return new Rect(fit.X + c.X * sx, fit.Y + c.Y * sy, c.Width * sx, c.Height * sy);
    }

    private (int X, int Y) ViewToVideo(Point p)
    {
        var fit = GetFitRect();
        if (_videoWidth <= 0 || _videoHeight <= 0 || fit.Width <= 0 || fit.Height <= 0)
            return (0, 0);

        int vx = (int)Math.Round((p.X - fit.X) * (_videoWidth / fit.Width));
        int vy = (int)Math.Round((p.Y - fit.Y) * (_videoHeight / fit.Height));
        return (Math.Clamp(vx, 0, _videoWidth), Math.Clamp(vy, 0, _videoHeight));
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var val) && val is IBrush brush)
            return brush;
        return fallback;
    }
}
