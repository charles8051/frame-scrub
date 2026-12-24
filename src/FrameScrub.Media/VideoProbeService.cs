// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using FrameFlow.Decoding;
using FrameFlow.Media;
using FrameScrub.Core;

namespace FrameScrub.Media;

/// <summary>Headless media metadata probe backed by FrameFlow's demux session.</summary>
public static class VideoProbeService
{
    public static async Task<VideoInfo> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Video file not found: {fullPath}", fullPath);

        FrameScrubMediaBootstrap.EnsureInitialized();

        var factory = new DemuxSessionFactory();
        await using var session = await factory.OpenAsync(MediaSource.FromFile(fullPath), cancellationToken)
            .ConfigureAwait(false);
        return ToVideoInfo(fullPath, session.MediaInfo);
    }

    public static VideoInfo ToVideoInfo(string filePath, MediaInfo info)
    {
        var video = info.VideoStreams.FirstOrDefault(v => !v.IsAttachedPicture)
            ?? info.VideoStreams.FirstOrDefault();
        var audio = info.AudioStreams.FirstOrDefault();

        return new VideoInfo(
            FilePath: Path.GetFullPath(filePath),
            ContainerName: info.ContainerName,
            CodecName: video?.CodecName ?? "none",
            Width: video?.DisplayWidth ?? 0,
            Height: video?.DisplayHeight ?? 0,
            FrameRate: video?.FrameRate ?? 0,
            Duration: info.Duration,
            HasAudio: audio is not null,
            AudioSampleRate: audio?.SampleRate ?? 0,
            AudioChannels: audio?.Channels ?? 0);
    }
}
