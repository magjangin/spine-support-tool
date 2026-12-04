using System;
using System.IO;
using System.Text.Json;
using SpineSupportTool.Models;
using SpineSupportTool.Services;
using Xunit;

namespace SpineSupportTool.Tests;

public class RecipeServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"sst-recipe-{Guid.NewGuid():N}");

    public RecipeServiceTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [Fact]
    public void LoadFromFile_ParsesNumberAndStringTime_AndKoreanPaths()
    {
        var koreanDir = Path.Combine(_tempRoot, "장면01", "원본");
        Directory.CreateDirectory(koreanDir);
        var airSkel = Path.Combine(koreanDir, "0115_air.skel");
        File.WriteAllBytes(airSkel, new byte[] { 1 });

        var recipePath = Path.Combine(_tempRoot, "test_recipe.json");
        var json = $$"""
        {
          "entries": [
            {
              "path": "{{airSkel.Replace("\\", "/")}}",
              "animation": "in_16_old",
              "time": 0.84,
              "name": "0115_air"
            },
            {
              "path": "장면01/원본/0115_air.skel",
              "animation": "standby",
              "time": "largest",
              "skin": "origin"
            }
          ]
        }
        """;
        File.WriteAllText(recipePath, json);

        var svc = new RecipeService();
        var entries = svc.LoadFromFile(recipePath);

        Assert.Equal(2, entries.Count);
        Assert.Equal("0.84", entries[0].Time);
        Assert.Equal(Path.GetFullPath(airSkel), entries[0].Path);
        Assert.Equal("largest", entries[1].Time);
        Assert.Equal(Path.GetFullPath(airSkel), entries[1].Path);

        // 배열 형식도 지원 + 저장 시 한글 이스케이프 없음
        var savedPath = Path.Combine(_tempRoot, "saved.json");
        svc.SaveToFile(savedPath, entries);
        var savedText = File.ReadAllText(savedPath);
        Assert.Contains("장면01", savedText);
        Assert.DoesNotContain(@"\uC7A5", savedText);

        var arrayPath = Path.Combine(_tempRoot, "array.json");
        File.WriteAllText(arrayPath, JsonSerializer.Serialize(entries));
        var fromArray = svc.LoadFromFile(arrayPath);
        Assert.Equal(2, fromArray.Count);
    }

    [Fact]
    public void ExpandPairs_AddsRoadCounterpartOnce_AndRespectsDuplicate()
    {
        var dir = Path.Combine(_tempRoot, "pair");
        Directory.CreateDirectory(dir);
        var air = Path.Combine(dir, "0105_air.skel");
        var road = Path.Combine(dir, "0105_road.skel");
        File.WriteAllBytes(air, new byte[] { 1 });
        File.WriteAllBytes(road, new byte[] { 2 });

        var entries = new[]
        {
            new RecipeEntry { Path = air, Animation = "standby", Time = "0.2", Skin = "origin", Name = "custom_air", Pair = true },
        };

        var expanded = RecipeService.ExpandPairs(entries);
        Assert.Equal(2, expanded.Count);
        Assert.Equal(air, expanded[0].Path);
        Assert.Equal("custom_air", expanded[0].Name);
        Assert.Equal(road, expanded[1].Path);
        Assert.Null(expanded[1].Name);
        Assert.False(expanded[1].Pair);
        Assert.Equal("0.2", expanded[1].Time);

        // 이미 road가 목록에 있으면 중복 추가하지 않는다.
        var withExistingRoad = new[]
        {
            new RecipeEntry { Path = air, Animation = "standby", Skin = "origin", Pair = true },
            new RecipeEntry { Path = road, Animation = "in_16_old", Skin = "origin", Pair = false },
        };
        var expanded2 = RecipeService.ExpandPairs(withExistingRoad);
        Assert.Equal(2, expanded2.Count);
    }

    [Fact]
    public void BuildEntryArgs_HandlesAllSkinAndCustomName()
    {
        var e1 = new RecipeEntry { Path = @"C:\a\0315_air.skel", Animation = "in_18", Time = "0.9", Skin = "hexie", Name = "0315_air__hexie" };
        var args1 = RecipeService.BuildEntryArgs(e1, e1.Path, @"C:\out", new RecipeRenderOptions());
        Assert.Contains(@"C:\out\0315_air__hexie.png", args1);
        Assert.Contains("--skin", args1);
        Assert.Contains("hexie", args1);

        var e2 = new RecipeEntry { Path = @"C:\a\0101.skel", Skin = "all" };
        var args2 = RecipeService.BuildEntryArgs(e2, e2.Path, @"C:\out", new RecipeRenderOptions());
        Assert.Contains(@"C:\out", args2);
        Assert.Contains("--skin", args2);
        Assert.Contains("all", args2);
    }
}
