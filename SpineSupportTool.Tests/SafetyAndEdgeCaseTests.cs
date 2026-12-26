using System.IO;
using SpineSupportTool.Models;
using SpineSupportTool.Services;
using Xunit;

namespace SpineSupportTool.Tests;

public class SafetyAndEdgeCaseTests
{
    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul", "_nul")]
    [InlineData("PRN.png", "_PRN.png")]
    [InlineData("aux ", "_aux")]
    [InlineData("COM1", "_COM1")]
    [InlineData("LPT9.atlas", "_LPT9.atlas")]
    [InlineData("CONIN$", "_CONIN$")]
    [InlineData("CONOUT$", "_CONOUT$")]
    [InlineData("foo...", "foo")]
    [InlineData("../evil", ".._evil")]
    [InlineData("a/b\\c:d", "a_b_c_d")]
    [InlineData("0315_air__hexie", "0315_air__hexie")]
    [InlineData("장면01", "장면01")]
    public void SanitizeFileName_HandlesReservedNamesAndInvalidChars(string input, string expected)
    {
        Assert.Equal(expected, PathSafety.SanitizeFileName(input));
    }

    [Fact]
    public void SanitizeFileName_UsesFallbackForDotsOrWhitespace()
    {
        Assert.Equal("fallback", PathSafety.SanitizeFileName("..", "fallback"));
        Assert.Equal("fallback", PathSafety.SanitizeFileName("   ", "fallback"));
        Assert.Equal("_CON", PathSafety.SanitizeFileName("...", "CON"));
    }

    [Fact]
    public void ExtractSceneTag_SanitizesReservedDeviceNames()
    {
        Assert.Equal("_con", BundleItem.ExtractSceneTag("gamescene_con_assets_all_1234.bundle"));
        Assert.Equal("dave", BundleItem.ExtractSceneTag("gamescene_dave_assets_all_1234.bundle"));
        Assert.Equal("장면01_cy", BundleItem.ExtractSceneTag("gamescene_01_cy_assets_all_1234.bundle"));
    }

    [Fact]
    public void BmsSync_IsSameOrNested_DetectsRootDirectoryContainment()
    {
        Assert.True(BmsSyncService.IsSameOrNested(@"C:\", @"C:\bms"));
        Assert.True(BmsSyncService.IsSameOrNested(@"C:\bms", @"C:\"));
        Assert.True(BmsSyncService.IsSameOrNested(@"C:\render", @"C:\render\sub"));
        Assert.False(BmsSyncService.IsSameOrNested(@"C:\render", @"C:\render2"));
    }

    [Theory]
    [InlineData("https://github.com/magjangin/spine-hwa", true, "magjangin", "spine-hwa")]
    [InlineData("https://github.com/magjangin/spine-hwa.git", true, "magjangin", "spine-hwa")]
    [InlineData("magjangin/spine-hwa", true, "magjangin", "spine-hwa")]
    [InlineData("https://evil.com/magjangin/spine-hwa", false, "", "")]
    [InlineData("https://github.com/../spine-hwa", false, "", "")]
    [InlineData("ftp://github.com/magjangin/spine-hwa", false, "", "")]
    public void TryParseGitHubRepo_ValidatesHostSchemeAndSegments(string url, bool expectedOk, string expectedOwner, string expectedRepo)
    {
        var ok = SpineHwaService.TryParseGitHubRepo(url, out var owner, out var repo);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedOwner, owner);
        Assert.Equal(expectedRepo, repo);
    }

    [Fact]
    public void BuildEntryArgs_SanitizesReservedAndTraversalOutputNames()
    {
        var outRoot = Path.GetFullPath(@"C:\out");

        var reserved = new RecipeEntry { Path = @"C:\a\0101.skel", Name = "CON" };
        var reservedArgs = RecipeService.BuildEntryArgs(reserved, reserved.Path, outRoot, new RecipeRenderOptions());
        Assert.Contains(Path.Combine(outRoot, "_CON.png"), reservedArgs);

        var traversal = new RecipeEntry { Path = @"C:\a\0101.skel", Name = @"..\evil" };
        var traversalArgs = RecipeService.BuildEntryArgs(traversal, traversal.Path, outRoot, new RecipeRenderOptions());
        Assert.Contains(Path.Combine(outRoot, ".._evil.png"), traversalArgs);
    }
}
