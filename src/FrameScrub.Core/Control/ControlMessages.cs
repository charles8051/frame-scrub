// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace FrameScrub.Core.Control;

/// <summary>Protocol constants and size limits for frame-scrub live control.</summary>
public static class ControlLimits
{
    public const int CurrentVersion = 1;
    public const int MaxRequestBytes = 4 * 1024 * 1024;
    public const int MaxResponseBytes = 64 * 1024 * 1024;
    public const int MaxConnections = 32;
}

/// <summary>Stable machine-readable error codes returned on the live-control wire.</summary>
public static class ControlErrors
{
    public const string RequestMalformed = "request.malformed";
    public const string RequestUnknownVerb = "request.unknown-verb";
    public const string RequestInvalid = "request.invalid";
    public const string RequestTooLarge = "request.too-large";
    public const string RequestFailed = "request.failed";
    public const string ServerBusy = "server.busy";
    public const string WindowClosed = "window.closed";
    public const string WindowNotFound = "window.not-found";
    public const string WindowAmbiguous = "window.ambiguous";
    public const string NoVideo = "video.none";
    public const string OpenReplaced = "video.open-replaced";
    public const string RecordMalformed = "record.malformed";
    public const string RecordVersion = "record.version";
    public const string RecordEndpoint = "record.endpoint";
    public const string SecurityRefused = "security.refused";
}

/// <summary>Flat error payload.</summary>
public sealed record ControlError(string Code, string Message);

/// <summary>Total result value for pure decoding and validation (no exceptions).</summary>
public readonly record struct ControlResult<T>(bool IsOk, T? Value, ControlError? Error)
{
    public static ControlResult<T> Ok(T value) => new(true, value, null);
    public static ControlResult<T> Fail(string code, string message) => new(false, default, new ControlError(code, message));
}

/// <summary>Discovery record written atomically to <c>&lt;liveDir&gt;/&lt;pid&gt;-&lt;window&gt;.json</c>.</summary>
public sealed record LiveRecord(
    int Version,
    int Pid,
    int Window,
    string Endpoint,
    string? VideoPath,
    string? State)
{
    public static string EndpointName(int pid, int window) => $"frame-scrub-live-{pid}-{window}";
    public static string FileName(int pid, int window) => $"{pid}-{window}.json";
}

/// <summary>Serializable crop rectangle.</summary>
public sealed record CropDto(int X, int Y, int Width, int Height)
{
    public static CropDto FromRect(CropRect r) => new(r.X, r.Y, r.Width, r.Height);
    public CropRect ToRect() => new(X, Y, Width, Height);
}

/// <summary>Serializable downsample configuration.</summary>
public sealed record DownsampleDto(double? Scale, int? MaxWidth, int? MaxHeight, bool ForceEven = true)
{
    public static DownsampleDto FromSpec(DownsampleSpec s) => new(s.Scale, s.MaxWidth, s.MaxHeight, s.ForceEven);
    public DownsampleSpec ToSpec() => new(Scale, MaxWidth, MaxHeight, ForceEven);
}

/// <summary>Serializable video stream summary.</summary>
public sealed record VideoInfoDto(
    string FilePath,
    string ContainerName,
    string CodecName,
    int Width,
    int Height,
    double FrameRate,
    double DurationSeconds,
    bool HasAudio,
    int AudioSampleRate,
    int AudioChannels)
{
    public static VideoInfoDto FromInfo(VideoInfo info) => new(
        info.FilePath,
        info.ContainerName,
        info.CodecName,
        info.Width,
        info.Height,
        info.FrameRate,
        info.Duration.TotalSeconds,
        info.HasAudio,
        info.AudioSampleRate,
        info.AudioChannels);
}

/// <summary>Serializable status payload reported by the <c>status</c> verb.</summary>
public sealed record ControlStatusDto(
    int Pid,
    int Window,
    VideoInfoDto? Video,
    string PlayState,
    double PositionSeconds,
    long? FrameIndex,
    double? RangeInSeconds,
    double? RangeOutSeconds,
    CropDto? Crop,
    DownsampleDto? Downsample,
    int OutputWidth,
    int OutputHeight,
    bool Muted,
    bool CropMode,
    string StatusMessage);

/// <summary>One row in a sampled-frames manifest (JSON/CSV).</summary>
public sealed record SampleManifestRow(
    int Index,
    string FileName,
    double TimestampSeconds,
    string Timecode,
    long? EstimatedFrameIndex,
    int SourceWidth,
    int SourceHeight,
    int CroppedWidth,
    int CroppedHeight,
    int OutputWidth,
    int OutputHeight);

