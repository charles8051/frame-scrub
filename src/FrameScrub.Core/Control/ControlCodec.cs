// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrameScrub.Core.Control;

/// <summary>Source-generated JSON serializer context for AOT-friendly, reflection-free wire IO.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(ControlRequest))]
[JsonSerializable(typeof(ControlResponse))]
[JsonSerializable(typeof(LiveRecord))]
[JsonSerializable(typeof(ControlStatusDto))]
[JsonSerializable(typeof(VideoInfoDto))]
[JsonSerializable(typeof(SampleManifestRow))]
[JsonSerializable(typeof(System.Collections.Immutable.ImmutableArray<SampleManifestRow>))]
public partial class ControlJsonContext : JsonSerializerContext;

/// <summary>Pretty-printed JSON serializer context for human-readable manifest files.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(System.Collections.Immutable.ImmutableArray<SampleManifestRow>))]
[JsonSerializable(typeof(VideoInfoDto))]
[JsonSerializable(typeof(ControlStatusDto))]
[JsonSerializable(typeof(ControlResponse))]
public partial class PrettyJsonContext : JsonSerializerContext;

/// <summary>Total newline-delimited JSON codec for live control and discovery records.</summary>
public static class ControlCodec
{
    public static string EncodeRequest(ControlRequest request) =>
        JsonSerializer.Serialize(request, ControlJsonContext.Default.ControlRequest);

    public static string EncodeResponse(ControlResponse response) =>
        JsonSerializer.Serialize(response, ControlJsonContext.Default.ControlResponse);

    public static string EncodeLiveRecord(LiveRecord record) =>
        JsonSerializer.Serialize(record, ControlJsonContext.Default.LiveRecord);

    public static ControlResult<ControlRequest> DecodeRequest(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return ControlResult<ControlRequest>.Fail(ControlErrors.RequestMalformed, "Empty request line.");

        if (Encoding.UTF8.GetByteCount(line) > ControlLimits.MaxRequestBytes)
            return ControlResult<ControlRequest>.Fail(ControlErrors.RequestTooLarge, "Request exceeds size limit.");

        try
        {
            var req = JsonSerializer.Deserialize(line, ControlJsonContext.Default.ControlRequest);
            return req is null
                ? ControlResult<ControlRequest>.Fail(ControlErrors.RequestMalformed, "Request decoded to null.")
                : ControlResult<ControlRequest>.Ok(req);
        }
        catch (JsonException ex)
        {
            return ControlResult<ControlRequest>.Fail(ControlErrors.RequestMalformed, ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return ControlResult<ControlRequest>.Fail(ControlErrors.RequestUnknownVerb, ex.Message);
        }
    }

    public static ControlResult<ControlResponse> DecodeResponse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return ControlResult<ControlResponse>.Fail(ControlErrors.RequestMalformed, "Empty response line.");

        if (Encoding.UTF8.GetByteCount(line) > ControlLimits.MaxResponseBytes)
            return ControlResult<ControlResponse>.Fail(ControlErrors.RequestMalformed, "Response exceeds size limit.");

        try
        {
            var resp = JsonSerializer.Deserialize(line, ControlJsonContext.Default.ControlResponse);
            return resp is null
                ? ControlResult<ControlResponse>.Fail(ControlErrors.RequestMalformed, "Response decoded to null.")
                : ControlResult<ControlResponse>.Ok(resp);
        }
        catch (JsonException ex)
        {
            return ControlResult<ControlResponse>.Fail(ControlErrors.RequestMalformed, ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return ControlResult<ControlResponse>.Fail(ControlErrors.RequestMalformed, ex.Message);
        }
    }

    public static ControlResult<LiveRecord> DecodeLiveRecord(string? json, int expectedPid, int expectedWindow)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordMalformed, "Discovery record is empty.");

        LiveRecord? rec;
        try
        {
            rec = JsonSerializer.Deserialize(json, ControlJsonContext.Default.LiveRecord);
        }
        catch (JsonException ex)
        {
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordMalformed, ex.Message);
        }

        if (rec is null)
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordMalformed, "Discovery record decoded to null.");
        if (rec.Version != ControlLimits.CurrentVersion)
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordVersion, $"Unsupported record version {rec.Version}.");
        if (rec.Pid != expectedPid || rec.Window != expectedWindow)
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordMalformed, "Record pid/window does not match filename.");

        var expectedEndpoint = LiveRecord.EndpointName(expectedPid, expectedWindow);
        if (!string.Equals(rec.Endpoint, expectedEndpoint, StringComparison.Ordinal))
            return ControlResult<LiveRecord>.Fail(ControlErrors.RecordEndpoint, $"Unexpected endpoint '{rec.Endpoint}'.");

        return ControlResult<LiveRecord>.Ok(rec);
    }
}
