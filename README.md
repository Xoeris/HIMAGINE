# HIMAGINE

HIMAGINE is a video, motion graphics and color grading studio with a desktop app (Avalonia, .NET 8) and an Android app
(Kotlin). It models a project as a multi-track timeline of clips with keyframed properties and per-clip color grades,
and previews it through `HLIB.Imaging`, a native C++ compositor that the two apps call over a C ABI.

The source is public and the license is proprietary. You can read it, build it and run it for yourself, but you cannot
redistribute it or reuse it in another product. See [License](#license).

> Status: early prototype, version 0.1. The timeline, keyframe, split and color grade logic is real and runs in native
> code. The preview, however, is a procedural stand-in: HIMAGINE does not decode video, images or audio yet, so a clip
> shows as a colored animated block, not as footage. Nothing in this repository has been built or run on Windows, macOS
> or a physical Android device by the author of this document. See [Known limits](#known-limits).

## What it can do

| You want to | Where | What actually happens today |
|---|---|---|
| Start a project from a preset | Hub, Templates tab | four templates (1080p motion, 4K 24 fps grade, 9:16 vertical, 1440p all-in-one) open the editor with that resolution and frame rate |
| Reopen a recent project | Hub, Projects tab | a list of recent entries (name, size, fps, path) is read from `projects.json` and relaunches the editor with those values |
| Search projects and templates | Hub, search box | filters the current list by name |
| Lay out clips on four tracks | Desktop editor | video, motion/FX, text and audio lanes; clips are added at the playhead with a fixed 3 second length |
| Cut a clip in two | Desktop editor, Split | splits the video clip under the playhead into two, the right half is named "(Part 2)" |
| Animate scale | Desktop editor, Keyframe | writes an ease-in-out scale keyframe at the playhead; scale between keyframes is interpolated |
| Grade color | Desktop editor, Color panel | exposure, contrast, saturation, temperature and vignette sliders, plus three presets (Rec.709 Neutral, Cinema Teal and Amber, High-Contrast Noir) |
| Scrub and play | Desktop editor | a slider and a play button drive a 480x270 RGBA8 preview at about 30 ticks per second |
| Mute the audio track | Desktop editor | sets the track's muted flag, which also hides it from the preview pass |
| Dump the composition as JSON | Desktop editor, Export | gets the JSON string from the native library and shows its byte count in the status bar, nothing is written to disk |
| Edit video on a phone | Android editor | layers of text, pictures and video, several audio tracks, voiceover, drafts and saved projects, MP4 export |

## Contents

- [What it can do](#what-it-can-do)
- [How it works](#how-it-works)
- [Architecture](#architecture)
- [The imaging core](#the-imaging-core)
- [Relation to HLIB, HENGINE and XIME](#relation-to-hlib-hengine-and-xime)
- [Project layout](#project-layout)
- [Building and running](#building-and-running)
- [Known limits](#known-limits)
- [License](#license)

## How it works

The idea is to keep the editing model and the pixel math in one native library and keep the apps thin.

1. An app creates a composition with a width, height and frame rate. The native side returns an opaque handle.
2. The app adds tracks (`Video`, `Audio`, `Text`, `Effect`, `Adjustment`) and clips on them. Every clip has a start, a
   duration, a name, a source URI string and an accent color.
3. The app can set keyframes on a clip property by name (the compositor reads `opacity`, `scale`, `posX` and `posY`) with
   an easing (`Linear`, `EaseIn`, `EaseOut`, `EaseInOut`, `Bezier`) and set a color grade on a clip.
4. To draw a frame, the app hands the library a time, a size and a byte buffer. The library fills the buffer with
   RGBA8 pixels, and the app copies it into a bitmap.

In the desktop editor a `DispatcherTimer` ticks every 33 ms. While playing it advances the playhead by 0.033 s, wraps at
the end of the composition, moves the scrub slider and renders one frame. Changing a grade slider re-applies the grade
to every clip on the video and effect tracks and re-renders.

The composition always reports at least 10 seconds as its duration on the .NET side, even when the clips are shorter.

### What the compositor draws

For each pixel it first paints a dark animated gradient as the canvas. Then, for every visible, unmuted, non-audio track
and every clip that covers the current time, it evaluates opacity, scale, posX and posY (keyframes first, clip defaults
otherwise) and draws a rectangle centered on the frame. Text clips use a flatter rectangle. The rectangle is filled with
a procedural pattern derived from the clip's accent color and a sine wave over time, not from the clip's source. Each
pixel then goes through the clip's color grade and is alpha-blended over what is already there.

The grade, in order: exposure as `2^stops`, a temperature shift on red and blue, per-channel lift, gain and gamma,
contrast around a 0.5 pivot, saturation against Rec.601 luma, and a radial vignette. This is the part that behaves like a
real grading pipeline. It runs on the CPU, one pixel at a time.

## Architecture

```
                 +---------------------------+      +---------------------------+
                 |  Hub/app  HIMAGINEHub     |      |  Android/  HubActivity    |
                 |  Avalonia 12 window       |      |  Material 3, Kotlin       |
                 +-------------+-------------+      +-------------+-------------+
                               | starts a process                 | startActivity
                               v                                  v
                 +---------------------------+      +---------------------------+
                 |  Editor/app  HIMAGINE     |      |  EditorActivity           |
                 |  Avalonia 12 window       |      |  TimelineView (Canvas)    |
                 +-------------+-------------+      +-------------+-------------+
                               |                                  |
                 +-------------v-------------+      +-------------v-------------+
                 |  shared/  HIMAGINE.Shared |      |  hlib.imaging.HlibImaging |
                 |  CompositionSession       |      |  (Java, JNI)              |
                 |  ProjectStore             |      +-------------+-------------+
                 +-------------+-------------+                    |
                               |                                  |
                 +-------------v-------------+      +-------------v-------------+
                 |  HLIB.Imaging (.NET)      |      |  libhlib_imaging_jni      |
                 |  P/Invoke, NativeComp.    |      +-------------+-------------+
                 +-------------+-------------+                    |
                               +----------------+-----------------+
                                                v
                                +-------------------------------+
                                |  libhlib_imaging_c  (C ABI)   |
                                |  HLIB::Imaging  (C++20)       |
                                |  Composition + compositor     |
                                +-------------------------------+
```

The Hub and the Editor are two separate executables. The Hub does not host the editor. `EditorLauncher` first looks for
a built binary at `Editor/app/bin/Debug/net8.0/HIMAGINE` (with `.exe` on Windows). If that is missing it falls back to
`dotnet run --project Editor/app/HIMAGINE.csproj`. It passes the project as command line arguments
(`--name`, `--width`, `--height`, `--fps`), and the editor reads them in `Program.Main`. If neither the binary nor the
project file exists, nothing happens and no error is shown. Because the launcher looks in a `Debug` folder, it expects
a Debug build of the editor; a Release-only build will take the `dotnet run` path.

`shared/` holds two things:

- `CompositionSession`, a managed wrapper over the P/Invoke class. It creates four tracks (V1 Main Video, V2 Motion/FX,
  T1 Titles and Captions, A1 Soundtrack), keeps a managed list of clips so the UI can draw the timeline, and implements
  split, scale keyframes, applying a grade and muting. A new session is seeded with a demo timeline of five clips and
  three scale keyframes on the first clip, so the editor is never empty.
- `ProjectStore`, which holds the four templates and reads and writes the recent-projects list as JSON in
  `<ApplicationData>/HIMAGINE/projects.json` (on Linux that resolves under `~/.config`). It keeps at most 20 entries and
  swallows I/O errors silently. If the file is missing, empty or unreadable, it returns three built-in sample entries.

The Android app has its own path: `HubActivity` shows the drafts and projects saved on the phone, and `EditorActivity`
keeps each one as JSON in the app's private storage through XIME.Studio's `ProjectStore`.

## The imaging core

`HLIB.Imaging` is not part of this repository. It lives in HLIB, next to this project in the workspace, and is built from
`libraries/open-source/HLIB/imaging`. This repository references it in three places:

- the solution and `shared/HIMAGINE.Shared.csproj` pull in the .NET binding project by relative path,
- `Editor/app/HIMAGINE.csproj` copies `libhlib_c.so` and `libhlib_imaging_c.so` from HLIB's `build/` folder next to the
  editor binary when they exist,
- `Android/app/build.gradle` points CMake at HLIB's `CMakeLists.txt` and adds HLIB's JNI Java sources to the app.

The data model is in `Timeline.hpp`: tracks with `muted`, `locked` and `visible` flags; clips with trim, speed, opacity,
position, scale, rotation, volume, blend mode and a `ColorGrade`; keyframes with optional bezier control points. Many of
these fields exist in the model but the compositor does not read all of them (see the limits below). The C ABI is at
version 0.1 and is checked when a composition is created.

HLIB ships one test for it, `imaging/tests/test_imaging_core.cpp`, which covers splitting, keyframe interpolation, a
rendered pixel's alpha and the JSON export. HIMAGINE itself has no tests.

## Relation to HLIB, HENGINE and XIME

HLIB is a hard dependency. Without `libhlib_imaging_c` the editor throws as soon as it creates a composition, and the
Android app cannot compile its native part. This repository expects HLIB at
`../../../libraries/open-source/HLIB` relative to the repository root, so the Xoeris workspace layout matters (see
[Building and running](#building-and-running)).

HENGINE is not a dependency. HIMAGINE copies its shape and look: a `shared`, `hub` and `editor` split, Avalonia 12, and
the same dark palette (`#0A0A0F` background, `#FFC94A` accent). No HENGINE code or binary is referenced from this
repository. The Android app borrows the HIDE Material 3 palette (`#0F0F0F` background, `#FFD600` accent) in the same way.

XIME is not used. Nothing in this repository references it.

## Project layout

```
HIMAGINE/
  HIMAGINE.sln                  HLIB.Imaging, HIMAGINE.Shared, HIMAGINEHub, HIMAGINE (editor)
  shared/
    CompositionSession.cs       managed session over the native composition, demo timeline, split, keyframes, grade
    ProjectStore.cs             templates, recent-projects JSON in the user's app data folder
  Hub/app/
    HubWindow.axaml(.cs)        sidebar tabs: Projects, Templates, Media, Settings; search; launch buttons
    EditorLauncher.cs           starts the editor binary or `dotnet run`
    App.axaml, Program.cs       Avalonia application setup and theme
  Editor/app/
    EditorWindow.axaml(.cs)     preview, transport, timeline lanes, motion and color panels
    Program.cs                  parses --name, --width, --height, --fps
    HIMAGINE.csproj             copies HLIB native libraries when present
  Android/
    app/src/main/java/com/xoeris/himagine/
      HubActivity.kt            sample project list, New Project
      EditorActivity.kt         one composition, one clip, scrub to render
      TimelineView.kt           canvas timeline with a fixed center playhead
    app/src/main/res/           layouts, colors, strings, theme
    app/build.gradle            applicationId com.xoeris.himagine, minSdk 26, targetSdk 35, version 0.1.0
```

## Building and running

### Prerequisites

- .NET SDK 8 or newer. The projects target `net8.0`, Avalonia 12.1.2.
- HLIB checked out in the workspace layout this repository assumes:

  ```
  <workspace>/
    applications/open-source/HIMAGINE/
    libraries/open-source/HLIB/
  ```

- For the desktop editor to show a preview, HLIB's native libraries built from `libraries/open-source/HLIB`.
- For Android: Android Studio or a Gradle install, the Android SDK for API 35, and the NDK with CMake.

### Build HLIB first

```bash
cd libraries/open-source/HLIB
cmake -S . -B build -G Ninja
cmake --build build
```

This produces `build/libhlib_c.so` and `build/libhlib_imaging_c.so` on Linux. `HLIB_BUILD_IMAGING` is on by default.

### Linux

```bash
cd applications/open-source/HIMAGINE
dotnet build HIMAGINE.sln
dotnet run --project Hub/app/HIMAGINEHub.csproj
dotnet run --project Editor/app/HIMAGINE.csproj
```

Run the Hub to pick a project, or run the editor directly to open the demo timeline. The editor build copies the two
`.so` files automatically if HLIB's `build/` folder has them. Run from a Debug build so the Hub's launcher finds the
editor binary.

### Windows and macOS

The code is plain Avalonia and .NET with no platform-specific branches except the `.exe` suffix in the launcher, so the
same `dotnet build` and `dotnet run` commands apply. What is missing is the native library. The editor project only
copies `libhlib_*.so` files, so on Windows (`hlib_imaging_c.dll`) and macOS (`libhlib_imaging_c.dylib`) you build HLIB
with CMake yourself and place the library next to the editor executable. This has not been tried. The P/Invoke name
is `hlib_imaging_c`, which .NET resolves to the platform's usual file name.

### Android

There is no Gradle wrapper in `Android/`, so open the folder in Android Studio or run Gradle 9.6 or newer:

```bash
cd Android
gradle :app:assembleDebug
```

The app uses XIME's `XIME.UI` and `XIME.Studio` modules. `XIME.Studio` holds the MediaCodec exporter, preview mixer and
voice recorder, and builds HLIB's `HLIB.Audio` for the resampling and mixing. XIME and HLIB must be checked out at
`../../libraries/open-source/` relative to this repository.

## Known limits

- No media decoding on desktop. Clips carry a `sourceUri` string (`media/scene01.mp4` and similar) that is never opened. The
  preview is a procedural shape, so what you see is clip timing, opacity, scale and grade, not your footage.
- No audio on desktop. The audio track exists, can be muted and shows a lane, but nothing is decoded or played.
- No real export on desktop. The Export button obtains a JSON description of tracks and clips (names, start and duration only, no
  keyframes or grades) and shows its size. There is no video encode and no file is written.
- Desktop projects are not saved. `ProjectStore` remembers a list of recent entries with a `.himagine` path, but no `.himagine`
  file is ever created or read. Reopening a project only relaunches the editor with its name, size and frame rate, and
  the editor then builds the same demo timeline.
- The editor's Edit, Motion, Color and Audio tabs and its timeline clips are visual only. Clips cannot be dragged,
  trimmed, selected or deleted. Added clips get placeholder names and a fixed 3 second length. Split only acts on the
  first video clip that covers the playhead. The keyframe button adds scale keyframes only, to the first video clip that
  covers the playhead.
- The Hub's Media and Settings tabs show static cards (two sample LUT and preset entries, one status entry). The
  Inspect and OK buttons do nothing, and the LUT and preset files they name do not exist in this repository.
- The Color Grade panel has no lift, gamma and gain wheels, no scopes and no LUT loading, even though the native grade
  struct has lift, gamma and gain fields. Only exposure, contrast, saturation, temperature and vignette are exposed.
- Several model fields are stored but not used when drawing: rotation, speed, trim, volume, blend mode, `scaleY`, and
  track `locked`. Adjustment tracks are drawn like any other visual track.
- On Android the editor imports videos, plays, splits, duplicates, deletes and undoes, stacks text, picture and video
  layers that can be moved, resized, rotated and faded (with a snapping magnet), changes a clip's speed from 0.25x to 4x
  with interpolated slow motion, mixes any number of music and voiceover tracks, and exports a
  1080p 30 fps H.264/AAC MP4 to `Movies/HIMAGINE`. A draft is saved automatically, and Save keeps it as a named project.
  Projects refer to your media files, so a moved or deleted file drops out of the project. Speed applies to main-track clips only.
  Effects, captions, filters and adjustments are not built.
- The desktop preview is CPU only, per pixel, at a fixed 480x270. Larger sizes are not exposed in the UI.
- Recent project entries are saved by the Hub only when a project is created from a template or the Blank button, and
  new ones use the path `<name>.himagine` relative to the working directory.
- There are no tests in this repository.

## Flows and diagrams

These follow `Hub/app`, `Editor/app` and `shared/CompositionSession.cs`.

### Hub to editor

```mermaid
sequenceDiagram
    participant U as User
    participant H as HIMAGINEHub
    participant S as ProjectStore
    participant L as EditorLauncher
    participant E as HIMAGINE editor process
    U->>H: pick a template, a recent project or Blank
    H->>S: SaveRecent, at most 20 entries, projects.json in AppData
    H->>L: Launch(name, width, height, fps)
    alt built editor binary found
        L->>E: start it with --name --width --height --fps
    else editor project found
        L->>E: dotnet run --project Editor/app
    else neither
        L-->>H: false
    end
    E->>E: CompositionSession(width, height, fps)
```

### Composition model

```mermaid
flowchart TD
    CS["CompositionSession"] --> NC["NativeComposition, opaque handle into HLIB imaging"]
    CS --> T1["V1 Main Video track"]
    CS --> T2["V2 Motion and FX track"]
    CS --> T3["T1 Titles track"]
    CS --> T4["A1 Soundtrack track"]
    CS --> Clips["List of ClipModel: track, id, name, kind, start, duration, accent colour"]
    NC --> KF["Keyframes by property name: opacity, scale, posX, posY"]
    NC --> GR["Colour grade per clip"]
    CS --> Seed["Constructor seeds a demo timeline with five clips and three scale keyframes"]
```

### Playback and preview

```mermaid
flowchart TD
    Tick["DispatcherTimer every 33 ms"] --> P{"Playing?"}
    P -->|no| Idle["Nothing"]
    P -->|yes| Adv["playhead += 0.033 s"]
    Adv --> Wrap{"Past the composition duration?"}
    Wrap -->|yes| Zero["playhead = 0"]
    Wrap -->|no| Slide["Move the scrub slider"]
    Zero --> Slide
    Slide --> Rend["RenderFrame(time, 480 x 270, RGBA buffer)"]
    Rend --> Bmp["Copy the buffer into a WriteableBitmap"]
    Scrub["User drags the scrub slider"] --> Rend
    Grade["Grade slider or preset"] --> Apply["ApplyGradeToVideoClips"] --> Rend
```

### Per-pixel compositing

```mermaid
flowchart TD
    A["For each pixel of the output frame"] --> B["Paint the animated dark gradient"]
    B --> C["For each visible, unmuted, non-audio track"]
    C --> D["For each clip covering the current time"]
    D --> E["Evaluate opacity, scale, posX, posY: keyframes first, clip defaults otherwise"]
    E --> F["Is the pixel inside the clip's centred rectangle?"]
    F -->|no| C
    F -->|yes| G["Procedural colour from the accent colour and a sine over time"]
    G --> H["Grade: exposure, temperature, lift gain gamma, contrast, saturation, vignette"]
    H --> I["Alpha blend over what is already there"]
    I --> C
```

### Editing actions

```mermaid
flowchart TD
    Split["Split button"] --> S1{"A video clip under the playhead, more than 0.15 s from both ends?"}
    S1 -->|no| S0["Nothing happens"]
    S1 -->|yes| S2["Native SplitClip returns the id of the right half"]
    S2 --> S3["Left clip shortened, new clip inserted as Part 2"]
    S3 --> UI["Rebuild the timeline lanes and re-render"]
    Key["Add keyframe button"] --> K1["Find the video clip under the playhead"]
    K1 --> K2["SetKeyframe scale at playhead minus clip start, EaseInOut"]
    K2 --> UI
    Add["Add clip buttons"] --> A1["AddClip on the matching track at the playhead, 3 s long"]
    A1 --> UI
    Mute["Mute audio"] --> M1["SetTrackMuted on A1"]
    Exp["Export JSON"] --> E1["ExportJson from the native side, size shown in the status line"]
```

### User flow

```mermaid
flowchart LR
    U1["Open the Hub"] --> U2["Choose a template or a recent project"]
    U2 --> U3["Editor opens with the demo timeline"]
    U3 --> U4["Play, scrub, split, add clips and keyframes"]
    U4 --> U5["Adjust the grade or pick Neutral, Teal and Orange, Noir"]
    U5 --> U6["Export the composition as JSON"]
```

On Android, `HubActivity` lists the drafts and saved projects and opens `EditorActivity`, which edits a main video track with text, picture and video layers over it and any number of sounds under it. `StageView` previews the layers, `TimelineView` shows the lanes, and XIME.Studio composites and exports.

## License

HIMAGINE is proprietary software with public source, distributed under the [HIMAGINE Source-Visible Proprietary
License](LICENSE.md). You may read, build and run it for your own use. You may not redistribute it, fork it or reuse its
code in another product. Third-party components, including Avalonia and the Inter font package, keep their own licenses.

Copyright (c) 2018 - 2026 Xoeris. All rights reserved.
