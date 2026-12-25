// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FrameScrub.App;
using FrameScrub.Core;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class CropOverlayTests
{
    /// <summary>A 400x200 overlay over a video twice that size, so one point is two pixels of the video.</summary>
    private static CropRect? Drag(CropRect? crop, Point from, Point to)
    {
        var overlay = new CropOverlay();
        var window = new Window { Width = 400, Height = 200, Content = overlay };
        window.Show();
        overlay.Update(800, 400, crop, cropMode: true);
        CropRect? changed = null;
        overlay.CropChanged += (_, rect) => changed = rect;
        window.CaptureRenderedFrame();

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        window.Close();
        return changed;
    }

    [AvaloniaFact]
    public void ACropCanBeDrawnWhereThereIsNone() =>
        Assert.Equal(new CropRect(100, 50, 400, 200), Drag(null, new Point(50, 25), new Point(250, 125)));

    [AvaloniaFact]
    public void ACropMovesWhenItsMiddleIsDragged() =>
        Assert.Equal(new CropRect(140, 80, 400, 200), Drag(new CropRect(100, 50, 400, 200), new Point(150, 75), new Point(170, 90)));
}
