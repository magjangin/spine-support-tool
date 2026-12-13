using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SpineSupportTool.Services;

public partial class SpineHwaService
{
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
