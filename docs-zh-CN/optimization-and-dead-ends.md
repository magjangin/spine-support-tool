[한국어](../docs/optimization-and-dead-ends.md) · [English](../docs-en/optimization-and-dead-ends.md) · [日本語](../docs-ja/optimization-and-dead-ends.md) · [简体中文](optimization-and-dead-ends.md)

> 本文档为韩语原版的翻译。

# 瓶颈优化、架构改进与 Dead Ends

## 1. 核心瓶颈优化实测 (v1.1)
- **测试环境:** 2026-11-14，11 个资源包（`장면01`～`06` + `cy`），12 线程 CPU，并发数 6（`AppConfig.MaxParallelJobs`）

| 阶段 | v1.0 | v1.1 | 原因 / 解决方案 |
|---|---|---|---|
| 资源包提取 | 10.6 秒 | 3.1 秒 | 逐个资源包顺序执行 `AssetStudioModCLI` → 按场景标签粒度使用 `Parallel.ForEachAsync` 并行执行 |
| 批量渲染 (v1.0 → v1.1 → v1.2) | 98.8 秒 (v1.0) | 27.2 秒 (v1.1) / 缩短实测 | v1.1：按骨骼单次调用并行化 → v1.2：`sv-cli --batch` 常驻工作进程（GL 仅初始化 1 次）+ 增量清单跳过 |
| 场景 01（52 种）单次 vs `--batch` 实测 (v1.2，并发 6) | 5.24 秒 (单次) | **1.00 秒 (`--batch`，5.25 倍)** / **0.01 秒 (增量跳过)** | 52 个 PNG 全部通过 SHA-256 逐字节一致性验证（2026-12-02 实测） |
| BMS 重新同步 | 145 ms | 31 ms | 每次全量覆盖 → 跳过大小与修改时间相同的文件 |
| 日志输出量 | 157,915 字符 | 3,994 字符 | 将 `sv-cli` 的整行最终结果 JSON（数百 KB）完整写入日志 → 解析 JSON 后仅输出摘要和失败原因 |

- **一致性验证:** 已确认渲染与 BMS 输出与 v1.0 **逐字节完全一致**。提取结果的文件集合也完全一致（参见下文 Dead Ends 中的 `#ID` 后缀说明）。
- **并发度设置:** 并发任务数通过 `AppConfig.MaxParallelJobs`（设置选项卡“并发任务数”（`동시 작업 수`），`0`=自动=核心数/2，`1～6`）调节。

---

## 2. 架构改进明细
1. **UI 节流（日志 + 进度）**:
   - 服务事件在后台线程中仅写入 `ConcurrentQueue`（日志）和“最新 1 条进度”槽位，由 `DispatcherTimer` 每 100ms 触发一次统一刷新到界面。
   - v1.0 每下载一个 80KB 分块就会触发 `Dispatcher.Post`，导致 UI 队列饱和。现日志采用 1,000 行环形缓冲区 + 单行 2,000 字符上限。
2. **`ProcessRunner` 公共化**:
   - 统一了 4 处外部 CLI（AssetStudio、`sv-cli` 渲染/帮助、`dist.ps1`）的调用代码。
   - 同时异步读取 stdout/stderr（防止管道死锁），向取消令牌**同步注册** `Kill(entireProcessTree)` 以在关闭窗口或取消时立即清理孤儿进程，并支持可选超时。
3. **`RunTaskAsync` 公共化（`MainWindow`）**:
   - 在同一处集中处理按钮锁定、CTS 生命周期、取消/异常处理以及状态显示。
   - v1.0 在 6 个处理程序中重复粘贴代码，且存在渲染/构建/下载将取消误报为“失败”的不一致问题。
4. **消除 UI 线程阻塞**:
   - 服务层使用 `ConfigureAwait(false)`，并将大规模枚举、ZIP 解压、目录扁平化放在线程池中执行。
   - v1.0 在 `await` 之后的延续会回到 UI 线程，导致在扁平化、ZIP 解压和骨骼枚举期间 UI 卡死。
5. **配置健壮性**:
   - 损坏的 `appsettings.json` 会先备份为 `.bak` 再以默认值启动（v1.0 会静默覆盖）。保存采用临时文件 → 原子替换，并将保存失败原因写入日志。
6. **关闭窗口时取消任务**:
   - 在 `Closing` 中取消 CTS → 终止正在运行的 `sv-cli`/`AssetStudio` 进程树。
