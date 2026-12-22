[한국어](README.md) · [English](README.en.md) · [日本語](README.ja.md) · [简体中文](README.zh-CN.md)

> 本文是韩文 README 的翻译。

# Spine Support Tool（Muse Dash & Spine 3.8 自动化工作站）

> **一键完成从提取 Muse Dash（喵斯快跑）`gamescene` 资源包、批量渲染 Spine 3.8 敌人／音符，到同步为 BMS 自制谱面编辑器音符皮肤规格的全部流程的 Avalonia UI 桌面工具**

[![GitHub Release](https://img.shields.io/github/v/release/magjangin/spine-support-tool?color=purple)](https://github.com/magjangin/spine-support-tool/releases)
[![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue.svg)](https://github.com/magjangin/spine-support-tool)
[![Target Framework](https://img.shields.io/badge/.NET-10.0-512bd4.svg)](https://dotnet.microsoft.com/)
[![UI Framework](https://img.shields.io/badge/UI-Avalonia_12.2.2-purple.svg)](https://avaloniaui.net/)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

---

## 📌 项目介绍

**Spine Support Tool** 是一款集成式工作站 GUI 应用程序，旨在让用户轻松地将节奏游戏 *Muse Dash* 的 Spine 3.8 资源引入 BMS 自制谱面编辑器和二次创作环境。

它将以往繁琐的四步手动流程统一为一条直观的、基于标签页的流水线：
```text
[Muse Dash StreamingAssets]
            │
            ▼ (1. 自动检测资源包 & 使用 AssetStudioModCLI 高速提取)
[gamescene 资源包扁平化 (장면NN/원본 = 场景NN/原始)]
            │
            ▼ (2. spine-hwa sv-cli.exe --scale 0.5 无头批量渲染)
[Alpha 透明 PNG 敌人/音符帧 (52 种以上)]
            │
            ▼ (3. 解析 BMS 谱面编辑器规格 & 自动分类)
[BMS 音符皮肤文件夹 (장면NN\XXXX\XXXX_air.png / Boss 物件结构)]
```

---

## ✨ 核心功能

### 1. `spine-hwa` 集成管理
- **一键自动安装**：以异步流式方式下载 GitHub 最新发布版（[magjangin/spine-hwa](https://github.com/magjangin/spine-hwa)）的 ZIP 资源，自动解压并关联路径。
- **本地 Rust 发布构建**：检测到本地源码（`Cargo.toml`、`dist.ps1`）时，可通过 PowerShell 进程一键执行 Rust 发布编译。
- **直接启动查看器**：可单独运行 `SpineViewer.exe`，或直接在查看器中打开指定的骨骼文件。

### 2. Muse Dash 资源包提取（`BundleExtractorService`）
- 自动查找 Muse Dash 安装目录下的 `StreamingAssets/aa/StandaloneWindows64/gamescene_*.bundle`。
- 支持快速选择场景 01～12 以及全选／取消全选。
- 在后台 **并行** 运行 `AssetStudioModCLI`，高速提取 `.skel`、`.atlas`、`.png` 资源（相比 v1.0 约快 3.4 倍）。
- **自动扁平化（Flatten）& 清理空文件夹**：检测 AssetStudio 特有的 `TextAsset\`、`Texture2D\` 分离式文件夹结构，立即合并到同一目录，并自动删除残留的空文件夹以整理磁盘。

### 3. 高级批量渲染器（`SpineHwaService`，v1.2 强化）
- **模式扩展**：GUI 全面支持单帧（`frame`）、精灵表 + 元数据（`sheet`）、多时间点采样（`frames`）以及骨骼信息查询（`info`）。
- **`sv-cli --batch` 常驻工作进程 + 崩溃隔离**：每个工作进程只初始化一次 OpenGL 上下文，并通过 stdin 流式连续处理，相比 v1.1 约快 **5.25 倍**（以场景 01 的 52 种为例，5.24 秒 → 1.00 秒；旧版 `sv-cli` 会自动回退）。
- **增量渲染跳过**：通过输出文件夹中的 `.spine-render-manifest.json` 校验选项、源文件、图集和输出文件，未发生变化的骨骼约 0.01 秒即可跳过。
- **标准 0.5 倍缩放 & 精细选项**：默认 `--scale 0.5`，支持 `--animation`、`--time`（自动／`largest`／直接指定秒数）、`--atlas`、`--keep-shadow`、`--no-crop`/`--no-sheet-crop`、`--no-pma`。
- **🛑 支持取消异步任务**：在提取、渲染、配方、构建过程中，可随时连同子进程树一起安全地强制终止。

### 4. 基于配方（JSON）的精确重新渲染（`RecipeService`，v1.2 新增）
- 支持加载／编辑／保存与 `spine_mcp.py` 兼容的配方 JSON（`{"entries": [...]}` 或整个文件夹批量），并并行重新渲染。
- 支持 `_air` ↔ `_road` 的 `pair` 自动展开，以及按条目直接在 `SpineViewer.exe` 中打开。

### 5. 自动同步到 BMS 编辑器规格（`BmsSyncService`）
- 解析渲染出的图片文件名（`0105_air.png`、`0105_road.png` 等），自动复制并分类到 BMS 编辑器的音符皮肤目录树（`장면01\0105\`，即场景 01）中。
- 0101～0103 号 Boss 物件会智能地自动放入 `장면01\보스\0101\`（场景 01\Boss\0101）层级结构中。
- **增量同步**：大小和修改时间相同的文件会被跳过，因此重新同步很快。

### 5. 智能性能优化 & UX 强化
- **节流式日志／进度渲染器**：用 100ms 批处理计时器合并更新日志和进度，并采用 1,000 行上限的缓冲区，解决了大量输出时的 UI 卡顿问题。
- **并发任务数设置**：可在“环境设置（환경 설정）”标签页中指定提取／渲染的并行进程数（0 = 根据 CPU 自动）。
- **后台渲染**：在屏幕上不可见的独立桌面中运行 sv-cli，渲染时不会有小黑窗闪烁或抢占焦点（渲染期间也可进行其他操作）。
- **安全退出**：关闭窗口或取消任务时，会立即清理正在运行的外部进程树。
- **环境设置一键浏览**：所有文件／目录路径都支持 `찾기...`（“浏览...”）对话框。
- **防止重复点击**：任务执行期间统一禁用运行按钮，防止并发冲突。

---

## 🚀 快速开始（下载二进制文件）

1. 从 [GitHub Releases](https://github.com/magjangin/spine-support-tool/releases) 下载最新的 `SpineSupportTool-v*.zip`。
2. 解压后运行 `SpineSupportTool.exe`（它是内含 .NET 运行时的 Self-Contained 单文件可执行程序，无需另外安装运行时）。
3. 在 **⚙️ 환경 설정（环境设置）** 标签页中确认／保存 Muse Dash 安装路径和联动工具的路径。
4. 按 **📦 번들 추출（提取资源包）** ➔ **🎨 몬스터 렌더（渲染敌人）** ➔ **🎵 BMS 동기화（BMS 同步）** 的顺序运行一键流水线。

---

## 🛠️ 源码构建指南

### 环境要求
- Windows 10/11 x64
- [.NET 10.0 SDK](https://dotnet.microsoft.com/)

### 构建与发布

```powershell
# 克隆仓库
git clone https://github.com/magjangin/spine-support-tool.git
cd spine-support-tool

# 调试构建
dotnet build SpineSupportTool/SpineSupportTool.csproj

# 发布可独立运行的 Self-Contained SingleFile 发布版
dotnet publish SpineSupportTool/SpineSupportTool.csproj -c Release -o publish
```

构建完成后，会生成可独立运行的 `publish/SpineSupportTool.exe`。

---

## 🔗 联动项目与库

- **[spine-hwa](https://github.com/magjangin/spine-hwa)**：直接对接 Spine 3.8.99 C++ 官方运行时的 Rust 高速查看器及批量渲染器 CLI（`sv-cli`）
- **[AssetStudioModCLI](https://github.com/Sterbenz/AssetStudioModCLI)**：Unity 资源包高速 CLI 解包工具
- **[Avalonia UI](https://github.com/AvaloniaUI/Avalonia)**：跨平台桌面 XAML UI 框架

---

## 📄 许可证

本项目依据 [MIT License](LICENSE) 授权，可自由使用、修改和再分发。
Muse Dash 的原始资源及 Spine 运行时的版权归各自的原著作权人所有。
