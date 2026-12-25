// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using Avalonia;

namespace FrameScrub.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.LaunchOptions = ParseArgs(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    internal static AppLaunchOptions ParseArgs(string[] args)
    {
        string? videoPath = null;
        string? seekSpec = null;
        bool muted = false;
        string? logFile = null;
        double? exitAfter = null;
        bool light = false;
        bool cpuView = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seek" when i + 1 < args.Length:
                    seekSpec = args[++i];
                    break;
                case "--muted":
                    muted = true;
                    break;
                case "--log-file" when i + 1 < args.Length:
                    logFile = args[++i];
                    break;
                case "--exit-after" when i + 1 < args.Length:
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) && sec > 0)
                        exitAfter = sec;
                    break;
                case "--light":
                    light = true;
                    break;
                case "--cpu-view":
                    cpuView = true;
                    break;
                default:
                    if (!args[i].StartsWith("--", StringComparison.Ordinal) && videoPath is null)
                        videoPath = args[i];
                    break;
            }
        }

        return new AppLaunchOptions(videoPath, seekSpec, muted, logFile, exitAfter, light, cpuView);
    }
}
