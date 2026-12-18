[한국어](../docs/optimization-and-dead-ends.md) · [English](optimization-and-dead-ends.md) · [日本語](../docs-ja/optimization-and-dead-ends.md) · [简体中文](../docs-zh-CN/optimization-and-dead-ends.md)

> This is a translation of the Korean document.

# Bottleneck Optimizations, Structural Improvements, and Dead Ends

## 1. Core Bottleneck Optimization Benchmarks (v1.1)
- **Measurement environment:** 2026-11-14, 11 bundles (`장면01`–`06` + `cy`), 12-thread CPU, concurrency 6 (`AppConfig.MaxParallelJobs`)

| Stage | v1.0 | v1.1 | Cause / Solution |
|---|---|---|---|
| Bundle extraction | 10.6 s | 3.1 s | Sequential `AssetStudioModCLI` per bundle → `Parallel.ForEachAsync` parallel execution per scene tag |
| Batch render (v1.0 → v1.1 → v1.2) | 98.8 s (v1.0) | 27.2 s (v1.1) / faster measured | v1.1: parallelized single-skeleton calls → v1.2: `sv-cli --batch` resident workers (1 GL init) + incremental manifest skip |
| Scene 01 (52 kinds) single vs `--batch` benchmark (v1.2, concurrency 6) | 5.24 s (single) | **1.00 s (`--batch`, 5.25×)** / **0.01 s (incremental skip)** | Verified byte-for-byte identical SHA-256 across all 52 PNGs (measured 2026-12-02) |
| BMS re-sync | 145 ms | 31 ms | Full overwrite every time → skip files with identical size + mtime |
| Log output volume | 157,915 chars | 3,994 chars | Dumping `sv-cli`'s entire final result JSON line (hundreds of KB) into the log → parse JSON and log only summary/failure reasons |

- **Identity verification:** Confirmed that render/BMS outputs are **byte-for-byte identical** to v1.0. Extracted file sets are also identical (see `#ID` suffix note in Dead Ends below).
- **Parallelism setting:** Concurrency is configured via `AppConfig.MaxParallelJobs` (Settings tab "Concurrent jobs" (`동시 작업 수`), `0`=auto=cores/2, `1–6`).

---

## 2. Structural Improvements
1. **UI Throttling (Logs + Progress)**:
   - Service events only write to a `ConcurrentQueue` (logs) and a "latest 1 progress" slot on background threads, and a 100 ms `DispatcherTimer` tick flushes them together.
   - In v1.0, `Dispatcher.Post` fired on every 80 KB download chunk, saturating the UI queue. Logs now use a 1,000-line ring buffer + 2,000-character cap per line.
2. **Unified `ProcessRunner`**:
   - Consolidated external CLI execution across 4 places (AssetStudio, `sv-cli` render/help, `dist.ps1`).
   - Concurrent async consumption of stdout/stderr (prevents pipe deadlock), **synchronous** registration of `Kill(entireProcessTree)` on the cancellation token so orphan processes are cleaned up immediately on window close/cancellation, and optional timeout support.
3. **Unified `RunTaskAsync` (`MainWindow`)**:
   - Handles button locking, CTS lifetime, cancellation/exception handling, and status updates in one place.
   - In v1.0, this was copy-pasted across 6 handlers, with inconsistencies where render/build/download reported cancellation as "failure".
4. **Eliminated UI Thread Blocking**:
   - Services use `ConfigureAwait(false)` and run large enumerations, ZIP extraction, and flattening on the thread pool.
   - In v1.0, continuations after `await` returned to the UI thread, freezing the UI during flattening, ZIP extraction, and skeleton enumeration.
5. **Configuration Robustness**:
   - Corrupted `appsettings.json` is backed up to `.bak` and falls back to defaults (v1.0 silently overwrote it). Saving writes to a temp file → atomic replace. Save failure reasons are logged.
6. **Job Cancellation on Window Close**:
   - `Closing` cancels the CTS → terminates running `sv-cli`/`AssetStudio` process trees.
