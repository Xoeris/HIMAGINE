# HIMAGINE

Cross-platform motion graphics, color grading, and video editing studio (After Effects + DaVinci Resolve + CapCut workflow), powered by `HLIB.Imaging`.

## Structure (mirrors HENGINE)

- `shared/` — `HIMAGINE.Shared`: project store, preset templates, and `HLIB.Imaging` C ABI session bridge.
- `hub/app/` — `HIMAGINEHub`: Desktop Hub (Avalonia 12, HENGINE dark theme `#0A0A0F` + `#FFC94A` accent).
- `editor/app/` — `HIMAGINE`: Desktop Studio Editor (Avalonia 12, HENGINE theme, live `HLIB.Imaging` RGBA8 compositor viewport, multi-track timeline, After Effects keyframes, DaVinci color grade controls).
- `android/` — Mobile Android app (HIDE Material 3 theme `#0F0F0F` + `#FFD600` accent, CapCut-inspired mobile editor layout wired to `HLIB.Imaging` JNI).

## Build Desktop (Linux / Windows / macOS)

```bash
dotnet build HIMAGINE.sln
dotnet run --project hub/app/HIMAGINEHub.csproj
dotnet run --project editor/app/HIMAGINE.csproj
```
