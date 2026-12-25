// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using CsCheck;
using FrameScrub.Core;
using Xunit;

namespace FrameScrub.Core.Tests;

public sealed class ScrubReducerTests
{
    private static readonly VideoInfo SampleVideo = new(
        FilePath: "sample.mp4",
        ContainerName: "mov,mp4",
        CodecName: "h264",
        Width: 1920,
        Height: 1080,
        FrameRate: 30.0,
        Duration: TimeSpan.FromSeconds(10),
        HasAudio: true,
        AudioSampleRate: 48000,
        AudioChannels: 2);

    [Fact]
    public void PlayWithoutVideoEmitsNoEffect()
    {
        var res = ScrubReducer.Step(ScrubState.Initial, new ScrubInput.Play());
        Assert.Empty(res.Effects);
        Assert.Equal(ScrubPlayState.Empty, res.State.PlayState);
    }

    [Fact]
    public void StepWhilePlayingPausesFirst()
    {
        var loaded = ScrubReducer.Step(ScrubState.Initial, new ScrubInput.VideoLoaded(SampleVideo)).State;
        var playing = ScrubReducer.Step(loaded, new ScrubInput.Play()).State;

        var res = ScrubReducer.Step(playing, new ScrubInput.StepFrames(1));

        Assert.Equal(ScrubPlayState.Paused, res.State.PlayState);
        Assert.Equal(2, res.Effects.Length);
        Assert.IsType<ScrubEffect.Pause>(res.Effects[0]);
        var step = Assert.IsType<ScrubEffect.StepFrame>(res.Effects[1]);
        Assert.Equal(1, step.Direction);
    }

    [Fact]
    public void AMoveThatEndsOutOfDateIsIgnored()
    {
        var loaded = ScrubReducer.Step(ScrubState.Initial, new ScrubInput.VideoLoaded(SampleVideo)).State;
        var first = ScrubReducer.Step(loaded, new ScrubInput.Seek(TimeSpan.FromSeconds(1))).State;
        var played = ScrubReducer.Step(first, new ScrubInput.Play()).State;
        var sought = ScrubReducer.Step(played, new ScrubInput.Seek(TimeSpan.FromSeconds(4), PauseFirst: true)).State;
        var stale = ScrubReducer.Step(
            sought, new ScrubInput.MoveEnded(first.LastRequestSeq, MoveOutcome.Shown, TimeSpan.FromSeconds(1))).State;

        Assert.Equal(TimeSpan.FromSeconds(4), stale.Position);
        Assert.True(stale.IsSeeking);
    }

    [Fact]
    public void ClearOverlayUnwindsInPriorityOrder()
    {
        var s = ScrubState.Initial with
        {
            Video = SampleVideo,
            ModalOpen = true,
            TextInputFocused = true,
            HelpVisible = true,
            CropMode = true,
        };

        s = ScrubReducer.Step(s, new ScrubInput.ClearOverlay()).State;
        Assert.False(s.ModalOpen);
        Assert.True(s.TextInputFocused);

        s = ScrubReducer.Step(s, new ScrubInput.ClearOverlay()).State;
        Assert.False(s.TextInputFocused);
        Assert.True(s.HelpVisible);

        s = ScrubReducer.Step(s, new ScrubInput.ClearOverlay()).State;
        Assert.False(s.HelpVisible);
        Assert.True(s.CropMode);

        s = ScrubReducer.Step(s, new ScrubInput.ClearOverlay()).State;
        Assert.False(s.CropMode);
    }

    [Fact]
    public void RangeAndCropAndPositionInvariantsHold()
    {
        var gen =
            from sec in Gen.Double[-5.0, 25.0]
            from inSec in Gen.Double[-5.0, 15.0]
            from outSec in Gen.Double[-5.0, 15.0]
            from cx in Gen.Int[-200, 2200]
            from cy in Gen.Int[-200, 1300]
            from cw in Gen.Int[1, 3000]
            from ch in Gen.Int[1, 2000]
            select (sec, inSec, outSec, cx, cy, cw, ch);

        gen.Sample(t =>
        {
            var s = ScrubReducer.Step(ScrubState.Initial, new ScrubInput.VideoLoaded(SampleVideo)).State;
            s = ScrubReducer.Step(s, new ScrubInput.Seek(TimeSpan.FromSeconds(t.sec))).State;
            s = ScrubReducer.Step(s, new ScrubInput.SetRange(
                TimeSpan.FromSeconds(t.inSec),
                TimeSpan.FromSeconds(t.outSec))).State;
            s = ScrubReducer.Step(s, new ScrubInput.SetCropRect(new CropRect(t.cx, t.cy, t.cw, t.ch))).State;

            Assert.InRange(s.Position, TimeSpan.Zero, SampleVideo.Duration);
            Assert.NotNull(s.RangeIn);
            Assert.NotNull(s.RangeOut);
            Assert.True(s.RangeIn <= s.RangeOut);
            Assert.InRange(s.RangeIn!.Value, TimeSpan.Zero, SampleVideo.Duration);
            Assert.InRange(s.RangeOut!.Value, TimeSpan.Zero, SampleVideo.Duration);

            var c = s.Crop!.Value;
            Assert.True(c.X >= 0 && c.Y >= 0);
            Assert.True(c.X + c.Width <= SampleVideo.Width);
            Assert.True(c.Y + c.Height <= SampleVideo.Height);
        });
    }
}
