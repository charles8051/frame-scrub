// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using FrameScrub.App;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class NewestJobTests
{
    [Fact]
    public async Task AJobThatIsTheOnlyOneRunsToItsEnd()
    {
        var jobs = new NewestJob();
        Assert.True(await jobs.RunAsync(_ => Task.CompletedTask));
        Assert.True(await jobs.RunAsync(_ => Task.CompletedTask));
    }

    [Fact]
    public async Task ANewJobStopsTheOneUnderWayAndWaitsForItsEnd()
    {
        var jobs = new NewestJob();
        var cleanUp = new TaskCompletionSource();
        var firstStopped = new TaskCompletionSource();
        bool secondStarted = false;
        var first = jobs.RunAsync(async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            finally
            {
                firstStopped.SetResult();
                await cleanUp.Task;
                Assert.False(secondStarted);
            }
        });
        var second = jobs.RunAsync(_ =>
        {
            secondStarted = true;
            return Task.CompletedTask;
        });

        await firstStopped.Task;
        cleanUp.SetResult();
        Assert.False(await first);
        Assert.True(await second);
        Assert.True(secondStarted);
    }

    [Fact]
    public async Task OnlyTheNewestOfTheJobsThatWaitIsRun()
    {
        var jobs = new NewestJob();
        var end = new TaskCompletionSource();
        var ran = new List<int>();
        var runs = new List<Task<bool>> { jobs.RunAsync(_ => end.Task) };
        for (int i = 1; i <= 3; i++)
        {
            int job = i;
            runs.Add(jobs.RunAsync(_ =>
            {
                ran.Add(job);
                return Task.CompletedTask;
            }));
        }
        end.SetResult();
        bool[] newest = await Task.WhenAll(runs);
        Assert.Equal([false, false, false, true], newest);
        Assert.Equal([3], ran);
    }

    [Fact]
    public async Task AJobThatFailsSaysSoAndTheNextOneRuns()
    {
        var jobs = new NewestJob();
        await Assert.ThrowsAsync<InvalidOperationException>(() => jobs.RunAsync(_ => throw new InvalidOperationException()));
        Assert.True(await jobs.RunAsync(_ => Task.CompletedTask));
    }

    [Fact]
    public async Task AFailureAfterAnotherJobTookOverIsDropped()
    {
        var jobs = new NewestJob();
        var end = new TaskCompletionSource();
        var first = jobs.RunAsync(_ => end.Task);
        var second = jobs.RunAsync(_ => Task.CompletedTask);
        end.SetException(new InvalidOperationException());
        Assert.False(await first);
        Assert.True(await second);
    }
}
