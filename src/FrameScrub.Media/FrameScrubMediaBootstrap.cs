// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using FrameFlow.Native;

namespace FrameScrub.Media;

/// <summary>One-shot FFmpeg native bootstrapper shared by headless CLI and desktop app paths.</summary>
public static class FrameScrubMediaBootstrap
{
    private static readonly Lock Gate = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        if (Volatile.Read(ref _initialized))
            return;

        lock (Gate)
        {
            if (_initialized)
                return;

            var bootstrapper = new FrameFlowBootstrapper(new FrameFlowNativeOptions
            {
                UseBundledBinaries = true,
                ProbeSystemLibraries = true,
            });
            var result = bootstrapper.Initialize();
            if (!result.IsSuccess)
                throw new InvalidOperationException($"FrameFlow native bootstrap failed: {result.Message}");

            _initialized = true;
        }
    }
}
