using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpineSupportTool.Models;

public enum RenderMode
{
    Frame,
    Sheet,
    Frames,
}

public sealed class RenderOptions
{
    public RenderMode Mode { get; set; } = RenderMode.Frame;
    public double Scale { get; set; } = 0.5;
    public string Skin { get; set; } = "all";
    public string? Animation { get; set; }
    public string? Time { get; set; }
    public bool KeepShadow { get; set; }
    public bool NoCrop { get; set; }
    public bool NoPma { get; set; }
    public string? AtlasPath { get; set; }

    // sheet 전용 옵션
    public double Fps { get; set; } = 24.0;
    public int Cols { get; set; } = 8;
    public bool WriteJson { get; set; } = true;

    // frames 전용 옵션
    public string? Animations { get; set; }
    public int Samples { get; set; } = 5;

    // 실행 전략 옵션 (출력 파일 내용에는 영향 없음)
    public bool SkipUpToDate { get; set; } = true;
    public bool UseBatchWorker { get; set; } = true;

    public string ModeCommand => Mode switch
    {
        RenderMode.Sheet => "sheet",
        RenderMode.Frames => "frames",
        _ => "frame",
    };

    public double ClampedScale => Math.Clamp(Scale, 0.01, 1.0);
    public double ClampedFps => Math.Clamp(Fps, 0.01, 240.0);
    public int ClampedCols => Math.Clamp(Cols, 1, 128);
    public int ClampedSamples => Math.Clamp(Samples, 1, 24);

    public List<string> BuildSingleArgs(string skeletonPath, string rootDir, string outRoot) =>
        BuildCommonArgs(skeletonPath, rootDir, outRoot, batch: false);

    public List<string> BuildBatchArgs(string rootDir, string outRoot) =>
        BuildCommonArgs(rootDir, rootDir, outRoot, batch: true);

    public List<string> BuildCommonArgs(string targetOrRoot, string rootDir, string outRoot, bool batch)
    {
        var args = new List<string>
        {
            ModeCommand,
            targetOrRoot,
            "--root", rootDir,
            "--out", outRoot,
            "--scale", ClampedScale.ToString("0.###", CultureInfo.InvariantCulture),
        };

        var skin = Skin?.Trim();
        if (!string.IsNullOrEmpty(skin))
        {
            args.Add("--skin");
            args.Add(skin);
        }

        var atlas = AtlasPath?.Trim();
        if (!string.IsNullOrEmpty(atlas))
        {
            args.Add("--atlas");
            args.Add(atlas);
        }

        switch (Mode)
        {
            case RenderMode.Frame:
            {
                var anim = Animation?.Trim();
                if (!string.IsNullOrEmpty(anim))
                {
                    args.Add("--animation");
                    args.Add(anim);
                }

                var time = Time?.Trim();
                if (!string.IsNullOrEmpty(time))
                {
                    args.Add("--time");
                    args.Add(time);
                }

                if (NoCrop) args.Add("--no-crop");
                break;
            }
            case RenderMode.Sheet:
            {
                var anim = Animation?.Trim();
                if (!string.IsNullOrEmpty(anim))
                {
                    args.Add("--animation");
                    args.Add(anim);
                }

                args.Add("--fps");
                args.Add(ClampedFps.ToString("0.###", CultureInfo.InvariantCulture));
                args.Add("--cols");
                args.Add(ClampedCols.ToString(CultureInfo.InvariantCulture));
                if (NoCrop) args.Add("--no-sheet-crop");
                if (!WriteJson) args.Add("--no-json");
                break;
            }
            case RenderMode.Frames:
            {
                var anims = Animations?.Trim();
                if (!string.IsNullOrEmpty(anims))
                {
                    args.Add("--animations");
                    args.Add(anims);
                }

                args.Add("--samples");
                args.Add(ClampedSamples.ToString(CultureInfo.InvariantCulture));
                if (NoCrop) args.Add("--no-crop");
                break;
            }
        }

        if (KeepShadow) args.Add("--keep-shadow");
        if (NoPma) args.Add("--no-pma");
        if (batch) args.Add("--batch");

        return args;
    }

    /// <summary>증분 스킵 판단을 위한 결정적 옵션 지문(SkipUpToDate/UseBatchWorker 제외).</summary>
    public string ComputeFingerprint()
    {
        var sb = new StringBuilder();
        sb.Append("mode=").Append(ModeCommand);
        sb.Append("|scale=").Append(ClampedScale.ToString("0.###", CultureInfo.InvariantCulture));
        sb.Append("|skin=").Append(Skin?.Trim() ?? string.Empty);
        sb.Append("|atlas=").Append(AtlasPath?.Trim() ?? string.Empty);
        sb.Append("|keepShadow=").Append(KeepShadow ? '1' : '0');
        sb.Append("|noCrop=").Append(NoCrop ? '1' : '0');
        sb.Append("|noPma=").Append(NoPma ? '1' : '0');

        switch (Mode)
        {
            case RenderMode.Frame:
                sb.Append("|anim=").Append(Animation?.Trim() ?? string.Empty);
                sb.Append("|time=").Append(Time?.Trim() ?? string.Empty);
                break;
            case RenderMode.Sheet:
                sb.Append("|anim=").Append(Animation?.Trim() ?? string.Empty);
                sb.Append("|fps=").Append(ClampedFps.ToString("0.###", CultureInfo.InvariantCulture));
                sb.Append("|cols=").Append(ClampedCols.ToString(CultureInfo.InvariantCulture));
                sb.Append("|writeJson=").Append(WriteJson ? '1' : '0');
                break;
            case RenderMode.Frames:
                sb.Append("|anims=").Append(Animations?.Trim() ?? string.Empty);
                sb.Append("|samples=").Append(ClampedSamples.ToString(CultureInfo.InvariantCulture));
                break;
        }

        return sb.ToString();
    }
}
