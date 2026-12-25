// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using FrameScrub.Core;
using FrameScrub.Core.Control;
using Xunit;

namespace FrameScrub.Core.Tests;

public sealed class ControlProtocolTests
{
    private static readonly VideoInfo SampleVideo = new(
        "test.mp4", "mov,mp4", "h264", 1280, 720, 30.0, TimeSpan.FromSeconds(5), false);

    [Fact]
    public void RequestAndResponseRoundTripViaSourceGenCodec()
    {
        ControlRequest[] requests =
        [
            new ControlRequest.Status(),
            new ControlRequest.Open("demo.mp4"),
            new ControlRequest.Seek(TimeSpec: "f45"),
            new ControlRequest.Step(-2),
            new ControlRequest.CropCenter(640, 360),
            new ControlRequest.DownsampleMax(MaxWidth: 640),
            new ControlRequest.Snapshot("out.png", AtSpec: "1.5s"),
            new ControlRequest.Sample("frames", Fps: 2, SheetPath: "sheet.png", WriteManifest: true),
            new ControlRequest.Quit(),
        ];

        foreach (var req in requests)
        {
            string line = ControlCodec.EncodeRequest(req);
            var decoded = ControlCodec.DecodeRequest(line);
            Assert.True(decoded.IsOk, decoded.Error?.Message);
            Assert.Equal(req.GetType(), decoded.Value!.GetType());
        }

        var status = ControlHandler.BuildStatus(ScrubState.Initial with { Video = SampleVideo }, 1234, 1);
        string respLine = ControlCodec.EncodeResponse(new ControlResponse.StatusOk(status));
        var decodedResp = ControlCodec.DecodeResponse(respLine);
        Assert.True(decodedResp.IsOk);
        var statusOk = Assert.IsType<ControlResponse.StatusOk>(decodedResp.Value);
        Assert.Equal(1280, statusOk.Status.Video!.Width);
    }

    [Fact]
    public void DecodeRejectsMalformedRequestsAndBadLiveRecords()
    {
        Assert.False(ControlCodec.DecodeRequest("").IsOk);
        Assert.False(ControlCodec.DecodeRequest("{not-json").IsOk);
        Assert.False(ControlCodec.DecodeRequest("{\"verb\":\"unknown\"}").IsOk);

        var badVersion = new LiveRecord(99, 10, 1, LiveRecord.EndpointName(10, 1), null, "empty");
        Assert.Equal(
            ControlErrors.RecordVersion,
            ControlCodec.DecodeLiveRecord(ControlCodec.EncodeLiveRecord(badVersion), 10, 1).Error!.Code);

        var badEndpoint = new LiveRecord(1, 10, 1, "wrong-endpoint", null, "empty");
        Assert.Equal(
            ControlErrors.RecordEndpoint,
            ControlCodec.DecodeLiveRecord(ControlCodec.EncodeLiveRecord(badEndpoint), 10, 1).Error!.Code);
    }

    [Fact]
    public void HandlerPlansStatusAndRefusesNoVideoSeek()
    {
        var noVideo = ControlHandler.Plan(ScrubState.Initial, new ControlRequest.Seek(Seconds: 1), 42, 1);
        var err = Assert.IsType<ControlPlan.Immediate>(noVideo);
        Assert.Equal(ControlErrors.NoVideo, Assert.IsType<ControlResponse.Error>(err.Response).Failure.Code);

        var loaded = ScrubState.Initial with { Video = SampleVideo };
        var seek = ControlHandler.Plan(loaded, new ControlRequest.Seek(TimeSpec: "f30"), 42, 1);
        var dispatch = Assert.IsType<ControlPlan.DispatchInput>(seek);
        Assert.True(dispatch.WaitForLanding);
        Assert.Equal(TimeFormat.MiddleOfFrame(30, SampleVideo.FrameRate), Assert.IsType<ScrubInput.Seek>(dispatch.Input).Position);
    }
}
