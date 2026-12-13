using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpineSupportTool.Models;

namespace SpineSupportTool.Services;

public partial class SpineHwaService
{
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
}
