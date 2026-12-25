// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using FrameScrub.Core;

namespace FrameScrub.App;

public sealed record AppLaunchOptions(
    string? VideoPath = null,
    string? SeekSpec = null,
    bool Muted = false,
    string? LogFile = null,
    double? ExitAfterSeconds = null,
    bool LightTheme = false,
    bool CpuView = false);

public partial class App : Application
{
    public static AppLaunchOptions LaunchOptions { get; set; } = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        RequestedThemeVariant = LaunchOptions.LightTheme ? ThemeVariant.Light : ThemeVariant.Dark;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(LaunchOptions, enableLiveControl: true);
            desktop.MainWindow = window;

            if (LaunchOptions.ExitAfterSeconds is { } sec && sec > 0)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(sec)).ConfigureAwait(false);
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(window.Close);
                });
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
