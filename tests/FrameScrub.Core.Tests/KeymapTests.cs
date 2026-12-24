// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using FrameScrub.Core;
using Xunit;

namespace FrameScrub.Core.Tests;

public sealed class KeymapTests
{
    [Theory]
    [InlineData(LogicalKey.Space, KeyMods.None, ScrubCommand.TogglePlayPause)]
    [InlineData(LogicalKey.Left, KeyMods.None, ScrubCommand.StepBack1)]
    [InlineData(LogicalKey.Comma, KeyMods.None, ScrubCommand.StepBack1)]
    [InlineData(LogicalKey.Right, KeyMods.None, ScrubCommand.StepForward1)]
    [InlineData(LogicalKey.Period, KeyMods.None, ScrubCommand.StepForward1)]
    [InlineData(LogicalKey.Left, KeyMods.Shift, ScrubCommand.StepBackLarge)]
    [InlineData(LogicalKey.Right, KeyMods.Shift, ScrubCommand.StepForwardLarge)]
    [InlineData(LogicalKey.I, KeyMods.None, ScrubCommand.SetRangeIn)]
    [InlineData(LogicalKey.O, KeyMods.None, ScrubCommand.SetRangeOut)]
    [InlineData(LogicalKey.C, KeyMods.None, ScrubCommand.ToggleCropMode)]
    [InlineData(LogicalKey.S, KeyMods.None, ScrubCommand.Snapshot)]
    [InlineData(LogicalKey.G, KeyMods.None, ScrubCommand.ExportContactSheet)]
    [InlineData(LogicalKey.M, KeyMods.None, ScrubCommand.ToggleMute)]
    [InlineData(LogicalKey.Escape, KeyMods.None, ScrubCommand.ClearOverlay)]
    public void GlobalBindingsResolveExpectedCommands(LogicalKey key, KeyMods mods, ScrubCommand expected)
    {
        var scopes = Keymap.ComputeScopes(ScrubState.Initial);
        var actual = Keymap.Resolve(new KeyChord(key, mods), scopes);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TextInputSwallowsTransportKeysButAllowsEscape()
    {
        var state = ScrubState.Initial with { TextInputFocused = true };
        var scopes = Keymap.ComputeScopes(state);

        Assert.Equal(ScrubCommand.None, Keymap.Resolve(new KeyChord(LogicalKey.Space), scopes));
        Assert.Equal(ScrubCommand.None, Keymap.Resolve(new KeyChord(LogicalKey.S), scopes));
        Assert.Equal(ScrubCommand.None, Keymap.Resolve(new KeyChord(LogicalKey.Left), scopes));
        Assert.Equal(ScrubCommand.ClearOverlay, Keymap.Resolve(new KeyChord(LogicalKey.Escape), scopes));
    }

    [Fact]
    public void CropModeStillAllowsSteppingAndEscapeClears()
    {
        var state = ScrubState.Initial with { CropMode = true };
        var scopes = Keymap.ComputeScopes(state);

        Assert.Equal(ScrubCommand.StepForward1, Keymap.Resolve(new KeyChord(LogicalKey.Right), scopes));
        Assert.Equal(ScrubCommand.ClearOverlay, Keymap.Resolve(new KeyChord(LogicalKey.Escape), scopes));
    }
}
