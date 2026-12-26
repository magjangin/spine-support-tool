using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using SpineSupportTool.Models;

namespace SpineSupportTool.Services;

public sealed class RenderManifestEntry
{
    public string OptionsFingerprint { get; set; } = string.Empty;
    public long SourceSize { get; set; }
    public long SourceMtimeUtcTicks { get; set; }
    public string? AtlasPath { get; set; }
    public long? AtlasMtimeUtcTicks { get; set; }
    public List<string> Outputs { get; set; } = new();
}

public sealed class RenderManifest
{
    public int Version { get; set; } = 1;
    public Dictionary<string, RenderManifestEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 출력 폴더별 증분 렌더 매니페스트(.spine-render-manifest.json)를 관리한다.
/// 스켈레톤/아틀라스 수정 시각, 파일 크기, 렌더 옵션 지문, 출력 파일 존재 여부를 모두 대조해 안전하게 스킵한다.
/// </summary>
public sealed class RenderManifestService
{
    public const string ManifestFileName = ".spine-render-manifest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string GetManifestPath(string outputDir) => Path.Combine(outputDir, ManifestFileName);

    public string MakeKey(RenderMode mode, string relSkeletonPath) =>
        $"{mode}|{relSkeletonPath.Replace('/', '\\')}";

    public RenderManifest Load(string outputDir)
    {
        var path = GetManifestPath(outputDir);
        if (!File.Exists(path)) return new RenderManifest();

        try
        {
            var text = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<RenderManifest>(text, JsonOptions);
            if (loaded?.Entries != null)
            {
                return new RenderManifest
                {
                    Version = loaded.Version,
                    Entries = new Dictionary<string, RenderManifestEntry>(loaded.Entries, StringComparer.OrdinalIgnoreCase),
                };
            }
        }
        catch
        {
            // 손상된 매니페스트는 무시하고 새로 구성한다.
        }

        return new RenderManifest();
    }

    public void SaveAtomic(string outputDir, RenderManifest manifest)
    {
        Directory.CreateDirectory(outputDir);
        var path = GetManifestPath(outputDir);
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public bool Clear(string outputDir)
    {
        var path = GetManifestPath(outputDir);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public bool IsUpToDate(
        RenderManifest manifest,
        RenderMode mode,
        string skeletonFullPath,
        string relSkeletonPath,
        string outputRoot,
        string fingerprint)
    {
        var key = MakeKey(mode, relSkeletonPath);
        if (!manifest.Entries.TryGetValue(key, out var entry)) return false;
        if (!string.Equals(entry.OptionsFingerprint, fingerprint, StringComparison.Ordinal)) return false;
        if (entry.Outputs.Count == 0) return false;

        var skelInfo = new FileInfo(skeletonFullPath);
        if (!skelInfo.Exists) return false;
        if (skelInfo.Length != entry.SourceSize || skelInfo.LastWriteTimeUtc.Ticks != entry.SourceMtimeUtcTicks)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(entry.AtlasPath))
        {
            var atlasInfo = new FileInfo(entry.AtlasPath);
            if (!atlasInfo.Exists || atlasInfo.LastWriteTimeUtc.Ticks != entry.AtlasMtimeUtcTicks)
            {
                return false;
            }
        }

        foreach (var relOut in entry.Outputs)
        {
            if (string.IsNullOrWhiteSpace(relOut)) return false;
            var fullOut = Path.Combine(outputRoot, relOut);
            var outInfo = new FileInfo(fullOut);
            if (!outInfo.Exists || outInfo.Length <= 0) return false;
        }

        return true;
    }

    public RenderManifestEntry CreateEntry(
        string skeletonFullPath,
        string outputRoot,
        string fingerprint,
        string? atlasPath,
        IReadOnlyList<string> outputFullPaths)
    {
        var skelInfo = new FileInfo(skeletonFullPath);
        long? atlasTicks = null;
        string? normalizedAtlas = null;
        if (!string.IsNullOrWhiteSpace(atlasPath) && File.Exists(atlasPath))
        {
            var atlasFull = Path.GetFullPath(atlasPath);
            normalizedAtlas = atlasFull;
            atlasTicks = new FileInfo(atlasFull).LastWriteTimeUtc.Ticks;
        }

        var relOutputs = outputFullPaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.GetRelativePath(outputRoot, Path.GetFullPath(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new RenderManifestEntry
        {
            OptionsFingerprint = fingerprint,
            SourceSize = skelInfo.Exists ? skelInfo.Length : 0,
            SourceMtimeUtcTicks = skelInfo.Exists ? skelInfo.LastWriteTimeUtc.Ticks : 0,
            AtlasPath = normalizedAtlas,
            AtlasMtimeUtcTicks = atlasTicks,
            Outputs = relOutputs,
        };
    }
}
