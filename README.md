# frame-scrub

Frame-accurate desktop video scrubber and agent-controllable frame sampler built on [FrameFlow](https://github.com/charles8051/frame-flow) and Avalonia.

## Architecture

- `src/FrameScrub.Core` — Pure immutable state machine (`ScrubReducer`), overlay-scoped `Keymap`, crop/downsample geometry, sampling & contact-sheet layout planner, and source-generated live-control protocol (`FrameScrub.Core.Control`).
- `src/FrameScrub.Theme` — Compact dark and light Avalonia theme (`Tokens.axaml`, `Theme.axaml`). All colours live in `Tokens.axaml` and are consumed via `{DynamicResource ...}`.
- `src/FrameScrub.Media` — Headless video probe, crop/downsample, PNG/JPEG encoding, and contact-sheet compositor backed by `FrameFlow.Decoding`, `FrameFlow.Player` (`FrameFlowPass`), and `SkiaSharp` (no external `ffmpeg` binary required).
- `src/FrameScrub.Control` — Current-user-only named-pipe (Windows) / 0700 Unix-socket IPC server and discovery client. Honours `FRAMESCRUB_LIVE_DIR`.
- `src/FrameScrub.App` — Avalonia desktop scrubber using `FrameFlowPlayer`, `AvaloniaVideoSink`, `FrameFlowVideoView`, `OpenAlAudioSink`, `SeekToFrameAsync`, and `StepAsync`, with an interactive crop overlay and In/Out scrub timeline.
- `src/FrameScrub.Cli` — `frame-scrub` command-line tool for driving live windows or running headless probes, snapshots, frame sequences, and contact sheets.

## Prerequisites & Local FrameFlow Feed

FrameFlow's `SeekToFrameAsync` and `StepAsync` APIs are not yet in a published nuget.org release. Until a release containing those APIs ships, pack a local checkout of `frame-flow` into `.local-nuget/` (gitignored):

```powershell
./scripts/pack-local-frameflow.ps1 -FrameFlowDir <path-to-frame-flow>
```

The script packs the required FrameFlow assemblies (version `0.20.0-local.1`, targeting Avalonia `12.*`) into `.local-nuget/`, which `nuget.config` resolves ahead of nuget.org. `FrameFlow.Native.Runtime` (`0.11.0`) is restored from nuget.org and ships the FFmpeg native libraries.

## Build & Test

```powershell
dotnet build frame-scrub.slnx -c Release
dotnet test tests/FrameScrub.Core.Tests -c Release
dotnet test tests/FrameScrub.App.Tests -c Release
```

Run test projects sequentially.

## Desktop App

```powershell
dotnet run --project src/FrameScrub.App -c Release -- [video-path] [--seek <time|fN>] [--muted] [--log-file <path>] [--exit-after <sec>] [--light]
```

### Keyboard Shortcuts

| Key | Action |
|---|---|
| `Space` | Play / Pause |
| `Left` / `,` | Step back 1 frame |
| `Right` / `.` | Step forward 1 frame |
| `Shift+Left` / `Shift+Right` | Jump back / forward 10 frames (0.5 s if FPS is unknown) |
| `I` / `O` | Set In / Out range point |
| `C` | Toggle crop mode |
| `S` | Save snapshot |
| `G` | Export contact sheet |
| `M` | Toggle mute |
| `Home` / `End` | Seek start / end |
| `Esc` | Clear active overlay or exit crop mode |

## CLI (`frame-scrub`)

### Live Window Control

```text
frame-scrub list [--json]
frame-scrub status [--pid <n>] [--json]
frame-scrub open <path> [--pid <n>]
frame-scrub seek <time|fN> [--pid <n>]
frame-scrub step <+1|-1|+N|-N> [--pid <n>]
frame-scrub play [--pid <n>]
frame-scrub pause [--pid <n>]
frame-scrub range --in <t> --out <t> | --clear [--pid <n>]
frame-scrub crop --rect <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h> | --clear [--pid <n>]
frame-scrub downsample --scale <f> | --max-width <px> [--max-height <px>] | --clear [--pid <n>]
frame-scrub quit [--pid <n>]
```

### Capture & Probe (live window, or standalone with `--file <video>`)

```text
frame-scrub probe --file <video> [--json]

frame-scrub snapshot --out <path> [--at <t>]
  [--crop <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h>]
  [--scale <f> | --max-width <px> [--max-height <px>]]
  [--format png|jpg] [--quality <1..100>] [--file <video>] [--pid <n>] [--json]

frame-scrub sample --dir <dir> [--from <t>] [--to <t>]
  (--fps <hz> | --interval-ms <ms> | --every-frames <n> | --count <n>)
  [--crop <x,y,w,h> | --center <w>x<h> | --norm <x,y,w,h>]
  [--scale <f> | --max-width <px> [--max-height <px>]]
  [--sheet <path> [--cols <n>] [--tile-width <px>] [--timestamps|--no-timestamps]]
  [--format png|jpg] [--quality <1..100>] [--manifest] [--file <video>] [--pid <n>] [--json]
```

## License

Copyright 2026 Charles Lee. Licensed under the [GNU Affero General Public License, version 3 only](LICENSE.md) (`AGPL-3.0-only`).
