using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpineSupportTool.Models;

namespace SpineSupportTool.Services;

public sealed class RecipeService : ServiceBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public RecipeService() : base("레시피")
    {
    }

    public List<RecipeEntry> LoadFromFile(string filePath, string? fallbackSearchDir = null)
    {
        var fullFile = Path.GetFullPath(filePath);
        var baseDir = Path.GetDirectoryName(fullFile);
        var text = File.ReadAllText(fullFile);

        List<RecipeEntry>? entries;
        using (var doc = JsonDocument.Parse(text))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                entries = JsonSerializer.Deserialize<List<RecipeEntry>>(text, JsonOptions);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var wrapper = JsonSerializer.Deserialize<RecipeFileDocument>(text, JsonOptions);
                entries = wrapper?.Entries;
            }
            else
            {
                throw new InvalidDataException("레시피 JSON은 {\"entries\": [...]} 객체 또는 배열이어야 합니다.");
            }
        }

        entries ??= new List<RecipeEntry>();
        foreach (var entry in entries)
        {
            entry.Path = NormalizeEntryPath(entry.Path, baseDir, fallbackSearchDir);
        }

        Log($"레시피 로드 완료: {Path.GetFileName(fullFile)} ({entries.Count}개 항목)");
        return entries;
    }

    public List<RecipeEntry> LoadFromDirectory(string dirPath, string? fallbackSearchDir = null)
    {
        var fullDir = Path.GetFullPath(dirPath);
        var all = new List<RecipeEntry>();
        var jsonFiles = Directory.EnumerateFiles(fullDir, "*.json", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in jsonFiles)
        {
            try
            {
                all.AddRange(LoadFromFile(file, fallbackSearchDir ?? fullDir));
            }
            catch (Exception ex)
            {
                Log($"레시피 파일 건너뜀 ({Path.GetFileName(file)}): {ex.Message}");
            }
        }

        Log($"레시피 폴더 로드 완료: {jsonFiles.Count}개 파일, 총 {all.Count}개 항목");
        return all;
    }

    public void SaveToFile(string filePath, IEnumerable<RecipeEntry> entries)
    {
        var fullPath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var doc = new RecipeFileDocument { Entries = entries.ToList() };
        var tmp = fullPath + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(doc, JsonOptions));
            File.Move(tmp, fullPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
        Log($"레시피 저장 완료: {fullPath} ({doc.Entries.Count}개 항목)");
    }

    /// <summary>
    /// spine_mcp.py _pair_path와 동일 규칙: _air ↔ _road 첫 출현을 치환해 같은 폴더에 짝 파일이 있으면 반환한다.
    /// </summary>
    public static string? FindPairPath(string skeletonPath)
    {
        if (string.IsNullOrWhiteSpace(skeletonPath)) return null;
        var normalized = skeletonPath.Replace('/', Path.DirectorySeparatorChar);
        var dir = Path.GetDirectoryName(normalized) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(normalized);
        var ext = Path.GetExtension(normalized);

        string? otherStem = null;
        int airIdx = stem.IndexOf("_air", StringComparison.Ordinal);
        if (airIdx >= 0)
        {
            otherStem = string.Concat(stem.AsSpan(0, airIdx), "_road", stem.AsSpan(airIdx + 4));
        }
        else
        {
            int roadIdx = stem.IndexOf("_road", StringComparison.Ordinal);
            if (roadIdx >= 0)
            {
                otherStem = string.Concat(stem.AsSpan(0, roadIdx), "_air", stem.AsSpan(roadIdx + 5));
            }
        }

        if (otherStem == null) return null;
        var candidate = Path.Combine(dir, otherStem + ext);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// pair=true인 항목에 대해 _air ↔ _road 짝 항목을 추가한다. 이미 같은 (경로, 스킨)이 있으면 중복 추가하지 않는다.
    /// </summary>
    public static List<RecipeEntry> ExpandPairs(IEnumerable<RecipeEntry> entries)
    {
        var source = entries.ToList();
        var expanded = new List<RecipeEntry>(source.Count);
        var seen = new HashSet<(string Path, string Skin)>();

        foreach (var e in source)
        {
            var norm = SafeNormalizeFullPath(e.ResolvedPath);
            seen.Add((norm, e.Skin?.Trim() ?? string.Empty));
        }

        foreach (var e in source)
        {
            expanded.Add(e);
            if (!e.Pair) continue;

            var other = FindPairPath(e.ResolvedPath);
            if (other == null) continue;

            var otherNorm = SafeNormalizeFullPath(other);
            var skinKey = e.Skin?.Trim() ?? string.Empty;
            if (!seen.Add((otherNorm, skinKey))) continue;

            expanded.Add(new RecipeEntry
            {
                IsSelected = e.IsSelected,
                Path = other,
                Animation = e.Animation,
                Time = e.Time,
                Skin = e.Skin,
                Name = null,
                Pair = false,
                Atlas = e.Atlas,
                Scale = e.Scale,
                KeepShadow = e.KeepShadow,
                Crop = e.Crop,
                Pma = e.Pma,
            });
        }

        return expanded;
    }

    public async Task<RecipeRenderSummary> RenderRecipeAsync(
        string svCliExe,
        IEnumerable<RecipeEntry> entries,
        string outputDir,
        RecipeRenderOptions defaults,
        int maxParallelJobs,
        CancellationToken ct = default)
    {
        if (!File.Exists(svCliExe))
        {
            var err = $"sv-cli.exe를 찾을 수 없습니다: {svCliExe}";
            Log($"오류: {err}");
            return new RecipeRenderSummary(0, 0, 1, new[] { err });
        }

        var selected = entries.Where(e => e.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Log("렌더링할 레시피 항목이 선택되지 않았습니다.");
            return new RecipeRenderSummary(0, 0, 0, Array.Empty<string>());
        }

        var expanded = ExpandPairs(selected);
        var outRoot = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outRoot);

        int parallel = Math.Clamp(maxParallelJobs, 1, Math.Max(1, expanded.Count));
        var cliDir = Path.GetDirectoryName(svCliExe);
        var sw = Stopwatch.StartNew();

        Log($"레시피 일괄 렌더링 시작 (요청 {expanded.Count}개, 원본 선택 {selected.Count}개, 동시 {parallel}개) -> {outRoot}");
        ReportProgress(0, expanded.Count);

        int completed = 0;
        int renderedCount = 0;
        int failedCount = 0;
        var errors = new ConcurrentBag<string>();

        try
        {
            await Parallel.ForEachAsync(expanded,
                new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
                async (entry, token) =>
                {
                    var skelPath = entry.ResolvedPath;
                    var label = string.IsNullOrWhiteSpace(entry.Name) ? entry.FileName : entry.Name!;
                    try
                    {
                        if (string.IsNullOrWhiteSpace(skelPath) || !File.Exists(skelPath))
                        {
                            Interlocked.Increment(ref failedCount);
                            errors.Add($"{label}: 스켈레톤 파일 없음 ({skelPath})");
                        }
                        else
                        {
                            var args = BuildEntryArgs(entry, skelPath, outRoot, defaults);
                            var result = await ProcessRunner.RunAsync(
                                svCliExe,
                                args,
                                workingDirectory: cliDir,
                                outputEncoding: ProcessRunner.Utf8NoBomEncoding,
                                hiddenDesktop: true,
                                ct: token).ConfigureAwait(false);

                            var summary = SpineHwaService.ParseCliSummary(result);
                            Interlocked.Add(ref renderedCount, summary.Rendered);
                            if (summary.Rendered == 0 || summary.Errors.Count > 0)
                            {
                                if (summary.Rendered == 0) Interlocked.Increment(ref failedCount);
                                foreach (var reason in summary.Errors)
                                {
                                    errors.Add($"{label}: {reason}");
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failedCount);
                        errors.Add($"{label}: {ex.Message}");
                    }

                    int done = Interlocked.Increment(ref completed);
                    ReportProgress(done, expanded.Count);
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Log("레시피 렌더링이 사용자에 의해 취소되었습니다.");
            throw;
        }

        var errorList = errors.Order(StringComparer.Ordinal).ToList();
        Log($"레시피 렌더링 완료: 출력 {renderedCount}개 생성, 요청 {expanded.Count}개, 실패 {failedCount}건 ({sw.Elapsed.TotalSeconds:F1}초)");
        foreach (var err in errorList.Take(30))
        {
            Log($"  ⚠ {err}");
        }
        if (errorList.Count > 30) Log($"  ... 외 {errorList.Count - 30}건");

        return new RecipeRenderSummary(expanded.Count, renderedCount, failedCount, errorList);
    }

    internal static List<string> BuildEntryArgs(RecipeEntry entry, string skelPath, string outRoot, RecipeRenderOptions defaults)
    {
        var args = new List<string> { "frame", skelPath };
        var skin = entry.Skin?.Trim();

        if (string.Equals(skin, "all", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--out");
            args.Add(outRoot);
            args.Add("--skin");
            args.Add("all");
        }
        else
        {
            var stem = Path.GetFileNameWithoutExtension(skelPath);
            var fallback = !string.IsNullOrEmpty(skin) ? $"{stem}__{skin}" : stem;
            var outName = PathSafety.SanitizeFileName(
                !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name : fallback,
                fallback);
            args.Add("--out");
            args.Add(Path.Combine(outRoot, outName + ".png"));
            if (!string.IsNullOrEmpty(skin))
            {
                args.Add("--skin");
                args.Add(skin);
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.Animation))
        {
            args.Add("--animation");
            args.Add(entry.Animation.Trim());
        }

        if (!string.IsNullOrWhiteSpace(entry.Time))
        {
            args.Add("--time");
            args.Add(entry.Time.Trim());
        }

        var scale = Math.Clamp(entry.Scale ?? defaults.Scale, 0.01, 1.0);
        args.Add("--scale");
        args.Add(scale.ToString("0.###", CultureInfo.InvariantCulture));

        if (!string.IsNullOrWhiteSpace(entry.Atlas))
        {
            args.Add("--atlas");
            args.Add(entry.Atlas.Trim().Replace('/', Path.DirectorySeparatorChar));
        }

        if (entry.KeepShadow ?? defaults.KeepShadow) args.Add("--keep-shadow");
        if (!(entry.Crop ?? defaults.Crop)) args.Add("--no-crop");
        if (!(entry.Pma ?? defaults.Pma)) args.Add("--no-pma");

        return args;
    }

    private static string NormalizeEntryPath(string rawPath, string? recipeDir, string? fallbackSearchDir)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return string.Empty;
        var norm = rawPath.Trim().Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(norm)) return Path.GetFullPath(norm);

        if (!string.IsNullOrEmpty(recipeDir))
        {
            var candidate = Path.GetFullPath(Path.Combine(recipeDir, norm));
            if (File.Exists(candidate)) return candidate;
        }

        if (!string.IsNullOrEmpty(fallbackSearchDir))
        {
            var candidate = Path.GetFullPath(Path.Combine(fallbackSearchDir, norm));
            if (File.Exists(candidate)) return candidate;
        }

        return !string.IsNullOrEmpty(recipeDir) ? Path.GetFullPath(Path.Combine(recipeDir, norm)) : norm;
    }

    private static string SafeNormalizeFullPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return Path.GetFullPath(path).ToLowerInvariant(); }
        catch { return path.ToLowerInvariant(); }
    }
}
