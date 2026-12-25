// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Immutable;
using System.Globalization;

namespace FrameScrub.Core;

/// <summary>How frames are selected across a time range.</summary>
public enum SamplingMode
{
    Fps,
    IntervalMs,
    EveryFrames,
    Count,
}

/// <summary>User or CLI specification for frame sampling.</summary>
public sealed record SamplingSpec(
    SamplingMode Mode = SamplingMode.Fps,
    double Value = 1.0)
{
    /// <summary>Validates that the sampling parameter is strictly positive and usable.</summary>
    public string? Validate()
    {
        if (!double.IsFinite(Value) || Value <= 0)
            return "Sampling value must be a positive finite number.";
        if (Mode is SamplingMode.EveryFrames or SamplingMode.Count && Value < 1.0)
            return $"{Mode} must be at least 1.";
        return null;
    }

    public static SamplingSpec ByFps(double fps) => new(SamplingMode.Fps, fps);
    public static SamplingSpec ByIntervalMs(double intervalMs) => new(SamplingMode.IntervalMs, intervalMs);
    public static SamplingSpec ByEveryFrames(int step) => new(SamplingMode.EveryFrames, step);
    public static SamplingSpec ByCount(int count) => new(SamplingMode.Count, count);
}

/// <summary>A planned sample instant or frame index.</summary>
public readonly record struct SampleTarget(int Index, TimeSpan Timestamp, long? FrameStep);

/// <summary>Pure contact-sheet configuration.</summary>
public sealed record ContactSheetSpec(
    int Columns = 4,
    int TileWidth = 320,
    int Padding = 8,
    bool BurnTimestamps = true)
{
    public string? Validate()
    {
        if (Columns <= 0)
            return "Columns must be positive.";
        if (TileWidth < 32)
            return "TileWidth must be at least 32 pixels.";
        if (Padding < 0)
            return "Padding cannot be negative.";
        return null;
    }
}

/// <summary>Pixel placement for a single contact-sheet tile.</summary>
public readonly record struct ContactSheetTile(int Index, int X, int Y, int Width, int Height);

/// <summary>Computed contact-sheet geometry and tile placements.</summary>
public sealed record ContactSheetLayout(
    int Columns,
    int Rows,
    int TileWidth,
    int TileHeight,
    int Padding,
    int LabelHeight,
    int CanvasWidth,
    int CanvasHeight,
    ImmutableArray<ContactSheetTile> Tiles);

