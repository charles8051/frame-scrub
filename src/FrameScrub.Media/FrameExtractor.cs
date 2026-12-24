// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FrameFlow.Graph;
using FrameFlow.Media;
using FrameFlow.Player;
using FrameScrub.Core;
using FrameScrub.Core.Control;
using SkiaSharp;

namespace FrameScrub.Media;

/// <summary>Result of a single-frame snapshot export.</summary>
public sealed record SnapshotResult(
    string OutPath,
    TimeSpan Timestamp,
    int OutputWidth,
    int OutputHeight,
    long ByteSize);

/// <summary>Options for multi-frame sampling and optional contact-sheet export.</summary>
public sealed record SampleOptions(
    string VideoPath,
    string OutDir,
    TimeSpan? From = null,
    TimeSpan? To = null,
    SamplingSpec? Sampling = null,
    CropRect? Crop = null,
    DownsampleSpec? Downsample = null,
    string Format = "png",
    int Quality = 90,
    string? SheetPath = null,
    ContactSheetSpec? SheetSpec = null,
    bool WriteManifest = false);

/// <summary>Result of a multi-frame sampling run.</summary>
public sealed record SampleResult(
    string OutDir,
    ImmutableArray<SampleManifestRow> Rows,
    string? SheetPath,
    string? ManifestJsonPath,
    string? ManifestCsvPath);

/// <summary>FrameFlow-based snapshot and frame-sequence extraction engine (no external ffmpeg binary).</summary>
public static class FrameExtractor
{
    public static async Task<SnapshotResult> SnapshotAsync(
        string videoPath,
        TimeSpan at,
        string outPath,
        CropRect? crop = null,
        DownsampleSpec? downsample = null,
        string format = "png",
        int quality = 90,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outPath);

        string fullVideo = Path.GetFullPath(videoPath);
        var info = await VideoProbeService.ProbeAsync(fullVideo, cancellationToken).ConfigureAwait(false);
        var target = ScrubReducer.ClampPosition(at, info.Duration);
        var startRange = target >= info.Duration && info.Duration > TimeSpan.FromMilliseconds(200)
            ? info.Duration - TimeSpan.FromMilliseconds(200)
            : target;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sink = new SnapshotCaptureSink(target, cts);

        await using (var pass = await FrameFlowPass
            .Create(fullVideo)
            .WithRange(startRange, null)
            .WithVideoSink(sink)
            .BuildAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            try
            {
                await pass.RunToCompletionAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (sink.Captured is not null && !cancellationToken.IsCancellationRequested)
            {
                // Expected early exit once the requested frame is captured.
            }
        }

        // If target was past the final frame PTS, fall back to the last frame near EOF.
        using var frame = sink.TakeCaptured()
            ?? throw new InvalidOperationException($"No video frame could be decoded near {TimeFormat.FormatCompact(target)}.");

        using var processed = FrameProcessing.CropAndScale(frame, crop, downsample);
        string fullOut = Path.GetFullPath(outPath);
        long bytes = FrameProcessing.SaveToFile(processed.Bitmap, fullOut, format, quality);

        return new SnapshotResult(
            OutPath: fullOut,
            Timestamp: frame.Pts,
            OutputWidth: processed.OutputWidth,
            OutputHeight: processed.OutputHeight,
            ByteSize: bytes);
    }

    public static async Task<SampleResult> SampleAsync(SampleOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.VideoPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutDir);

        string fullVideo = Path.GetFullPath(options.VideoPath);
        string fullOutDir = Path.GetFullPath(options.OutDir);
        Directory.CreateDirectory(fullOutDir);

        var info = await VideoProbeService.ProbeAsync(fullVideo, cancellationToken).ConfigureAwait(false);
        var start = ScrubReducer.ClampPosition(options.From ?? TimeSpan.Zero, info.Duration);
        var end = ScrubReducer.ClampPosition(options.To ?? info.Duration, info.Duration);
        if (end < start)
            end = start;

        var sampling = options.Sampling ?? new SamplingSpec(SamplingMode.Fps, 1.0);
        var validationError = sampling.Validate();
        if (validationError is not null)
            throw new ArgumentException(validationError, nameof(options));

        var targets = FrameSamplePlan.Build(start, end, sampling, info.FrameRate);
        string ext = FrameProcessing.NormalizeExtension(options.Format);
        bool keepForSheet = !string.IsNullOrWhiteSpace(options.SheetPath);
        var sheetSpec = options.SheetSpec ?? new ContactSheetSpec();
        var sheetEntries = new List<ContactSheetEntry>();
        var rows = ImmutableArray.CreateBuilder<SampleManifestRow>();

        var sink = new SamplingSink(
            sampling,
            targets,
            options.Crop,
            options.Downsample,
            info.FrameRate,
            fullOutDir,
            ext,
            options.Quality,
            keepForSheet,
            sheetEntries,
            rows);

        TimeSpan? endExclusive = end < info.Duration ? end + TimeSpan.FromMilliseconds(50) : null;
        await using (var pass = await FrameFlowPass
            .Create(fullVideo)
            .WithRange(start, endExclusive)
            .WithVideoSink(sink)
            .BuildAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            await pass.RunToCompletionAsync(cancellationToken).ConfigureAwait(false);
        }

        string? sheetFullPath = null;
        if (keepForSheet && sheetEntries.Count > 0)
        {
            try
            {
                using var sheetBitmap = FrameProcessing.RenderContactSheet(sheetEntries, sheetSpec);
                sheetFullPath = Path.GetFullPath(options.SheetPath!);
                string sheetFormat = Path.GetExtension(sheetFullPath);
                if (string.IsNullOrWhiteSpace(sheetFormat))
                    sheetFormat = options.Format;
                FrameProcessing.SaveToFile(sheetBitmap, sheetFullPath, sheetFormat, options.Quality);
            }
            finally
            {
                foreach (var entry in sheetEntries)
                    entry.Bitmap.Dispose();
            }
        }
        else
        {
            foreach (var entry in sheetEntries)
                entry.Bitmap.Dispose();
        }

