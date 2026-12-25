// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Immutable;

namespace FrameScrub.Core;

/// <summary>Result of one pure reducer transition.</summary>
public readonly record struct ScrubStepResult(ScrubState State, ImmutableArray<ScrubEffect> Effects)
{
    public static ScrubStepResult Stay(ScrubState state) => new(state, ImmutableArray<ScrubEffect>.Empty);
    public static ScrubStepResult Emit(ScrubState state, params ScrubEffect[] effects) => new(state, [.. effects]);
}

/// <summary>
/// Pure state machine for frame-scrub: <c>Step(state, input) -> (state, effects)</c>.
/// No IO, no clocks, no threads, no UI framework dependencies.
/// </summary>
public static class ScrubReducer
{
    public static ScrubStepResult Step(ScrubState state, ScrubInput input)
    {
        switch (input)
        {
            case ScrubInput.RequestOpenDialog:
                return ScrubStepResult.Emit(state, new ScrubEffect.OpenVideoDialog());

            case ScrubInput.RequestOpenPath open:
                if (string.IsNullOrWhiteSpace(open.FilePath))
                    return ScrubStepResult.Stay(state with { StatusMessage = "No file path provided" });
                return ScrubStepResult.Emit(
                    state with { StatusMessage = $"Opening {open.FilePath}" },
                    new ScrubEffect.OpenVideo(open.FilePath));

            case ScrubInput.VideoLoaded loaded:
            {
                var v = loaded.Video;
                return ScrubStepResult.Stay(state with
                {
                    Video = v,
                    PlayState = ScrubPlayState.Paused,
                    Position = TimeSpan.Zero,
                    CurrentFrameIndex = v.FrameRate > 0 ? 0 : null,
                    RangeIn = null,
                    RangeOut = null,
                    Crop = null,
                    CropMode = false,
                    Moves = MoveQueue.Empty,
                    StatusMessage = $"Loaded {v.Width}x{v.Height} @ {v.FrameRate:0.###} fps",
                });
            }

            case ScrubInput.VideoClosed:
                return ScrubStepResult.Stay(state with
                {
                    Video = null,
                    PlayState = ScrubPlayState.Empty,
                    Position = TimeSpan.Zero,
                    CurrentFrameIndex = null,
                    RangeIn = null,
                    RangeOut = null,
                    Crop = null,
                    CropMode = false,
                    Moves = MoveQueue.Empty,
                    StatusMessage = "No video loaded",
                });

            case ScrubInput.VideoFailed failed:
                return ScrubStepResult.Stay(state with
                {
                    PlayState = ScrubPlayState.Error,
                    Moves = MoveQueue.Empty,
                    StatusMessage = failed.Message,
                });

            case ScrubInput.Play:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                return ScrubStepResult.Emit(
                    state with { PlayState = ScrubPlayState.Playing, Moves = MoveQueue.Empty, StatusMessage = "Playing" },
                    new ScrubEffect.Play());

            case ScrubInput.Pause:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                return ScrubStepResult.Emit(
                    state with { PlayState = ScrubPlayState.Paused, StatusMessage = "Paused" },
                    new ScrubEffect.Pause());

            case ScrubInput.TogglePlayPause:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                if (state.PlayState == ScrubPlayState.Playing)
                {
                    return ScrubStepResult.Emit(
                        state with { PlayState = ScrubPlayState.Paused, StatusMessage = "Paused" },
                        new ScrubEffect.Pause());
                }
                return ScrubStepResult.Emit(
                    state with { PlayState = ScrubPlayState.Playing, Moves = MoveQueue.Empty, StatusMessage = "Playing" },
                    new ScrubEffect.Play());

            case ScrubInput.Seek seek:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });

