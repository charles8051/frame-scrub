// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using FrameFlow.Encoding;
using FrameFlow.Graph;
using FrameFlow.Media;
using FrameScrub.Core;
using FrameScrub.Media;
using SkiaSharp;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class MediaPipelineIntegrationTests
{
    [Fact]
    public async Task ProbeSnapshotAndSampleWorkEndToEndOnSyntheticVideo()
    {
        var ct = TestContext.Current.CancellationToken;
        string tempDir = Path.Combine(Path.GetTempPath(), $"frame-scrub-media-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string videoPath = Path.Combine(tempDir, "synthetic.mp4");

        try
        {
            await GenerateSyntheticVideoAsync(videoPath, width: 320, height: 180, frameCount: 30, fps: 15, ct);

            var info = await VideoProbeService.ProbeAsync(videoPath, ct);
            Assert.Equal(320, info.Width);
            Assert.Equal(180, info.Height);
            Assert.True(info.Duration > TimeSpan.FromSeconds(1.5));

            // Snapshot with center crop + downsample.
            string snapPath = Path.Combine(tempDir, "snap.png");
            var snap = await FrameExtractor.SnapshotAsync(
                videoPath,
                TimeSpan.FromMilliseconds(500),
                snapPath,
                crop: CropRect.Center(320, 180, 160, 120, forceEven: true),
                downsample: DownsampleSpec.FromScale(0.5),
                format: "png",
                cancellationToken: ct);
            Assert.True(File.Exists(snap.OutPath));
            Assert.Equal(80, snap.OutputWidth);
            Assert.Equal(60, snap.OutputHeight);
            using (var decodedSnap = SKBitmap.Decode(snap.OutPath))
            {
                Assert.NotNull(decodedSnap);
                Assert.Equal(80, decodedSnap!.Width);
                Assert.Equal(60, decodedSnap.Height);
            }

            // Sample sequence + contact sheet + manifest.
            string sampleDir = Path.Combine(tempDir, "frames");
            string sheetPath = Path.Combine(tempDir, "sheet.png");
            var sample = await FrameExtractor.SampleAsync(new SampleOptions(
                VideoPath: videoPath,
                OutDir: sampleDir,
                From: TimeSpan.Zero,
                To: TimeSpan.FromSeconds(1.6),
                Sampling: SamplingSpec.ByCount(4),
                Crop: CropRect.Center(320, 180, 240, 120, forceEven: true),
                Downsample: DownsampleSpec.FromMaxBounds(120, 120),
                Format: "png",
                SheetPath: sheetPath,
                SheetSpec: new ContactSheetSpec(Columns: 2, TileWidth: 120, Padding: 6, BurnTimestamps: true),
                WriteManifest: true), ct);

            Assert.Equal(4, sample.Rows.Length);
            Assert.NotNull(sample.SheetPath);
            Assert.True(File.Exists(sample.SheetPath!));
            Assert.NotNull(sample.ManifestJsonPath);
            Assert.True(File.Exists(sample.ManifestJsonPath!));
            Assert.NotNull(sample.ManifestCsvPath);
            Assert.True(File.Exists(sample.ManifestCsvPath!));
            Assert.All(sample.Rows, r =>
            {
                Assert.Equal(120, r.OutputWidth);
                Assert.Equal(60, r.OutputHeight);
            });
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static async Task GenerateSyntheticVideoAsync(
        string outputPath,
        int width,
        int height,
        int frameCount,
        int fps,
        CancellationToken ct)
    {
        FrameScrubMediaBootstrap.EnsureInitialized();

        var options = new H264EncoderOptions
        {
            Width = width,
            Height = height,
            FrameRateNumerator = fps,
            FrameRateDenominator = 1,
            GopSize = 10,
            BitRate = 500_000,
        };

        await using var writer = Mp4VideoWriter.Create(outputPath, options);
        var duration = TimeSpan.FromSeconds(1.0 / fps);
        for (int i = 0; i < frameCount; i++)
        {
            byte r = (byte)((i * 8) % 256);
            byte g = (byte)((255 - i * 6) % 256);
            byte b = (byte)(64 + ((i * 12) % 160));
            int stripeX = (i * 10) % Math.Max(1, width - 20);

            var frame = CpuVideoFrame.Create(
                PixelFormat.Bgra32,
                width,
                height,
                TimeSpan.FromSeconds((double)i / fps),
                duration,
                TimelineId.None,
                (R: r, G: g, B: b, StripeX: stripeX, W: width, H: height),
                static (planes, s) =>
                {
                    var dst = planes.Y;
                    int stride = planes.StrideY;
                    for (int y = 0; y < s.H; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < s.W; x++)
                        {
                            bool stripe = x >= s.StripeX && x < s.StripeX + 20;
                            int idx = row + x * 4;
                            dst[idx + 0] = stripe ? (byte)255 : s.B;
                            dst[idx + 1] = stripe ? (byte)255 : s.G;
                            dst[idx + 2] = stripe ? (byte)255 : s.R;
                            dst[idx + 3] = 255;
                        }
                    }
                });

            await writer.WriteAsync(frame, ct);
        }

        await writer.CompleteAsync(ct);
    }
}
