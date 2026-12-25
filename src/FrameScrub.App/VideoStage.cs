// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using FrameFlow.Avalonia;
using FrameFlow.Avalonia.Windows;
using FrameFlow.Media;
using Microsoft.Extensions.Logging;

namespace FrameScrub.App;

/// <summary>
/// Holds the video view and knows which frame is on screen. The GPU view is used where Avalonia can take its
/// pictures, and the CPU view everywhere else. All members except <see cref="OnScreen"/> are for the UI thread.
/// </summary>
internal sealed partial class VideoStage : IAsyncDisposable
{
    /// <summary>How long the first frame of a video may take to get from the GPU view to the screen.</summary>
    internal static readonly TimeSpan FirstFrameLimit = TimeSpan.FromSeconds(2);

    private readonly Panel _host;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _log;
    private readonly Func<Task<IVideoSurface?>> _createGpuView;
    private readonly TimeProvider _time;
    private IVideoSurface? _surface;
    private bool _onGpu;
    private bool _gpuRuledOut;

    /// <summary>Ticks of the frame on screen, or -1. The presenter writes it, on whichever thread it uses.</summary>
    private long _onScreenTicks = -1;
    private TaskCompletionSource _firstFrame = NewSignal();

    public VideoStage(Panel host, ILoggerFactory loggers, bool cpuOnly)
        : this(host, loggers, cpuOnly ? () => Task.FromResult<IVideoSurface?>(null) : () => CreateGpuViewAsync(host), TimeProvider.System)
    {
    }

    internal VideoStage(Panel host, ILoggerFactory loggers, Func<Task<IVideoSurface?>> createGpuView, TimeProvider time)
    {
        _host = host;
        _loggers = loggers;
        _log = loggers.CreateLogger<VideoStage>();
        _createGpuView = createGpuView;
        _time = time;
    }

    /// <summary>The time of the frame on screen, or null before a video has shown one.</summary>
    public TimeSpan? OnScreen => Interlocked.Read(ref _onScreenTicks) is >= 0 and var ticks ? TimeSpan.FromTicks(ticks) : null;

    /// <summary>The view for the next video. The host has to be in an open window.</summary>
    public async Task<IVideoSurface> PrepareAsync()
    {
        if (_surface is null)
        {
            var gpu = _gpuRuledOut ? null : await _createGpuView();
            _onGpu = gpu is not null;
            _surface = gpu ?? new FrameFlowVideoView();
            _host.Children.Add(_surface.Control);
            if (_surface.AttachSink(_loggers) is IFramePresentedSource source)
                source.FramePresented += OnFramePresented;
            LogView(_onGpu ? "GPU" : "CPU");
        }
        Interlocked.Exchange(ref _onScreenTicks, -1);
        // A video opened over one that is still waiting ends that wait, which would find nothing.
        _firstFrame.TrySetResult();
        _firstFrame = NewSignal();
        return _surface;
    }

    /// <summary>
    /// Call once the player has shown a video's first frame. False when that frame never got from the GPU view
    /// to the screen, as when the decoder and the window are on different graphics cards. The next
    /// <see cref="PrepareAsync"/> then gives the CPU view. The player has to be disposed before that.
    /// </summary>
    public async Task<bool> ReachesScreenAsync()
    {
        // Nothing is drawn for a minimised window, which says nothing about the view.
        if (!_onGpu || TopLevel.GetTopLevel(_host) is not Window { WindowState: not WindowState.Minimized })
            return true;
        try
        {
            await _firstFrame.Task.WaitAsync(FirstFrameLimit, _time);
            return true;
        }
        catch (TimeoutException)
        {
            LogNothingShown();
            _gpuRuledOut = true;
            return false;
        }
    }

    /// <summary>Takes down a view that has been ruled out.</summary>
    public async Task DropRuledOutViewAsync()
    {
        if (_gpuRuledOut && _onGpu)
            await DropViewAsync();
    }

    public async ValueTask DisposeAsync() => await DropViewAsync();

    private async Task DropViewAsync()
    {
        if (_surface is not { } surface)
            return;
        _surface = null;
        _onGpu = false;
        _host.Children.Remove(surface.Control);
        if (surface is IAsyncDisposable disposable)
            await disposable.DisposeAsync();
    }

    private void OnFramePresented(object? sender, FramePresentedInfo frame)
    {
        Interlocked.Exchange(ref _onScreenTicks, frame.PresentationTime.Ticks);
        _firstFrame.TrySetResult();
    }

    /// <summary>
    /// The GPU view reports nothing when it cannot work, so Avalonia is asked first whether it can take a
    /// D3D11 picture the way that view hands it over.
    /// </summary>
    private static async Task<IVideoSurface?> CreateGpuViewAsync(Panel host)
    {
        if (!OperatingSystem.IsWindows() || ElementComposition.GetElementVisual(host)?.Compositor is not { } compositor)
            return null;
        const string Handle = KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle;
        return await compositor.TryGetCompositionGpuInterop() is { } gpu
            && gpu.SupportedImageHandleTypes.Contains(Handle)
            && gpu.GetSynchronizationCapabilities(Handle).HasFlag(CompositionGpuImportedImageSynchronizationCapabilities.KeyedMutex)
            ? new CompositionInteropVideoView()
            : null;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [LoggerMessage(Level = LogLevel.Information, Message = "Video is shown through the {View} view")]
    private partial void LogView(string view);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The GPU view did not get a frame to the screen, so the CPU view is used from here on")]
    private partial void LogNothingShown();
}
