using System;
using System.IO;
using SpineSupportTool.Models;
using SpineSupportTool.Services;
using Xunit;

namespace SpineSupportTool.Tests;

public class RenderManifestServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"sst-manifest-{Guid.NewGuid():N}");

    public RenderManifestServiceTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [Fact]
    public void Manifest_DetectsUpToDate_AndInvalidatesOnChange()
    {
        var inDir = Path.Combine(_tempRoot, "in");
        var outDir = Path.Combine(_tempRoot, "out");
        Directory.CreateDirectory(inDir);
        Directory.CreateDirectory(outDir);

        var skel = Path.Combine(inDir, "0101.skel");
        var atlas = Path.Combine(inDir, "0101.atlas");
        var png = Path.Combine(outDir, "0101__origin.png");
        File.WriteAllBytes(skel, new byte[] { 1, 2, 3, 4 });
        File.WriteAllText(atlas, "atlas");
        File.WriteAllBytes(png, new byte[] { 10, 20 });

        var svc = new RenderManifestService();
        var fp = new RenderOptions { Scale = 0.5 }.ComputeFingerprint();

        var manifest = new RenderManifest();
        var key = svc.MakeKey(RenderMode.Frame, "0101.skel");
        manifest.Entries[key] = svc.CreateEntry(skel, outDir, fp, atlas, new[] { png });
        svc.SaveAtomic(outDir, manifest);

        var loaded = svc.Load(outDir);
        Assert.True(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));

        // 1. 옵션 지문 변경 시 무효화
        var fp2 = new RenderOptions { Scale = 1.0 }.ComputeFingerprint();
        Assert.False(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp2));

        // 2. 모드 분리 확인
        Assert.False(svc.IsUpToDate(loaded, RenderMode.Sheet, skel, "0101.skel", outDir, fp));

        // 3. 아틀라스 수정 시각 변경 시 무효화
        var origAtlasTicks = File.GetLastWriteTimeUtc(atlas);
        File.SetLastWriteTimeUtc(atlas, origAtlasTicks.AddSeconds(5));
        Assert.False(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));
        File.SetLastWriteTimeUtc(atlas, origAtlasTicks);
        Assert.True(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));

        // 4. 스켈레톤 수정 시각 변경 시 무효화
        var origSkelTicks = File.GetLastWriteTimeUtc(skel);
        File.SetLastWriteTimeUtc(skel, origSkelTicks.AddSeconds(5));
        Assert.False(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));
        File.SetLastWriteTimeUtc(skel, origSkelTicks);
        Assert.True(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));

        // 5. 출력 PNG 삭제 시 무효화
        File.Delete(png);
        Assert.False(svc.IsUpToDate(loaded, RenderMode.Frame, skel, "0101.skel", outDir, fp));
    }

    [Fact]
    public void Clear_RemovesManifestFile()
    {
        var svc = new RenderManifestService();
        var m = new RenderManifest();
        svc.SaveAtomic(_tempRoot, m);
        Assert.True(File.Exists(svc.GetManifestPath(_tempRoot)));

        Assert.True(svc.Clear(_tempRoot));
        Assert.False(File.Exists(svc.GetManifestPath(_tempRoot)));
        Assert.False(svc.Clear(_tempRoot));
    }
}
