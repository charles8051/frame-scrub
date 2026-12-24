// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Globalization;
using System.Text.RegularExpressions;

namespace FrameScrub.Control;

/// <summary>Paths and filename parsing for live-control discovery records.</summary>
public static partial class LivePaths
{
    public const string LiveDirEnvVar = "FRAMESCRUB_LIVE_DIR";

    /// <summary>Returns the configured live directory, honoring <c>FRAMESCRUB_LIVE_DIR</c>.</summary>
    public static string GetLiveDirectory()
    {
        string? overrideDir = Environment.GetEnvironmentVariable(LiveDirEnvVar);
        if (!string.IsNullOrWhiteSpace(overrideDir))
            return Path.GetFullPath(overrideDir);

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Path.GetTempPath();
        return Path.Combine(localAppData, "frame-scrub", "live");
    }

    public static string GetRecordPath(string liveDir, int pid, int window) =>
        Path.Combine(liveDir, $"{pid}-{window}.json");

    public static string GetSocketPath(string liveDir, string endpoint) =>
        Path.Combine(liveDir, $"{endpoint}.sock");

    public static bool TryParseRecordFileName(string fileName, out int pid, out int window)
    {
        pid = 0;
        window = 0;
        var match = RecordNameRegex().Match(fileName);
        if (!match.Success)
            return false;

        return int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid)
            && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out window)
            && pid > 0
            && window > 0;
    }

    [GeneratedRegex(@"^(\d+)-(\d+)\.json$")]
    private static partial Regex RecordNameRegex();
}
