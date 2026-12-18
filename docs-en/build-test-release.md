[한국어](../docs/build-test-release.md) · [English](build-test-release.md) · [日本語](../docs-ja/build-test-release.md) · [简体中文](../docs-zh-CN/build-test-release.md)

> This is a translation of the Korean document.

# Build, Regression Verification, and Release Packaging

## 1. Build and Output Locations
```powershell
# Debug build
dotnet build SpineSupportTool\SpineSupportTool.csproj

# Self-Contained SingleFile release publish
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **Single standalone executable path:** `h:\source\repos\spine support tool\publish\SpineSupportTool.exe` (Self-Contained, `PublishSingleFile`, `PublishReadyToRun`)

---

## 2. Performance / Regression Verification Method
- Because the services (`Models/`, `Services/`) have no Avalonia dependency, link them in a console harness project via `<Compile Include="...\Services\*.cs" />`, run extraction → rendering → BMS synchronization against actual bundles, and compare against the previous version's output using `diff -rq`.
- **Measured environment:**
  - Game path: `H:\muse dash hwa`
  - Bundle extractor: `AssetStudioModCLI` v0.19.0 (`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`)
  - Renderer: `H:\source\repos\spine hwa\bin\sv-cli.exe`

---

## 3. Release Packaging and Distribution Procedure (v1.1.0+)
- **ZIP packaging spec:** Put **only** `publish\SpineSupportTool.exe` into the ZIP: `SpineSupportTool-v<version>-win-x64.zip` (~56 MB).
  - *Note (lesson from v1.0.0):* v1.0.0 also included the native `.pdb` (~100 MB) and an `appsettings.json` with all paths empty. If the config file is absent, it is generated on first launch using default paths relative to the Documents folder, so do not include it in the ZIP.
- **Version synchronization:** Bump both `<Version>` in `SpineSupportTool.csproj` and the header text in `MainWindow.axaml` together.
- **GitHub release distribution:**
  ```powershell
  gh release create v<version> <zip> --target main --notes-file <notes>
  ```
  - Before publishing, extract the ZIP into a temporary folder and verify that it launches and displays the window.