        var finalRows = rows.ToImmutable();
        string? jsonPath = null;
        string? csvPath = null;
        if (options.WriteManifest)
        {
            jsonPath = Path.Combine(fullOutDir, "manifest.json");
            var json = JsonSerializer.Serialize(finalRows, PrettyJsonContext.Default.ImmutableArraySampleManifestRow);
            await File.WriteAllTextAsync(jsonPath, json, cancellationToken).ConfigureAwait(false);

            csvPath = Path.Combine(fullOutDir, "manifest.csv");
            await File.WriteAllTextAsync(csvPath, BuildCsv(finalRows), cancellationToken).ConfigureAwait(false);
        }

        return new SampleResult(fullOutDir, finalRows, sheetFullPath, jsonPath, csvPath);
    }

    private static string BuildCsv(ImmutableArray<SampleManifestRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("index,file_name,timestamp_seconds,timecode,estimated_frame_index,source_width,source_height,cropped_width,cropped_height,output_width,output_height");
        foreach (var r in rows)
        {
            sb.Append(r.Index.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.FileName).Append(',')
              .Append(r.TimestampSeconds.ToString("0.######", CultureInfo.InvariantCulture)).Append(',')
              .Append(r.Timecode).Append(',')
              .Append(r.EstimatedFrameIndex?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
              .Append(r.SourceWidth.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.SourceHeight.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.CroppedWidth.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.CroppedHeight.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.OutputWidth.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.OutputHeight.ToString(CultureInfo.InvariantCulture))
              .AppendLine();
        }
        return sb.ToString();
    }

    private sealed class SnapshotCaptureSink(TimeSpan target, CancellationTokenSource cancelOnCapture) : IVideoSink
    {
        private IVideoFrame? _captured;
        private bool _done;

        public IVideoFrame? Captured => _captured;
        public FrameMemoryDomains AcceptedDomains => FrameMemoryDomains.Cpu;
        public int? MaxHeldFrames => 1;

        public ValueTask OnFormatChangedAsync(VideoFormatInfo format, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask PresentAsync(IVideoFrame frame, CancellationToken ct)
        {
            if (_done)
            {
                frame.Dispose();
                return ValueTask.CompletedTask;
            }

            _captured?.Dispose();
            _captured = frame;

            if (frame.Pts >= target - TimeSpan.FromMilliseconds(2))
            {
                _done = true;
                cancelOnCapture.Cancel();
            }

            return ValueTask.CompletedTask;
        }

        public IVideoFrame? TakeCaptured()
        {
            var f = _captured;
            _captured = null;
            return f;
        }

        public ValueTask DisposeAsync()
        {
            _captured?.Dispose();
            _captured = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SamplingSink(
        SamplingSpec spec,
        ImmutableArray<SampleTarget> targets,
        CropRect? crop,
        DownsampleSpec? downsample,
        double fps,
        string outDir,
        string ext,
        int quality,
        bool keepForSheet,
        List<ContactSheetEntry> sheetEntries,
        ImmutableArray<SampleManifestRow>.Builder rows) : IVideoSink
    {
        private int _decodedIndex;
        private int _targetCursor;
        private int _savedCount;

        public FrameMemoryDomains AcceptedDomains => FrameMemoryDomains.Cpu;
        public int? MaxHeldFrames => 1;

        public ValueTask OnFormatChangedAsync(VideoFormatInfo format, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask PresentAsync(IVideoFrame frame, CancellationToken ct)
        {
            try
            {
                int currentIdx = _decodedIndex++;
                bool shouldCapture;

                if (spec.Mode == SamplingMode.EveryFrames)
                {
                    int every = Math.Max(1, (int)Math.Round(spec.Value));
                    shouldCapture = (currentIdx % every) == 0;
                }
                else
                {
                    shouldCapture = false;
                    while (_targetCursor < targets.Length && frame.Pts >= targets[_targetCursor].Timestamp - TimeSpan.FromMilliseconds(1))
                    {
                        shouldCapture = true;
                        _targetCursor++;
                    }
                }

                if (!shouldCapture)
                    return ValueTask.CompletedTask;

                using var processed = FrameProcessing.CropAndScale(frame, crop, downsample);
                int sampleIdx = _savedCount++;
                string fileName = $"frame_{sampleIdx:00000}.{ext}";
                string filePath = Path.Combine(outDir, fileName);
                FrameProcessing.SaveToFile(processed.Bitmap, filePath, ext, quality);

                if (keepForSheet)
                {
                    var copy = processed.Bitmap.Copy();
                    if (copy is not null)
                        sheetEntries.Add(new ContactSheetEntry(sampleIdx, frame.Pts, copy));
                }

                rows.Add(new SampleManifestRow(
                    Index: sampleIdx,
                    FileName: fileName,
                    TimestampSeconds: frame.Pts.TotalSeconds,
                    Timecode: TimeFormat.FormatTimecode(frame.Pts),
                    EstimatedFrameIndex: TimeFormat.EstimateFrameIndex(frame.Pts, fps),
                    SourceWidth: processed.SourceWidth,
                    SourceHeight: processed.SourceHeight,
                    CroppedWidth: processed.CroppedWidth,
                    CroppedHeight: processed.CroppedHeight,
                    OutputWidth: processed.OutputWidth,
                    OutputHeight: processed.OutputHeight));
            }
            finally
            {
                frame.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
