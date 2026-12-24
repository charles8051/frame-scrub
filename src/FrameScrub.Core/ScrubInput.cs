// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

namespace FrameScrub.Core;

/// <summary>Closed union of inputs consumed by <see cref="ScrubReducer.Step"/>.</summary>
public abstract record ScrubInput
{
    private ScrubInput() { }

    // Media lifecycle
    public sealed record RequestOpenDialog : ScrubInput;
    public sealed record RequestOpenPath(string FilePath) : ScrubInput;
    public sealed record VideoLoaded(VideoInfo Video) : ScrubInput;
    public sealed record VideoClosed : ScrubInput;
    public sealed record VideoFailed(string Message) : ScrubInput;

    // Transport
    public sealed record Play : ScrubInput;
    public sealed record Pause : ScrubInput;
    public sealed record TogglePlayPause : ScrubInput;
    public sealed record Seek(TimeSpan Position, long Seq = 0, bool PauseFirst = false) : ScrubInput;
    public sealed record SeekLanded(TimeSpan Position, long? FrameIndex, long Seq = 0, string Outcome = "Shown") : ScrubInput;
    public sealed record StepFrames(int Delta) : ScrubInput;
    public sealed record PositionUpdated(TimeSpan Position) : ScrubInput;
    public sealed record PlayStateChanged(ScrubPlayState PlayState) : ScrubInput;
    public sealed record ToggleMute : ScrubInput;
    public sealed record SetMuted(bool Muted) : ScrubInput;

    // Range
    public sealed record SetRangeIn(TimeSpan? Position = null) : ScrubInput;
    public sealed record SetRangeOut(TimeSpan? Position = null) : ScrubInput;
    public sealed record SetRange(TimeSpan? In, TimeSpan? Out) : ScrubInput;
    public sealed record ClearRange : ScrubInput;

    // Crop
    public sealed record ToggleCropMode : ScrubInput;
    public sealed record SetCropMode(bool Enabled) : ScrubInput;
    public sealed record SetCropRect(CropRect Rect) : ScrubInput;
    public sealed record SetCropCenter(int Width, int Height) : ScrubInput;
    public sealed record SetCropNormalized(double X, double Y, double Width, double Height) : ScrubInput;
    public sealed record ClearCrop : ScrubInput;

    // Downsample
    public sealed record SetDownsample(DownsampleSpec Spec) : ScrubInput;
    public sealed record ClearDownsample : ScrubInput;

    // Sampling & contact sheet
    public sealed record SetSampling(SamplingSpec Spec) : ScrubInput;
    public sealed record SetContactSheet(ContactSheetSpec Spec) : ScrubInput;

    // Exports
    public sealed record RequestSnapshot(string? OutPath = null, string Format = "png", int Quality = 90) : ScrubInput;
    public sealed record RequestSequenceExport(string? OutDir = null, string Format = "png", int Quality = 90, bool WriteManifest = true) : ScrubInput;
    public sealed record RequestContactSheetExport(string? OutPath = null, string Format = "png", int Quality = 90) : ScrubInput;
    public sealed record ExportCompleted(string Path, string Summary) : ScrubInput;
    public sealed record ExportFailed(string Message) : ScrubInput;

    // UI / overlays
    public sealed record ToggleTheme : ScrubInput;
    public sealed record SetTheme(ScrubThemeMode Theme) : ScrubInput;
    public sealed record SetTextInputFocused(bool Focused) : ScrubInput;
    public sealed record SetHelpVisible(bool Visible) : ScrubInput;
    public sealed record SetModalOpen(bool Open) : ScrubInput;
    public sealed record ClearOverlay : ScrubInput;
    public sealed record RequestQuit : ScrubInput;
}
