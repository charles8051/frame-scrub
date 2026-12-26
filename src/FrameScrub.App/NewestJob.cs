// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

namespace FrameScrub.App;

/// <summary>
/// Runs jobs one at a time. A new job tells the one under way to stop, starts once that one has ended, and takes
/// the place of any that still wait. For use from one thread.
/// </summary>
internal sealed class NewestJob
{
    private CancellationTokenSource _newest = new();
    private Task _last = Task.CompletedTask;

    /// <summary>
    /// Runs a job. False when a newer one took over, before this one started or before it ended. What a job
    /// throws after that is dropped, since stopping is what it was told to do.
    /// </summary>
    public async Task<bool> RunAsync(Func<CancellationToken, Task> job)
    {
        var (older, before) = (_newest, _last);
        var mine = _newest = new CancellationTokenSource();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _last = ended.Task;
        older.Cancel();
        try
        {
            await before;
            if (!mine.IsCancellationRequested)
                await job(mine.Token);
        }
        catch (Exception) when (mine.IsCancellationRequested)
        {
        }
        finally
        {
            ended.SetResult();
        }
        return !mine.IsCancellationRequested;
    }
}
