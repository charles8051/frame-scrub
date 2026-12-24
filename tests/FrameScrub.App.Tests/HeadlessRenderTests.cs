// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using FrameScrub.App;
using FrameScrub.Core;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(FrameScrub.App.Tests.TestAppBuilder))]

namespace FrameScrub.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<FrameScrub.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
            })
            .WithInterFont();
}

public sealed class HeadlessRenderTests
{
    private static readonly VideoInfo PreviewVideo = new(
        FilePath: "demo_clip.mp4",
        ContainerName: "mov,mp4",
        CodecName: "h264",
        Width: 1920,
        Height: 1080,
        FrameRate: 30.0,
        Duration: TimeSpan.FromSeconds(12.5),
        HasAudio: true,
        AudioSampleRate: 48000,
        AudioChannels: 2);

    [AvaloniaTheory]
    [InlineData(false, "main-dark.png")]
    [InlineData(true, "main-light.png")]
    public void RendersMainWindowAt1920x1080(bool light, string fileName)
    {
        Application.Current!.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;

        var window = new MainWindow(new AppLaunchOptions(LightTheme: light), enableLiveControl: false);
        window.ApplyPreviewState(ScrubState.Initial with
        {
            Video = PreviewVideo,
            PlayState = ScrubPlayState.Paused,
            Position = TimeSpan.FromSeconds(4.2),
            CurrentFrameIndex = 126,
            RangeIn = TimeSpan.FromSeconds(1.5),
            RangeOut = TimeSpan.FromSeconds(8.75),
            Crop = new CropRect(320, 180, 1280, 720),
            CropMode = true,
            Downsample = DownsampleSpec.FromMaxBounds(640, 360),
            Theme = light ? ScrubThemeMode.Light : ScrubThemeMode.Dark,
            StatusMessage = "00:04.200 (f126)",
        });

        window.Show();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Assert.Equal(1920, frame!.PixelSize.Width);
        Assert.Equal(1080, frame.PixelSize.Height);

        string renderDir = Environment.GetEnvironmentVariable("FRAMESCRUB_RENDER_DIR")
            ?? Path.Combine(FindRepoRoot(), "renders");
        Directory.CreateDirectory(renderDir);
        string outPath = Path.Combine(renderDir, fileName);
        frame.Save(outPath, PngBitmapEncoderOptions.Default);

        Assert.True(new FileInfo(outPath).Length > 1024);
        window.Close();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "frame-scrub.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }
}
