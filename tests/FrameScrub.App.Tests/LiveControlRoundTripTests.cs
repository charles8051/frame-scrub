// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using FrameScrub.Control;
using FrameScrub.Core;
using FrameScrub.Core.Control;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed class LiveControlRoundTripTests
{
    [Fact]
    public async Task ServerAndClientRoundTripThroughIsolatedLiveDir()
    {
        var ct = TestContext.Current.CancellationToken;
        string liveDir = Path.Combine(Path.GetTempPath(), $"frame-scrub-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(liveDir);
        var state = ScrubState.Initial with
        {
            Video = new VideoInfo("clip.mp4", "mov,mp4", "h264", 640, 360, 30, TimeSpan.FromSeconds(5), false),
            PlayState = ScrubPlayState.Paused,
        };

        try
        {
            await using (var server = new ControlServer(
                window: 1,
                (req, _) =>
                {
                    var plan = ControlHandler.Plan(state, req, Environment.ProcessId, 1);
                    return Task.FromResult<ControlResponse>(plan switch
                    {
                        ControlPlan.Immediate imm => imm.Response,
                        ControlPlan.DispatchInput d => new ControlResponse.FrameLandedOk(
                            "Shown", 1.0, "00:00:01.000", 30, "paused"),
                        _ => ControlResponse.Error.Of(ControlErrors.RequestInvalid, "Not handled in stub"),
                    });
                },
                liveDirOverride: liveDir))
            {
                server.Start("clip.mp4", "paused");

                var discovered = ControlClient.ListLiveWindows(liveDir);
                Assert.Single(discovered);
                Assert.Equal(Environment.ProcessId, discovered[0].Pid);

                var statusResp = await ControlClient.SendAsync(
                    discovered[0], new ControlRequest.Status(), liveDirOverride: liveDir, cancellationToken: ct);
                var statusOk = Assert.IsType<ControlResponse.StatusOk>(statusResp);
                Assert.Equal(640, statusOk.Status.Video!.Width);

                var stepResp = await ControlClient.SendAsync(
                    discovered[0], new ControlRequest.Step(1), liveDirOverride: liveDir, cancellationToken: ct);
                var landed = Assert.IsType<ControlResponse.FrameLandedOk>(stepResp);
                Assert.Equal("Shown", landed.Outcome);
                Assert.Equal(30, landed.FrameIndex);
            }

            Assert.Empty(ControlClient.ListLiveWindows(liveDir));
        }
        finally
        {
            try { Directory.Delete(liveDir, recursive: true); } catch { }
        }
    }
}