                var target = ClampPosition(seek.Position, state.Video!.Duration);
                return StartMove(
                    state with
                    {
                        Position = target,
                        CurrentFrameIndex = TimeFormat.FrameIndexAt(target, state.Video.FrameRate),
                        Moves = state.PendingMoves.Seek(target),
                        PlayState = seek.PauseFirst ? ScrubPlayState.Paused : state.PlayState,
                        StatusMessage = $"Seeking {TimeFormat.FormatCompact(target)}",
                    },
                    pauseFirst: seek.PauseFirst && state.PlayState == ScrubPlayState.Playing);
            }

            // When the player had kept the last frame of a drag, a Play has to decode first. One plain seek to
            // the same place readies it.
            case ScrubInput.EndScrub end:
                if (!state.HasVideo || state.PlayState == ScrubPlayState.Playing)
                    return ScrubStepResult.Stay(state);
                return StartMove(state with
                {
                    Moves = state.PendingMoves.Settle(ClampPosition(end.Position, state.Video!.Duration)),
                });

            case ScrubInput.StepFrames step:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                if (step.Delta == 0)
                    return ScrubStepResult.Stay(state);
                return StartMove(
                    state with
                    {
                        Moves = state.PendingMoves.Step(step.Delta),
                        PlayState = state.PlayState == ScrubPlayState.Playing ? ScrubPlayState.Paused : state.PlayState,
                        StatusMessage = step.Delta > 0 ? $"Step +{step.Delta}f" : $"Step {step.Delta}f",
                    },
                    pauseFirst: state.PlayState == ScrubPlayState.Playing);

            case ScrubInput.MoveEnded ended:
            {
                var moves = state.PendingMoves;
                if (state.Video is not { } video || moves.Current is null || ended.Seq != moves.CurrentSeq)
                    return ScrubStepResult.Stay(state);

                var next = state with { Moves = moves.End(ended.Outcome, ended.KeptFrame) };

                // The position is already that of the seek that waits.
                if (moves.Target is null && moves.Current is not Move.Settle)
                    next = Landed(next, video, ended);
                return StartMove(next);
            }

            case ScrubInput.MoveFailed failed:
                if (state.PendingMoves.Current is null || failed.Seq != state.PendingMoves.CurrentSeq)
                    return ScrubStepResult.Stay(state);
                return ScrubStepResult.Stay(state with { Moves = MoveQueue.Empty, StatusMessage = failed.Message });

            case ScrubInput.RetryMove:
                return state.PendingMoves.Held
                    ? StartMove(state with { Moves = state.PendingMoves.Retry() })
                    : ScrubStepResult.Stay(state);

            case ScrubInput.FrameOnScreen shown:
                if (!state.HasVideo || state.IsSeeking || state.PlayState == ScrubPlayState.Playing)
                    return ScrubStepResult.Stay(state);
                return ScrubStepResult.Stay(AtFrame(state, state.Video!, shown.Position));

            case ScrubInput.PositionUpdated pos:
            {
                if (!state.HasVideo || state.IsSeeking)
                    return ScrubStepResult.Stay(state);
                var clamped = ClampPosition(pos.Position, state.Video!.Duration);
                return ScrubStepResult.Stay(state with
                {
                    Position = clamped,
                    CurrentFrameIndex = TimeFormat.FrameIndexAt(clamped, state.Video.FrameRate),
                });
            }

            case ScrubInput.PlayStateChanged changed:
                // A move pauses the player first, and until that is done the player says it plays.
                if (changed.PlayState == ScrubPlayState.Playing && state.IsSeeking)
                    return ScrubStepResult.Stay(state);
                return ScrubStepResult.Stay(state with { PlayState = changed.PlayState });

            case ScrubInput.ToggleMute:
            {
                bool next = !state.Muted;
                return ScrubStepResult.Emit(
                    state with { Muted = next, StatusMessage = next ? "Muted" : "Unmuted" },
                    new ScrubEffect.SetMuted(next));
            }

            case ScrubInput.SetMuted muted:
                return ScrubStepResult.Emit(
                    state with { Muted = muted.Muted },
                    new ScrubEffect.SetMuted(muted.Muted));

            case ScrubInput.SetRangeIn rIn:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var value = ClampPosition(rIn.Position ?? state.Position, state.Video!.Duration);
                var outVal = state.RangeOut is { } o && o < value ? value : state.RangeOut;
                return ScrubStepResult.Stay(state with
                {
                    RangeIn = value,
                    RangeOut = outVal,
                    StatusMessage = $"In {TimeFormat.FormatCompact(value)}",
                });
            }

            case ScrubInput.SetRangeOut rOut:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var value = ClampPosition(rOut.Position ?? state.Position, state.Video!.Duration);
                var inVal = state.RangeIn is { } i && i > value ? value : state.RangeIn;
                return ScrubStepResult.Stay(state with
                {
                    RangeIn = inVal,
                    RangeOut = value,
                    StatusMessage = $"Out {TimeFormat.FormatCompact(value)}",
                });
            }

            case ScrubInput.SetRange range:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var dur = state.Video!.Duration;
                TimeSpan? rIn = range.In is { } i ? ClampPosition(i, dur) : null;
                TimeSpan? rOut = range.Out is { } o ? ClampPosition(o, dur) : null;
                if (rIn is { } iv && rOut is { } ov && iv > ov)
                    (rIn, rOut) = (ov, iv);
                return ScrubStepResult.Stay(state with
                {
                    RangeIn = rIn,
                    RangeOut = rOut,
                    StatusMessage = "Range updated",
                });
            }

            case ScrubInput.ClearRange:
                return ScrubStepResult.Stay(state with
                {
                    RangeIn = null,
                    RangeOut = null,
                    StatusMessage = "Range cleared",
                });

            case ScrubInput.ToggleCropMode:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                bool next = !state.CropMode;
                return ScrubStepResult.Stay(state with
                {
                    CropMode = next,
                    StatusMessage = next ? "Crop mode on" : "Crop mode off",
                });
            }

            case ScrubInput.SetCropMode mode:
                return ScrubStepResult.Stay(state with { CropMode = state.HasVideo && mode.Enabled });

            case ScrubInput.SetCropRect rect:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var clamped = rect.Rect.ClampTo(state.Video!.Width, state.Video.Height, forceEven: state.Downsample?.ForceEven ?? false);
                if (clamped is null)
                    return ScrubStepResult.Stay(state with { StatusMessage = "Invalid crop" });
                return ScrubStepResult.Stay(state with
                {
                    Crop = clamped,
                    StatusMessage = $"Crop {clamped.Value}",
                });
            }

            case ScrubInput.SetCropCenter center:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var clamped = CropRect.Center(
                    state.Video!.Width, state.Video.Height,
                    center.Width, center.Height,
                    forceEven: state.Downsample?.ForceEven ?? false);
                if (clamped is null)
                    return ScrubStepResult.Stay(state with { StatusMessage = "Invalid center crop" });
                return ScrubStepResult.Stay(state with
                {
                    Crop = clamped,
                    StatusMessage = $"Crop {clamped.Value}",
                });
            }

            case ScrubInput.SetCropNormalized norm:
            {
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state);
                var clamped = CropRect.FromNormalized(
                    state.Video!.Width, state.Video.Height,
                    norm.X, norm.Y, norm.Width, norm.Height,
                    forceEven: state.Downsample?.ForceEven ?? false);
                if (clamped is null)
                    return ScrubStepResult.Stay(state with { StatusMessage = "Invalid normalized crop" });
                return ScrubStepResult.Stay(state with
                {
                    Crop = clamped,
                    StatusMessage = $"Crop {clamped.Value}",
                });
            }

            case ScrubInput.ClearCrop:
                return ScrubStepResult.Stay(state with
                {
                    Crop = null,
                    StatusMessage = "Crop cleared",
                });

            case ScrubInput.SetDownsample ds:
            {
                var err = ds.Spec.Validate();
                if (err is not null)
                    return ScrubStepResult.Stay(state with { StatusMessage = err });
                var effective = ds.Spec.IsIdentity ? null : ds.Spec;
                return ScrubStepResult.Stay(state with
                {
                    Downsample = effective,
                    StatusMessage = effective is null ? "Downsample cleared" : "Downsample updated",
                });
            }

            case ScrubInput.ClearDownsample:
                return ScrubStepResult.Stay(state with
                {
                    Downsample = null,
                    StatusMessage = "Downsample cleared",
                });

            case ScrubInput.SetSampling sampling:
            {
                var err = sampling.Spec.Validate();
                if (err is not null)
                    return ScrubStepResult.Stay(state with { StatusMessage = err });
                return ScrubStepResult.Stay(state with
                {
                    Sampling = sampling.Spec,
                    StatusMessage = $"Sampling {sampling.Spec.Mode} {sampling.Spec.Value:0.###}",
                });
            }

            case ScrubInput.SetContactSheet sheet:
            {
                var err = sheet.Spec.Validate();
                if (err is not null)
                    return ScrubStepResult.Stay(state with { StatusMessage = err });
                return ScrubStepResult.Stay(state with { Sheet = sheet.Spec });
            }

            case ScrubInput.RequestSnapshot snap:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                return ScrubStepResult.Emit(
                    state with { IsExporting = true, StatusMessage = "Saving snapshot..." },
                    new ScrubEffect.SaveSnapshot(snap.OutPath, snap.Format, Math.Clamp(snap.Quality, 1, 100)));

            case ScrubInput.RequestSequenceExport seq:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                return ScrubStepResult.Emit(
                    state with { IsExporting = true, StatusMessage = "Exporting sequence..." },
                    new ScrubEffect.ExportSequence(seq.OutDir, seq.Format, Math.Clamp(seq.Quality, 1, 100), seq.WriteManifest));

            case ScrubInput.RequestContactSheetExport sheet:
                if (!state.HasVideo)
                    return ScrubStepResult.Stay(state with { StatusMessage = "No video loaded" });
                return ScrubStepResult.Emit(
                    state with { IsExporting = true, StatusMessage = "Exporting contact sheet..." },
                    new ScrubEffect.ExportContactSheet(sheet.OutPath, sheet.Format, Math.Clamp(sheet.Quality, 1, 100)));

            case ScrubInput.ExportCompleted done:
                return ScrubStepResult.Stay(state with
                {
                    IsExporting = false,
                    LastExportPath = done.Path,
                    StatusMessage = done.Summary,
                });

            case ScrubInput.ExportFailed fail:
                return ScrubStepResult.Stay(state with
                {
                    IsExporting = false,
                    StatusMessage = fail.Message,
                });

            case ScrubInput.ToggleTheme:
            {
                var next = state.Theme == ScrubThemeMode.Dark ? ScrubThemeMode.Light : ScrubThemeMode.Dark;
                return ScrubStepResult.Emit(
                    state with { Theme = next },
                    new ScrubEffect.SetTheme(next));
            }

            case ScrubInput.SetTheme theme:
                return ScrubStepResult.Emit(
                    state with { Theme = theme.Theme },
                    new ScrubEffect.SetTheme(theme.Theme));

            case ScrubInput.SetTextInputFocused focused:
                return ScrubStepResult.Stay(state with { TextInputFocused = focused.Focused });

            case ScrubInput.SetHelpVisible help:
                return ScrubStepResult.Stay(state with { HelpVisible = help.Visible });

            case ScrubInput.SetModalOpen modal:
                return ScrubStepResult.Stay(state with { ModalOpen = modal.Open });

            case ScrubInput.ClearOverlay:
                if (state.ModalOpen)
                    return ScrubStepResult.Stay(state with { ModalOpen = false });
                if (state.TextInputFocused)
                    return ScrubStepResult.Stay(state with { TextInputFocused = false });
                if (state.HelpVisible)
                    return ScrubStepResult.Stay(state with { HelpVisible = false });
                if (state.CropMode)
                    return ScrubStepResult.Stay(state with { CropMode = false, StatusMessage = "Crop mode off" });
                return ScrubStepResult.Stay(state);

            case ScrubInput.RequestQuit:
                return ScrubStepResult.Emit(state, new ScrubEffect.Quit());

            default:
                return ScrubStepResult.Stay(state);
        }
    }

    /// <summary>Sends the next move that waits, when none is under way.</summary>
    private static ScrubStepResult StartMove(ScrubState state, bool pauseFirst = false)
    {
        long seq = state.LastRequestSeq + 1;
        var (moves, started) = state.PendingMoves.Start(seq);
        var next = state with { Moves = moves, LastRequestSeq = started is null ? state.LastRequestSeq : seq };

        var effects = ImmutableArray.CreateBuilder<ScrubEffect>();
        if (pauseFirst)
            effects.Add(new ScrubEffect.Pause());
        switch (started)
        {
            case Move.Seek seek:
                effects.Add(new ScrubEffect.SeekToFrame(seek.Position, seq));
                break;
            case Move.Step step:
                effects.Add(new ScrubEffect.StepFrame(step.Direction, seq));
                break;
            case Move.Settle settle:
                effects.Add(new ScrubEffect.SettleAt(settle.Position, seq));
                break;
        }
        return new ScrubStepResult(next, effects.ToImmutable());
    }

    private static ScrubState Landed(ScrubState state, VideoInfo video, ScrubInput.MoveEnded ended)
    {
        switch (ended.Outcome)
        {
            case MoveOutcome.Shown when ended.Position is { } position:
            {
                var at = AtFrame(state, video, position);
                return at with
                {
                    StatusMessage = at.CurrentFrameIndex is { } frame
                        ? $"{TimeFormat.FormatCompact(at.Position)} (f{frame})"
                        : TimeFormat.FormatCompact(at.Position),
                };
            }
            case MoveOutcome.NoFrame:
                return state with { StatusMessage = $"Boundary ({TimeFormat.FormatCompact(state.Position)})" };
            default:
                return state;
        }
    }

    private static ScrubState AtFrame(ScrubState state, VideoInfo video, TimeSpan frameTime)
    {
        var position = ClampPosition(frameTime, video.Duration);
        return state with
        {
            Position = position,
            CurrentFrameIndex = TimeFormat.EstimateFrameIndex(position, video.FrameRate),
        };
    }

    /// <summary>Clamps a timestamp to <c>[0, duration]</c> (if duration is positive).</summary>
    public static TimeSpan ClampPosition(TimeSpan position, TimeSpan duration)
    {
        if (position < TimeSpan.Zero)
            return TimeSpan.Zero;
        if (duration > TimeSpan.Zero && position > duration)
            return duration;
        return position;
    }
}
