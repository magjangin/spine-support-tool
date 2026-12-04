using SpineSupportTool.Models;
using Xunit;

namespace SpineSupportTool.Tests;

public class RenderOptionsTests
{
    [Fact]
    public void BuildSingleArgs_FrameMode_FormatsInvariantCultureAndFlags()
    {
        var opts = new RenderOptions
        {
            Mode = RenderMode.Frame,
            Scale = 0.5,
            Skin = "all",
            Animation = "in_nor_33",
            Time = "largest",
            AtlasPath = @"C:\art\s01.atlas",
            KeepShadow = true,
            NoCrop = true,
            NoPma = true,
        };

        var args = opts.BuildSingleArgs(@"C:\in\0101.skel", @"C:\in", @"C:\out");

        Assert.Equal("frame", args[0]);
        Assert.Equal(@"C:\in\0101.skel", args[1]);
        Assert.Contains("--root", args);
        Assert.Contains("--out", args);
        Assert.Contains("0.5", args);
        Assert.Contains("--animation", args);
        Assert.Contains("in_nor_33", args);
        Assert.Contains("--time", args);
        Assert.Contains("largest", args);
        Assert.Contains("--atlas", args);
        Assert.Contains("--keep-shadow", args);
        Assert.Contains("--no-crop", args);
        Assert.DoesNotContain("--no-sheet-crop", args);
        Assert.Contains("--no-pma", args);
        Assert.DoesNotContain("--batch", args);
    }

    [Fact]
    public void BuildBatchArgs_SheetMode_UsesNoSheetCropAndNoJson()
    {
        var opts = new RenderOptions
        {
            Mode = RenderMode.Sheet,
            Scale = 0.25,
            Skin = "",
            Animation = "standby",
            Fps = 12.5,
            Cols = 6,
            NoCrop = true,
            WriteJson = false,
        };

        var args = opts.BuildBatchArgs(@"C:\in", @"C:\out");

        Assert.Equal("sheet", args[0]);
        Assert.Equal(@"C:\in", args[1]);
        Assert.Contains("--fps", args);
        Assert.Contains("12.5", args);
        Assert.Contains("--cols", args);
        Assert.Contains("6", args);
        Assert.Contains("--no-sheet-crop", args);
        Assert.DoesNotContain("--no-crop", args);
        Assert.Contains("--no-json", args);
        Assert.DoesNotContain("--skin", args);
        Assert.Contains("--batch", args);
    }

    [Fact]
    public void BuildSingleArgs_FramesMode_IncludesAnimationsAndSamples()
    {
        var opts = new RenderOptions
        {
            Mode = RenderMode.Frames,
            Animations = "standby,in_boss",
            Samples = 8,
            NoCrop = true,
        };

        var args = opts.BuildSingleArgs(@"C:\in\0101.skel", @"C:\in", @"C:\out");

        Assert.Equal("frames", args[0]);
        Assert.Contains("--animations", args);
        Assert.Contains("standby,in_boss", args);
        Assert.Contains("--samples", args);
        Assert.Contains("8", args);
        Assert.Contains("--no-crop", args);
    }

    [Fact]
    public void ComputeFingerprint_IgnoresExecutionStrategyFlags_AndDetectsOutputChanges()
    {
        var a = new RenderOptions { Mode = RenderMode.Frame, Scale = 0.5, SkipUpToDate = true, UseBatchWorker = true };
        var b = new RenderOptions { Mode = RenderMode.Frame, Scale = 0.5, SkipUpToDate = false, UseBatchWorker = false };
        var c = new RenderOptions { Mode = RenderMode.Frame, Scale = 0.5, KeepShadow = true };
        var d = new RenderOptions { Mode = RenderMode.Sheet, Scale = 0.5 };

        Assert.Equal(a.ComputeFingerprint(), b.ComputeFingerprint());
        Assert.NotEqual(a.ComputeFingerprint(), c.ComputeFingerprint());
        Assert.NotEqual(a.ComputeFingerprint(), d.ComputeFingerprint());
    }
}
