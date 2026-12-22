[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

> This is a translation of the Korean README.

# Spine Support Tool (Muse Dash & Spine 3.8 automation workstation)

> **An Avalonia UI desktop tool that handles everything in one click, from extracting Muse Dash `gamescene` asset bundles to batch rendering Spine 3.8 enemies/notes and syncing them to the note skin spec of the BMS custom chart editor**

[![GitHub Release](https://img.shields.io/github/v/release/magjangin/spine-support-tool?color=purple)](https://github.com/magjangin/spine-support-tool/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue.svg)](https://github.com/magjangin/spine-support-tool)
[![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4.svg)](https://dotnet.microsoft.com/)
[![UI Framework](https://img.shields.io/badge/UI-Avalonia_12.2.2-purple.svg)](https://avaloniaui.net/)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

---

## 📌 About the project

**Spine Support Tool** is an integrated workstation GUI application designed to make it easy to bring the Spine 3.8 assets of the rhythm game *Muse Dash* into the BMS custom chart editor and fan-creation environments.

It unifies the previously tedious four-step manual workflow into a single intuitive tab-based pipeline:
```text
[Muse Dash StreamingAssets]
            │
            ▼ (1. Automatic bundle detection & fast extraction with AssetStudioModCLI)
[gamescene bundle flattening (장면NN/원본 = sceneNN/original)]
            │
            ▼ (2. spine-hwa sv-cli.exe --scale 0.5 headless batch render)
[Alpha-transparent PNG enemy/note frames (52+ kinds)]
            │
            ▼ (3. BMS chart editor spec parsing & automatic sorting)
[BMS note skin folders (장면NN\XXXX\XXXX_air.png / boss object structure)]
```

---

## ✨ Key features

### 1. Integrated `spine-hwa` management
- **One-click automatic install**: Downloads the ZIP asset of the latest GitHub release ([magjangin/spine-hwa](https://github.com/magjangin/spine-hwa)) with asynchronous streaming, then automatically extracts it and links the path.
- **Local Rust release build**: When local sources (`Cargo.toml`, `dist.ps1`) are detected, runs a Rust release compile in one click through a PowerShell process.
- **Direct viewer launch**: Runs `SpineViewer.exe` on its own, or opens a given skeleton file directly in the viewer.

### 2. Muse Dash asset bundle extraction (`BundleExtractorService`)
- Automatically finds `StreamingAssets/aa/StandaloneWindows64/gamescene_*.bundle` inside the Muse Dash installation folder.
- Supports quick selection of scenes 01–12 and select all / deselect all.
- Runs `AssetStudioModCLI` **in parallel** in the background to extract `.skel`, `.atlas` and `.png` assets quickly (about 3.4× faster than v1.0).
- **Automatic flattening & empty folder cleanup**: Detects AssetStudio's characteristic split folder structure of `TextAsset\` and `Texture2D\`, immediately merges it into a single directory, and automatically deletes the leftover empty folders to keep the disk tidy.

### 3. Advanced batch renderer (`SpineHwaService`, enhanced in v1.2)
- **Extended modes**: The GUI supports all of single frame (`frame`), sprite sheet + metadata (`sheet`), multi-timepoint samples (`frames`) and skeleton info lookup (`info`).
- **Resident `sv-cli --batch` workers + crash isolation**: Initializes the OpenGL context only once per worker and processes jobs continuously over stdin streaming, about **5.25×** faster than v1.1 (5.24 s → 1.00 s for the 52 kinds in scene 01; falls back automatically for older `sv-cli` versions).
- **Incremental render skip**: Verifies options, sources, atlases and output files with `.spine-render-manifest.json` in the output folder, and skips unchanged skeletons in about 0.01 s.
- **Standard 0.5 scale & precise options**: `--scale 0.5` by default; supports `--animation`, `--time` (auto / `largest` / seconds set directly), `--atlas`, `--keep-shadow`, `--no-crop`/`--no-sheet-crop` and `--no-pma`.
- **🛑 Asynchronous job cancellation**: During extraction, rendering, recipes or builds, you can force-stop at any time, safely including the whole child process tree.

### 4. Precise re-rendering from recipes (JSON) (`RecipeService`, new in v1.2)
- Load/edit/save recipe JSON compatible with `spine_mcp.py` (`{"entries": [...]}` or a whole folder at once) and re-render in parallel.
- Automatic `_air` ↔ `_road` `pair` expansion, and opening each entry directly in `SpineViewer.exe`.

### 5. Automatic sync to the BMS editor spec (`BmsSyncService`)
- Parses rendered image file names (`0105_air.png`, `0105_road.png`, etc.) and automatically copies and sorts them into the BMS editor note skin tree (`장면01\0105\`, scene 01).
- Boss objects 0101–0103 are intelligently placed automatically in the `장면01\보스\0101\` (scene 01\boss\0101) hierarchy.
- **Incremental sync**: Files with the same size and modification time are skipped, so re-syncing is fast.

### 5. Smart performance optimization & better UX
- **Throttled log/progress renderer**: Batches log and progress updates with a 100 ms timer and applies a 1,000-line capped buffer, fixing UI freezes during heavy output.
- **Concurrent job count setting**: Set the number of parallel extraction/render processes in the Settings (환경 설정) tab (0 = automatic based on CPU).
- **Background rendering**: Runs sv-cli on a separate, invisible desktop, so small black windows don't flash or steal focus while rendering (you can do other work while it renders).
- **Safe shutdown**: Closing the window or cancelling a job immediately cleans up the running external process trees.
- **One-click browsing in settings**: Every file/directory path supports a `찾기...` ("Browse...") dialog.
- **Double-click prevention**: Run buttons are all disabled during a job to prevent concurrency conflicts.

---

## 🚀 Quick start (binary download)

1. Download the latest `SpineSupportTool-v*.zip` from [GitHub Releases](https://github.com/magjangin/spine-support-tool/releases).
2. Extract it and run `SpineSupportTool.exe` (it is a Self-Contained single executable that includes the .NET runtime, so no separate runtime installation is needed).
3. In the **⚙️ 환경 설정 (Settings)** tab, check/save the Muse Dash installation path and the paths of the linked tools.
4. Run the one-click pipeline in the order **📦 번들 추출 (Bundle extraction)** ➔ **🎨 몬스터 렌더 (Enemy render)** ➔ **🎵 BMS 동기화 (BMS sync)**.

---

## 🛠️ Building from source

### Prerequisites
- Windows 10/11 x64
- [.NET 10.0 SDK](https://dotnet.microsoft.com/)

### Build and publish

```powershell
# Clone the repository
git clone https://github.com/magjangin/spine-support-tool.git
cd spine-support-tool

# Debug build
dotnet build SpineSupportTool/SpineSupportTool.csproj

# Publish a standalone Self-Contained SingleFile release
dotnet publish SpineSupportTool/SpineSupportTool.csproj -c Release -o publish
```

When the build finishes, the standalone executable `publish/SpineSupportTool.exe` is created.

---

## 🔗 Related projects and libraries

- **[spine-hwa](https://github.com/magjangin/spine-hwa)**: A fast Rust viewer and batch renderer CLI (`sv-cli`) directly linked to the official Spine 3.8.99 C++ runtime
- **[AssetStudioModCLI](https://github.com/Sterbenz/AssetStudioModCLI)**: A fast CLI unpacking tool for Unity asset bundles
- **[Avalonia UI](https://github.com/AvaloniaUI/Avalonia)**: A cross-platform desktop XAML UI framework

---

## 📄 License

This project may be freely used, modified and redistributed under the [MIT License](LICENSE).
Copyright in the original Muse Dash assets and the Spine runtime belongs to their respective original copyright holders.
