// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using CsCheck;
using FrameScrub.Core;
using FrameScrub.Core.Control;
using Xunit;

namespace FrameScrub.Core.Tests;

/// <summary>Seeks, steps and drags through the reducer, against a player that is a plain frame number.</summary>
public sealed class MoveTests
{
    private const double Fps = 30;
    private const int Frames = 100_000;
    private static readonly double[] Rates = [23.976, 24, 25, 29.97, 30, 50, 59.94];

    private static readonly VideoInfo Video = new(
        "sample.mp4", "mov,mp4", "h264", 1920, 1080, Fps, TimeSpan.FromSeconds(Frames / Fps), HasAudio: false);

    /// <summary>The time of a frame as an MP4 gives it, cut to a whole microsecond.</summary>
    private static TimeSpan TimeOf(long frame) => TimeSpan.FromMicroseconds(Math.Floor(frame / Fps * 1e6));

    private sealed class Rig
    {
        private readonly Queue<ScrubEffect> _sent = new();

        public Rig(long frame)
        {
            Frame = frame;
            Do(new ScrubInput.VideoLoaded(Video));
            Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(frame, Fps)));
            Drain();
        }

        public ScrubState State { get; private set; } = ScrubState.Initial;
        public long Frame { get; private set; }
        public int UnderWay => _sent.Count;

        public void Do(ScrubInput input)
        {
            var (state, effects) = ScrubReducer.Step(State, input);
            State = state;
            foreach (var effect in effects)
                if (effect is ScrubEffect.SeekToFrame or ScrubEffect.StepFrame or ScrubEffect.SettleAt)
                    _sent.Enqueue(effect);
        }

        /// <summary>Ends the move under way, if there is one.</summary>
        public ScrubEffect? Answer(bool busy = false, bool kept = false)
        {
            if (!_sent.TryDequeue(out var effect))
                return null;
            switch (effect)
            {
                case ScrubEffect.SeekToFrame seek:
                    Frame = Math.Min(Frames - 1, (long)Math.Floor(seek.Position.TotalSeconds * Fps));
                    Do(new ScrubInput.MoveEnded(seek.Seq, MoveOutcome.Shown, TimeOf(Frame), kept));
                    break;
                case ScrubEffect.StepFrame step when busy:
                    Do(new ScrubInput.MoveEnded(step.Seq, MoveOutcome.Busy));
                    break;
                case ScrubEffect.StepFrame step when Frame + step.Direction is < 0 or >= Frames:
                    Do(new ScrubInput.MoveEnded(step.Seq, MoveOutcome.NoFrame));
                    break;
                case ScrubEffect.StepFrame step:
                    Frame += step.Direction;
                    Do(new ScrubInput.MoveEnded(step.Seq, MoveOutcome.Shown, TimeOf(Frame)));
                    break;
                case ScrubEffect.SettleAt settle:
                    Do(new ScrubInput.MoveEnded(settle.Seq, MoveOutcome.Shown));
                    break;
            }
            return effect;
        }

        public List<ScrubEffect> Drain(bool kept = false)
        {
            var done = new List<ScrubEffect>();
            for (int i = 0; i < 10_000 && State.IsSeeking; i++)
            {
                if (Answer(kept: kept) is { } effect)
                    done.Add(effect);
                else
                    Do(new ScrubInput.RetryMove());
            }
            Assert.False(State.IsSeeking);
            return done;
        }

        public void Key(ScrubCommand command) => Do(Keymap.ToInput(command, State)!);
    }

    private enum Act { Left, Right, BackTen, ForwardTen, Seek, Answer, AnswerBusy, Retry }

    [Fact]
    public void NoMoveIsLostAndTheReadoutIsTheFrameOnScreen()
    {
        var gen = Gen.Select(Gen.Enum<Act>(), Gen.Int[40_000, 60_000]).Array[0, 60];
        gen.Sample(acts =>
        {
            var rig = new Rig(50_000);
            long wanted = 50_000;
            foreach (var (act, frame) in acts)
            {
                switch (act)
                {
                    case Act.Left: rig.Key(ScrubCommand.StepBack1); wanted--; break;
                    case Act.Right: rig.Key(ScrubCommand.StepForward1); wanted++; break;
                    case Act.BackTen: rig.Key(ScrubCommand.StepBackLarge); wanted -= 10; break;
                    case Act.ForwardTen: rig.Key(ScrubCommand.StepForwardLarge); wanted += 10; break;
                    case Act.Seek: rig.Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(frame, Fps))); wanted = frame; break;
                    case Act.Answer: rig.Answer(); break;
                    case Act.AnswerBusy: rig.Answer(busy: true); break;
                    case Act.Retry: rig.Do(new ScrubInput.RetryMove()); break;
                }
                Assert.InRange(rig.UnderWay, 0, 1);
            }
            rig.Drain();
            Assert.Equal(wanted, rig.Frame);
            Assert.Equal(wanted, rig.State.CurrentFrameIndex);
            Assert.Equal(TimeOf(wanted), rig.State.Position);
        });
    }

    [Fact]
    public void AJumpAfterASeekDoesNotCountAStepFromBeforeIt()
    {
        var rig = new Rig(230);
        rig.Key(ScrubCommand.StepBack1);
        rig.Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(100, Fps)));
        rig.Key(ScrubCommand.StepForwardLarge);
        rig.Drain();
        Assert.Equal(110, rig.State.CurrentFrameIndex);
    }

    [Fact]
    public void ABusyAnswerLeavesTheReadoutAndTheStep()
    {
        var rig = new Rig(230);
        rig.Key(ScrubCommand.StepBack1);
        rig.Answer(busy: true);
        Assert.Equal(230, rig.State.CurrentFrameIndex);
        Assert.Equal(0, rig.UnderWay);

        rig.Do(new ScrubInput.RetryMove());
        rig.Drain();
        Assert.Equal(229, rig.State.CurrentFrameIndex);
    }

    [Fact]
    public void AnEdgeEndsTheStepsThatWaitForIt()
    {
        var rig = new Rig(2);
        for (int i = 0; i < 10; i++)
            rig.Key(ScrubCommand.StepBack1);
        Assert.Equal(3, rig.Drain().Count);
        Assert.Equal(0, rig.State.CurrentFrameIndex);

        rig.Key(ScrubCommand.StepBackLarge);
        rig.Drain();
        Assert.Equal(0, rig.State.CurrentFrameIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADragShowsOnlyTheNewestTargetThatWaitsAndReadiesPlayWhenItsFrameWasKept(bool kept)
    {
        var rig = new Rig(230);
        for (int frame = 220; frame >= 200; frame--)
            rig.Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(frame, Fps), PauseFirst: true));
        var end = TimeFormat.MiddleOfFrame(200, Fps);
        rig.Do(new ScrubInput.EndScrub(end));

        var done = rig.Drain(kept);
        Assert.Equal(
            [TimeFormat.MiddleOfFrame(220, Fps), end],
            done.OfType<ScrubEffect.SeekToFrame>().Select(e => e.Position));
        Assert.Equal(kept ? [end] : [], done.OfType<ScrubEffect.SettleAt>().Select(e => e.Position));
        Assert.Equal(200, rig.State.CurrentFrameIndex);
    }

    [Fact]
    public void ALandingDoesNotMoveThePositionBackFromANewerTarget()
    {
        var rig = new Rig(230);
        rig.Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(220, Fps)));
        rig.Do(new ScrubInput.Seek(TimeFormat.MiddleOfFrame(200, Fps)));
        rig.Answer();
        Assert.Equal(200, rig.State.CurrentFrameIndex);
        Assert.True(rig.State.IsSeeking);
    }

    [Fact]
    public void PlayDropsTheMovesThatWait()
    {
        var rig = new Rig(230);
        rig.Key(ScrubCommand.StepBack1);
        rig.Key(ScrubCommand.StepBack1);
        rig.Do(new ScrubInput.Play());
        Assert.False(rig.State.IsSeeking);
        rig.Answer();
        Assert.Equal(0, rig.UnderWay);
        Assert.Equal(ScrubPlayState.Playing, rig.State.PlayState);
    }

    [Fact]
    public void AFailedMoveDropsTheRestAndSaysWhy()
    {
        var rig = new Rig(230);
        rig.Key(ScrubCommand.StepBack1);
        rig.Key(ScrubCommand.StepBack1);
        rig.Do(new ScrubInput.MoveFailed(rig.State.LastRequestSeq, "no"));
        Assert.False(rig.State.IsSeeking);
        Assert.Equal("no", rig.State.StatusMessage);
    }

    [Fact]
    public void ThePlayersOldStateDoesNotUndoAMove()
    {
        var rig = new Rig(230);
        rig.Do(new ScrubInput.Play());
        rig.Key(ScrubCommand.StepBack1);
        rig.Do(new ScrubInput.PlayStateChanged(ScrubPlayState.Playing));
        rig.Do(new ScrubInput.PositionUpdated(TimeSpan.FromSeconds(50)));
        Assert.Equal(ScrubPlayState.Paused, rig.State.PlayState);
        rig.Drain();
        Assert.Equal(229, rig.State.CurrentFrameIndex);
    }

    [Fact]
    public void AStoppedPlayerReadsOutTheFrameOnScreen()
    {
        var rig = new Rig(230);
        rig.Do(new ScrubInput.Play());
        rig.Do(new ScrubInput.PositionUpdated(TimeOf(255)));
        rig.Do(new ScrubInput.FrameOnScreen(TimeOf(257)));
        Assert.Equal(255, rig.State.CurrentFrameIndex);

        rig.Do(new ScrubInput.Pause());
        rig.Do(new ScrubInput.FrameOnScreen(TimeOf(257)));
        Assert.Equal(257, rig.State.CurrentFrameIndex);
        Assert.Equal(TimeOf(257), rig.State.Position);
    }

    [Theory]
    [InlineData(SeekSpecKind.Frame)]
    [InlineData(SeekSpecKind.Time)]
    public void AControlSeekToAFrameNumberAimsInsideThatFrame(SeekSpecKind kind)
    {
        var rig = new Rig(230);
        bool byFrame = kind == SeekSpecKind.Frame;
        var plan = ControlHandler.Plan(rig.State, new ControlRequest.Seek(TimeSpec: byFrame ? "f200" : "4.5"), 1, 1);
        var seek = Assert.IsType<ScrubInput.Seek>(Assert.IsType<ControlPlan.DispatchInput>(plan).Input);
        Assert.Equal(byFrame ? TimeFormat.MiddleOfFrame(200, Fps) : TimeSpan.FromSeconds(4.5), seek.Position);
    }

    public enum SeekSpecKind { Frame, Time }

    [Theory]
    [InlineData(8.0, 7.93, 30.0, 7.93)]
    [InlineData(9.07, 8.8, 30.0, 8.8)]
    [InlineData(8.0, 2.0, 30.0, 8.0)]
    [InlineData(8.0, 6.0, 0.5, 6.0)]
    [InlineData(8.0, null, 30.0, 8.0)]
    public void AFrameFarFromThePositionIsNotWhereThePlayerStopped(double position, double? onScreen, double fps, double expected) =>
        Assert.Equal(
            TimeSpan.FromSeconds(expected),
            TimeFormat.StoppedAt(TimeSpan.FromSeconds(position), onScreen is { } s ? TimeSpan.FromSeconds(s) : null, fps));

    [Fact]
    public void ATargetInTheMiddleOfAFrameIsThatFrameAndSoIsItsRoundedTime() =>
        Gen.Select(Gen.Long[0, 1_000_000], Gen.Int[0, Rates.Length - 1].Select(i => Rates[i])).Sample((frame, fps) =>
        {
            Assert.Equal(frame, TimeFormat.FrameIndexAt(TimeFormat.MiddleOfFrame(frame, fps), fps));
            Assert.Equal(frame, TimeFormat.FrameIndexAt(TimeSpan.FromMilliseconds(Math.Round(frame / fps * 1000)), fps));
        });
}
