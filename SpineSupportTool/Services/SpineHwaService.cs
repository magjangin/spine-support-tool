using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpineSupportTool.Models;

namespace SpineSupportTool.Services;

public class SpineHwaService : ServiceBase
{
    /// <summary>sv-cli가 스켈레톤으로 인식하는 확장자 (spine-hwa headless.rs collect_inputs와 동일).</summary>
    private static readonly string[] SkeletonExtensions = { ".skel", ".json" };

    private static readonly HttpClient HttpClient = CreateHttpClient();

    private readonly ConfigService _configService;
    private readonly RenderManifestService _manifestService = new();

    public SpineHwaService(ConfigService configService) : base("spine-hwa")
    {
        _configService = configService;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpineSupportTool");
        return client;
    }

    public bool IsViewerInstalled() => File.Exists(_configService.Config.SpineViewerExe);

    public bool IsCliInstalled() => File.Exists(_configService.Config.SvCliExe);

    public bool HasLocalSource() =>
        !string.IsNullOrWhiteSpace(_configService.Config.SpineHwaPath)
        && File.Exists(Path.Combine(_configService.Config.SpineHwaPath, "Cargo.toml"));

    public void LaunchViewer(string? targetFile = null)
    {
        var exe = _configService.Config.SpineViewerExe;
        if (!File.Exists(exe))
        {
            Log($"오류: SpineViewer.exe가 없습니다: {exe}");
            return;
        }

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exe)
        };

        bool hasTarget = !string.IsNullOrWhiteSpace(targetFile) && File.Exists(targetFile);
        if (hasTarget) psi.ArgumentList.Add(targetFile!);

        try
        {
            using var _ = Process.Start(psi);
            Log($"SpineViewer.exe 실행됨 (대상: {(hasTarget ? targetFile : "대시보드")})");
        }
        catch (Exception ex)
        {
            Log($"SpineViewer.exe 실행 실패: {ex.Message}");
        }
    }

    /// <summary>sv-cli 동작 확인용 도움말 출력. sv-cli는 인자 없이 호출해야 stderr에 사용법 전체를 출력한다.</summary>
    public async Task<string?> GetCliHelpAsync(CancellationToken ct = default)
    {
        var cli = _configService.Config.SvCliExe;
        if (!File.Exists(cli))
        {
            Log($"오류: sv-cli.exe를 찾을 수 없습니다: {cli}");
            return null;
        }

        var result = await ProcessRunner.RunAsync(cli, Array.Empty<string>(), Path.GetDirectoryName(cli),
            timeout: TimeSpan.FromSeconds(10), outputEncoding: ProcessRunner.Utf8NoBomEncoding, ct: ct).ConfigureAwait(false);
        // sv-cli는 사용법을 stderr로, 오류 JSON을 stdout으로 출력한다.
        return string.Join(Environment.NewLine, new[] { result.StdErr.Trim(), result.StdOut.Trim() }.Where(s => s.Length > 0));
    }

    public bool ClearRenderManifest(string outputDir)
    {
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            Log("오류: 출력 폴더가 비어 있습니다.");
            return false;
        }

        var deleted = _manifestService.Clear(Path.GetFullPath(outputDir));
        Log(deleted
            ? $"증분 렌더 캐시(.spine-render-manifest.json)를 삭제했습니다: {outputDir}"
            : $"삭제할 증분 렌더 캐시가 없습니다: {outputDir}");
        return deleted;
    }

    /// <summary>sv-cli info로 스켈레톤의 아틀라스 짝, 스킨 목록, 애니메이션/길이를 조회해 로그로 출력한다.</summary>
    public async Task<bool> InspectSkeletonsAsync(string inputPath, string? atlasPath = null, CancellationToken ct = default)
    {
        var cli = _configService.Config.SvCliExe;
        if (!File.Exists(cli))
        {
            Log($"오류: sv-cli.exe가 없습니다: {cli}");
            return false;
        }

        if (!File.Exists(inputPath) && !Directory.Exists(inputPath))
        {
            Log($"오류: 입력 경로가 없습니다: {inputPath}");
            return false;
        }

        var args = new List<string> { "info", Path.GetFullPath(inputPath) };
        if (!string.IsNullOrWhiteSpace(atlasPath))
        {
            args.Add("--atlas");
            args.Add(Path.GetFullPath(atlasPath.Trim()));
        }

        Log($"스켈레톤 정보 조회 중 (sv-cli info): {inputPath}");
        ReportProgress(0, 1, 0);

        var result = await ProcessRunner.RunAsync(cli, args, Path.GetDirectoryName(cli),
            outputEncoding: ProcessRunner.Utf8NoBomEncoding, ct: ct).ConfigureAwait(false);
        ReportProgress(1, 1, 100);

        var jsonLine = FindLastJsonLine(result.StdOut);
        if (jsonLine == null)
        {
            Log($"조회 실패 (코드 {result.ExitCode}): {result.StdErr.Trim()}");
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var rootEl = doc.RootElement;
            if (!rootEl.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            {
                var err = rootEl.TryGetProperty("error", out var e) ? e.GetString() : jsonLine;
                Log($"조회 실패: {err}");
                return false;
            }

            int count = rootEl.TryGetProperty("count", out var c) && c.TryGetInt32(out var cv) ? cv : 0;
            var skippedCount = rootEl.TryGetProperty("skipped", out var skArr) && skArr.ValueKind == JsonValueKind.Array
                ? skArr.GetArrayLength()
                : 0;
            Log($"스켈레톤 정보 조회 완료: {count}개 성공, {skippedCount}개 스킵");

            if (rootEl.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                int shown = 0;
                const int maxShown = 30;
                foreach (var item in results.EnumerateArray())
                {
                    if (shown >= maxShown)
                    {
                        Log($"  ... 외 {count - maxShown}개 생략");
                        break;
                    }
                    shown++;

                    var inputName = Path.GetFileName(item.TryGetProperty("input", out var inp) ? inp.GetString() ?? "?" : "?");
                    var atlasName = Path.GetFileName(item.TryGetProperty("atlas", out var atl) ? atl.GetString() ?? "?" : "?");
                    var skins = item.TryGetProperty("skins", out var sks) && sks.ValueKind == JsonValueKind.Array
                        ? string.Join(", ", sks.EnumerateArray().Select(s => s.GetString()).Where(s => !string.IsNullOrEmpty(s)))
                        : "-";
                    var anims = item.TryGetProperty("animations", out var ans) && ans.ValueKind == JsonValueKind.Array
                        ? string.Join(", ", ans.EnumerateArray().Select(a =>
                        {
                            var n = a.TryGetProperty("name", out var nm) ? nm.GetString() ?? "?" : "?";
                            var d = a.TryGetProperty("duration", out var du) && du.TryGetDouble(out var dv) ? dv : 0;
                            return $"{n}({d:0.##}s)";
                        }))
                        : "-";
                    Log($"  • {inputName} [atlas: {atlasName}] | 스킨: [{skins}] | 애니: {anims}");
                }
            }

            if (skippedCount > 0 && rootEl.TryGetProperty("skipped", out var skipped))
            {
                foreach (var s in skipped.EnumerateArray().Take(15))
                {
                    var inp = Path.GetFileName(s.TryGetProperty("input", out var iv) ? iv.GetString() ?? "?" : "?");
                    var reason = s.TryGetProperty("reason", out var rv) ? rv.GetString() ?? "?" : "?";
                    Log($"  ⚠ 스킵 {inp}: {reason}");
                }
            }

            return true;
        }
        catch (JsonException ex)
        {
            Log($"조회 응답 파싱 오류: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> BuildLocalSourceAsync(CancellationToken ct = default)
    {
        var root = _configService.Config.SpineHwaPath;
        var distScript = Path.Combine(root, "dist.ps1");

        if (!File.Exists(distScript))
        {
            Log($"오류: dist.ps1 스크립트를 찾을 수 없습니다: {distScript}");
            return false;
        }

        Log("로컬 Rust 릴리즈 빌드 & 배포 시작 (dist.ps1)...");
        ReportProgress(0, 100, 0.0);

        // 빌드 단계 수를 알 수 없으므로 출력 줄마다 90%까지 점근적으로 증가시킨다.
        double fakeProgress = 0.0;
        void OnLine(string line)
        {
            Log(line);
            fakeProgress += (90.0 - fakeProgress) * 0.05;
            ReportProgress((int)fakeProgress, 100, fakeProgress);
        }

        try
        {
            var result = await ProcessRunner.RunAsync("powershell.exe",
                new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", distScript },
                workingDirectory: root,
                onStdOutLine: OnLine,
                onStdErrLine: line => Log($"[STDERR] {line}"),
                ct: ct).ConfigureAwait(false);

            if (result.Success)
            {
                ReportProgress(100, 100, 100.0);
                Log("빌드 완료! bin/ 폴더에 최신 바이너리가 배포되었습니다.");
                return true;
            }

            Log($"빌드 실패: 프로세스가 코드 {result.ExitCode}로 종료되었습니다.");
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log($"빌드 실행 오류: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> DownloadFromGitHubReleaseAsync(string repoUrl, string installPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(installPath))
        {
            Log("오류: spine-hwa 설치 경로가 비어 있습니다. 환경 설정에서 지정하세요.");
            return false;
        }

        if (!TryParseGitHubRepo(repoUrl, out var owner, out var repo))
        {
            Log("오류: 올바른 GitHub 저장소 URL 형식이 아닙니다. (예: https://github.com/owner/repo)");
            return false;
        }

        var tempZip = Path.Combine(Path.GetTempPath(), $"spine-hwa-{Guid.NewGuid():N}.zip");
        try
        {
            var apiUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
            Log($"GitHub 리포지토리 최신 릴리즈 확인 중: {owner}/{repo}...");
            ReportProgress(0, 100, 0.0);

            var (zipUrl, totalBytes) = await FindReleaseZipAsync(apiUrl, ct).ConfigureAwait(false);
            if (zipUrl == null)
            {
                return false;
            }

            Log($"다운로드 시작: {zipUrl} (크기: {totalBytes / (1024.0 * 1024.0):F2} MB)");
            await DownloadFileAsync(zipUrl, tempZip, totalBytes, ct).ConfigureAwait(false);

            Log("압축 해제 및 설치 중...");
            ReportProgress(95, 100, 95.0);
            Directory.CreateDirectory(installPath);
            // 압축 해제는 동기 API이므로 스레드 풀에서 실행해 UI 스레드를 막지 않는다.
            await Task.Run(() => ZipFile.ExtractToDirectory(tempZip, installPath, overwriteFiles: true), ct).ConfigureAwait(false);

            ReportProgress(100, 100, 100.0);
            Log($"설치 완료! 위치: {installPath}");
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log($"GitHub 다운로드/설치 실패: {ex.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(tempZip); } catch { /* 임시 파일 정리 실패 무시 */ }
        }
    }

    private async Task<(string? Url, long Size)> FindReleaseZipAsync(string apiUrl, CancellationToken ct)
    {
        using var response = await HttpClient.GetAsync(apiUrl, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            Log($"GitHub API 응답 오류: {(int)response.StatusCode} {response.StatusCode} ({apiUrl})");
            return (null, 0);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                long size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var v) ? v : 0;
                if (!string.IsNullOrEmpty(url)) return (url, size);
            }
        }

        Log("오류: 릴리즈에서 다운로드할 .zip 에셋을 찾을 수 없습니다.");
        return (null, 0);
    }

    private async Task DownloadFileAsync(string url, string destPath, long totalBytes, CancellationToken ct)
    {
        using var response = await HttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (totalBytes <= 0) totalBytes = response.Content.Headers.ContentLength ?? 0;

        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long totalRead = 0;
        int lastReportedPct = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalRead += read;

            if (totalBytes <= 0) continue;
            // 80KB 청크마다 이벤트를 쏘지 않고 1% 단위로만 보고한다 (0~94%: 이후는 압축 해제 단계).
            int pct = (int)(totalRead * 94 / totalBytes);
            if (pct != lastReportedPct)
            {
                lastReportedPct = pct;
                ReportProgress((int)(totalRead / 1024), (int)(totalBytes / 1024), pct);
            }
        }
    }

    internal static bool TryParseGitHubRepo(string? repoUrl, out string owner, out string repo)
    {
        owner = repo = string.Empty;
        if (string.IsNullOrWhiteSpace(repoUrl)) return false;

        var trimmed = repoUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^4];

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2) return false;
            owner = segments[0];
            repo = segments[1];
        }
        else
        {
            // "owner/repo" 축약형 허용
            var parts = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            owner = parts[0];
            repo = parts[1];
        }
        return owner.Length > 0 && repo.Length > 0;
    }

    private sealed record SkeletonWorkItem(string FullPath, string RelativePath);

    private sealed class BatchUnsupportedException : Exception
    {
        public BatchUnsupportedException() : base("sv-cli --batch 미지원") { }
    }

    /// <summary>
    /// 스켈레톤(단일 파일 또는 폴더)을 sv-cli로 렌더링한다.
    /// - 증분 스킵(RenderManifestService)으로 변경 없는 항목은 건너뛴다.
    /// - UseBatchWorker 활성화 시 sv-cli --batch 상주 워커로 GL 초기화를 1회만 수행해 3~5배 가속한다.
    /// - 크래시가 발생한 스켈레톤은 스킵 기록 후 새 워커로 이어서 처리하며, 구버전 sv-cli면 단일 실행으로 자동 폴백한다.
    /// </summary>
    public async Task<bool> RenderAsync(string inputPath, string outputDir, RenderOptions options, CancellationToken ct = default)
    {
        var cli = _configService.Config.SvCliExe;
        if (!File.Exists(cli))
        {
            Log($"오류: sv-cli.exe가 없습니다: {cli}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(inputPath) || (!File.Exists(inputPath) && !Directory.Exists(inputPath)))
        {
            Log($"오류: 입력 경로가 없습니다: {inputPath}");
            return false;
        }

        var fullInput = Path.GetFullPath(inputPath);
        bool isSingleFile = File.Exists(fullInput);
        var root = isSingleFile ? Path.GetDirectoryName(fullInput)! : fullInput;
        var outRoot = Path.GetFullPath(outputDir);
        var cliDir = Path.GetDirectoryName(cli);

        List<string> skeletons = isSingleFile
            ? new List<string> { fullInput }
            : await Task.Run(() => Directory
                .EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => SkeletonExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList(), ct).ConfigureAwait(false);

        if (skeletons.Count == 0)
        {
            Log($"오류: 입력 폴더에서 스켈레톤(.skel/.json)을 찾지 못했습니다: {root}");
            return false;
        }

        Directory.CreateDirectory(outRoot);
        var sw = Stopwatch.StartNew();
        var fingerprint = options.ComputeFingerprint();
        var manifest = _manifestService.Load(outRoot);

        var workItems = new List<SkeletonWorkItem>(skeletons.Count);
        int skippedUpToDate = 0;

        if (options.SkipUpToDate)
        {
            await Task.Run(() =>
            {
                foreach (var skel in skeletons)
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(root, skel);
                    if (_manifestService.IsUpToDate(manifest, options.Mode, skel, rel, outRoot, fingerprint))
                    {
                        skippedUpToDate++;
                    }
                    else
                    {
                        workItems.Add(new SkeletonWorkItem(skel, rel));
                    }
                }
            }, ct).ConfigureAwait(false);
        }
        else
        {
            foreach (var skel in skeletons)
            {
                workItems.Add(new SkeletonWorkItem(skel, Path.GetRelativePath(root, skel)));
            }
        }

        int total = skeletons.Count;
        ReportProgress(skippedUpToDate, total);

        if (workItems.Count == 0)
        {
            Log($"렌더링 건너뜀 (모드={options.ModeCommand}): 전체 {total}개 스켈레톤 모두 최신 상태입니다 ({sw.Elapsed.TotalSeconds:F2}초)");
            return true;
        }

        int parallel = Math.Min(_configService.Config.EffectiveParallelJobs, workItems.Count);
        Log($"Spine 배치 렌더링 시작 [{options.ModeCommand}] (대상 {workItems.Count}/{total}개, 증분 스킵 {skippedUpToDate}개, 동시 {parallel}개, {(options.UseBatchWorker ? "--batch 워커" : "단일 호출")})");
        Log($"  - 입력: {fullInput}");
        Log($"  - 출력: {outRoot}");
        Log($"  - 옵션: {fingerprint}");

        int completed = skippedUpToDate;
        int generatedCount = 0;
        var failures = new ConcurrentBag<string>();
        var manifestUpdates = new ConcurrentDictionary<string, RenderManifestEntry>(StringComparer.OrdinalIgnoreCase);
        var processedRels = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (options.UseBatchWorker)
            {
                var batchArgs = options.BuildBatchArgs(root, outRoot);
                var buckets = Enumerable.Range(0, parallel)
                    .Select(w => workItems.Where((_, idx) => idx % parallel == w).ToList())
                    .Where(b => b.Count > 0)
                    .ToList();

                bool fallbackNeeded = false;
                try
                {
                    await Parallel.ForEachAsync(buckets,
                        new ParallelOptions { MaxDegreeOfParallelism = buckets.Count, CancellationToken = ct },
                        async (bucket, token) =>
                        {
                            await RunBatchBucketAsync(
                                cli, cliDir, outRoot, options, fingerprint, batchArgs, bucket,
                                processedRels, manifestUpdates, failures,
                                count => Interlocked.Add(ref generatedCount, count),
                                () =>
                                {
                                    int done = Interlocked.Increment(ref completed);
                                    ReportProgress(done, total);
                                },
                                token).ConfigureAwait(false);
                        }).ConfigureAwait(false);
                }
                catch (BatchUnsupportedException)
                {
                    fallbackNeeded = true;
                }

                if (fallbackNeeded)
                {
                    Log("구버전 sv-cli 감지(--batch 미지원) → 단일 실행 폴백 모드로 전환합니다.");
                    var remaining = workItems.Where(w => !processedRels.ContainsKey(w.RelativePath)).ToList();
                    if (remaining.Count > 0)
                    {
                        await RunSingleModeAsync(
                            cli, cliDir, root, outRoot, options, fingerprint, remaining, parallel, total,
                            () => Interlocked.Increment(ref completed),
                            count => Interlocked.Add(ref generatedCount, count),
                            manifestUpdates, failures, ct).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                await RunSingleModeAsync(
                    cli, cliDir, root, outRoot, options, fingerprint, workItems, parallel, total,
                    () => Interlocked.Increment(ref completed),
                    count => Interlocked.Add(ref generatedCount, count),
                    manifestUpdates, failures, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            Log("렌더링 작업이 사용자에 의해 취소되었습니다.");
            throw;
        }
        finally
        {
            if (!manifestUpdates.IsEmpty)
            {
                foreach (var kv in manifestUpdates)
                {
                    manifest.Entries[kv.Key] = kv.Value;
                }
                try
                {
                    _manifestService.SaveAtomic(outRoot, manifest);
                }
                catch (Exception ex)
                {
                    Log($"매니페스트 저장 알림: {ex.Message}");
                }
            }
        }

        Log($"렌더링 완료 [{options.ModeCommand}]: 출력 {generatedCount}개 생성, 처리 {workItems.Count}개, 증분 스킵 {skippedUpToDate}개, 실패/스킵 {failures.Count}건 ({sw.Elapsed.TotalSeconds:F1}초)");
        const int maxShown = 30;
        foreach (var f in failures.Order(StringComparer.Ordinal).Take(maxShown))
        {
            Log($"  ⚠ {f}");
        }
        if (failures.Count > maxShown) Log($"  ... 외 {failures.Count - maxShown}건");

        return generatedCount > 0 || skippedUpToDate > 0;
    }

    private async Task RunBatchBucketAsync(
        string cli,
        string? cliDir,
        string outRoot,
        RenderOptions options,
        string fingerprint,
        IReadOnlyList<string> batchArgs,
        List<SkeletonWorkItem> bucket,
        ConcurrentDictionary<string, byte> processedRels,
        ConcurrentDictionary<string, RenderManifestEntry> manifestUpdates,
        ConcurrentBag<string> failures,
        Action<int> addGenerated,
        Action onItemFinished,
        CancellationToken ct)
    {
        var pending = new List<SkeletonWorkItem>(bucket);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var stdinPayload = string.Join('\n', pending.Select(x => x.FullPath)) + "\n";
            int finished = 0;
            bool batchUnsupported = false;
            var lineLock = new object();

            void HandleStdOutLine(string line)
            {
                var kind = TryParseBatchLine(line, out int batchIndex, out var envelope, out var errorMsg);
                if (kind == BatchLineKind.BatchUnsupported)
                {
                    lock (lineLock)
                    {
                        if (finished == 0) batchUnsupported = true;
                    }
                    return;
                }
                if (kind != BatchLineKind.Item) return;

                SkeletonWorkItem? item = null;
                lock (lineLock)
                {
                    if (batchIndex == finished && batchIndex < pending.Count)
                    {
                        item = pending[batchIndex];
                        finished++;
                    }
                }
                if (item == null) return;

                processedRels.TryAdd(item.RelativePath, 0);
                var parsed = ParseCliEnvelope(envelope);
                addGenerated(parsed.PrimaryCount);

                if (parsed.OutputFiles.Count > 0)
                {
                    var key = _manifestService.MakeKey(options.Mode, item.RelativePath);
                    manifestUpdates[key] = _manifestService.CreateEntry(
                        item.FullPath, outRoot, fingerprint, parsed.AtlasPath, parsed.OutputFiles);
                }

                foreach (var reason in parsed.Errors)
                {
                    failures.Add($"{item.RelativePath}: {reason}");
                }

                onItemFinished();
            }

            var result = await ProcessRunner.RunAsync(
                cli,
                batchArgs,
                workingDirectory: cliDir,
                onStdOutLine: HandleStdOutLine,
                outputEncoding: ProcessRunner.Utf8NoBomEncoding,
                standardInput: stdinPayload,
                inputEncoding: ProcessRunner.Utf8NoBomEncoding,
                ct: ct).ConfigureAwait(false);

            if (batchUnsupported && finished == 0)
            {
                throw new BatchUnsupportedException();
            }

            if (finished >= pending.Count)
            {
                break;
            }

            // 자식이 도중에 비정상 종료한 경우: 아직 결과를 받지 못한 첫 항목을 크래시로 격리 기록하고 나머지를 새 워커로 이어간다.
            var crashed = pending[finished];
            processedRels.TryAdd(crashed.RelativePath, 0);
            var firstErr = result.StdErr
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
            if (firstErr == null && finished == 0)
            {
                var outErr = FindLastJsonLine(result.StdOut);
                if (outErr != null && TryExtractError(outErr, out var msg)) firstErr = msg;
            }

            failures.Add($"{crashed.RelativePath}: 처리 중 비정상 종료 (코드 {result.ExitCode}){(firstErr != null ? $" - {firstErr}" : "")}");
            onItemFinished();
            pending.RemoveRange(0, finished + 1);
        }
    }

    private async Task RunSingleModeAsync(
        string cli,
        string? cliDir,
        string root,
        string outRoot,
        RenderOptions options,
        string fingerprint,
        List<SkeletonWorkItem> items,
        int parallel,
        int total,
        Func<int> incrementCompleted,
        Action<int> addGenerated,
        ConcurrentDictionary<string, RenderManifestEntry> manifestUpdates,
        ConcurrentBag<string> failures,
        CancellationToken ct)
    {
        await Parallel.ForEachAsync(items,
            new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
            async (item, token) =>
            {
                try
                {
                    var args = options.BuildSingleArgs(item.FullPath, root, outRoot);
                    var result = await ProcessRunner.RunAsync(
                        cli,
                        args,
                        workingDirectory: cliDir,
                        outputEncoding: ProcessRunner.Utf8NoBomEncoding,
                        hiddenDesktop: true,
                        ct: token).ConfigureAwait(false);

                    var parsed = ParseCliSummaryDetailed(result);
                    addGenerated(parsed.PrimaryCount);
                    if (parsed.OutputFiles.Count > 0)
                    {
                        var key = _manifestService.MakeKey(options.Mode, item.RelativePath);
                        manifestUpdates[key] = _manifestService.CreateEntry(
                            item.FullPath, outRoot, fingerprint, parsed.AtlasPath, parsed.OutputFiles);
                    }
                    foreach (var reason in parsed.Errors)
                    {
                        failures.Add($"{item.RelativePath}: {reason}");
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add($"{item.RelativePath}: {ex.Message}");
                }

                int done = incrementCompleted();
                ReportProgress(done, total);
            }).ConfigureAwait(false);
    }

    internal enum BatchLineKind
    {
        Ignore,
        Item,
        Done,
        BatchUnsupported,
    }

    internal static BatchLineKind TryParseBatchLine(string line, out int batchIndex, out JsonElement value, out string? errorMsg)
    {
        batchIndex = -1;
        value = default;
        errorMsg = null;

        var trimmed = line.Trim();
        if (!trimmed.StartsWith('{')) return BatchLineKind.Ignore;

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;

            if (root.TryGetProperty("batchIndex", out var idxProp)
                && idxProp.TryGetInt32(out int idx)
                && root.TryGetProperty("value", out var valProp))
            {
                batchIndex = idx;
                value = valProp.Clone();
                return BatchLineKind.Item;
            }

            if (root.TryGetProperty("batchDone", out var doneProp) && doneProp.ValueKind == JsonValueKind.True)
            {
                return BatchLineKind.Done;
            }

            if (root.TryGetProperty("ok", out var okProp)
                && okProp.ValueKind == JsonValueKind.False
                && root.TryGetProperty("error", out var errProp))
            {
                errorMsg = errProp.GetString();
                if (errorMsg != null && errorMsg.Contains("--batch", StringComparison.OrdinalIgnoreCase))
                {
                    return BatchLineKind.BatchUnsupported;
                }
            }
        }
        catch (JsonException)
        {
            // JSON이 아닌 줄은 무시
        }

        return BatchLineKind.Ignore;
    }

    internal readonly record struct CliSummary(int Rendered, IReadOnlyList<string> Errors);

    internal readonly record struct CliEnvelopeResult(
        int PrimaryCount,
        string? AtlasPath,
        IReadOnlyList<string> OutputFiles,
        IReadOnlyList<string> Errors);

    /// <summary>sv-cli 출력의 마지막 JSON 줄({ok, count, results, skipped} 또는 {ok:false, error})을 요약한다.</summary>
    internal static CliSummary ParseCliSummary(ProcessResult result)
    {
        var detailed = ParseCliSummaryDetailed(result);
        return new CliSummary(detailed.PrimaryCount, detailed.Errors);
    }

    internal static CliEnvelopeResult ParseCliSummaryDetailed(ProcessResult result)
    {
        var lines = result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines.Reverse())
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                return ParseCliEnvelope(doc.RootElement);
            }
            catch (JsonException)
            {
                // JSON이 아닌 줄은 건너뛴다.
            }
        }

        var stderr = result.StdErr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return new CliEnvelopeResult(0, null, Array.Empty<string>(),
            new[] { $"결과 JSON 없음 (코드 {result.ExitCode}){(stderr != null ? $": {stderr}" : "")}" });
    }

    internal static CliEnvelopeResult ParseCliEnvelope(JsonElement rootEl)
    {
        var errors = new List<string>();
        var outputFiles = new List<string>();
        string? atlasPath = null;

        if (rootEl.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
        {
            int count = rootEl.TryGetProperty("count", out var c) && c.TryGetInt32(out var cv) ? cv : 0;
            int framesFileCount = 0;

            if (rootEl.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in results.EnumerateArray())
                {
                    if (atlasPath == null && item.TryGetProperty("atlas", out var atl) && atl.ValueKind == JsonValueKind.String)
                    {
                        atlasPath = atl.GetString();
                    }

                    if (item.TryGetProperty("output", out var outProp) && outProp.ValueKind == JsonValueKind.String)
                    {
                        var p = outProp.GetString();
                        if (!string.IsNullOrWhiteSpace(p)) outputFiles.Add(p);
                    }

                    if (item.TryGetProperty("metadata", out var metaProp) && metaProp.ValueKind == JsonValueKind.String)
                    {
                        var p = metaProp.GetString();
                        if (!string.IsNullOrWhiteSpace(p)) outputFiles.Add(p);
                    }

                    // frames 모드: results[*].animations[*].frames[*].file 수집
                    if (item.TryGetProperty("animations", out var anims) && anims.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var anim in anims.EnumerateArray())
                        {
                            if (!anim.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array) continue;
                            foreach (var fr in frames.EnumerateArray())
                            {
                                if (fr.TryGetProperty("file", out var fileProp) && fileProp.ValueKind == JsonValueKind.String)
                                {
                                    var p = fileProp.GetString();
                                    if (!string.IsNullOrWhiteSpace(p))
                                    {
                                        outputFiles.Add(p);
                                        framesFileCount++;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (rootEl.TryGetProperty("skipped", out var skipped) && skipped.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in skipped.EnumerateArray())
                {
                    errors.Add(s.TryGetProperty("reason", out var r) ? r.GetString() ?? "?" : s.ToString());
                }
            }

            int primaryCount = framesFileCount > 0 ? framesFileCount : count;
            return new CliEnvelopeResult(primaryCount, atlasPath, outputFiles, errors);
        }

        errors.Add(rootEl.TryGetProperty("error", out var err) ? err.GetString() ?? "알 수 없는 오류" : rootEl.GetRawText());
        return new CliEnvelopeResult(0, null, Array.Empty<string>(), errors);
    }

    private static string? FindLastJsonLine(string stdOut)
    {
        if (string.IsNullOrWhiteSpace(stdOut)) return null;
        var lines = stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines.Reverse())
        {
            if (line.StartsWith('{')) return line;
        }
        return null;
    }

    private static bool TryExtractError(string jsonLine, out string? error)
    {
        error = null;
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                error = err.GetString();
                return !string.IsNullOrEmpty(error);
            }
        }
        catch (JsonException)
        {
            // 무시
        }
        return false;
    }
}
