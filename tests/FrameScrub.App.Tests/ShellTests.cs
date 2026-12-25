// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FrameScrub.App;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class ShellTests
{
    private static (Window Window, List<TimeSpan> Sought, List<TimeSpan> Ended) ShowTimeline()
    {
        var timeline = new TimelineBar();
        var sought = new List<TimeSpan>();
        var ended = new List<TimeSpan>();
        timeline.SeekRequested += (_, at) => sought.Add(at);
        timeline.ScrubEnded += (_, at) => ended.Add(at);
        timeline.Update(TimeSpan.FromSeconds(100), TimeSpan.Zero, null, null);
        var window = new Window { Width = 212, Height = 24, Content = timeline };
        window.Show();
        return (window, sought, ended);
    }

    [AvaloniaFact]
    public void ADragEndsOnceAtItsLastTarget()
    {
        var (window, sought, ended) = ShowTimeline();
        window.MouseDown(new Point(106, 12), MouseButton.Left);
        window.MouseMove(new Point(86, 12));
        window.MouseMove(new Point(86, 14));
        window.MouseMove(new Point(66, 12));
        Assert.Empty(ended);
        window.MouseUp(new Point(66, 12), MouseButton.Left);

        Assert.Equal([50, 40, 30], sought.Select(t => (int)Math.Round(t.TotalSeconds)));
        Assert.Equal(sought[^1], Assert.Single(ended));
        window.Close();
    }

    [AvaloniaFact]
    public void AClickIsOneSeekAndNoDrag()
    {
        var (window, sought, ended) = ShowTimeline();
        window.MouseDown(new Point(106, 12), MouseButton.Left);
        window.MouseUp(new Point(106, 12), MouseButton.Left);
        Assert.Single(sought);
        Assert.Empty(ended);
        window.Close();
    }

    [AvaloniaFact]
    public void TheSystemTitleIsNotDrawnOverTheMenu()
    {
        var window = new MainWindow();
        var shown = WindowDrawnDecorations.GetTitleBarDecorations(window);
        Assert.False(shown.HasFlag(TitleBarDecorations.Title));
        Assert.True(shown.HasFlag(TitleBarDecorations.CloseButton));
        Assert.Equal("frame-scrub", window.Title);
    }

    [Fact]
    public void TheLogFileHoldsEachLineAsItIsWritten()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"frame-scrub-log-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "new", "app.log");
        try
        {
            using var log = new FileLog(path);
            log.CreateLogger("Test").LogWarning(new InvalidOperationException("why"), "It {What}", "failed");
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            string text = reader.ReadToEnd();
            Assert.Contains("[Warning] Test: It failed", text, StringComparison.Ordinal);
            Assert.Contains("why", text, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