/// <summary>Closed JSON-polymorphic union of live-control requests.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "verb")]
[JsonDerivedType(typeof(Status), "status")]
[JsonDerivedType(typeof(Open), "open")]
[JsonDerivedType(typeof(Seek), "seek")]
[JsonDerivedType(typeof(Step), "step")]
[JsonDerivedType(typeof(Play), "play")]
[JsonDerivedType(typeof(Pause), "pause")]
[JsonDerivedType(typeof(RangeSet), "range.set")]
[JsonDerivedType(typeof(RangeClear), "range.clear")]
[JsonDerivedType(typeof(CropSet), "crop.set")]
[JsonDerivedType(typeof(CropCenter), "crop.center")]
[JsonDerivedType(typeof(CropNorm), "crop.norm")]
[JsonDerivedType(typeof(CropClear), "crop.clear")]
[JsonDerivedType(typeof(DownsampleScale), "downsample.scale")]
[JsonDerivedType(typeof(DownsampleMax), "downsample.max")]
[JsonDerivedType(typeof(DownsampleClear), "downsample.clear")]
[JsonDerivedType(typeof(Snapshot), "snapshot")]
[JsonDerivedType(typeof(Sample), "sample")]
[JsonDerivedType(typeof(Quit), "quit")]
public abstract record ControlRequest
{
    private ControlRequest() { }

    public sealed record Status : ControlRequest;
    public sealed record Open(string Path) : ControlRequest;
    public sealed record Seek(double? Seconds = null, string? TimeSpec = null) : ControlRequest;
    public sealed record Step(int Delta = 1) : ControlRequest;
    public sealed record Play : ControlRequest;
    public sealed record Pause : ControlRequest;
    public sealed record RangeSet(string? InSpec = null, string? OutSpec = null, double? InSeconds = null, double? OutSeconds = null) : ControlRequest;
    public sealed record RangeClear : ControlRequest;
    public sealed record CropSet(int X, int Y, int Width, int Height) : ControlRequest;
    public sealed record CropCenter(int Width, int Height) : ControlRequest;
    public sealed record CropNorm(double X, double Y, double Width, double Height) : ControlRequest;
    public sealed record CropClear : ControlRequest;
    public sealed record DownsampleScale(double Scale) : ControlRequest;
    public sealed record DownsampleMax(int? MaxWidth = null, int? MaxHeight = null) : ControlRequest;
    public sealed record DownsampleClear : ControlRequest;
    public sealed record Snapshot(
        string OutPath,
        string? AtSpec = null,
        CropDto? Crop = null,
        string? CenterCrop = null,
        string? NormCrop = null,
        double? Scale = null,
        int? MaxWidth = null,
        int? MaxHeight = null,
        string Format = "png",
        int Quality = 90) : ControlRequest;
    public sealed record Sample(
        string OutDir,
        string? FromSpec = null,
        string? ToSpec = null,
        double? Fps = null,
        double? IntervalMs = null,
        int? EveryFrames = null,
        int? Count = null,
        CropDto? Crop = null,
        string? CenterCrop = null,
        string? NormCrop = null,
        double? Scale = null,
        int? MaxWidth = null,
        int? MaxHeight = null,
        string? SheetPath = null,
        int SheetCols = 4,
        int SheetTileWidth = 320,
        bool BurnTimestamps = true,
        string Format = "png",
        int Quality = 90,
        bool WriteManifest = false) : ControlRequest;
    public sealed record Quit : ControlRequest;
}

/// <summary>Closed JSON-polymorphic union of live-control responses.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StatusOk), "status")]
[JsonDerivedType(typeof(OpenOk), "open")]
[JsonDerivedType(typeof(FrameLandedOk), "frame")]
[JsonDerivedType(typeof(StateOk), "state")]
[JsonDerivedType(typeof(SnapshotOk), "snapshot")]
[JsonDerivedType(typeof(SampleOk), "sample")]
[JsonDerivedType(typeof(QuitOk), "quit")]
[JsonDerivedType(typeof(Error), "error")]
public abstract record ControlResponse
{
    private ControlResponse() { }

    public sealed record StatusOk(ControlStatusDto Status) : ControlResponse;
    public sealed record OpenOk(VideoInfoDto Video) : ControlResponse;
    public sealed record FrameLandedOk(
        string Outcome,
        double PositionSeconds,
        string Timecode,
        long? FrameIndex,
        string PlayState) : ControlResponse;
    public sealed record StateOk(string Message, ControlStatusDto Status) : ControlResponse;
    public sealed record SnapshotOk(
        string OutPath,
        double TimestampSeconds,
        string Timecode,
        int OutputWidth,
        int OutputHeight,
        long ByteSize) : ControlResponse;
    public sealed record SampleOk(
        string OutDir,
        int Count,
        string? SheetPath,
        string? ManifestJsonPath,
        string? ManifestCsvPath,
        ImmutableArray<SampleManifestRow> Frames) : ControlResponse;
    public sealed record QuitOk : ControlResponse;
    public sealed record Error(ControlError Failure) : ControlResponse
    {
        public static Error Of(string code, string message) => new(new ControlError(code, message));
    }
}
