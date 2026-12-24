// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Text.Json;
using FrameScrub.Control;
using FrameScrub.Core;
using FrameScrub.Core.Control;
using FrameScrub.Media;

namespace FrameScrub.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        string verb = args[0].ToLowerInvariant();
        var rest = args[1..];
        bool jsonOutput = HasFlag(rest, "--json");

        try
        {
            return verb switch
            {
                "list" => RunList(jsonOutput),
                "status" => await RunLiveCommandAsync(rest, new ControlRequest.Status(), jsonOutput),
                "open" => await RunOpenAsync(rest, jsonOutput),
                "seek" => await RunSeekAsync(rest, jsonOutput),
                "step" => await RunStepAsync(rest, jsonOutput),
                "play" => await RunLiveCommandAsync(rest, new ControlRequest.Play(), jsonOutput),
                "pause" => await RunLiveCommandAsync(rest, new ControlRequest.Pause(), jsonOutput),
                "range" => await RunRangeAsync(rest, jsonOutput),
                "crop" => await RunCropAsync(rest, jsonOutput),
                "downsample" => await RunDownsampleAsync(rest, jsonOutput),
                "snapshot" => await RunSnapshotAsync(rest, jsonOutput),
                "sample" => await RunSampleAsync(rest, jsonOutput),
                "probe" => await RunProbeAsync(rest, jsonOutput),
                "quit" => await RunLiveCommandAsync(rest, new ControlRequest.Quit(), jsonOutput),
                _ => Fail($"Unknown command '{verb}'. Run 'frame-scrub --help' for usage."),
            };
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    private static int RunList(bool jsonOutput)
    {
        var live = ControlClient.ListLiveWindows();
        if (jsonOutput)
        {
            var payload = live.Select(ControlCodec.EncodeLiveRecord);
            Console.WriteLine("[" + string.Join(",", payload) + "]");
            return 0;
        }

        if (live.Count == 0)
        {
            Console.WriteLine("No live frame-scrub windows.");
            return 0;
        }

        foreach (var r in live)
            Console.WriteLine($"pid={r.Pid} window={r.Window} state={r.State ?? "?"} video={r.VideoPath ?? "(none)"}");
        return 0;
    }

    private static async Task<int> RunOpenAsync(string[] args, bool jsonOutput)
    {
        string? path = FirstPositional(args);
        if (string.IsNullOrWhiteSpace(path))
            return Fail("open requires a video <path>.");
        return await RunLiveCommandAsync(args, new ControlRequest.Open(Path.GetFullPath(path)), jsonOutput);
    }

    private static async Task<int> RunSeekAsync(string[] args, bool jsonOutput)
    {
        string? spec = FirstPositional(args);
        if (string.IsNullOrWhiteSpace(spec))
            return Fail("seek requires <time|fN>.");
        return await RunLiveCommandAsync(args, new ControlRequest.Seek(TimeSpec: spec), jsonOutput);
    }

    private static async Task<int> RunStepAsync(string[] args, bool jsonOutput)
    {
        string? raw = FirstPositional(args);
        int delta = 1;
        if (raw is not null && (!int.TryParse(raw.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out delta) || delta == 0))
            return Fail($"Invalid step delta '{raw}'. Use +1, -1, +N, or -N.");
        if (raw is not null && raw.StartsWith('-'))
            delta = int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
        return await RunLiveCommandAsync(args, new ControlRequest.Step(delta), jsonOutput);
    }

    private static async Task<int> RunRangeAsync(string[] args, bool jsonOutput)
    {
        if (HasFlag(args, "--clear"))
            return await RunLiveCommandAsync(args, new ControlRequest.RangeClear(), jsonOutput);

        string? inSpec = GetOption(args, "--in");
        string? outSpec = GetOption(args, "--out");
        if (inSpec is null && outSpec is null)
            return Fail("range requires --in <t>, --out <t>, or --clear.");

        return await RunLiveCommandAsync(args, new ControlRequest.RangeSet(InSpec: inSpec, OutSpec: outSpec), jsonOutput);
    }

    private static async Task<int> RunCropAsync(string[] args, bool jsonOutput)
    {
        if (HasFlag(args, "--clear"))
            return await RunLiveCommandAsync(args, new ControlRequest.CropClear(), jsonOutput);

        if (GetOption(args, "--rect") is { } rectText)
        {
            if (!CropRect.TryParseRect(rectText, out var rect))
                return Fail($"Invalid --rect '{rectText}'. Expected x,y,w,h.");
            return await RunLiveCommandAsync(args, new ControlRequest.CropSet(rect.X, rect.Y, rect.Width, rect.Height), jsonOutput);
        }

        if (GetOption(args, "--center") is { } centerText)
        {
            if (!CropRect.TryParseSize(centerText, out int w, out int h))
                return Fail($"Invalid --center '{centerText}'. Expected WxH.");
            return await RunLiveCommandAsync(args, new ControlRequest.CropCenter(w, h), jsonOutput);
        }

        if (GetOption(args, "--norm") is { } normText)
        {
            if (!CropRect.TryParseNormalized(normText, out double x, out double y, out double w, out double h))
                return Fail($"Invalid --norm '{normText}'. Expected x,y,w,h.");
            return await RunLiveCommandAsync(args, new ControlRequest.CropNorm(x, y, w, h), jsonOutput);
        }

        return Fail("crop requires --rect <x,y,w,h>, --center <w>x<h>, --norm <x,y,w,h>, or --clear.");
    }

    private static async Task<int> RunDownsampleAsync(string[] args, bool jsonOutput)
    {
        if (HasFlag(args, "--clear"))
            return await RunLiveCommandAsync(args, new ControlRequest.DownsampleClear(), jsonOutput);

        if (GetDouble(args, "--scale") is { } scale)
            return await RunLiveCommandAsync(args, new ControlRequest.DownsampleScale(scale), jsonOutput);

        int? maxW = GetInt(args, "--max-width");
        int? maxH = GetInt(args, "--max-height");
        if (maxW is not null || maxH is not null)
            return await RunLiveCommandAsync(args, new ControlRequest.DownsampleMax(maxW, maxH), jsonOutput);

        return Fail("downsample requires --scale <f>, --max-width/--max-height, or --clear.");
    }

    private static async Task<int> RunSnapshotAsync(string[] args, bool jsonOutput)
    {
        string? outPath = GetOption(args, "--out");
        if (string.IsNullOrWhiteSpace(outPath))
            return Fail("snapshot requires --out <path>.");

        string? file = GetOption(args, "--file");
        string? atSpec = GetOption(args, "--at");
        string? cropText = GetOption(args, "--crop");
        string? centerText = GetOption(args, "--center");
        string? normText = GetOption(args, "--norm");
        double? scale = GetDouble(args, "--scale");
        int? maxW = GetInt(args, "--max-width");
        int? maxH = GetInt(args, "--max-height");
        string format = GetOption(args, "--format") ?? Path.GetExtension(outPath).TrimStart('.');
        if (string.IsNullOrWhiteSpace(format))
            format = "png";
        int quality = GetInt(args, "--quality") ?? 90;

        CropDto? cropDto = null;
        if (cropText is not null)
        {
            if (!CropRect.TryParseRect(cropText, out var parsed))
                return Fail($"Invalid --crop '{cropText}'. Expected x,y,w,h.");
            cropDto = CropDto.FromRect(parsed);
        }

        if (file is null)
        {
            var req = new ControlRequest.Snapshot(
                OutPath: Path.GetFullPath(outPath),
                AtSpec: atSpec,
                Crop: cropDto,
                CenterCrop: centerText,
                NormCrop: normText,
                Scale: scale,
                MaxWidth: maxW,
                MaxHeight: maxH,
                Format: format,
                Quality: quality);
            return await RunLiveCommandAsync(args, req, jsonOutput);
        }

        string fullVideo = Path.GetFullPath(file);
        var info = await VideoProbeService.ProbeAsync(fullVideo);
        var at = TimeSpan.Zero;
        if (atSpec is not null && !TimeFormat.TryParseTimeSpec(atSpec, info.FrameRate, out at, out _))
            return Fail($"Invalid --at '{atSpec}'.");

        var crop = ResolveCrop(info, cropDto, centerText, normText);
        var ds = (scale is not null || maxW is not null || maxH is not null)
            ? new DownsampleSpec(scale, maxW, maxH, ForceEven: true)
            : null;
        var res = await FrameExtractor.SnapshotAsync(fullVideo, at, Path.GetFullPath(outPath), crop, ds, format, quality);

        var resp = new ControlResponse.SnapshotOk(
            res.OutPath,
            res.Timestamp.TotalSeconds,
            TimeFormat.FormatTimecode(res.Timestamp),
            res.OutputWidth,
            res.OutputHeight,
            res.ByteSize);
        PrintResponse(resp, jsonOutput);
        return 0;
    }

    private static async Task<int> RunSampleAsync(string[] args, bool jsonOutput)
    {
        string? outDir = GetOption(args, "--dir");
        if (string.IsNullOrWhiteSpace(outDir))
            return Fail("sample requires --dir <dir>.");

        string? file = GetOption(args, "--file");
        string? fromSpec = GetOption(args, "--from");
        string? toSpec = GetOption(args, "--to");
        double? fps = GetDouble(args, "--fps");
        double? intervalMs = GetDouble(args, "--interval-ms");
        int? everyFrames = GetInt(args, "--every-frames");
        int? count = GetInt(args, "--count");

        if (fps is null && intervalMs is null && everyFrames is null && count is null)
            return Fail("sample requires one of --fps, --interval-ms, --every-frames, or --count.");

        string? cropText = GetOption(args, "--crop");
        string? centerText = GetOption(args, "--center");
        string? normText = GetOption(args, "--norm");
        double? scale = GetDouble(args, "--scale");
        int? maxW = GetInt(args, "--max-width");
        int? maxH = GetInt(args, "--max-height");
        string? sheetPath = GetOption(args, "--sheet");
        int sheetCols = GetInt(args, "--cols") ?? 4;
        int tileW = GetInt(args, "--tile-width") ?? 320;
        bool burn = HasFlag(args, "--timestamps") || !HasFlag(args, "--no-timestamps");
        string format = GetOption(args, "--format") ?? "png";
        int quality = GetInt(args, "--quality") ?? 90;
        bool manifest = HasFlag(args, "--manifest");

        CropDto? cropDto = null;
        if (cropText is not null)
        {
            if (!CropRect.TryParseRect(cropText, out var parsed))
                return Fail($"Invalid --crop '{cropText}'. Expected x,y,w,h.");
            cropDto = CropDto.FromRect(parsed);
        }

        if (file is null)
        {
            var req = new ControlRequest.Sample(
                OutDir: Path.GetFullPath(outDir),
                FromSpec: fromSpec,
                ToSpec: toSpec,
                Fps: fps,
                IntervalMs: intervalMs,
                EveryFrames: everyFrames,
                Count: count,
                Crop: cropDto,
                CenterCrop: centerText,
                NormCrop: normText,
                Scale: scale,
                MaxWidth: maxW,
                MaxHeight: maxH,
                SheetPath: sheetPath is not null ? Path.GetFullPath(sheetPath) : null,
                SheetCols: sheetCols,
                SheetTileWidth: tileW,
                BurnTimestamps: burn,
                Format: format,
                Quality: quality,
                WriteManifest: manifest);
            return await RunLiveCommandAsync(args, req, jsonOutput);
        }

        string fullVideo = Path.GetFullPath(file);
        var info = await VideoProbeService.ProbeAsync(fullVideo);
        TimeSpan from = TimeSpan.Zero;
        TimeSpan to = info.Duration;
        if (fromSpec is not null && !TimeFormat.TryParseTimeSpec(fromSpec, info.FrameRate, out from, out _))
            return Fail($"Invalid --from '{fromSpec}'.");
        if (toSpec is not null && !TimeFormat.TryParseTimeSpec(toSpec, info.FrameRate, out to, out _))
            return Fail($"Invalid --to '{toSpec}'.");

        SamplingSpec sampling = fps is { } f ? SamplingSpec.ByFps(f)
            : intervalMs is { } ms ? SamplingSpec.ByIntervalMs(ms)
            : everyFrames is { } ef ? SamplingSpec.ByEveryFrames(ef)
            : SamplingSpec.ByCount(count!.Value);

        var crop = ResolveCrop(info, cropDto, centerText, normText);
        var ds = (scale is not null || maxW is not null || maxH is not null)
            ? new DownsampleSpec(scale, maxW, maxH, ForceEven: true)
            : null;
        var res = await FrameExtractor.SampleAsync(new SampleOptions(
            VideoPath: fullVideo,
            OutDir: Path.GetFullPath(outDir),
            From: from,
            To: to,
            Sampling: sampling,
            Crop: crop,
            Downsample: ds,
            Format: format,
            Quality: quality,
            SheetPath: sheetPath is not null ? Path.GetFullPath(sheetPath) : null,
            SheetSpec: new ContactSheetSpec(sheetCols, tileW, 8, burn),
            WriteManifest: manifest));

        var resp = new ControlResponse.SampleOk(
            res.OutDir,
            res.Rows.Length,
            res.SheetPath,
            res.ManifestJsonPath,
            res.ManifestCsvPath,
            res.Rows);
        PrintResponse(resp, jsonOutput);
        return 0;
    }

    private static async Task<int> RunProbeAsync(string[] args, bool jsonOutput)
    {
        string? file = GetOption(args, "--file") ?? FirstPositional(args);
        if (string.IsNullOrWhiteSpace(file))
            return Fail("probe requires --file <video>.");

        var info = await VideoProbeService.ProbeAsync(Path.GetFullPath(file));
        var dto = VideoInfoDto.FromInfo(info);
        if (jsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(dto, PrettyJsonContext.Default.VideoInfoDto));
            return 0;
        }

        Console.WriteLine($"file:       {dto.FilePath}");
        Console.WriteLine($"container:  {dto.ContainerName}");
        Console.WriteLine($"codec:      {dto.CodecName}");
        Console.WriteLine($"dimensions: {dto.Width}x{dto.Height}");
        Console.WriteLine($"fps:        {dto.FrameRate:0.###}");
        Console.WriteLine($"duration:   {TimeFormat.FormatTimecode(info.Duration)} ({dto.DurationSeconds:0.###}s)");
        Console.WriteLine($"audio:      {(dto.HasAudio ? $"{dto.AudioSampleRate} Hz, {dto.AudioChannels} ch" : "none")}");
        return 0;
    }

    private static async Task<int> RunLiveCommandAsync(string[] args, ControlRequest request, bool jsonOutput)
    {
        int? pid = GetInt(args, "--pid");
        var target = ControlClient.ResolveTarget(pid);
        if (!target.IsOk)
            return Fail($"{target.Error!.Code}: {target.Error.Message}");

        var response = await ControlClient.SendAsync(target.Value!, request);
        PrintResponse(response, jsonOutput);
        return response is ControlResponse.Error ? 1 : 0;
    }

    private static void PrintResponse(ControlResponse response, bool jsonOutput)
    {
        if (jsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(response, PrettyJsonContext.Default.ControlResponse));
            return;
        }

        switch (response)
        {
            case ControlResponse.StatusOk ok:
            {
                var s = ok.Status;
                Console.WriteLine($"pid={s.Pid} state={s.PlayState} pos={TimeFormat.FormatTimecode(TimeSpan.FromSeconds(s.PositionSeconds))} frame={s.FrameIndex?.ToString() ?? "?"} muted={s.Muted}");
                if (s.Video is { } v)
                    Console.WriteLine($"video: {v.FilePath} ({v.Width}x{v.Height} @ {v.FrameRate:0.###} fps, {v.CodecName})");
                Console.WriteLine($"output: {s.OutputWidth}x{s.OutputHeight} crop={(s.Crop is { } c ? $"{c.X},{c.Y},{c.Width},{c.Height}" : "none")}");
                break;
            }
            case ControlResponse.OpenOk open:
                Console.WriteLine($"Opened {open.Video.FilePath} ({open.Video.Width}x{open.Video.Height} @ {open.Video.FrameRate:0.###} fps)");
                break;
            case ControlResponse.FrameLandedOk frame:
                Console.WriteLine($"{frame.Outcome} {frame.Timecode} ({frame.PositionSeconds:0.######}s, f{frame.FrameIndex?.ToString() ?? "?"}) [{frame.PlayState}]");
                break;
            case ControlResponse.StateOk state:
                Console.WriteLine(state.Message);
                break;
            case ControlResponse.SnapshotOk snap:
                Console.WriteLine($"Saved {snap.OutPath} ({snap.OutputWidth}x{snap.OutputHeight}, {snap.ByteSize} bytes) @ {snap.Timecode}");
                break;
            case ControlResponse.SampleOk sample:
                Console.WriteLine($"Sampled {sample.Count} frames to {sample.OutDir}");
                if (sample.SheetPath is not null)
                    Console.WriteLine($"Contact sheet: {sample.SheetPath}");
                if (sample.ManifestJsonPath is not null)
                    Console.WriteLine($"Manifest JSON: {sample.ManifestJsonPath}");
                if (sample.ManifestCsvPath is not null)
                    Console.WriteLine($"Manifest CSV:  {sample.ManifestCsvPath}");
                break;
            case ControlResponse.QuitOk:
                Console.WriteLine("Quit requested.");
                break;
            case ControlResponse.Error err:
                Console.Error.WriteLine($"{err.Failure.Code}: {err.Failure.Message}");
                break;
        }
    }

    private static CropRect? ResolveCrop(VideoInfo v, CropDto? rect, string? center, string? norm)
    {
        if (rect is not null)
            return rect.ToRect().ClampTo(v.Width, v.Height, forceEven: true);
        if (CropRect.TryParseSize(center, out int cw, out int ch))
            return CropRect.Center(v.Width, v.Height, cw, ch, forceEven: true);
        if (CropRect.TryParseNormalized(norm, out double nx, out double ny, out double nw, out double nh))
            return CropRect.FromNormalized(v.Width, v.Height, nx, ny, nw, nh, forceEven: true);
        return null;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? GetOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static int? GetInt(string[] args, string name) =>
        int.TryParse(GetOption(args, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static double? GetDouble(string[] args, string name) =>
        double.TryParse(GetOption(args, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;

    private static string? FirstPositional(string[] args)
    {
        var valueFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--pid", "--in", "--out", "--rect", "--center", "--norm", "--scale",
            "--max-width", "--max-height", "--at", "--format", "--quality", "--file",
            "--dir", "--from", "--to", "--fps", "--interval-ms", "--every-frames",
            "--count", "--crop", "--sheet", "--cols", "--tile-width",
        };
        for (int i = 0; i < args.Length; i++)
        {
            if (valueFlags.Contains(args[i]))
            {
                i++;
                continue;
            }
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
                return args[i];
        }
        return null;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            frame-scrub - desktop video scrubber control & headless frame sampler

            Live window commands:
              list [--json]
              status [--pid <n>] [--json]
              open <path> [--pid <n>]
              seek <time|fN> [--pid <n>]
              step <+1|-1|+N|-N> [--pid <n>]
              play [--pid <n>]
              pause [--pid <n>]
              range --in <t> --out <t> | --clear [--pid <n>]
              crop --rect <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h> | --clear [--pid <n>]
              downsample --scale <f> | --max-width <px> [--max-height <px>] | --clear [--pid <n>]
              quit [--pid <n>]

            Capture commands (live window, or standalone with --file <video>):
              snapshot --out <path> [--at <t>] [--crop <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h>]
                       [--scale <f> | --max-width <px> [--max-height <px>]] [--format png|jpg]
                       [--quality <1..100>] [--file <video>] [--pid <n>] [--json]
              sample   --dir <dir> [--from <t>] [--to <t>]
                       (--fps <hz> | --interval-ms <ms> | --every-frames <n> | --count <n>)
                       [--crop <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h>]
                       [--scale <f> | --max-width <px> [--max-height <px>]]
                       [--sheet <path> [--cols <n>] [--tile-width <px>] [--timestamps|--no-timestamps]]
                       [--format png|jpg] [--quality <1..100>] [--manifest] [--file <video>] [--pid <n>] [--json]

            Metadata command:
              probe --file <video> [--json]

            License: AGPL-3.0-only (https://github.com/charles8051/frame-scrub)
            """);
    }
}
