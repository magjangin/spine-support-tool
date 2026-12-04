using System.Text.Json;
using SpineSupportTool.Services;
using Xunit;

namespace SpineSupportTool.Tests;

public class SpineHwaParsingTests
{
    [Fact]
    public void TryParseBatchLine_ParsesItemDoneAndUnsupported()
    {
        var itemLine = """{"batchIndex":2,"value":{"ok":true,"count":1,"results":[{"atlas":"C:\\a.atlas","output":"C:\\out\\a.png"}],"skipped":[]}}""";
        var kind = SpineHwaService.TryParseBatchLine(itemLine, out int idx, out JsonElement val, out _);
        Assert.Equal(SpineHwaService.BatchLineKind.Item, kind);
        Assert.Equal(2, idx);

        var env = SpineHwaService.ParseCliEnvelope(val);
        Assert.Equal(1, env.PrimaryCount);
        Assert.Equal(@"C:\a.atlas", env.AtlasPath);
        Assert.Single(env.OutputFiles, @"C:\out\a.png");
        Assert.Empty(env.Errors);

        var doneKind = SpineHwaService.TryParseBatchLine("""{"ok":true,"batchDone":true}""", out _, out _, out _);
        Assert.Equal(SpineHwaService.BatchLineKind.Done, doneKind);

        var oldCliKind = SpineHwaService.TryParseBatchLine("""{"error":"--batch 값이 없습니다.","ok":false}""", out _, out _, out _);
        Assert.Equal(SpineHwaService.BatchLineKind.BatchUnsupported, oldCliKind);
    }

    [Fact]
    public void ParseCliSummaryDetailed_ParsesSheetAndFramesOutputs()
    {
        var sheetJson = """{"ok":true,"count":1,"results":[{"atlas":"C:\\s.atlas","output":"C:\\out\\s_sheet.png","metadata":"C:\\out\\s_sheet.json"}],"skipped":[]}""";
        var sheetRes = SpineHwaService.ParseCliSummaryDetailed(new ProcessResult(0, sheetJson, ""));
        Assert.Equal(1, sheetRes.PrimaryCount);
        Assert.Equal(2, sheetRes.OutputFiles.Count);

        var framesJson = """{"ok":true,"count":1,"results":[{"atlas":"C:\\s.atlas","animations":[{"name":"standby","frames":[{"index":0,"file":"C:\\out\\0.png"},{"index":1,"file":null,"empty":true},{"index":2,"file":"C:\\out\\2.png"}]}]}],"skipped":[]}""";
        var framesRes = SpineHwaService.ParseCliSummaryDetailed(new ProcessResult(0, framesJson, ""));
        Assert.Equal(2, framesRes.PrimaryCount);
        Assert.Equal(2, framesRes.OutputFiles.Count);
    }
}
