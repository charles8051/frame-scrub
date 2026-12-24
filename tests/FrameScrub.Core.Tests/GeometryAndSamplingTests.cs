// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using CsCheck;
using FrameScrub.Core;
using Xunit;

namespace FrameScrub.Core.Tests;

public sealed class GeometryAndSamplingTests
{
    [Fact]
    public void CenterAndNormalizedCropClampAndStayEven()
    {
        var center = CropRect.Center(1920, 1080, 640, 360, forceEven: true);
        Assert.Equal(new CropRect(640, 360, 640, 360), center);

        var norm = CropRect.FromNormalized(1000, 500, 0.25, 0.25, 0.5, 0.5, forceEven: true);
        Assert.Equal(new CropRect(250, 124, 500, 250), norm);
    }

    [Fact]
    public void DownsamplePreservesAspectAndNeverUpscales()
    {
        var scaled = FrameGeometry.ComputeOutputSize(1920, 1080, null, DownsampleSpec.FromScale(0.5));
        Assert.Equal(new PixelSize(960, 540), scaled);

        var capped = FrameGeometry.ComputeOutputSize(1920, 1080, null, DownsampleSpec.FromMaxBounds(640, 640));
        Assert.Equal(new PixelSize(640, 360), capped);

        var noUpscale = FrameGeometry.ComputeOutputSize(320, 240, null, DownsampleSpec.FromMaxBounds(1920, 1080));
        Assert.Equal(new PixelSize(320, 240), noUpscale);
    }

    [Fact]
    public void DownsamplePropertyNeverExceedsBoundsOrProducesOddDimensions()
    {
        var gen =
            from srcW in Gen.Int[16, 3840]
            from srcH in Gen.Int[16, 2160]
            from maxW in Gen.Int[16, 2000]
            from maxH in Gen.Int[16, 2000]
            select (srcW, srcH, maxW, maxH);

        gen.Sample(t =>
        {
            var size = FrameGeometry.ComputeOutputSize(
                t.srcW, t.srcH, null,
                DownsampleSpec.FromMaxBounds(t.maxW, t.maxH, forceEven: true));

            Assert.InRange(size.Width, 2, Math.Min(t.srcW, t.maxW));
            Assert.InRange(size.Height, 2, Math.Min(t.srcH, t.maxH));
            Assert.Equal(0, size.Width % 2);
            Assert.Equal(0, size.Height % 2);
        });
    }

    [Fact]
    public void FrameSamplePlanCoversAllModes()
    {
        var start = TimeSpan.Zero;
        var end = TimeSpan.FromSeconds(4);

        var byFps = FrameSamplePlan.Build(start, end, SamplingSpec.ByFps(1.0), 30);
        Assert.Equal(5, byFps.Length);

        var byMs = FrameSamplePlan.Build(start, end, SamplingSpec.ByIntervalMs(1000), 30);
        Assert.Equal(5, byMs.Length);

        var byCount = FrameSamplePlan.Build(start, end, SamplingSpec.ByCount(5), 30);
        Assert.Equal(5, byCount.Length);
        Assert.Equal(start, byCount[0].Timestamp);
        Assert.Equal(end, byCount[^1].Timestamp);

        var byFrames = FrameSamplePlan.Build(start, TimeSpan.FromSeconds(1), SamplingSpec.ByEveryFrames(10), 30);
        Assert.Equal(4, byFrames.Length);
        Assert.Equal(0, byFrames[0].FrameStep);
        Assert.Equal(30, byFrames[3].FrameStep);
    }

    [Fact]
    public void ContactSheetLayoutPlacesTilesInsideCanvas()
    {
        var layout = FrameSamplePlan.ComputeContactSheetLayout(
            frameCount: 6,
            frameWidth: 640,
            frameHeight: 360,
            new ContactSheetSpec(Columns: 4, TileWidth: 320, Padding: 8, BurnTimestamps: true));

        Assert.Equal(4, layout.Columns);
        Assert.Equal(2, layout.Rows);
        Assert.Equal(180, layout.TileHeight);
        Assert.Equal(6, layout.Tiles.Length);
        foreach (var tile in layout.Tiles)
        {
            Assert.True(tile.X >= 0 && tile.Y >= 0);
            Assert.True(tile.X + tile.Width <= layout.CanvasWidth);
            Assert.True(tile.Y + tile.Height <= layout.CanvasHeight);
        }
    }

    [Theory]
    [InlineData("f60", 30.0, 2.0, 60L)]
    [InlineData("500ms", 30.0, 0.5, null)]
    [InlineData("12.5s", 30.0, 12.5, null)]
    [InlineData("01:02.500", 30.0, 62.5, null)]
    [InlineData("00:01:02.250", 30.0, 62.25, null)]
    public void TimeFormatParsesAllSpecs(string spec, double fps, double expectedSeconds, long? expectedFrame)
    {
        Assert.True(TimeFormat.TryParseTimeSpec(spec, fps, out var ts, out var frameIdx));
        Assert.Equal(expectedSeconds, ts.TotalSeconds, precision: 6);
        Assert.Equal(expectedFrame, frameIdx);
    }
}
