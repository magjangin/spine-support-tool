using System.IO;
using SpineSupportTool.Services;
using Xunit;

namespace SpineSupportTool.Tests;

public class BmsSyncServiceTests
{
    [Theory]
    [InlineData(@"C:\render\장면01\원본\0101.png", @"C:\bms\장면01\보스\0101\0101.png")]
    [InlineData(@"C:\render\장면01\원본\0103_air.png", @"C:\bms\장면01\보스\0103\0103_air.png")]
    [InlineData(@"C:\render\장면01\원본\0105_road.png", @"C:\bms\장면01\0105\0105_road.png")]
    [InlineData(@"C:\render\extra\note.png", @"C:\bms\extra\note.png")]
    public void GetDestinationPath_MapsBossRegularAndFallbackPaths(string srcFile, string expectedDest)
    {
        var actual = BmsSyncService.GetDestinationPath(@"C:\render", @"C:\bms", srcFile);
        Assert.Equal(Path.GetFullPath(expectedDest), Path.GetFullPath(actual));
    }
}
