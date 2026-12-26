[한국어](../docs/pipeline-and-architecture.md) · [English](pipeline-and-architecture.md) · [日本語](../docs-ja/pipeline-and-architecture.md) · [简体中文](../docs-zh-CN/pipeline-and-architecture.md)

> This is a translation of the Korean document.

# Pipeline Architecture and Module Structure

## 1. Project Overview and Target Environment
- **Project name:** Spine Support Tool (`v1.2.1`, `.NET 10.0` WinExe + `Avalonia 12.2.2`)
- **Purpose:** An Avalonia UI desktop tool that provides one-click extraction of Muse Dash `gamescene_*.bundle` asset bundles, Spine 3.8 enemy/note batch rendering (`frame`/`sheet`/`frames`/`info`) via `spine-hwa` (`SpineViewer.exe` / `sv-cli.exe`), precision recipe (JSON) re-rendering, and note-skin spec synchronization for the BMS custom chart editor.
- **Target game:** Muse Dash (Unity / Il2Cpp)
  - Game path: `H:\muse dash hwa` (or user-configured custom path)
  - Asset bundle path: `MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`
  - Steam Build ID / version management: Complies with Steam downgrade and `.acf` auto-update blocking setup.
- **Core integrated tools:**
  - `spine-hwa` (`H:\source\repos\spine hwa`): High-speed Rust viewer and headless batch renderer CLI (`sv-cli.exe`) directly linked to the official Spine 3.8.99 C++ runtime
  - `AssetStudioModCLI` (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`): High-speed extraction of TextAsset (`.skel`, `.atlas`) and Texture2D (`PNG`) from Unity bundles

---

## 2. Design Rationale & Pipeline Decisions
1. **Unifying a Fragmented Workflow into a Single GUI**:
   - Previously, users had to repeat a tedious manual process: ① unpack bundles manually in AssetStudio -> ② copy to `gamescene_추출` -> ③ type `sv-cli` options on the console -> ④ manually sort rendered enemy images into each BMS editor folder (`장면01/0105/0105_air.png`).
   - `Spine Support Tool` automates this entire flow as a tab-based workflow so the final BMS note skins are produced in just a few clicks.
2. **Rationale for Standardizing Spine 3.8 Scale at 0.5**:
   - Original Muse Dash Spine skeletons are authored at 2× the size of their in-game display and Spine Pro editor standard (0.5× scale).
   - Therefore, `--scale 0.5` must be applied when rendering enemies so that they match the standard pixel dimensions of both the game and the BMS editor exactly.
3. **Asset Bundle Flattening Mechanism**:
   - AssetStudio splits extracted output into separate `TextAsset\` and `Texture2D\` folders.
   - Immediately after extraction, `BundleExtractorService` moves files into a single folder (`장면NN\원본`) so `sv-cli` can match skeletons and atlases 1:1 right away.
   - Empty directories left behind after moving files are automatically and safely cleaned up (deleted) to prevent disk clutter.
4. **Automatic Structuring to the BMS Editor Spec**:
   - Parses rendered files such as `0105_air.png` and `0105_road.png` using the scene number (`01`) and enemy code (`0105`) in the filename, and automatically sorts them into `장면01\0105\`.
   - Boss objects `0101–0103` are automatically placed into `장면01\보스\0101\`.

---

## 3. Core Module Structure
- **`Models/RenderOptions.cs` & `Models/RecipeModels.cs`**: Builds `frame`/`sheet`/`frames` CLI arguments (`--no-crop` vs `--no-sheet-crop`), computes option fingerprints, and provides a JSON converter for mixed numeric/string `time` values.
- **`Services/ServiceBase.cs`**: Common base for `LogReceived` / `ProgressChanged` events. Events may be raised from background threads.
- **`Services/ProcessRunner.cs`**: Common external process runner helper (output capture, UTF-8 without BOM stdin pipe delivery, process-tree termination on cancellation, timeout, output encoding). `sv-cli` uses UTF-8 without BOM, while `AssetStudio` and PowerShell use the system default encoding.
- **`Services/HiddenDesktop.cs`**: Executes processes on an invisible desktop (`CreateDesktopW`) to prevent Windows black window flashes and focus stealing when older `sv-cli` versions spawn an eframe window (used in single-run fallback and recipe runs).
- **`Services/RenderManifestService.cs`**: Atomically saves/loads `.spine-render-manifest.json` in the output folder, checking option fingerprints, skeleton/atlas size & mtime, and output file existence for incremental skipping.
- **`Services/SpineHwaService.cs`**:
  - Detects and launches `SpineViewer.exe` / `sv-cli.exe`, runs no-argument help check (10 s timeout), and queries skeleton/skin/animation info via `sv-cli info`
  - Downloads and installs the latest GitHub (`magjangin/spine-hwa`) release ZIP (with 1%-granularity progress)
  - Compiles Rust release builds from local source via `dist.ps1` PowerShell script
  - `RenderAsync`: Incremental skip filtering → `--batch` resident worker parallel execution (crash isolation & automatic fallback for older versions) → `frame`/`sheet`/`frames` JSON summary and manifest update
- **`Services/RecipeService.cs`**: Batch-loads `spine_mcp.py`-compatible recipe JSON (`{"entries": [...]}` / arrays) and folders, automatically expands `_air`↔`_road` `pair`s, and performs parallel re-rendering and saving.
- **`Services/BundleExtractorService.cs`**:
  - Automatically scans `StreamingAssets` for `gamescene_*.bundle`
  - Runs parallel extraction per scene tag with `AssetStudioModCLI`, flattens folders, and automatically cleans up empty folders
- **`Services/BmsSyncService.cs`**:
  - Incrementally syncs rendered PNGs into the BMS note skin tree (`장면NN\NNMM\`; numbers `01–03` go into `장면NN\보스\NNMM\`). Rejects if source and destination folders contain one another.
- **`Services/ConfigService.cs`**: Loads and atomically saves `appsettings.json` (next to the executable), backing up corrupted files to `.bak`.

---

## 4. `sv-cli` Integration Contract (Based on `spine-hwa` `crates/spine-viewer-core/src/headless.rs`)
- Calling `sv-cli` with no arguments prints full usage to stderr (`--help` is misinterpreted as a key-value option and returns an error JSON).
- `--batch` mode: Launch `<cmd> <root> --root <root> --out <out> ... --batch` and pass newline-delimited absolute skeleton paths over stdin (UTF-8 without BOM); the worker initializes the GL context once, immediately flushes `{"batchIndex":k,"value":{ok,count,results,skipped}}` to stdout per item, and outputs `{"ok":true,"batchDone":true}` on exit.
- Output paths mirror the directory structure relative to `--root` underneath `--out`. Filenames: `{stem}__{skin}.png` if a skin is specified, otherwise `{stem}.png`. `sheet` uses `{stem}[__{skin}]_{anim}_sheet.png`/`.json`, and `frames` uses `{stem}[__{skin}]/{anim}__{i}.png`.
