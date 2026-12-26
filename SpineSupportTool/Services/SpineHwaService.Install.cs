using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpineSupportTool.Services;

public partial class SpineHwaService
{
    private static readonly HttpClient HttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpineSupportTool");
        return client;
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
                if (!string.IsNullOrEmpty(url)
                    && Uri.TryCreate(url, UriKind.Absolute, out var downloadUri)
                    && downloadUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                {
                    return (url, size);
                }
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
            if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                && !uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                && !uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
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
        return owner.Length > 0 && repo.Length > 0 && owner is not ("." or "..") && repo is not ("." or "..");
    }
}
