// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using FrameFlow.Audio.OpenAL;
using FrameFlow.Avalonia;
using FrameFlow.Media;
using FrameFlow.Playback;
using FrameFlow.Player;
using FrameScrub.Control;
using FrameScrub.Core;
using FrameScrub.Core.Control;
using FrameScrub.Media;

namespace FrameScrub.App;

public partial class MainWindow : Window
{
    private readonly AppLaunchOptions _launchOptions;
    private readonly bool _enableLiveControl;
    private readonly ControlServer? _controlServer;
    private readonly DispatcherTimer _pollTimer;

    private ScrubState _state = ScrubState.Initial;
    private IMediaPlayer? _player;
    private OpenAlAudioSink? _audioSink;
    private bool _seekInFlight;
    private TimeSpan? _queuedSeek;
    private bool _closing;

    public ScrubState CurrentState => _state;

    public MainWindow()
        : this(new AppLaunchOptions(), enableLiveControl: false)
    {
    }

    public MainWindow(AppLaunchOptions launchOptions, bool enableLiveControl = true)
    {
        _launchOptions = launchOptions ?? new AppLaunchOptions();
        _enableLiveControl = enableLiveControl;

        InitializeComponent();
        WireEvents();

        if (_launchOptions.Muted)
            _state = _state with { Muted = true };
        if (_launchOptions.LightTheme)
            _state = _state with { Theme = ScrubThemeMode.Light };

        ApplyStateToUi();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _pollTimer.Tick += (_, _) => PollTransport();

        if (_enableLiveControl)
        {
            _controlServer = new ControlServer(window: 1, HandleControlRequestAsync);
            _controlServer.Start(videoPath: null, state: "empty");
        }
        else
        {
            LiveControlText.Text = "OFFLINE";
            if (this.TryFindResource("TextDim", ActualThemeVariant, out var dim) && dim is global::Avalonia.Media.IBrush brush)
                LiveControlText.Foreground = brush;
        }

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    /// <summary>Populates state for headless rendering tests without requiring a live media file.</summary>
    public void ApplyPreviewState(ScrubState state)
    {
        _state = state;
        ApplyStateToUi();
    }

    private void WireEvents()
    {
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        MenuOpen.Click += (_, _) => Dispatch(new ScrubInput.RequestOpenDialog());
        MenuExit.Click += (_, _) => Dispatch(new ScrubInput.RequestQuit());
        MenuPlayPause.Click += (_, _) => Dispatch(new ScrubInput.TogglePlayPause());
        MenuStepBack.Click += (_, _) => Dispatch(new ScrubInput.StepFrames(-1));
        MenuStepFwd.Click += (_, _) => Dispatch(new ScrubInput.StepFrames(1));
        MenuMute.Click += (_, _) => Dispatch(new ScrubInput.ToggleMute());
        MenuSetIn.Click += (_, _) => Dispatch(new ScrubInput.SetRangeIn());
        MenuSetOut.Click += (_, _) => Dispatch(new ScrubInput.SetRangeOut());
        MenuClearRange.Click += (_, _) => Dispatch(new ScrubInput.ClearRange());
        MenuSnapshot.Click += (_, _) => Dispatch(new ScrubInput.RequestSnapshot(Format: SelectedFormat()));
        MenuSequence.Click += (_, _) => Dispatch(new ScrubInput.RequestSequenceExport(Format: SelectedFormat()));
        MenuContactSheet.Click += (_, _) => Dispatch(new ScrubInput.RequestContactSheetExport(Format: SelectedFormat()));
        MenuCropMode.Click += (_, _) => Dispatch(new ScrubInput.ToggleCropMode());
        MenuTheme.Click += (_, _) => Dispatch(new ScrubInput.ToggleTheme());

        BtnOpen.Click += (_, _) => Dispatch(new ScrubInput.RequestOpenDialog());
        BtnEmptyOpen.Click += (_, _) => Dispatch(new ScrubInput.RequestOpenDialog());
        BtnPlayPause.Click += (_, _) => Dispatch(new ScrubInput.TogglePlayPause());
        BtnStepBack1.Click += (_, _) => Dispatch(new ScrubInput.StepFrames(-1));
        BtnStepFwd1.Click += (_, _) => Dispatch(new ScrubInput.StepFrames(1));
        BtnStepBack10.Click += (_, _) => DispatchLargeStep(-1);
        BtnStepFwd10.Click += (_, _) => DispatchLargeStep(1);
        BtnSetIn.Click += (_, _) => Dispatch(new ScrubInput.SetRangeIn());
        BtnSetOut.Click += (_, _) => Dispatch(new ScrubInput.SetRangeOut());
        BtnClearRange.Click += (_, _) => Dispatch(new ScrubInput.ClearRange());
        BtnCropMode.Click += (_, _) => Dispatch(new ScrubInput.SetCropMode(BtnCropMode.IsChecked == true));
        BtnMute.Click += (_, _) => Dispatch(new ScrubInput.SetMuted(BtnMute.IsChecked == true));
        BtnSnapshot.Click += (_, _) => Dispatch(new ScrubInput.RequestSnapshot(Format: SelectedFormat()));
        BtnSheet.Click += (_, _) => Dispatch(new ScrubInput.RequestContactSheetExport(Format: SelectedFormat()));
        BtnTheme.Click += (_, _) => Dispatch(new ScrubInput.ToggleTheme());

        BtnApplyRange.Click += (_, _) => ApplyRangeFromBoxes();
        BtnResetRange.Click += (_, _) => Dispatch(new ScrubInput.ClearRange());
        BtnCropCenter50.Click += (_, _) => ApplyCenterCrop(0.5);
        BtnCropCenter75.Click += (_, _) => ApplyCenterCrop(0.75);
        BtnCropClear.Click += (_, _) => Dispatch(new ScrubInput.ClearCrop());
        BtnApplyCrop.Click += (_, _) => ApplyCropFromBoxes();
        BtnApplyDownsample.Click += (_, _) => ApplyDownsampleFromBoxes();
        BtnClearDownsample.Click += (_, _) => Dispatch(new ScrubInput.ClearDownsample());

        BtnExportSnapshot.Click += (_, _) => Dispatch(new ScrubInput.RequestSnapshot(Format: SelectedFormat()));
        BtnExportSheet.Click += (_, _) => Dispatch(new ScrubInput.RequestContactSheetExport(Format: SelectedFormat()));
        BtnExportSequence.Click += (_, _) => Dispatch(new ScrubInput.RequestSequenceExport(Format: SelectedFormat()));

        SamplingModeCombo.SelectionChanged += (_, _) => ApplySamplingFromInputs();
        SamplingValueBox.LostFocus += (_, _) => ApplySamplingFromInputs();
        SheetColsBox.LostFocus += (_, _) => ApplySheetFromInputs();
        SheetTileWidthBox.LostFocus += (_, _) => ApplySheetFromInputs();
        ChkBurnTimestamps.IsCheckedChanged += (_, _) => ApplySheetFromInputs();

        CropOverlayControl.CropChanged += (_, rect) => Dispatch(new ScrubInput.SetCropRect(rect));
        TimelineControl.SeekRequested += (_, ts) => QueueScrubSeek(ts);

        foreach (var box in new[]
        {
            RangeInBox, RangeOutBox, SamplingValueBox, SheetColsBox, SheetTileWidthBox,
            CropXBox, CropYBox, CropWBox, CropHBox, ScaleBox, MaxWBox, MaxHBox,
        })
        {
            box.GotFocus += (_, _) => Dispatch(new ScrubInput.SetTextInputFocused(true));
            box.LostFocus += (_, _) => Dispatch(new ScrubInput.SetTextInputFocused(false));
        }
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (!_enableLiveControl)
            return;

        _pollTimer.Start();

        if (!string.IsNullOrWhiteSpace(_launchOptions.VideoPath))
        {
            await OpenVideoAsync(_launchOptions.VideoPath);
            if (!string.IsNullOrWhiteSpace(_launchOptions.SeekSpec) && _state.Video is { } v)
            {
                if (TimeFormat.TryParseTimeSpec(_launchOptions.SeekSpec, v.FrameRate, out var ts, out _))
                    await SeekAndWaitAsync(ts);
            }
        }
    }

    private async void OnWindowClosed(object? sender, EventArgs e)
    {
        _closing = true;
        _pollTimer.Stop();

        if (_controlServer is not null)
            await _controlServer.DisposeAsync();

        await DisposePlayerAsync();
        await VideoView.DisposeAsync();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        var logical = MapKey(e.Key);
        if (logical == LogicalKey.Unknown)
            return;

        var mods = KeyMods.None;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) mods |= KeyMods.Shift;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) mods |= KeyMods.Ctrl;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) mods |= KeyMods.Alt;

        var scopes = Keymap.ComputeScopes(_state);
        var cmd = Keymap.Resolve(new KeyChord(logical, mods), scopes);
        if (cmd == ScrubCommand.None)
            return;

        var input = Keymap.ToInput(cmd, _state);
        if (input is not null)
        {
            if (cmd == ScrubCommand.ClearOverlay && FocusManager?.GetFocusedElement() is TextBox)
                Focus();
            Dispatch(input);
            e.Handled = true;
        }
    }

    private static LogicalKey MapKey(Key key) => key switch
    {
        Key.Space => LogicalKey.Space,
        Key.Left => LogicalKey.Left,
        Key.Right => LogicalKey.Right,
        Key.OemComma => LogicalKey.Comma,
        Key.OemPeriod => LogicalKey.Period,
        Key.I => LogicalKey.I,
        Key.O => LogicalKey.O,
        Key.C => LogicalKey.C,
        Key.S => LogicalKey.S,
        Key.G => LogicalKey.G,
        Key.M => LogicalKey.M,
        Key.Escape => LogicalKey.Escape,
        Key.Home => LogicalKey.Home,
        Key.End => LogicalKey.End,
        Key.OemQuestion => LogicalKey.Question,
        _ => LogicalKey.Unknown,
    };

    private void Dispatch(ScrubInput input)
    {
        var result = ScrubReducer.Step(_state, input);
        _state = result.State;
        ApplyStateToUi();
        _controlServer?.UpdateRecord(_state.Video?.FilePath, _state.PlayState.ToString().ToLowerInvariant());

        foreach (var effect in result.Effects)
            _ = ExecuteEffectAsync(effect);
    }

    private async Task ExecuteEffectAsync(ScrubEffect effect)
    {
        try
        {
            switch (effect)
            {
                case ScrubEffect.OpenVideoDialog:
                    await OpenVideoDialogAsync();
                    break;
                case ScrubEffect.OpenVideo open:
                    await OpenVideoAsync(open.FilePath);
                    break;
                case ScrubEffect.Play:
                    if (_player is not null)
                        await _player.PlayAsync();
                    break;
                case ScrubEffect.Pause:
                    if (_player is not null)
                        await _player.PauseAsync();
                    break;
                case ScrubEffect.SeekToFrame seek:
                    await SeekAndWaitAsync(seek.Position, seek.Seq);
                    break;
                case ScrubEffect.StepFrame step:
                    await StepAndWaitAsync(step.Delta, step.Seq);
                    break;
                case ScrubEffect.SetMuted muted:
                    if (_player is not null)
                        _player.Muted = muted.Muted;
                    if (_audioSink is not null)
                        _audioSink.Muted = muted.Muted;
                    break;
                case ScrubEffect.SetTheme theme:
                    if (Application.Current is not null)
                        Application.Current.RequestedThemeVariant = theme.Theme == ScrubThemeMode.Light
                            ? ThemeVariant.Light
                            : ThemeVariant.Dark;
                    break;
                case ScrubEffect.SaveSnapshot snap:
                    await SaveSnapshotInteractiveAsync(snap.OutPath, snap.Format, snap.Quality);
                    break;
                case ScrubEffect.ExportSequence seq:
                    await ExportSequenceInteractiveAsync(seq.OutDir, seq.Format, seq.Quality, seq.WriteManifest);
                    break;
                case ScrubEffect.ExportContactSheet sheet:
                    await ExportSheetInteractiveAsync(sheet.OutPath, sheet.Format, sheet.Quality);
                    break;
                case ScrubEffect.Quit:
                    Close();
                    break;
            }
        }
        catch (Exception ex)
        {
            Dispatch(new ScrubInput.ExportFailed(ex.Message));
        }
    }

    private async Task OpenVideoDialogAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Video",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Video files") { Patterns = ["*.mp4", "*.mkv", "*.mov", "*.webm", "*.avi", "*.m4v"] },
                FilePickerFileTypes.All,
            ],
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            await OpenVideoAsync(path);
    }

    private async Task OpenVideoAsync(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            await DisposePlayerAsync();

            var info = await VideoProbeService.ProbeAsync(fullPath);
            _audioSink = new OpenAlAudioSink { Muted = _state.Muted };

            var player = await FrameFlowPlayer
                .Create()
                .WithMedia(fullPath)
                .WithAvaloniaVideoView(VideoView)
                .WithAudioSink(_audioSink)
                .BuildPlayerAsync();

            player.Muted = _state.Muted;
            _player = player;

            Dispatch(new ScrubInput.VideoLoaded(info));
            await SeekAndWaitAsync(TimeSpan.Zero);
        }
        catch (Exception ex)
        {
            Dispatch(new ScrubInput.VideoFailed($"Open failed: {ex.Message}"));
        }
    }

    private async Task DisposePlayerAsync()
    {
        if (_player is not null)
        {
            var p = _player;
            _player = null;
            await p.DisposeAsync();
        }
        if (_audioSink is not null)
        {
            var a = _audioSink;
            _audioSink = null;
            await a.DisposeAsync();
        }
    }

    private void QueueScrubSeek(TimeSpan target)
    {
        if (_player is null || _state.Video is null)
            return;

        _queuedSeek = target;
        if (!_seekInFlight)
            _ = DrainScrubQueueAsync();
    }

    private async Task DrainScrubQueueAsync()
    {
        _seekInFlight = true;
        try
        {
            while (_queuedSeek is { } target && !_closing)
            {
                _queuedSeek = null;
                await SeekAndWaitAsync(target);
            }
        }
        finally
        {
            _seekInFlight = false;
        }
    }

    private async Task<ControlResponse> SeekAndWaitAsync(TimeSpan target, long seq = 0)
    {
        if (_player is null || _state.Video is null)
            return ControlResponse.Error.Of(ControlErrors.NoVideo, "No video loaded.");

        if (_player.State == PlaybackState.Playing)
            await _player.PauseAsync();

        var result = await _player.SeekToFrameAsync(target);
        if (!result.IsSuccess)
            return ControlResponse.Error.Of(ControlErrors.RequestFailed, result.Error?.Message ?? "Seek failed.");

        var landing = result.Value;
        var pos = landing.Outcome == FrameLandingOutcome.Shown ? landing.PresentationTime : target;
        long? frameIdx = TimeFormat.EstimateFrameIndex(pos, _state.Video.FrameRate);
        Dispatch(new ScrubInput.SeekLanded(pos, frameIdx, seq, landing.Outcome.ToString()));

        return new ControlResponse.FrameLandedOk(
            landing.Outcome.ToString(),
            pos.TotalSeconds,
            TimeFormat.FormatTimecode(pos),
            frameIdx,
            _state.PlayState.ToString().ToLowerInvariant());
    }

    private async Task<ControlResponse> StepAndWaitAsync(int delta, long seq = 0)
    {
        if (_player is null || _state.Video is null)
            return ControlResponse.Error.Of(ControlErrors.NoVideo, "No video loaded.");

        if (_player.State == PlaybackState.Playing)
            await _player.PauseAsync();

        var direction = delta >= 0 ? StepDirection.Forward : StepDirection.Backward;
        int steps = Math.Abs(delta);
        FrameLanding last = default;

        for (int i = 0; i < steps; i++)
        {
            var res = await _player.StepAsync(direction);
            if (!res.IsSuccess)
                return ControlResponse.Error.Of(ControlErrors.RequestFailed, res.Error?.Message ?? "Step failed.");
            last = res.Value;
            if (last.Outcome != FrameLandingOutcome.Shown)
                break;
        }

        var pos = last.Outcome == FrameLandingOutcome.Shown ? last.PresentationTime : _player.Position;
        long? frameIdx = TimeFormat.EstimateFrameIndex(pos, _state.Video.FrameRate);
        Dispatch(new ScrubInput.SeekLanded(pos, frameIdx, seq, last.Outcome.ToString()));

        return new ControlResponse.FrameLandedOk(
            last.Outcome.ToString(),
            pos.TotalSeconds,
            TimeFormat.FormatTimecode(pos),
            frameIdx,
            _state.PlayState.ToString().ToLowerInvariant());
    }

    private void PollTransport()
    {
        if (_player is null || _state.Video is null || _closing)
            return;

        var mapped = _player.State switch
        {
            PlaybackState.Playing => ScrubPlayState.Playing,
            PlaybackState.Paused => ScrubPlayState.Paused,
            PlaybackState.Ended => ScrubPlayState.Ended,
            PlaybackState.Error => ScrubPlayState.Error,
            _ => _state.PlayState,
        };

        if (mapped != _state.PlayState)
            Dispatch(new ScrubInput.PlayStateChanged(mapped));

        if (_player.State == PlaybackState.Playing)
            Dispatch(new ScrubInput.PositionUpdated(_player.Position));
    }

    private void DispatchLargeStep(int sign)
    {
        var input = Keymap.ToInput(sign > 0 ? ScrubCommand.StepForwardLarge : ScrubCommand.StepBackLarge, _state);
        if (input is not null)
            Dispatch(input);
    }

    private async Task<ControlResponse> HandleControlRequestAsync(ControlRequest request, CancellationToken ct)
    {
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (_closing)
                return ControlResponse.Error.Of(ControlErrors.WindowClosed, "Window is closing.");

            var plan = ControlHandler.Plan(_state, request, _controlServer!.Pid, _controlServer.Window);
            switch (plan)
            {
                case ControlPlan.Immediate imm:
                    return imm.Response;

                case ControlPlan.OpenVideo open:
                    await OpenVideoAsync(open.FilePath);
                    return _state.Video is { } v
                        ? new ControlResponse.OpenOk(VideoInfoDto.FromInfo(v))
                        : ControlResponse.Error.Of(ControlErrors.RequestFailed, _state.StatusMessage);

                case ControlPlan.DispatchInput dispatch:
                    if (dispatch.Input is ScrubInput.Seek s)
                        return await SeekAndWaitAsync(s.Position);
                    if (dispatch.Input is ScrubInput.StepFrames sf)
                        return await StepAndWaitAsync(sf.Delta);
                    Dispatch(dispatch.Input);
                    return new ControlResponse.StateOk(
                        _state.StatusMessage,
                        ControlHandler.BuildStatus(_state, _controlServer.Pid, _controlServer.Window));

                case ControlPlan.TakeSnapshot snap:
                {
                    var req = snap.Request;
                    var sv = _state.Video!;
                    var at = _state.Position;
                    if (req.AtSpec is not null && !TimeFormat.TryParseTimeSpec(req.AtSpec, sv.FrameRate, out at, out _))
                        return ControlResponse.Error.Of(ControlErrors.RequestInvalid, $"Invalid at spec '{req.AtSpec}'.");

                    var crop = ResolveCropOverride(sv, req.Crop, req.CenterCrop, req.NormCrop) ?? _state.Crop;
                    var ds = ResolveDownsampleOverride(req.Scale, req.MaxWidth, req.MaxHeight) ?? _state.Downsample;
                    var result = await FrameExtractor.SnapshotAsync(sv.FilePath, at, req.OutPath, crop, ds, req.Format, req.Quality, ct);
                    return new ControlResponse.SnapshotOk(
                        result.OutPath,
                        result.Timestamp.TotalSeconds,
                        TimeFormat.FormatTimecode(result.Timestamp),
                        result.OutputWidth,
                        result.OutputHeight,
                        result.ByteSize);
                }

                case ControlPlan.RunSample sample:
                {
                    var req = sample.Request;
                    var rv = _state.Video!;
                    TimeSpan from = _state.EffectiveRangeStart;
                    TimeSpan to = _state.EffectiveRangeEnd;
                    if (req.FromSpec is not null && !TimeFormat.TryParseTimeSpec(req.FromSpec, rv.FrameRate, out from, out _))
                        return ControlResponse.Error.Of(ControlErrors.RequestInvalid, $"Invalid from spec '{req.FromSpec}'.");
                    if (req.ToSpec is not null && !TimeFormat.TryParseTimeSpec(req.ToSpec, rv.FrameRate, out to, out _))
                        return ControlResponse.Error.Of(ControlErrors.RequestInvalid, $"Invalid to spec '{req.ToSpec}'.");

                    var sampling = ResolveSamplingOverride(req) ?? _state.EffectiveSampling;
                    var crop = ResolveCropOverride(rv, req.Crop, req.CenterCrop, req.NormCrop) ?? _state.Crop;
                    var ds = ResolveDownsampleOverride(req.Scale, req.MaxWidth, req.MaxHeight) ?? _state.Downsample;
                    var sheetSpec = new ContactSheetSpec(req.SheetCols, req.SheetTileWidth, 8, req.BurnTimestamps);

                    var result = await FrameExtractor.SampleAsync(new SampleOptions(
                        VideoPath: rv.FilePath,
                        OutDir: req.OutDir,
                        From: from,
                        To: to,
                        Sampling: sampling,
                        Crop: crop,
                        Downsample: ds,
                        Format: req.Format,
                        Quality: req.Quality,
                        SheetPath: req.SheetPath,
                        SheetSpec: sheetSpec,
                        WriteManifest: req.WriteManifest), ct);

                    return new ControlResponse.SampleOk(
                        result.OutDir,
                        result.Rows.Length,
                        result.SheetPath,
                        result.ManifestJsonPath,
                        result.ManifestCsvPath,
                        result.Rows);
                }

                case ControlPlan.CloseWindow:
                    Dispatcher.UIThread.Post(Close);
                    return new ControlResponse.QuitOk();

                default:
                    return ControlResponse.Error.Of(ControlErrors.RequestUnknownVerb, "Unhandled control plan.");
            }
        });
    }

    private async Task SaveSnapshotInteractiveAsync(string? outPath, string format, int quality)
    {
        if (_state.Video is not { } v)
            return;

        string target = outPath ?? Path.Combine(
            Path.GetDirectoryName(v.FilePath) ?? Environment.CurrentDirectory,
            $"{Path.GetFileNameWithoutExtension(v.FilePath)}_snap_{_state.Position.TotalMilliseconds:0}.{FrameProcessing.NormalizeExtension(format)}");

        var result = await FrameExtractor.SnapshotAsync(v.FilePath, _state.Position, target, _state.Crop, _state.Downsample, format, quality);
        Dispatch(new ScrubInput.ExportCompleted(result.OutPath, $"Saved {Path.GetFileName(result.OutPath)}"));
    }

    private async Task ExportSheetInteractiveAsync(string? outPath, string format, int quality)
    {
        if (_state.Video is not { } v)
            return;

        string baseDir = Path.GetDirectoryName(v.FilePath) ?? Environment.CurrentDirectory;
        string stem = Path.GetFileNameWithoutExtension(v.FilePath);
        string dir = Path.Combine(baseDir, $"{stem}_frames");
        string sheet = outPath ?? Path.Combine(baseDir, $"{stem}_sheet.{FrameProcessing.NormalizeExtension(format)}");

        var result = await FrameExtractor.SampleAsync(new SampleOptions(
            VideoPath: v.FilePath,
            OutDir: dir,
            From: _state.EffectiveRangeStart,
            To: _state.EffectiveRangeEnd,
            Sampling: _state.EffectiveSampling,
            Crop: _state.Crop,
            Downsample: _state.Downsample,
            Format: format,
            Quality: quality,
            SheetPath: sheet,
            SheetSpec: _state.EffectiveSheet,
            WriteManifest: true));

        Dispatch(new ScrubInput.ExportCompleted(result.SheetPath ?? dir, $"Sheet: {result.Rows.Length} frames"));
    }

    private async Task ExportSequenceInteractiveAsync(string? outDir, string format, int quality, bool writeManifest)
    {
        if (_state.Video is not { } v)
            return;

        string baseDir = Path.GetDirectoryName(v.FilePath) ?? Environment.CurrentDirectory;
        string dir = outDir ?? Path.Combine(baseDir, $"{Path.GetFileNameWithoutExtension(v.FilePath)}_frames");

        var result = await FrameExtractor.SampleAsync(new SampleOptions(
            VideoPath: v.FilePath,
            OutDir: dir,
            From: _state.EffectiveRangeStart,
            To: _state.EffectiveRangeEnd,
            Sampling: _state.EffectiveSampling,
            Crop: _state.Crop,
            Downsample: _state.Downsample,
            Format: format,
            Quality: quality,
            WriteManifest: writeManifest));

        Dispatch(new ScrubInput.ExportCompleted(result.OutDir, $"Exported {result.Rows.Length} frames"));
    }

    private void ApplyRangeFromBoxes()
    {
        if (_state.Video is not { } v)
            return;
        TimeSpan? rIn = TimeFormat.TryParseTimeSpec(RangeInBox.Text, v.FrameRate, out var pIn, out _) ? pIn : null;
        TimeSpan? rOut = TimeFormat.TryParseTimeSpec(RangeOutBox.Text, v.FrameRate, out var pOut, out _) ? pOut : null;
        Dispatch(new ScrubInput.SetRange(rIn, rOut));
    }

    private void ApplyCenterCrop(double fraction)
    {
        if (_state.Video is not { } v)
            return;
        int w = Math.Max(2, (int)Math.Round(v.Width * fraction));
        int h = Math.Max(2, (int)Math.Round(v.Height * fraction));
        Dispatch(new ScrubInput.SetCropCenter(w, h));
    }

    private void ApplyCropFromBoxes()
    {
        if (int.TryParse(CropXBox.Text, out int x)
            && int.TryParse(CropYBox.Text, out int y)
            && int.TryParse(CropWBox.Text, out int w)
            && int.TryParse(CropHBox.Text, out int h)
            && w > 0 && h > 0)
        {
            Dispatch(new ScrubInput.SetCropRect(new CropRect(x, y, w, h)));
        }
    }

    private void ApplyDownsampleFromBoxes()
    {
        double? scale = double.TryParse(ScaleBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0 ? s : null;
        int? maxW = int.TryParse(MaxWBox.Text, out int mw) && mw > 0 ? mw : null;
        int? maxH = int.TryParse(MaxHBox.Text, out int mh) && mh > 0 ? mh : null;
        if (scale is null && maxW is null && maxH is null)
            Dispatch(new ScrubInput.ClearDownsample());
        else
            Dispatch(new ScrubInput.SetDownsample(new DownsampleSpec(scale, maxW, maxH, ForceEven: true)));
    }

    private void ApplySamplingFromInputs()
    {
        if (!double.TryParse(SamplingValueBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || val <= 0)
            return;
        var mode = SamplingModeCombo.SelectedIndex switch
        {
            1 => SamplingMode.IntervalMs,
            2 => SamplingMode.EveryFrames,
            3 => SamplingMode.Count,
            _ => SamplingMode.Fps,
        };
        Dispatch(new ScrubInput.SetSampling(new SamplingSpec(mode, val)));
    }

    private void ApplySheetFromInputs()
    {
        int cols = int.TryParse(SheetColsBox.Text, out int c) && c > 0 ? c : 4;
        int tileW = int.TryParse(SheetTileWidthBox.Text, out int tw) && tw >= 32 ? tw : 320;
        bool burn = ChkBurnTimestamps.IsChecked == true;
        Dispatch(new ScrubInput.SetContactSheet(new ContactSheetSpec(cols, tileW, 8, burn)));
    }

    private string SelectedFormat() => ExportFormatCombo.SelectedIndex == 1 ? "jpg" : "png";

    private static CropRect? ResolveCropOverride(VideoInfo v, CropDto? rect, string? center, string? norm)
    {
        if (rect is not null)
            return rect.ToRect().ClampTo(v.Width, v.Height, forceEven: true);
        if (CropRect.TryParseSize(center, out int cw, out int ch))
            return CropRect.Center(v.Width, v.Height, cw, ch, forceEven: true);
        if (CropRect.TryParseNormalized(norm, out double nx, out double ny, out double nw, out double nh))
            return CropRect.FromNormalized(v.Width, v.Height, nx, ny, nw, nh, forceEven: true);
        return null;
    }

    private static DownsampleSpec? ResolveDownsampleOverride(double? scale, int? maxW, int? maxH)
    {
        if (scale is null && maxW is null && maxH is null)
            return null;
        return new DownsampleSpec(scale, maxW, maxH, ForceEven: true);
    }

    private static SamplingSpec? ResolveSamplingOverride(ControlRequest.Sample req)
    {
        if (req.Fps is { } fps) return SamplingSpec.ByFps(fps);
        if (req.IntervalMs is { } ms) return SamplingSpec.ByIntervalMs(ms);
        if (req.EveryFrames is { } every) return SamplingSpec.ByEveryFrames(every);
        if (req.Count is { } count) return SamplingSpec.ByCount(count);
        return null;
    }

    private void ApplyStateToUi()
    {
        bool hasVideo = _state.HasVideo;
        EmptyPlaceholder.IsVisible = !hasVideo;

        TitleText.Text = _state.Video is { } v
            ? $"frame-scrub - {Path.GetFileName(v.FilePath)}"
            : "frame-scrub";
        FileNameText.Text = _state.Video is { } vf ? Path.GetFileName(vf.FilePath) : "No source";

        BtnPlayPause.Content = _state.PlayState == ScrubPlayState.Playing ? "Pause" : "Play";
        BtnCropMode.IsChecked = _state.CropMode;
        BtnMute.IsChecked = _state.Muted;
        BtnTheme.IsChecked = _state.Theme == ScrubThemeMode.Light;
        BtnTheme.Content = _state.Theme == ScrubThemeMode.Light ? "Dark" : "Light";

        TimecodeText.Text = TimeFormat.FormatTimecode(_state.Position);
        FrameIndexText.Text = _state.CurrentFrameIndex is { } fi ? $"f{fi}" : "--";
        DurationText.Text = _state.Video is { } vd ? TimeFormat.FormatTimecode(vd.Duration) : "00:00:00.000";
        RangeSummaryText.Text = (_state.RangeIn is null && _state.RangeOut is null)
            ? "Range: full"
            : $"Range: {TimeFormat.FormatCompact(_state.EffectiveRangeStart)} - {TimeFormat.FormatCompact(_state.EffectiveRangeEnd)}";

        TimelineControl.Update(
            _state.Video?.Duration ?? TimeSpan.Zero,
            _state.Position,
            _state.RangeIn,
            _state.RangeOut);

        CropOverlayControl.Update(
            _state.Video?.Width ?? 0,
            _state.Video?.Height ?? 0,
            _state.Crop,
            _state.CropMode);

        if (_state.Video is { } info)
        {
            InfoResolution.Text = $"{info.Width} x {info.Height}";
            InfoFps.Text = info.FrameRate > 0 ? $"{info.FrameRate:0.###} fps" : "unknown";
            InfoCodec.Text = $"{info.CodecName} ({info.ContainerName})";
            InfoAudio.Text = info.HasAudio ? $"{info.AudioSampleRate} Hz / {info.AudioChannels} ch" : "none";
            var outSize = _state.EffectiveOutputSize;
            OutputSizeChip.Text = $"{outSize.Width}x{outSize.Height}";
        }
        else
        {
            InfoResolution.Text = "--";
            InfoFps.Text = "--";
            InfoCodec.Text = "--";
            InfoAudio.Text = "--";
            OutputSizeChip.Text = "--";
        }

        if (_state.Crop is { } c)
        {
            if (!CropXBox.IsFocused) CropXBox.Text = c.X.ToString(CultureInfo.InvariantCulture);
            if (!CropYBox.IsFocused) CropYBox.Text = c.Y.ToString(CultureInfo.InvariantCulture);
            if (!CropWBox.IsFocused) CropWBox.Text = c.Width.ToString(CultureInfo.InvariantCulture);
            if (!CropHBox.IsFocused) CropHBox.Text = c.Height.ToString(CultureInfo.InvariantCulture);
            CropStatusText.Text = $"Crop: {c.Width}x{c.Height} @{c.X},{c.Y}";
        }
        else
        {
            CropStatusText.Text = "Crop: none";
        }

        DownsampleStatusText.Text = _state.Downsample is { } ds
            ? ds.Scale is { } s ? $"Scale: {s:0.##}x" : $"Max: {ds.MaxWidth?.ToString() ?? "-"}x{ds.MaxHeight?.ToString() ?? "-"}"
            : "Scale: 1.0x";

        StateText.Text = _state.PlayState.ToString().ToUpperInvariant();
        StatusText.Text = _state.StatusMessage;

        StateChip.Classes.Set("accent", _state.PlayState == ScrubPlayState.Playing);
        StateChip.Classes.Set("good", _state.PlayState == ScrubPlayState.Paused);
        StateChip.Classes.Set("error", _state.PlayState == ScrubPlayState.Error);

        if (!_state.TextInputFocused)
        {
            RangeInBox.Text = _state.RangeIn is { } ri ? TimeFormat.FormatTimecode(ri) : string.Empty;
            RangeOutBox.Text = _state.RangeOut is { } ro ? TimeFormat.FormatTimecode(ro) : string.Empty;
        }
    }
}
