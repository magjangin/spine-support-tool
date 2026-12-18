[한국어](../docs/pipeline-and-architecture.md) · [English](../docs-en/pipeline-and-architecture.md) · [日本語](../docs-ja/pipeline-and-architecture.md) · [简体中文](pipeline-and-architecture.md)

> 本文档为韩语原版的翻译。

# 流水线架构与模块组成

## 1. 项目概述与目标环境
- **项目名称:** Spine Support Tool（`v1.2.0`，`.NET 10.0` WinExe + `Avalonia 12.1.3`）
- **目的:** 一键支持 Muse Dash（喵斯快跑）`gamescene_*.bundle` 资源包提取、通过 `spine-hwa`（`SpineViewer.exe` / `sv-cli.exe`）批量渲染 Spine 3.8 敌人/音符（`frame`/`sheet`/`frames`/`info`）、配方（JSON）精确重渲染以及同步到 BMS 自制谱面编辑器音符皮肤规范的 Avalonia UI 桌面工具。
- **目标游戏:** Muse Dash（Unity / Il2Cpp）
  - 游戏路径: `H:\muse dash hwa`（或用户环境自定义路径）
  - 资源包路径: `MuseDash_Data\StreamingAssets\aa\StandaloneWindows64\gamescene_*.bundle`
  - Steam Build ID / 版本管理: 遵守 Steam 降级及 `.acf` 自动更新屏蔽环境要求。
- **核心联动工具:**
  - `spine-hwa`（`H:\source\repos\spine hwa`）：直连 Spine 3.8.99 C++ 官方运行时的 Rust 高速查看器与无头批量渲染器 CLI（`sv-cli.exe`）
  - `AssetStudioModCLI`（`H:\AssetStudioMod.v0.19.0\cli\AssetStudioModCLI_net9_win64\AssetStudioModCLI.exe`）：从 Unity 资源包高速提取 TextAsset（`.skel`、`.atlas`）和 Texture2D（`PNG`）

---

## 2. 设计意图与流水线 Rationale
1. **将割裂的工作流整合进单一 GUI**:
   - 过去需要重复繁琐的手动步骤：① 在 AssetStudio 手动解包资源 -> ② 复制到 `gamescene_추출` -> ③ 在控制台手动输入 `sv-cli` 参数 -> ④ 将渲染后的敌人图片手动分类到 BMS 编辑器各个目录（`장면01/0105/0105_air.png`）。
   - `Spine Support Tool` 将整条流程自动化为按选项卡划分的工作流，只需点击几次鼠标即可生成最终的 BMS 音符皮肤。
2. **Spine 3.8 缩放 0.5 标准化依据**:
   - Muse Dash 原始 Spine 骨骼是按游戏内显示及 Spine Pro 编辑器基准（0.5 倍率）的 2 倍尺寸制作的。
   - 因此，渲染敌人时必须应用 `--scale 0.5`，才能与游戏内及 BMS 编辑器的标准像素尺寸精确一致。