7. **Hiding `sv-cli` Black Window (`Services/HiddenDesktop.cs`)**:
   - `sv-cli` creates an eframe window for its GL context with `with_visible(false)`, yet on Windows an 80×103 black window still actually appears and **steals focus** (observed). Because `sv-cli` was launched once per skeleton, it flashed hundreds of times during rendering, making other work impossible.
   - → Launched via `CreateProcessW` on an invisible desktop (`SpineSupportTool_<PID>`) created with `CreateDesktopW` (`STARTUPINFOEX.lpDesktop`, inheriting only pipe handles via `PROC_THREAD_ATTRIBUTE_HANDLE_LIST`).
   - **Measured result:** Across 2 render runs (~600 processes): 0 visible windows, 0 focus steals, byte-identical output PNGs, identical speed. Automatically falls back to normal launch if desktop creation fails.
   - **Usage & limitations:** Enabled via `ProcessRunner.RunAsync(hiddenDesktop: true)` (line-by-line callbacks and timeouts are not supported).
8. **Miscellaneous**:
   - `[GeneratedRegex]` source-generated regexes, `ServiceBase` (shared log/progress events), hardened GitHub URL parsing (`.git` suffix, `owner/repo` shorthand), 10-second timeout on `sv-cli` test, and `PublishReadyToRun` on release builds for faster startup.

---

## 3. Failed Attempts (Dead Ends)
- **Direct reference to AssetStudio C# libraries**:
  - Attempted to reference AssetStudio's original DLLs directly in the Avalonia project for in-memory asset extraction, but hit compatibility issues with modern Unity LZ4 compression and dependency conflicts with .NET 10.
  - **Conclusion:** Launching the battle-tested native performance of `AssetStudioModCLI.exe` as an async process and flattening the folders is overwhelmingly more stable and maintainable.
- **Direct live text-block binding for render logs**:
  - Updating the entire text box on the UI thread for every `proc.OutputDataReceived` created tens of thousands of string instances during bulk processing, causing GC spikes and UI freezes.
  - **Conclusion:** Completely resolved with the 100 ms batch timer flush + ring buffer (1,000-line cap) architecture.
- **Passing a folder directly to `sv-cli` (v1.0)**:
  - Passing a single folder caused `sv-cli`'s internal `supervise` loop to process skeletons sequentially, leaving the CPU idle, and with no progress logs, progress reporting essentially didn't work (the `"saved/frame/png/ok"` string-matching heuristic only triggered on the single final JSON line).
  - **Conclusion:** Split per skeleton in the tool and invoke in parallel with `--root`. Output structure and contents are identical.
- **Hiding the `sv-cli` window via `ProcessStartInfo.WindowStyle = Hidden` / `CreateNoWindow`**:
  - `CreateNoWindow` only suppresses console windows, and `WindowStyle.Hidden` (`STARTUPINFO` `wShowWindow=SW_HIDE`) does not apply to eframe/winit windows, so both still showed the black window and stole focus (observed).
  - **Conclusion:** Solved by running on a hidden desktop. The root fix belongs in `spine-hwa` (`sv-cli`) by creating the window off-screen/inactive, but handling it in the tool ensures it also works with other `sv-cli` versions.
- **`#ID` suffix differences in extracted output are not a tool bug**:
  - When a single bundle contains two textures with the same name (e.g., `S02_word` in Scene 02), `AssetStudioModCLI` appends `_#<PathID>` to one of them; which one receives the suffix can vary between runs (even in a single-bundle, single-process run). File sets and contents are identical.
- **`sv-cli --help` flag & stdin UTF-8 BOM pitfall (resolved in v1.2)**:
  - `sv-cli.exe` parses `--help` as a key-value option and returns `{"error":"--help 값이 없습니다."}` ("missing value for --help"); it must be **invoked with no arguments** to print full usage to stderr (fixed `GetCliHelpAsync` to invoke with no arguments).
  - Using .NET's `new UTF8Encoding(true)` (the default `Encoding.UTF8`) for `StandardInputEncoding` prepends a UTF-8 BOM (`\uFEFF`) before the first line's path, causing Rust `PathBuf` to fail to locate the first file → resolved by using `ProcessRunner.Utf8NoBomEncoding`.
