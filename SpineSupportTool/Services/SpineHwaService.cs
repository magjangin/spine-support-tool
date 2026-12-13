using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpineSupportTool.Services;

public partial class SpineHwaService : ServiceBase
{
    /// <summary>sv-cli가 스켈레톤으로 인식하는 확장자 (spine-hwa headless.rs collect_inputs와 동일).</summary>
    private static readonly string[] SkeletonExtensions = { ".skel", ".json" };

    private readonly ConfigService _configService;
    private readonly RenderManifestService _manifestService = new();

    public SpineHwaService(ConfigService configService) : base("spine-hwa")
    {
        _configService = configService;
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
}
