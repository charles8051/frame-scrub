// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

namespace FrameScrub.Core.Control;

/// <summary>Result of planning a live-control request against pure <see cref="ScrubState"/>.</summary>
public abstract record ControlPlan
{
    private ControlPlan() { }

    /// <summary>Immediate pure response with no shell mutation needed.</summary>
    public sealed record Immediate(ControlResponse Response) : ControlPlan;

    /// <summary>Dispatch a pure reducer input and optionally wait for an async frame landing.</summary>
    public sealed record DispatchInput(ScrubInput Input, bool WaitForLanding = false) : ControlPlan;

    /// <summary>Execute a media open directly in the shell.</summary>
    public sealed record OpenVideo(string FilePath) : ControlPlan;

    /// <summary>Execute a snapshot capture in the shell.</summary>
    public sealed record TakeSnapshot(ControlRequest.Snapshot Request) : ControlPlan;

    /// <summary>Execute a multi-frame sample / contact-sheet export in the shell.</summary>
    public sealed record RunSample(ControlRequest.Sample Request) : ControlPlan;

    /// <summary>Close the live window cleanly.</summary>
    public sealed record CloseWindow : ControlPlan;
}

/// <summary>Total pure planner converting <see cref="ControlRequest"/> into responses or shell plans.</summary>
public static class ControlHandler
{
    public static ControlStatusDto BuildStatus(ScrubState state, int pid, int window)
    {
        var outSize = state.EffectiveOutputSize;
        return new ControlStatusDto(
            Pid: pid,
            Window: window,
            Video: state.Video is { } v ? VideoInfoDto.FromInfo(v) : null,
            PlayState: state.PlayState.ToString().ToLowerInvariant(),
            PositionSeconds: state.Position.TotalSeconds,
            FrameIndex: state.CurrentFrameIndex,
            RangeInSeconds: state.RangeIn?.TotalSeconds,
            RangeOutSeconds: state.RangeOut?.TotalSeconds,
            Crop: state.Crop is { } c ? CropDto.FromRect(c) : null,
            Downsample: state.Downsample is { } d ? DownsampleDto.FromSpec(d) : null,
            OutputWidth: outSize.Width,
            OutputHeight: outSize.Height,
            Muted: state.Muted,
            CropMode: state.CropMode,
            StatusMessage: state.StatusMessage);
    }

