using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SpineSupportTool.Models;
using RenderOptions = SpineSupportTool.Models.RenderOptions;

namespace SpineSupportTool;

public partial class MainWindow
{
    #region Event Handlers - spine-hwa Tab

    private void OnRefreshStatusClick(object? sender, RoutedEventArgs e)
    {
        RefreshSpineHwaStatus();
        AppendLog("[spine-hwa] 상태를 새로고침했습니다.");
    }

    private async void OnTestCliClick(object? sender, RoutedEventArgs e)
    {
        await RunTaskAsync("sv-cli 테스트 실행 중...", "spine-hwa", async ct =>
        {
            var output = await _spineHwaService.GetCliHelpAsync(ct);
            if (output == null) return "sv-cli 없음";
            AppendLog($"sv-cli 도움말 출력:{Environment.NewLine}{output}");
            return ReadyStatus;
        });
    }

    private async void OnDownloadReleaseClick(object? sender, RoutedEventArgs e)
    {
        var url = TxtGithubUrl.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(url))
        {
            AppendLog("오류: 올바른 GitHub URL을 입력하세요.");
            return;
        }

        await RunTaskAsync("GitHub 릴리즈 다운로드 및 설치 중...", "spine-hwa", async ct =>
        {
            var success = await _spineHwaService.DownloadFromGitHubReleaseAsync(url, _configService.Config.SpineHwaPath, ct);
            RefreshSpineHwaStatus();
            return success ? "설치 성공" : "설치 실패";
        });
    }

    private async void OnBuildLocalClick(object? sender, RoutedEventArgs e)
    {
        await RunTaskAsync("로컬 Rust 릴리즈 컴파일 중...", "spine-hwa", async ct =>
        {
            var success = await _spineHwaService.BuildLocalSourceAsync(ct);
            RefreshSpineHwaStatus();
            return success ? "컴파일 및 배포 완료" : "컴파일 실패";
        });
    }

    #endregion

    #region Event Handlers - Bundle Extractor Tab

    private async void OnRefreshBundlesClick(object? sender, RoutedEventArgs e) => await RefreshBundlesAsync();

    private void OnSelectAllBundlesClick(object? sender, RoutedEventArgs e) => SelectBundles(_ => true);

    private void OnDeselectAllBundlesClick(object? sender, RoutedEventArgs e) => SelectBundles(_ => false);

    private void OnSelectMainScenesClick(object? sender, RoutedEventArgs e) =>
        SelectBundles(b => b.IsMainScene && !b.IsFoolVariant);

    private void SelectBundles(Func<BundleItem, bool> predicate)
    {
        foreach (var b in _bundles) b.IsSelected = predicate(b);
    }

    private async void OnStartExtractBundlesClick(object? sender, RoutedEventArgs e)
    {
        var selected = _bundles.Where(b => b.IsSelected).ToList();
        if (selected.Count == 0)
        {
            AppendLog("추출할 번들이 선택되지 않았습니다.");
            return;
        }

        var targetDir = _configService.Config.ExtractedOutputDir;
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            AppendLog("오류: 환경 설정에서 작업 기본 출력 폴더를 먼저 지정하세요.");
            return;
        }

        await RunTaskAsync($"번들 추출 중 ({selected.Count}개)...", "번들추출", async ct =>
        {
            var ok = await _bundleService.ExtractBundlesAsync(selected, targetDir, ct);
            return ok ? "번들 추출 완료" : "추출 완료 (오류 포함)";
        });
    }

    private void OnOpenExtractedDirClick(object? sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(_configService.Config.ExtractedOutputDir);

    #endregion

    #region Event Handlers - Batch Render Tab

    private async void OnBrowseRenderInputDirClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(TxtRenderInputDir, "렌더링할 스켈레톤 폴더 선택");

    private async void OnBrowseRenderInputFileClick(object? sender, RoutedEventArgs e)
    {
        var file = await PickFileAsync("렌더링할 스켈레톤 파일 선택", "Spine 스켈레톤 (*.skel, *.json)", "*.skel", "*.json");
        if (file != null) TxtRenderInputDir.Text = file;
    }

    private async void OnBrowseRenderOutputDirClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(TxtRenderOutputDir, "렌더링 결과 저장 폴더 선택");

    private async void OnBrowseRenderAtlasClick(object? sender, RoutedEventArgs e)
    {
        var file = await PickFileAsync("아틀라스 파일 선택", "Spine 아틀라스 (*.atlas)", "*.atlas");
        if (file != null) TxtRenderAtlas.Text = file;
    }

    private void OnRenderModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PnlFrameOptions == null || PnlSheetOptions == null || PnlFramesOptions == null || ChkNoCrop == null) return;

        int idx = CmbRenderMode.SelectedIndex;
        PnlFrameOptions.IsVisible = idx == 0;
        PnlSheetOptions.IsVisible = idx == 1;
        PnlFramesOptions.IsVisible = idx == 2;
        ChkNoCrop.Content = idx == 1 ? "크롭 끄기 (--no-sheet-crop)" : "크롭 끄기 (--no-crop)";
    }

    private void OnFrameTimeModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (TxtFrameTimeValue == null) return;
        TxtFrameTimeValue.IsEnabled = CmbFrameTimeMode.SelectedIndex == 2;
    }

    private void OnSetScalePresetClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }
            && decimal.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            NumRenderScale.Value = val;
        }
    }

    private RenderOptions? TryBuildRenderOptions()
    {
        var mode = CmbRenderMode.SelectedIndex switch
        {
            1 => RenderMode.Sheet,
            2 => RenderMode.Frames,
            _ => RenderMode.Frame,
        };

        string? time = null;
        if (mode == RenderMode.Frame)
        {
            if (CmbFrameTimeMode.SelectedIndex == 1)
            {
                time = "largest";
            }
            else if (CmbFrameTimeMode.SelectedIndex == 2)
            {
                var raw = TxtFrameTimeValue.Text?.Trim();
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) || t < 0)
                {
                    AppendLog("오류: 직접 입력 시점(--time)은 0 이상의 숫자여야 합니다.");
                    return null;
                }
                time = t.ToString("0.###", CultureInfo.InvariantCulture);
            }
        }

        string? animation = mode switch
        {
            RenderMode.Frame => TxtFrameAnimation.Text?.Trim(),
            RenderMode.Sheet => TxtSheetAnimation.Text?.Trim(),
            _ => null,
        };

        return new RenderOptions
        {
            Mode = mode,
            Scale = (double)(NumRenderScale.Value ?? 0.5m),
            Skin = TxtRenderSkin.Text?.Trim() ?? string.Empty,
            Animation = animation,
            Time = time,
            AtlasPath = TxtRenderAtlas.Text?.Trim(),
            KeepShadow = ChkKeepShadow.IsChecked ?? false,
            NoCrop = ChkNoCrop.IsChecked ?? false,
            NoPma = ChkNoPma.IsChecked ?? false,
            Fps = (double)(NumSheetFps.Value ?? 24m),
            Cols = (int)(NumSheetCols.Value ?? 8m),
            WriteJson = ChkSheetWriteJson.IsChecked ?? true,
            Animations = TxtFramesAnimations.Text?.Trim(),
            Samples = (int)(NumFramesSamples.Value ?? 5m),
            SkipUpToDate = ChkSkipUpToDate.IsChecked ?? true,
            UseBatchWorker = ChkUseBatchWorker.IsChecked ?? true,
        };
    }

    private async void OnStartBatchRenderClick(object? sender, RoutedEventArgs e)
    {
        var inPath = TxtRenderInputDir.Text?.Trim();
        var outDir = TxtRenderOutputDir.Text?.Trim();

        if (string.IsNullOrEmpty(inPath) || string.IsNullOrEmpty(outDir))
        {
            AppendLog("오류: 렌더 입력 경로 및 출력 폴더를 지정해주세요.");
            return;
        }

        var options = TryBuildRenderOptions();
        if (options == null) return;

        await RunTaskAsync($"Spine 배치 렌더링 중 ({options.ModeCommand})...", "sv-cli", async ct =>
        {
            var ok = await _spineHwaService.RenderAsync(inPath, outDir, options, ct);
            return ok ? $"렌더링 완료 ({options.ModeCommand})" : "렌더링 완료 (확인 필요)";
        });
    }

    private async void OnInspectSkeletonsClick(object? sender, RoutedEventArgs e)
    {
        var inPath = TxtRenderInputDir.Text?.Trim();
        if (string.IsNullOrEmpty(inPath))
        {
            AppendLog("오류: 조회할 스켈레톤 파일 또는 폴더를 지정해주세요.");
            return;
        }

        var atlas = TxtRenderAtlas.Text?.Trim();
        await RunTaskAsync("스켈레톤 정보 조회 중 (sv-cli info)...", "sv-cli", async ct =>
        {
            var ok = await _spineHwaService.InspectSkeletonsAsync(inPath, atlas, ct);
            return ok ? "정보 조회 완료" : "정보 조회 실패";
        });
    }

    private void OnClearRenderCacheClick(object? sender, RoutedEventArgs e)
    {
        var outDir = TxtRenderOutputDir.Text?.Trim();
        if (string.IsNullOrEmpty(outDir))
        {
            AppendLog("오류: 출력 폴더가 비어 있습니다.");
            return;
        }
        _spineHwaService.ClearRenderManifest(outDir);
    }

    private void OnOpenRenderOutputDirClick(object? sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(TxtRenderOutputDir.Text);

    #endregion
}
