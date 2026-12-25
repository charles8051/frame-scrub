// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

namespace FrameScrub.Core;

/// <summary>One thing for the player to do that changes the frame on screen.</summary>
public abstract record Move
{
    private Move() { }

    /// <summary>Show the frame at a position.</summary>
    public sealed record Seek(TimeSpan Position) : Move;

    /// <summary>Show the next frame (<c>1</c>) or the one before (<c>-1</c>).</summary>
    public sealed record Step(int Direction) : Move;

    /// <summary>Ready the player for a Play from a position whose frame is already on screen.</summary>
    public sealed record Settle(TimeSpan Position) : Move;
}

/// <summary>How a move ended.</summary>
public enum MoveOutcome
{
    /// <summary>The frame was shown.</summary>
    Shown,

    /// <summary>There was no frame to show.</summary>
    NoFrame,

    /// <summary>Something newer took its place.</summary>
    Superseded,

    /// <summary>The player was still busy with another frame, and did nothing.</summary>
    Busy,
}

/// <summary>
/// The moves the player still owes. One is under way at a time. A new seek replaces everything that waits,
/// and steps add up, so what waits is at most one seek and a net number of steps after it.
/// </summary>
public sealed record MoveQueue
{
    public static MoveQueue Empty { get; } = new();

    /// <summary>The move under way.</summary>
    public Move? Current { get; private init; }

    /// <summary>The number of the move under way. A result with another number is out of date.</summary>
    public long CurrentSeq { get; private init; }

    /// <summary>Where the waiting seek goes.</summary>
    public TimeSpan? Target { get; private init; }

    /// <summary>The steps that wait, forward ones counted up and backward ones down.</summary>
    public int Steps { get; private init; }

    /// <summary>Where the player is to be readied for a Play, once nothing else waits.</summary>
    public TimeSpan? SettleAt { get; private init; }

    /// <summary>The player was busy, so nothing is sent until <see cref="Retry"/>.</summary>
    public bool Held { get; private init; }

    /// <summary>
    /// The frame on screen came from the frames the player keeps. The player has not decoded up to it, and a
    /// Play would have to do that first.
    /// </summary>
    public bool ShowsKeptFrame { get; private init; }

    public bool IsIdle => Current is null && Target is null && Steps == 0 && SettleAt is null;

    /// <summary>
    /// The steps still to be taken from the position in the state. The one under way is among them, unless a
    /// seek waits, which replaces where that step leads.
    /// </summary>
    public int StepsOwed => Steps + (Target is null && Current is Move.Step step ? step.Direction : 0);

    public MoveQueue Seek(TimeSpan target) =>
        this with { Target = target, Steps = 0, SettleAt = null, Held = false };

    public MoveQueue Step(int delta) =>
        this with { Steps = (int)Math.Clamp((long)Steps + delta, -int.MaxValue, int.MaxValue), SettleAt = null };

    /// <summary>Does nothing after steps, which have left that position.</summary>
    public MoveQueue Settle(TimeSpan at) => StepsOwed == 0 ? this with { SettleAt = at } : this;

    public MoveQueue Retry() => this with { Held = false };

    /// <summary>Forgets every move. One under way has no number any more, so its result is out of date.</summary>
    public MoveQueue Clear() => Empty;

    /// <summary>Takes the next move, when none is under way.</summary>
    public (MoveQueue Queue, Move? Started) Start(long seq)
    {
        if (Current is not null || Held)
            return (this, null);
        if (Target is { } target)
            return Begin(new Move.Seek(target), this with { Target = null }, seq);
        if (Steps != 0)
        {
            int direction = Math.Sign(Steps);
            return Begin(new Move.Step(direction), this with { Steps = Steps - direction }, seq);
        }
        var rest = this with { SettleAt = null };
        return SettleAt is { } at && ShowsKeptFrame ? Begin(new Move.Settle(at), rest, seq) : (rest, null);
    }

    /// <summary>Takes note of how the move under way ended.</summary>
    public MoveQueue End(MoveOutcome outcome, bool keptFrame = false)
    {
        var ended = this with
        {
            Current = null,
            CurrentSeq = 0,
            ShowsKeptFrame = Current is not Move.Settle && (outcome == MoveOutcome.Shown ? keptFrame : ShowsKeptFrame),
        };
        if (Current is not Move.Step step)
            return ended;
        return outcome switch
        {
            // The step is still owed, unless a seek has come after it.
            MoveOutcome.Busy when Target is null => ended.Step(step.Direction) with { Held = true },
            // There is nothing further that way. Steps the other way have come since, and still count.
            MoveOutcome.NoFrame when Target is null && Math.Sign(Steps) == step.Direction => ended with { Steps = 0 },
            _ => ended,
        };
    }

    private static (MoveQueue, Move?) Begin(Move move, MoveQueue rest, long seq) =>
        (rest with { Current = move, CurrentSeq = seq }, move);
}