3. **资源包扁平化（Flatten）机制**:
   - AssetStudio 提取时会将输出拆分为 `TextAsset\` 和 `Texture2D\` 两个独立目录。
   - `BundleExtractorService` 在提取后立即将文件移动至同一目录（`장면NN\원본`），使 `sv-cli` 能够立即将骨骼与图集 1:1 匹配。
   - 移动文件后残留的空目录会自动安全清理（删除），避免磁盘杂乱。
4. **按 BMS 编辑器规范自动组织目录**:
   - 根据文件名中的场景编号（`01`）与敌人编号（`0105`）解析渲染出的 `0105_air.png`、`0105_road.png` 等文件，自动归类至 `장면01\0105\` 目录。
   - `0101～0103` 号 Boss 物件自动放入 `장면01\보스\0101\` 结构。

---

## 3. 核心模块组成
- **`Models/RenderOptions.cs` & `Models/RecipeModels.cs`**: 生成 `frame`/`sheet`/`frames` CLI 参数（`--no-crop` vs `--no-sheet-crop`）、计算选项指纹、以及 `time` 数字/字符串混合 JSON 转换器。
- **`Services/ServiceBase.cs`**: `LogReceived` / `ProgressChanged` 事件的公共基类。事件可能在后台线程上触发。
- **`Services/ProcessRunner.cs`**: 外部进程运行公共辅助类（输出收集、无 BOM UTF-8 stdin 管道传递、取消时终止进程树、超时、输出编码）。`sv-cli` 使用无 BOM UTF-8，`AssetStudio`/PowerShell 使用系统默认编码。
- **`Services/HiddenDesktop.cs`**: 为防止旧版 `sv-cli` 等弹出 eframe 窗口时出现 Windows 黑窗闪烁与抢占焦点，在隐藏桌面（`CreateDesktopW`）中运行进程（用于单次运行回退及配方执行）。
- **`Services/RenderManifestService.cs`**: 原子化保存/加载输出目录中的 `.spine-render-manifest.json`，校验选项指纹、骨骼/图集大小与 mtime 及输出文件是否存在，从而实现增量跳过。
- **`Services/SpineHwaService.cs`**:
  - 检测并启动 `SpineViewer.exe` / `sv-cli.exe`，无参数帮助检查（10 秒超时），通过 `sv-cli info` 查询骨骼/皮肤/动画信息
  - 下载并安装 GitHub（`magjangin/spine-hwa`）最新发布版 ZIP（1% 粒度进度）
  - 通过本地 `dist.ps1` PowerShell 脚本编译 Rust 源码 Release 版本
  - `RenderAsync`: 增量跳过过滤 → `--batch` 常驻工作进程并行执行（崩溃隔离及旧版自动回退）→ `frame`/`sheet`/`frames` JSON 摘要与清单更新
- **`Services/RecipeService.cs`**: 批量加载兼容 `spine_mcp.py` 的配方 JSON（`{"entries": [...]}` / 数组）及文件夹，自动展开 `_air`↔`_road` `pair`，并行重渲染并保存。
- **`Services/BundleExtractorService.cs`**:
  - 自动扫描 `StreamingAssets` 中的 `gamescene_*.bundle`
  - 使用 `AssetStudioModCLI` 按场景标签并行提取、目录扁平化及自动清理空目录
- **`Services/BmsSyncService.cs`**:
  - 将渲染出的 PNG 增量同步至 BMS 音符皮肤目录树（`장면NN\NNMM\`，`01～03` 号放入 `장면NN\보스\NNMM\`）。若源目录与目标目录存在包含关系则拒绝执行。
- **`Services/ConfigService.cs`**: 加载与原子化保存（位于可执行文件旁的）`appsettings.json`，损坏时备份为 `.bak`。

---

## 4. `sv-cli` 集成约定（以 `spine-hwa` `crates/spine-viewer-core/src/headless.rs` 为准）
- 不带参数调用 `sv-cli` 时会在 stderr 输出完整用法（`--help` 会被误认为键值选项并返回错误 JSON）。
- `--batch` 模式：以 `<cmd> <root> --root <root> --out <out> ... --batch` 启动，并通过 stdin 以换行符分隔传递骨骼绝对路径（无 BOM UTF-8）；工作进程仅初始化 1 次 GL 上下文，随后每处理完一项立即向 stdout flush `{"batchIndex":k,"value":{ok,count,results,skipped}}`，并在结束时输出 `{"ok":true,"batchDone":true}`。
- 输出路径会在 `--out` 下保持相对于 `--root` 的目录结构。文件名：指定皮肤时为 `{stem}__{skin}.png`，否则为 `{stem}.png`。`sheet` 为 `{stem}[__{skin}]_{anim}_sheet.png`/`.json`，`frames` 为 `{stem}[__{skin}]/{anim}__{i}.png`。
