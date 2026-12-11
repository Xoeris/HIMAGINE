# HIMAGINE

HIMAGINE is a video editor with a desktop app (Avalonia, .NET 8) and an Android app (Kotlin). Both put video clips on a
main track, stack text, pictures, video and sound over it, change speed with interpolated slow motion, record
voiceovers and export an MP4.

The source is public and the license is proprietary. You can read it, build it and run it for yourself, but you cannot
redistribute it or reuse it in another product. See [License](#license).

## What it can do

| Feature | Desktop | Android |
|---|---|---|
| Drafts saved automatically, and projects saved by name | yes | yes |
| Main video track: add, split, duplicate, delete, undo and redo | yes | yes |
| Text, picture and video layers, restacked and trimmed on the timeline | yes | yes |
| Move, resize, rotate and fade on the picture, with a snapping magnet | yes | yes |
| Speed from 0.25x to 4x, pitch kept, slow motion filled in by XIME's frame interpolation | yes | yes |
| Music tracks, voiceover, volume and mute | yes | yes |
| Export 1080p 30 fps H.264/AAC MP4, wide or upright | yes | yes |
| Colour adjustments (exposure, contrast, saturation, temperature, vignette) | yes | no |
| Size keyframes on main clips | yes | no |
| Show or hide a layer | yes | no |

## The desktop editor

The window follows the layout of motion graphics editors such as EffectCraft:

- **Menus** in the title bar, in HENGINE's style, with Save and Export at its right, and a narrow **tool sidebar** down the left like HENGINE's: selection (V), hand (H), zoom (Z) and rotate (W) tools, new text, overlay, video,
  music, voiceover, split, and the snapping switch.
- **Project** on the left lists the files and titles in the composition.
- **Composition** in the middle is the picture. Drag an item to move it, drag a red handle to resize it.
- **Preview** and **Properties** on the right. Blue numbers can be dragged sideways or clicked and typed.
- **Timeline** along the bottom: one row per layer, topmost first, then the main video and the sounds. The eye and
  speaker switches hide and mute. Drag a selected bar to move it, or either end to trim it.

Help, Keyboard shortcuts lists the keys.

The separate Hub (`HIMAGINEHub`) is the home screen, in the same design as HENGINE Hub:

- **Projects** shows your drafts and saved projects, their disk usage and recent activity. Click one to open it;
  its menu renames or deletes it.
- **Templates** starts a landscape or portrait video.
- **Editor** and **About** show what is installed and where projects are kept.

The editor is opened from the Hub. Run on its own it opens the Hub instead; set `HIMAGINE_ALLOW_DIRECT=1` to skip
that while developing.

## Project layout

| Folder | What is in it |
|---|---|
| `shared/` | the desktop engine: project model and files, edits, compositor (SkiaSharp), frame decoding, slow motion, sound mixing, export |
| `Editor/app/` | the desktop editor window |
| `Hub/app/` | the desktop home screen |
| `Android/` | the Android app |
| `tests/` | tests for the desktop engine |

The preview and the export are drawn by the same compositor. Video is decoded and encoded by the system's `ffmpeg`.
Projects are folders under `~/.local/share/HIMAGINE/projects/`, each with a `project.json` in the same shape the
Android app writes. They refer to your media files where they are.

## App icon

The wordmark is `branding/himagine_wordmark.svg`, drawn in the lettering of HENGINE's with HIDE's E. The logo is `branding/himagine_logo.svg`. `branding/make-icons.py` builds every desktop and Android icon from it, in the
same tile design as HENGINE's icon.

## Building and running

HLIB and XIME must be checked out at `../../libraries/open-source/` relative to this repository.

### Desktop on Linux

You need the .NET SDK (8 or newer, with the .NET 8 runtime), a C compiler, and `ffmpeg`, `ffprobe` and `ffplay`.
Voiceover records from the PulseAudio or PipeWire default microphone.

Install for your user, with a menu entry and a `himagine` command:

```bash
./install-desktop.sh
```

Or run from the source tree:

```bash
dotnet build HIMAGINE.sln
```

```bash
dotnet run --project Hub/app
```

Run the tests:

```bash
dotnet test tests
```

### Android

There is no Gradle wrapper in `Android/`, so open the folder in Android Studio or run Gradle 9.6 or newer:

```bash
cd Android
gradle :app:assembleRelease
```

The app uses XIME's `XIME.UI` and `XIME.Studio` modules. `XIME.Studio` holds the MediaCodec exporter, preview mixer and
voice recorder, and builds HLIB's `HLIB.Audio` for the resampling and mixing.

## Known limits

- The desktop app has been run on Linux only. Smooth slow motion is built on Linux only.
- Speed and size keyframes apply to main-track clips only.
- The desktop preview is drawn on the CPU at half resolution, so heavy projects may drop frames while playing.
- Projects refer to your media files, so a moved or deleted file drops out of the project.
- On Android, effects, captions, filters and adjustments are not built.

## License

HIMAGINE is proprietary software with public source, distributed under the [HIMAGINE Source-Visible Proprietary
License](LICENSE.md). You may read, build and run it for your own use. You may not redistribute it, fork it or reuse its
code in another product. Third-party components, including Avalonia, SkiaSharp and the Inter font package, keep their
own licenses.

Copyright (c) 2018 - 2026 Xoeris. All rights reserved.