7. **隐藏 `sv-cli` 黑色窗口（`Services/HiddenDesktop.cs`）**:
   - `sv-cli` 虽然使用 `with_visible(false)` 创建 GL 上下文所需的 eframe 窗口，但在 Windows 上实际上仍会出现一个 80×103 的黑色窗口并**抢占焦点**（实测）。由于每个骨骼都会启动一次 `sv-cli`，渲染期间会闪烁数百次，导致无法进行其他工作。
   - → 改为在通过 `CreateDesktopW` 创建的隐藏桌面（`SpineSupportTool_<PID>`）上调用 `CreateProcessW`（`STARTUPINFOEX.lpDesktop`，并通过 `PROC_THREAD_ATTRIBUTE_HANDLE_LIST` 仅继承管道句柄）运行。
   - **实测结果:** 两次渲染（约 600 个进程）期间，可见窗口 0 个、焦点抢占 0 次，输出 PNG 逐字节一致，速度不变。若桌面创建失败则自动回退到普通启动方式。
   - **用法与限制:** 通过 `ProcessRunner.RunAsync(hiddenDesktop: true)` 启用（不支持逐行回调与超时）。
8. **其他**:
   - `[GeneratedRegex]` 源生成正则表达式、`ServiceBase`（公共日志/进度事件）、强化 GitHub URL 解析（`.git` 后缀、`owner/repo` 简写）、`sv-cli` 测试 10 秒超时、发布版启用 `PublishReadyToRun` 加快启动速度。

---

## 3. 尝试过但失败的方案 (Dead Ends / Failed Attempts)
- **直接引用 AssetStudio C# 库方案**:
  - 曾尝试在 Avalonia 项目中直接引用 AssetStudio 原生 DLL 以在内存中提取资源，但遇到新版 Unity LZ4 压缩算法兼容性问题以及与 .NET 10 的依赖冲突。
  - **结论:** 以异步进程方式调用经过验证、具备原生性能的 `AssetStudioModCLI.exe` 并对目录进行扁平化的流水线在稳定性和可维护性上具有压倒性优势。
- **渲染日志实时直接绑定文本块**:
  - 每次 `proc.OutputDataReceived` 都回到 UI 线程更新整个文本框的方式，在批量处理文件时会生成数万行字符串实例，引发 GC 尖峰与 UI 冻结。
  - **结论:** 通过 100ms 批量定时器刷新 + 环形缓冲区（1,000 行上限）架构彻底解决。
- **直接向 `sv-cli` 传入文件夹 (v1.0)**:
  - 仅传入一个文件夹时，`sv-cli` 内部的 `supervise` 会串行处理骨骼导致 CPU 闲置，且没有进度日志，使进度条形同虚设（`"saved/frame/png/ok"` 字符串匹配仅在最后那一行 JSON 时才命中）。
  - **结论:** 在工具侧按骨骼拆分并配合 `--root` 并行调用，输出结构与内容完全相同。
- **隐藏 `sv-cli` 窗口：`ProcessStartInfo.WindowStyle = Hidden` / `CreateNoWindow`**:
  - `CreateNoWindow` 仅能屏蔽控制台窗口，而 `WindowStyle.Hidden`（`STARTUPINFO` `wShowWindow=SW_HIDE`）对 eframe/winit 窗口无效，两者均无法消除黑窗闪烁和焦点抢占（实测）。
  - **结论:** 通过在隐藏桌面上运行得以解决。根本修复应在 `spine-hwa`（`sv-cli`）侧将窗口创建在屏幕外或设为非激活状态，但在工具侧处理可确保对不同版本的 `sv-cli` 同样有效。
- **提取结果中的 `#ID` 后缀差异并非工具问题**:
  - 当同一个资源包内存在两个同名纹理（例如场景 02 的 `S02_word`）时，`AssetStudioModCLI` 会在其中一个名称后追加 `_#<PathID>`，而哪一个获得该后缀在每次运行时可能会变化（即使单包、单进程也是如此）。文件集合与内容完全相同。
- **`sv-cli --help` 参数与 stdin UTF-8 BOM 陷阱 (v1.2 已解决)**:
  - `sv-cli.exe` 会把 `--help` 解析为键值参数并返回 `{"error":"--help 값이 없습니다."}`，**只有不带任何参数调用时**才会在 stderr 输出完整用法（已将 `GetCliHelpAsync` 改为无参调用）。
  - 若将 .NET 的 `new UTF8Encoding(true)`（即默认的 `Encoding.UTF8`）用于 `StandardInputEncoding`，第一行路径前会附带 UTF-8 BOM（`\uFEFF`），导致 Rust 的 `PathBuf` 找不到第一个文件路径 → 改用 `ProcessRunner.Utf8NoBomEncoding` 后解决。
