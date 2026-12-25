// Copyright 2026 Charles Lee
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Immutable;

namespace FrameScrub.Core;

/// <summary>Platform-independent logical key identifier.</summary>
public enum LogicalKey
{
    Unknown,
    Space,
    Left,
    Right,
    Comma,
    Period,
    I,
    O,
    C,
    S,
    G,
    M,
    Escape,
    Home,
    End,
    Question,
}

[Flags]
public enum KeyMods
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
}

/// <summary>Key chord composed of a logical key and modifiers.</summary>
public readonly record struct KeyChord(LogicalKey Key, KeyMods Mods = KeyMods.None);

/// <summary>Active key scope stack entry, ordered innermost first.</summary>
public enum KeyScope
{
    Modal,
    TextInput,
    HelpOverlay,
    CropMode,
    Global,
}

/// <summary>High-level command produced by the pure keymap.</summary>
public enum ScrubCommand
{
    None,
    ClearOverlay,
    TogglePlayPause,
    StepBack1,
    StepForward1,
    StepBackLarge,
    StepForwardLarge,
    SetRangeIn,
    SetRangeOut,
    ToggleCropMode,
    Snapshot,
    ExportContactSheet,
    ToggleMute,
    SeekStart,
    SeekEnd,
    ToggleHelp,
}

/// <summary>Pure overlay scope computation + keymap resolution.</summary>
public static class Keymap
{
    /// <summary>Computes the active key scope stack from state, innermost first.</summary>
    public static ImmutableArray<KeyScope> ComputeScopes(ScrubState state)
    {
        var builder = ImmutableArray.CreateBuilder<KeyScope>();
        if (state.ModalOpen)
            builder.Add(KeyScope.Modal);
        if (state.TextInputFocused)
            builder.Add(KeyScope.TextInput);
        if (state.HelpVisible)
            builder.Add(KeyScope.HelpOverlay);
        if (state.CropMode)
            builder.Add(KeyScope.CropMode);
        builder.Add(KeyScope.Global);
        return builder.ToImmutable();
    }

    /// <summary>Resolves a key chord against the active scope stack (innermost first).</summary>
    public static ScrubCommand Resolve(KeyChord chord, ImmutableArray<KeyScope> scopes)
    {
        if (chord.Key == LogicalKey.Escape && chord.Mods == KeyMods.None)
            return ScrubCommand.ClearOverlay;

        foreach (var scope in scopes)
        {
            switch (scope)
            {
                case KeyScope.Modal:
                case KeyScope.TextInput:
                    // Swallow bare typing/navigation keys while a dialog or text box owns focus.
                    return ScrubCommand.None;

                case KeyScope.HelpOverlay:
                    if (chord is { Key: LogicalKey.Question })
                        return ScrubCommand.ToggleHelp;
                    return ScrubCommand.None;

                case KeyScope.CropMode:
                    // Allow transport stepping/range/snapshot while cropping; Esc exits crop mode.
                    continue;

                case KeyScope.Global:
                    return ResolveGlobal(chord);
            }
        }

        return ScrubCommand.None;
    }

    private static ScrubCommand ResolveGlobal(KeyChord chord) => chord switch
    {
        { Key: LogicalKey.Space, Mods: KeyMods.None } => ScrubCommand.TogglePlayPause,
        { Key: LogicalKey.Left, Mods: KeyMods.None } => ScrubCommand.StepBack1,
        { Key: LogicalKey.Comma, Mods: KeyMods.None } => ScrubCommand.StepBack1,
        { Key: LogicalKey.Right, Mods: KeyMods.None } => ScrubCommand.StepForward1,
        { Key: LogicalKey.Period, Mods: KeyMods.None } => ScrubCommand.StepForward1,
        { Key: LogicalKey.Left, Mods: KeyMods.Shift } => ScrubCommand.StepBackLarge,
        { Key: LogicalKey.Right, Mods: KeyMods.Shift } => ScrubCommand.StepForwardLarge,
        { Key: LogicalKey.I, Mods: KeyMods.None } => ScrubCommand.SetRangeIn,
        { Key: LogicalKey.O, Mods: KeyMods.None } => ScrubCommand.SetRangeOut,
        { Key: LogicalKey.C, Mods: KeyMods.None } => ScrubCommand.ToggleCropMode,
        { Key: LogicalKey.S, Mods: KeyMods.None } => ScrubCommand.Snapshot,
        { Key: LogicalKey.G, Mods: KeyMods.None } => ScrubCommand.ExportContactSheet,
        { Key: LogicalKey.M, Mods: KeyMods.None } => ScrubCommand.ToggleMute,
        { Key: LogicalKey.Home, Mods: KeyMods.None } => ScrubCommand.SeekStart,
        { Key: LogicalKey.End, Mods: KeyMods.None } => ScrubCommand.SeekEnd,
        { Key: LogicalKey.Question } => ScrubCommand.ToggleHelp,
        _ => ScrubCommand.None,
    };

    /// <summary>Converts a resolved <see cref="ScrubCommand"/> into a <see cref="ScrubInput"/>.</summary>
    public static ScrubInput? ToInput(ScrubCommand command, ScrubState state) => command switch
    {
        ScrubCommand.ClearOverlay => new ScrubInput.ClearOverlay(),
        ScrubCommand.TogglePlayPause => new ScrubInput.TogglePlayPause(),
        ScrubCommand.StepBack1 => new ScrubInput.StepFrames(-1),
        ScrubCommand.StepForward1 => new ScrubInput.StepFrames(1),
        ScrubCommand.StepBackLarge => BuildLargeStep(state, -1),
        ScrubCommand.StepForwardLarge => BuildLargeStep(state, 1),
        ScrubCommand.SetRangeIn => new ScrubInput.SetRangeIn(),
        ScrubCommand.SetRangeOut => new ScrubInput.SetRangeOut(),
        ScrubCommand.ToggleCropMode => new ScrubInput.ToggleCropMode(),
        ScrubCommand.Snapshot => new ScrubInput.RequestSnapshot(),
        ScrubCommand.ExportContactSheet => new ScrubInput.RequestContactSheetExport(),
        ScrubCommand.ToggleMute => new ScrubInput.ToggleMute(),
        ScrubCommand.SeekStart => new ScrubInput.Seek(TimeSpan.Zero, PauseFirst: true),
        ScrubCommand.SeekEnd => state.Video is { } v ? new ScrubInput.Seek(v.Duration, PauseFirst: true) : null,
        ScrubCommand.ToggleHelp => new ScrubInput.SetHelpVisible(!state.HelpVisible),
        _ => null,
    };

    private static ScrubInput BuildLargeStep(ScrubState state, int sign)
    {
        if (state is { Video: { FrameRate: > 0 } v, CurrentFrameIndex: { } frame })
        {
            long target = Math.Max(0, frame + state.PendingMoves.StepsOwed + 10 * sign);
            return new ScrubInput.Seek(TimeFormat.MiddleOfFrame(target, v.FrameRate), PauseFirst: true);
        }
        return new ScrubInput.Seek(state.Position + TimeSpan.FromMilliseconds(500 * sign), PauseFirst: true);
    }
}