    public static ControlPlan Plan(ScrubState state, ControlRequest request, int pid, int window)
    {
        switch (request)
        {
            case ControlRequest.Status:
                return new ControlPlan.Immediate(new ControlResponse.StatusOk(BuildStatus(state, pid, window)));

            case ControlRequest.Open open:
                if (string.IsNullOrWhiteSpace(open.Path))
                    return Error(ControlErrors.RequestInvalid, "Open path cannot be empty.");
                return new ControlPlan.OpenVideo(open.Path);

            case ControlRequest.Seek seek:
            {
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");

                TimeSpan target;
                if (seek.TimeSpec is not null)
                {
                    if (!TimeFormat.TryParseTimeSpec(seek.TimeSpec, state.Video!.FrameRate, out target, out long? frame))
                        return Error(ControlErrors.RequestInvalid, $"Invalid time specification '{seek.TimeSpec}'.");
                    if (frame is { } index)
                        target = TimeFormat.MiddleOfFrame(index, state.Video.FrameRate);
                }
                else if (seek.Seconds is { } sec && double.IsFinite(sec) && sec >= 0)
                {
                    target = TimeSpan.FromSeconds(sec);
                }
                else
                {
                    return Error(ControlErrors.RequestInvalid, "Seek requires a valid timeSpec or non-negative seconds.");
                }

                return new ControlPlan.DispatchInput(new ScrubInput.Seek(target, PauseFirst: true), WaitForLanding: true);
            }

            case ControlRequest.Step step:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (step.Delta == 0)
                    return Error(ControlErrors.RequestInvalid, "Step delta cannot be zero.");
                return new ControlPlan.DispatchInput(new ScrubInput.StepFrames(step.Delta), WaitForLanding: true);

            case ControlRequest.Play:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                return new ControlPlan.DispatchInput(new ScrubInput.Play());

            case ControlRequest.Pause:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                return new ControlPlan.DispatchInput(new ScrubInput.Pause());

            case ControlRequest.RangeSet rs:
            {
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");

                double fps = state.Video!.FrameRate;
                TimeSpan? inVal = rs.InSeconds is { } iSec && double.IsFinite(iSec) && iSec >= 0
                    ? TimeSpan.FromSeconds(iSec)
                    : null;
                TimeSpan? outVal = rs.OutSeconds is { } oSec && double.IsFinite(oSec) && oSec >= 0
                    ? TimeSpan.FromSeconds(oSec)
                    : null;

                if (rs.InSpec is not null)
                {
                    if (!TimeFormat.TryParseTimeSpec(rs.InSpec, fps, out var parsedIn, out _))
                        return Error(ControlErrors.RequestInvalid, $"Invalid range in '{rs.InSpec}'.");
                    inVal = parsedIn;
                }
                if (rs.OutSpec is not null)
                {
                    if (!TimeFormat.TryParseTimeSpec(rs.OutSpec, fps, out var parsedOut, out _))
                        return Error(ControlErrors.RequestInvalid, $"Invalid range out '{rs.OutSpec}'.");
                    outVal = parsedOut;
                }
                if (inVal is null && outVal is null)
                    return Error(ControlErrors.RequestInvalid, "range.set requires at least one bound.");

                return new ControlPlan.DispatchInput(new ScrubInput.SetRange(inVal ?? state.RangeIn, outVal ?? state.RangeOut));
            }

            case ControlRequest.RangeClear:
                return new ControlPlan.DispatchInput(new ScrubInput.ClearRange());

            case ControlRequest.CropSet cs:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (cs.Width <= 0 || cs.Height <= 0)
                    return Error(ControlErrors.RequestInvalid, "Crop width and height must be positive.");
                return new ControlPlan.DispatchInput(new ScrubInput.SetCropRect(new CropRect(cs.X, cs.Y, cs.Width, cs.Height)));

            case ControlRequest.CropCenter cc:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (cc.Width <= 0 || cc.Height <= 0)
                    return Error(ControlErrors.RequestInvalid, "Center crop dimensions must be positive.");
                return new ControlPlan.DispatchInput(new ScrubInput.SetCropCenter(cc.Width, cc.Height));

            case ControlRequest.CropNorm cn:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (!double.IsFinite(cn.X) || !double.IsFinite(cn.Y) || !double.IsFinite(cn.Width) || !double.IsFinite(cn.Height)
                    || cn.Width <= 0 || cn.Height <= 0)
                    return Error(ControlErrors.RequestInvalid, "Normalized crop requires finite values and positive width/height.");
                return new ControlPlan.DispatchInput(new ScrubInput.SetCropNormalized(cn.X, cn.Y, cn.Width, cn.Height));

            case ControlRequest.CropClear:
                return new ControlPlan.DispatchInput(new ScrubInput.ClearCrop());

            case ControlRequest.DownsampleScale ds:
            {
                var spec = DownsampleSpec.FromScale(ds.Scale);
                var err = spec.Validate();
                if (err is not null)
                    return Error(ControlErrors.RequestInvalid, err);
                return new ControlPlan.DispatchInput(new ScrubInput.SetDownsample(spec));
            }

            case ControlRequest.DownsampleMax dm:
            {
                if (dm.MaxWidth is null && dm.MaxHeight is null)
                    return Error(ControlErrors.RequestInvalid, "Provide maxWidth and/or maxHeight.");
                var spec = DownsampleSpec.FromMaxBounds(dm.MaxWidth, dm.MaxHeight);
                var err = spec.Validate();
                if (err is not null)
                    return Error(ControlErrors.RequestInvalid, err);
                return new ControlPlan.DispatchInput(new ScrubInput.SetDownsample(spec));
            }

            case ControlRequest.DownsampleClear:
                return new ControlPlan.DispatchInput(new ScrubInput.ClearDownsample());

            case ControlRequest.Snapshot snap:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (string.IsNullOrWhiteSpace(snap.OutPath))
                    return Error(ControlErrors.RequestInvalid, "Snapshot outPath cannot be empty.");
                return new ControlPlan.TakeSnapshot(snap);

            case ControlRequest.Sample sample:
                if (!state.HasVideo)
                    return Error(ControlErrors.NoVideo, "No video is loaded.");
                if (string.IsNullOrWhiteSpace(sample.OutDir))
                    return Error(ControlErrors.RequestInvalid, "Sample outDir cannot be empty.");
                return new ControlPlan.RunSample(sample);

            case ControlRequest.Quit:
                return new ControlPlan.CloseWindow();

            default:
                return Error(ControlErrors.RequestUnknownVerb, "Unsupported request verb.");
        }
    }

    private static ControlPlan.Immediate Error(string code, string message) =>
        new(ControlResponse.Error.Of(code, message));
}