/// <summary>Pure planner for frame sampling and contact-sheet grid layout.</summary>
public static class FrameSamplePlan
{
    /// <summary>
    /// Computes the ordered sampling targets within <c>[start, end]</c>.
    /// For <see cref="SamplingMode.EveryFrames"/>, timestamps are estimated from
    /// <paramref name="sourceFps"/> when known; exact matching uses <see cref="SampleTarget.FrameStep"/>.
    /// </summary>
    public static ImmutableArray<SampleTarget> Build(
        TimeSpan start,
        TimeSpan end,
        SamplingSpec spec,
        double sourceFps)
    {
        if (start < TimeSpan.Zero)
            start = TimeSpan.Zero;
        if (end < start)
            end = start;

        if (!double.IsFinite(spec.Value) || spec.Value <= 0)
            return ImmutableArray<SampleTarget>.Empty;

        TimeSpan span = end - start;
        var builder = ImmutableArray.CreateBuilder<SampleTarget>();

        switch (spec.Mode)
        {
            case SamplingMode.Fps:
            {
                var step = TimeSpan.FromSeconds(1.0 / spec.Value);
                if (step <= TimeSpan.Zero)
                    return ImmutableArray<SampleTarget>.Empty;
                int i = 0;
                for (var t = start; t <= end + TimeSpan.FromMilliseconds(0.5); t += step)
                {
                    var clamped = t > end ? end : t;
                    builder.Add(new SampleTarget(i++, clamped, null));
                    if (i >= 100_000)
                        break;
                }
                break;
            }

            case SamplingMode.IntervalMs:
            {
                var step = TimeSpan.FromMilliseconds(spec.Value);
                if (step <= TimeSpan.Zero)
                    return ImmutableArray<SampleTarget>.Empty;
                int i = 0;
                for (var t = start; t <= end + TimeSpan.FromMilliseconds(0.5); t += step)
                {
                    var clamped = t > end ? end : t;
                    builder.Add(new SampleTarget(i++, clamped, null));
                    if (i >= 100_000)
                        break;
                }
                break;
            }

            case SamplingMode.Count:
            {
                int count = Math.Max(1, (int)Math.Round(spec.Value));
                if (count == 1 || span == TimeSpan.Zero)
                {
                    builder.Add(new SampleTarget(0, start, null));
                }
                else
                {
                    for (int i = 0; i < count; i++)
                    {
                        double frac = (double)i / (count - 1);
                        var t = start + TimeSpan.FromTicks((long)Math.Round(span.Ticks * frac));
                        builder.Add(new SampleTarget(i, t, null));
                    }
                }
                break;
            }

            case SamplingMode.EveryFrames:
            {
                int every = Math.Max(1, (int)Math.Round(spec.Value));
                if (sourceFps > 0 && double.IsFinite(sourceFps))
                {
                    double totalFrames = span.TotalSeconds * sourceFps;
                    int maxSamples = Math.Min(100_000, Math.Max(1, (int)Math.Floor(totalFrames / every) + 1));
                    for (int i = 0; i < maxSamples; i++)
                    {
                        long frameOffset = (long)i * every;
                        var t = start + TimeSpan.FromSeconds(frameOffset / sourceFps);
                        if (t > end && i > 0)
                            break;
                        builder.Add(new SampleTarget(i, t > end ? end : t, frameOffset));
                    }
                }
                else
                {
                    // Unknown FPS: emit sentinel descriptor so the decoder counts frames directly.
                    builder.Add(new SampleTarget(0, start, every));
                }
                break;
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>Computes the pixel layout for a contact sheet of <paramref name="frameCount"/> tiles.</summary>
    public static ContactSheetLayout ComputeContactSheetLayout(
        int frameCount,
        int frameWidth,
        int frameHeight,
        ContactSheetSpec spec)
    {
        int count = Math.Max(0, frameCount);
        int cols = Math.Max(1, spec.Columns);
        int effectiveCols = count > 0 ? Math.Min(cols, count) : cols;
        int rows = count > 0 ? (int)Math.Ceiling((double)count / effectiveCols) : 1;
        int pad = Math.Max(0, spec.Padding);
        int tileW = Math.Max(32, spec.TileWidth);
        int tileH = frameWidth > 0 && frameHeight > 0
            ? Math.Max(18, (int)Math.Round((double)tileW * frameHeight / frameWidth))
            : Math.Max(18, tileW * 9 / 16);
        int labelH = spec.BurnTimestamps ? 20 : 0;

        int canvasW = pad + effectiveCols * (tileW + pad);
        int canvasH = pad + rows * (tileH + labelH + pad);

        var tiles = ImmutableArray.CreateBuilder<ContactSheetTile>(count);
        for (int i = 0; i < count; i++)
        {
            int col = i % effectiveCols;
            int row = i / effectiveCols;
            int x = pad + col * (tileW + pad);
            int y = pad + row * (tileH + labelH + pad);
            tiles.Add(new ContactSheetTile(i, x, y, tileW, tileH));
        }

        return new ContactSheetLayout(
            Columns: effectiveCols,
            Rows: rows,
            TileWidth: tileW,
            TileHeight: tileH,
            Padding: pad,
            LabelHeight: labelH,
            CanvasWidth: canvasW,
            CanvasHeight: canvasH,
            Tiles: tiles.MoveToImmutable());
    }
}

/// <summary>Pure timecode and frame-index formatting/parsing helpers.</summary>
public static class TimeFormat
{
    /// <summary>Formats a timestamp as <c>HH:MM:SS.mmm</c>.</summary>
    public static string FormatTimecode(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
            ts = TimeSpan.Zero;
        int totalHours = (int)Math.Floor(ts.TotalHours);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{totalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}");
    }

    /// <summary>Formats a compact timestamp (<c>MM:SS.mmm</c> or <c>HH:MM:SS.mmm</c>).</summary>
    public static string FormatCompact(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
            ts = TimeSpan.Zero;
        int totalHours = (int)Math.Floor(ts.TotalHours);
        return totalHours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{totalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}")
            : string.Create(CultureInfo.InvariantCulture, $"{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}");
    }

    /// <summary>
    /// Parses a time or frame specification:
    /// <list type="bullet">
    ///   <item><c>f120</c> or <c>F120</c>: frame index (converted using <paramref name="fps"/>).</item>
    ///   <item><c>500ms</c>: milliseconds.</item>
    ///   <item><c>12.5</c> or <c>12.5s</c>: seconds.</item>
    ///   <item><c>01:02.500</c> or <c>00:01:02.500</c>: clock timecode.</item>
    /// </list>
    /// </summary>
    public static bool TryParseTimeSpec(string? text, double fps, out TimeSpan result, out long? frameIndex)
    {
        result = TimeSpan.Zero;
        frameIndex = null;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string s = text.Trim();
        var culture = CultureInfo.InvariantCulture;

        // Frame index: f120
        if ((s.StartsWith('f') || s.StartsWith('F')) && long.TryParse(s[1..], NumberStyles.Integer, culture, out long idx) && idx >= 0)
        {
            if (fps <= 0 || !double.IsFinite(fps))
                return false;
            frameIndex = idx;
            result = TimeSpan.FromSeconds(idx / fps);
            return true;
        }

        // Milliseconds: 250ms
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase)
            && double.TryParse(s[..^2], NumberStyles.Float, culture, out double ms)
            && double.IsFinite(ms)
            && ms >= 0)
        {
            result = TimeSpan.FromMilliseconds(ms);
            return true;
        }

        // Seconds with optional 's' suffix
        string secPart = s.EndsWith('s') || s.EndsWith('S') ? s[..^1] : s;
        if (double.TryParse(secPart, NumberStyles.Float, culture, out double seconds)
            && double.IsFinite(seconds)
            && seconds >= 0)
        {
            result = TimeSpan.FromSeconds(seconds);
            return true;
        }

        // Clock timecode: MM:SS(.fff) or HH:MM:SS(.fff)
        if (s.Contains(':'))
        {
            var parts = s.Split(':');
            if (parts.Length == 2
                && int.TryParse(parts[0], NumberStyles.Integer, culture, out int m2)
                && double.TryParse(parts[1], NumberStyles.Float, culture, out double s2)
                && m2 >= 0 && s2 >= 0 && double.IsFinite(s2))
            {
                result = TimeSpan.FromMinutes(m2) + TimeSpan.FromSeconds(s2);
                return true;
            }
            if (parts.Length == 3
                && int.TryParse(parts[0], NumberStyles.Integer, culture, out int h3)
                && int.TryParse(parts[1], NumberStyles.Integer, culture, out int m3)
                && double.TryParse(parts[2], NumberStyles.Float, culture, out double s3)
                && h3 >= 0 && m3 >= 0 && s3 >= 0 && double.IsFinite(s3))
            {
                result = TimeSpan.FromHours(h3) + TimeSpan.FromMinutes(m3) + TimeSpan.FromSeconds(s3);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The middle of a frame's time on screen. A seek shows the last frame at or before its target, and a
    /// frame's own time is rounded in the file, so a seek to that time can show the frame before.
    /// </summary>
    public static TimeSpan MiddleOfFrame(long frame, double fps) => TimeSpan.FromSeconds((frame + 0.5) / fps);

    /// <summary>
    /// The frame a seek to this position shows. Containers round frame times, down to a millisecond in some,
    /// so a position just short of a frame counts as that frame.
    /// </summary>
    public static long? FrameIndexAt(TimeSpan position, double fps)
    {
        if (fps <= 0 || !double.IsFinite(fps))
            return null;
        return position <= TimeSpan.Zero ? 0 : (long)Math.Floor(position.TotalSeconds * fps + 0.05);
    }

    /// <summary>
    /// The time to read out for a player that has stopped playing: that of the frame on screen. The picture can
    /// trail the clock by some tenths of a second when decoding is slow. When it is further off, the video has
    /// ended before the sound, and the position is used.
    /// </summary>
    public static TimeSpan StoppedAt(TimeSpan position, TimeSpan? onScreen, double fps)
    {
        double tolerance = Math.Max(1, fps > 0 && double.IsFinite(fps) ? 1.5 / fps : 0);
        return onScreen is { } frame && Math.Abs((frame - position).TotalSeconds) <= tolerance ? frame : position;
    }

    /// <summary>Estimates the 0-based index of a frame from its own timestamp and FPS.</summary>
    public static long? EstimateFrameIndex(TimeSpan pts, double fps)
    {
        if (fps <= 0 || !double.IsFinite(fps))
            return null;
        if (pts <= TimeSpan.Zero)
            return 0;
        return (long)Math.Round(pts.TotalSeconds * fps);
    }
}
