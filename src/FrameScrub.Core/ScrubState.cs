// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

namespace FrameScrub.Core;

/// <summary>Theme variant preference.</summary>
public enum ScrubThemeMode
{
    Dark,
    Light,
}

/// <summary>High-level playback status mirrored from the transport shell.</summary>
public enum ScrubPlayState
{
    Empty,
    Ready,
    Playing,
    Paused,
    Ended,
    Error,
}

/// <summary>Active UI overlay / input scope.</summary>
public enum ScrubOverlay
{
    None,
    TextInput,
    CropMode,
    HelpOverlay,
    ModalDialog,
}

/// <summary>Immutable metadata snapshot for the loaded video.</summary>
public sealed record VideoInfo(
    string FilePath,
    string ContainerName,
    string CodecName,
    int Width,
    int Height,
    double FrameRate,
    TimeSpan Duration,
    bool HasAudio,
    int AudioSampleRate = 0,
    int AudioChannels = 0);

/// <summary>Immutable root state for the pure frame-scrub reducer.</summary>
public sealed record ScrubState(
    VideoInfo? Video = null,
    ScrubPlayState PlayState = ScrubPlayState.Empty,
    TimeSpan Position = default,
    long? CurrentFrameIndex = null,
    TimeSpan? RangeIn = null,
    TimeSpan? RangeOut = null,
    CropRect? Crop = null,
    DownsampleSpec? Downsample = null,
    SamplingSpec? Sampling = null,
    ContactSheetSpec? Sheet = null,
    bool CropMode = false,
    bool TextInputFocused = false,
    bool HelpVisible = false,
    bool ModalOpen = false,
    bool Muted = false,
    ScrubThemeMode Theme = ScrubThemeMode.Dark,
    bool IsExporting = false,
    string StatusMessage = "No video loaded",
    string? LastExportPath = null,
    long LastRequestSeq = 0,
    MoveQueue? Moves = null)
{
    public static ScrubState Initial { get; } = new(
        Sampling: new SamplingSpec(SamplingMode.Fps, 1.0),
        Sheet: new ContactSheetSpec(Columns: 4, TileWidth: 320, Padding: 8, BurnTimestamps: true));

    public SamplingSpec EffectiveSampling => Sampling ?? new SamplingSpec(SamplingMode.Fps, 1.0);
    public ContactSheetSpec EffectiveSheet => Sheet ?? new ContactSheetSpec();
    public bool HasVideo => Video is not null;

    /// <summary>What the player still has to show.</summary>
    public MoveQueue PendingMoves => Moves ?? MoveQueue.Empty;

    /// <summary>Whether the frame that was asked for is still to come.</summary>
    public bool IsSeeking => !PendingMoves.IsIdle;
    public TimeSpan EffectiveRangeStart => RangeIn ?? TimeSpan.Zero;
    public TimeSpan EffectiveRangeEnd => RangeOut ?? (Video?.Duration ?? TimeSpan.Zero);

    public PixelSize EffectiveOutputSize => Video is { } v
        ? FrameGeometry.ComputeOutputSize(v.Width, v.Height, Crop, Downsample)
        : new PixelSize(0, 0);
}
