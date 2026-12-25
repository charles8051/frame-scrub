// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FrameFlow.Avalonia;
using FrameFlow.Media;
using FrameScrub.App;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class VideoStageTests
{
    /// <summary>Stands in for the GPU view. A test says when a frame reaches the screen.</summary>
    private sealed class FakeGpuView : global::Avalonia.Controls.Control, IVideoSurface, IVideoSink, IFramePresentedSource
    {
        public bool Disposed { get; private set; }
        public event EventHandler<FramePresentedInfo>? FramePresented;

        public global::Avalonia.Controls.Control Control => this;
        public IVideoSink AttachSink(ILoggerFactory loggerFactory) => this;
        public void Show(TimeSpan at) => FramePresented?.Invoke(this, new FramePresentedInfo(at, DateTime.UnixEpoch));

        public ValueTask PresentAsync(IVideoFrame frame, CancellationToken ct) => default;
        public ValueTask OnFormatChangedAsync(VideoFormatInfo format, CancellationToken ct) => default;
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return default;
        }
    }

    private sealed class Rig
    {
        public Panel Host { get; } = new();
        public Window Window { get; }
        public FakeTimeProvider Time { get; } = new();
        public FakeGpuView Gpu { get; } = new();
        public VideoStage Stage { get; }

        public Rig(bool gpuUsable = true)
        {
            Window = new Window { Content = Host };
            Window.Show();
            Stage = new VideoStage(Host, NullLoggerFactory.Instance, () => Task.FromResult<IVideoSurface?>(gpuUsable ? Gpu : null), Time);
        }
    }

    [AvaloniaFact]
    public async Task WithoutGpuInteropTheCpuViewIsUsed()
    {
        // The headless compositor cannot take D3D11 pictures, so this asks it for real.
        var host = new Panel();
        var window = new Window { Content = host };
        window.Show();
        await using var stage = new VideoStage(host, NullLoggerFactory.Instance, cpuOnly: false);

        var surface = await stage.PrepareAsync();
        Assert.IsType<FrameFlowVideoView>(surface);
        Assert.Same(surface.Control, Assert.Single(host.Children));
        Assert.True(await stage.ReachesScreenAsync());
        window.Close();
    }

    [AvaloniaFact]
    public async Task AGpuViewThatShowsAFrameIsKeptForTheNextVideo()
    {
        var rig = new Rig();
        Assert.Same(rig.Gpu, await rig.Stage.PrepareAsync());
        var reaches = rig.Stage.ReachesScreenAsync();
        Assert.False(reaches.IsCompleted);
        rig.Gpu.Show(TimeSpan.FromSeconds(3));
        Assert.True(await reaches);
        Assert.Equal(TimeSpan.FromSeconds(3), rig.Stage.OnScreen);

        Assert.Same(rig.Gpu, await rig.Stage.PrepareAsync());
        Assert.Null(rig.Stage.OnScreen);
        Assert.Same(rig.Gpu, Assert.Single(rig.Host.Children));

        await rig.Stage.DisposeAsync();
        Assert.True(rig.Gpu.Disposed);
        Assert.Empty(rig.Host.Children);
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task AGpuViewThatShowsNothingIsReplacedForGood()
    {
        var rig = new Rig();
        await rig.Stage.PrepareAsync();
        var reaches = rig.Stage.ReachesScreenAsync();
        rig.Time.Advance(VideoStage.FirstFrameLimit);
        Assert.False(await reaches);

        // The view stays until the player that feeds it has been disposed.
        Assert.False(rig.Gpu.Disposed);
        await rig.Stage.DropRuledOutViewAsync();
        Assert.True(rig.Gpu.Disposed);

        var surface = await rig.Stage.PrepareAsync();
        Assert.IsType<FrameFlowVideoView>(surface);
        Assert.Same(surface.Control, Assert.Single(rig.Host.Children));
        Assert.True(await rig.Stage.ReachesScreenAsync());
        await rig.Stage.DropRuledOutViewAsync();
        Assert.Same(surface, await rig.Stage.PrepareAsync());

        await rig.Stage.DisposeAsync();
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task AVideoOpenedOverOneThatIsStillWaitingEndsThatWait()
    {
        var rig = new Rig();
        await rig.Stage.PrepareAsync();
        var first = rig.Stage.ReachesScreenAsync();
        await rig.Stage.PrepareAsync();
        var second = rig.Stage.ReachesScreenAsync();
        rig.Gpu.Show(TimeSpan.Zero);
        Assert.True(await second);
        Assert.True(await first);
        await rig.Stage.DropRuledOutViewAsync();
        Assert.False(rig.Gpu.Disposed);
        await rig.Stage.DisposeAsync();
        rig.Window.Close();
    }

    [AvaloniaFact]
    public async Task AMinimisedWindowDoesNotRuleOutTheGpuView()
    {
        var rig = new Rig();
        await rig.Stage.PrepareAsync();
        rig.Window.WindowState = WindowState.Minimized;
        Assert.True(await rig.Stage.ReachesScreenAsync());
        await rig.Stage.DisposeAsync();
        rig.Window.Close();
    }
}
