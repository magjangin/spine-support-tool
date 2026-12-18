[한국어](../docs/build-test-release.md) · [English](../docs-en/build-test-release.md) · [日本語](../docs-ja/build-test-release.md) · [简体中文](build-test-release.md)

> 本文档为韩语原版的翻译。

# 构建、回归验证与发布打包

## 1. 构建与产物位置
```powershell
# 调试构建
dotnet build SpineSupportTool\SpineSupportTool.csproj

# 独立运行的 Self-Contained SingleFile 发布构建
dotnet publish SpineSupportTool\SpineSupportTool.csproj -c Release -o publish
```
- **独立单文件可执行程序位置:** `h:\source\repos\spine support tool\publish\SpineSupportTool.exe`（Self-Contained、`PublishSingleFile`、`PublishReadyToRun`）

---

## 2. 性能 / 回归验证方法
- 服务层（`Models/`、`Services/`）不依赖 Avalonia，因此可在控制台测试项目中通过 `<Compile Include="...\Services\*.cs" />` 链接源码，使用真实资源包执行提取 → 渲染 → BMS 同步流程，并通过 `diff -rq` 与上一版本的输出进行比对。
- **实测环境:**
  - 游戏路径: `H:\muse dash hwa`
  - 资源包提取器: `AssetStudioModCLI` v0.19.0（`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`）
  - 渲染器: `H:\source\repos\spine hwa\bin\sv-cli.exe`

---

## 3. 发布打包与分发流程 (v1.1.0+)
- **ZIP 打包规范:** ZIP 中**仅**放入 `publish\SpineSupportTool.exe` 一个文件：`SpineSupportTool-v<version>-win-x64.zip`（约 56MB）。
  - *参考（v1.0.0 教训）:* v1.0.0 曾把原生 `.pdb`（约 100MB）以及所有路径为空的 `appsettings.json` 一并打入包内。若不存在配置文件，首次启动时会基于“文档”文件夹生成默认路径，因此不要将配置文件放入 ZIP。
- **版本同步:** 同时提升 `SpineSupportTool.csproj` 中的 `<Version>` 与 `MainWindow.axaml` 的标题版本号文案。
- **GitHub Release 发布:**
  ```powershell
  gh release create v<version> <zip> --target main --notes-file <notes>
  ```
  - 发布前先将 ZIP 解压到临时文件夹，确认能够正常启动并显示窗口。
