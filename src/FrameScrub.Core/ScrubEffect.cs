// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

namespace FrameScrub.Core;

/// <summary>Closed union of side effects emitted by <see cref="ScrubReducer.Step"/>.</summary>
public abstract record ScrubEffect
{
    private ScrubEffect() { }

    public sealed record OpenVideoDialog : ScrubEffect;
    public sealed record OpenVideo(string FilePath) : ScrubEffect;
    public sealed record Play : ScrubEffect;
    public sealed record Pause : ScrubEffect;
    public sealed record SeekToFrame(TimeSpan Position, long Seq) : ScrubEffect;
    public sealed record StepFrame(int Delta, long Seq) : ScrubEffect;
    public sealed record SetMuted(bool Muted) : ScrubEffect;
    public sealed record SetTheme(ScrubThemeMode Theme) : ScrubEffect;
    public sealed record SaveSnapshot(string? OutPath, string Format, int Quality) : ScrubEffect;
    public sealed record ExportSequence(string? OutDir, string Format, int Quality, bool WriteManifest) : ScrubEffect;
    public sealed record ExportContactSheet(string? OutPath, string Format, int Quality) : ScrubEffect;
    public sealed record Quit : ScrubEffect;
}
