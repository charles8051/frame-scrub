// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Text.RegularExpressions;
using Xunit;

namespace FrameScrub.App.Tests;

public sealed partial class UiHexGuardrailTests
{
    [Fact]
    public void NoHexColorLiteralsAppearInAxamlOutsideTokens()
    {
        string repoRoot = FindRepoRoot();
        var violations = new List<string>();

        foreach (string file in Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), "*.axaml", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(file), "Tokens.axaml", StringComparison.OrdinalIgnoreCase))
                continue;

            string text = File.ReadAllText(file);
            // Strip XML comments before scanning.
            string stripped = XmlCommentRegex().Replace(text, string.Empty);
            foreach (Match m in HexColorRegex().Matches(stripped))
            {
                violations.Add($"{Path.GetRelativePath(repoRoot, file)}: {m.Value}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Found hex colour literal(s) outside Tokens.axaml:\n" + string.Join('\n', violations));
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
        throw new DirectoryNotFoundException("Could not locate repository root containing frame-scrub.slnx.");
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlCommentRegex();

    [GeneratedRegex(@"#[0-9A-Fa-f]{3,8}\b")]
    private static partial Regex HexColorRegex();
}
