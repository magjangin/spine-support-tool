using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SpineSupportTool.Models;
using SpineSupportTool.Services;

namespace SpineSupportTool;

public partial class MainWindow
{
    #region Event Handlers - Recipe Tab

    private async void OnLoadRecipeFileClick(object? sender, RoutedEventArgs e)
    {
        var file = await PickFileAsync("레시피 JSON 파일 선택", "레시피 JSON (*.json)", "*.json");
        if (file == null) return;

        try
        {
            var fallbackDir = _configService.Config.ExtractedOutputDir;
            var loaded = await Task.Run(() => _recipeService.LoadFromFile(file, fallbackDir));
            if (_isClosing) return;
            _recipeEntries.Clear();
            _recipeEntries.AddRange(loaded);
            _configService.Config.LastRecipePath = file;
            _configService.Save();
        }
        catch (Exception ex)
        {
            if (!_isClosing) AppendLog($"[레시피] 파일 로드 실패: {ex.Message}");
        }
    }

    private async void OnLoadRecipeDirClick(object? sender, RoutedEventArgs e)
    {
        var dir = await PickFolderAsync("레시피 JSON 폴더 선택");
        if (dir == null) return;

        try
        {
            var fallbackDir = _configService.Config.ExtractedOutputDir;
            var loaded = await Task.Run(() => _recipeService.LoadFromDirectory(dir, fallbackDir));
            if (_isClosing) return;
            _recipeEntries.Clear();
            _recipeEntries.AddRange(loaded);
            _configService.Config.LastRecipePath = dir;
            _configService.Save();
        }
        catch (Exception ex)
        {
            if (!_isClosing) AppendLog($"[레시피] 폴더 로드 실패: {ex.Message}");
        }
    }

    private async void OnSaveRecipeFileClick(object? sender, RoutedEventArgs e)
    {
        if (_recipeEntries.Count == 0)
        {
            AppendLog("[레시피] 저장할 항목이 없습니다.");
            return;
        }

        var file = await SaveFileAsync("레시피 JSON 저장", "recipe.json", "레시피 JSON (*.json)", "*.json");
        if (file == null) return;

        try
        {
            var snapshot = _recipeEntries.ToList();
            await Task.Run(() => _recipeService.SaveToFile(file, snapshot));
            if (_isClosing) return;
            _configService.Config.LastRecipePath = file;
            _configService.Save();
        }
        catch (Exception ex)
        {
            if (!_isClosing) AppendLog($"[레시피] 저장 실패: {ex.Message}");
        }
    }

    private void OnSelectAllRecipesClick(object? sender, RoutedEventArgs e)
    {
        foreach (var entry in _recipeEntries) entry.IsSelected = true;
    }

    private void OnDeselectAllRecipesClick(object? sender, RoutedEventArgs e)
    {
        foreach (var entry in _recipeEntries) entry.IsSelected = false;
    }

    private void OnClearRecipesClick(object? sender, RoutedEventArgs e) => _recipeEntries.Clear();

    private async void OnBrowseRecipeOutputDirClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(TxtRecipeOutputDir, "레시피 렌더링 결과 폴더 선택");

    private void OnOpenRecipeOutputDirClick(object? sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(TxtRecipeOutputDir.Text);

    private void OnOpenRecipeEntryViewerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            _spineHwaService.LaunchViewer(path);
        }
    }

    private async void OnBrowseNewRecipePathClick(object? sender, RoutedEventArgs e)
    {
        var file = await PickFileAsync("스켈레톤 파일 선택", "Spine 스켈레톤 (*.skel, *.json)", "*.skel", "*.json");
        if (file != null) TxtNewRecipePath.Text = file;
    }

    private void OnAddRecipeEntryClick(object? sender, RoutedEventArgs e)
    {
        var path = TxtNewRecipePath.Text?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            AppendLog("[레시피] 추가할 스켈레톤 경로를 입력하세요.");
            return;
        }

        _recipeEntries.Add(new RecipeEntry
        {
            IsSelected = true,
            Path = path,
            Animation = NullIfBlank(TxtNewRecipeAnim.Text),
            Time = NullIfBlank(TxtNewRecipeTime.Text),
            Skin = NullIfBlank(TxtNewRecipeSkin.Text),
            Name = NullIfBlank(TxtNewRecipeName.Text),
            Pair = ChkNewRecipePair.IsChecked ?? false,
        });
    }

    private void OnRemoveSelectedRecipeClick(object? sender, RoutedEventArgs e)
    {
        var kept = _recipeEntries.Where(x => !x.IsSelected).ToList();
        if (kept.Count == _recipeEntries.Count) return;
        _recipeEntries.Clear();
        _recipeEntries.AddRange(kept);
    }

    private async void OnStartRecipeRenderClick(object? sender, RoutedEventArgs e)
    {
        var outDir = TxtRecipeOutputDir.Text?.Trim();
        if (string.IsNullOrEmpty(outDir))
        {
            AppendLog("[레시피] 오류: 출력 폴더를 지정하세요.");
            return;
        }

        var selected = _recipeEntries.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            AppendLog("[레시피] 렌더링할 항목이 선택되지 않았습니다.");
            return;
        }

        var defaults = new RecipeRenderOptions(
            Scale: (double)(NumRecipeScale.Value ?? 0.5m),
            KeepShadow: ChkRecipeKeepShadow.IsChecked ?? false,
            Crop: !(ChkRecipeNoCrop.IsChecked ?? false),
            Pma: !(ChkRecipeNoPma.IsChecked ?? false));

        await RunTaskAsync($"레시피 일괄 렌더링 중 ({selected.Count}개)...", "레시피", async ct =>
        {
            var summary = await _recipeService.RenderRecipeAsync(
                _configService.Config.SvCliExe,
                selected,
                outDir,
                defaults,
                _configService.Config.EffectiveParallelJobs,
                ct);
            return $"레시피 렌더 완료 (출력 {summary.Rendered} / 실패 {summary.Failed})";
        });
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    #endregion

    #region Event Handlers - BMS Sync Tab

    private async void OnBrowseBmsSourceDirClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(TxtBmsSourceDir, "렌더링된 소스 폴더 선택");

    private async void OnBrowseBmsTargetDirClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(TxtBmsTargetDir, "BMS 에디터 노트 스킨 타깃 폴더 선택");

    private async void OnSyncBmsClick(object? sender, RoutedEventArgs e)
    {
        var src = TxtBmsSourceDir.Text?.Trim();
        var dst = TxtBmsTargetDir.Text?.Trim();

        if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst))
        {
            AppendLog("오류: 소스 및 대상 폴더를 지정해주세요.");
            return;
        }

        await RunTaskAsync("BMS 에디터 규격 폴더로 동기화 중...", "BMS동기화", async ct =>
        {
            var result = await _bmsService.SyncRenderedMonstersToBmsAsync(src, dst, ct);
            return $"BMS 동기화 완료 (복사 {result.Copied} / 변경 없음 {result.Unchanged}{(result.Failed > 0 ? $" / 실패 {result.Failed}" : "")})";
        });
    }

    private void OnOpenBmsDirClick(object? sender, RoutedEventArgs e) => OpenFolderInExplorer(TxtBmsTargetDir.Text);

    #endregion

    #region Event Handlers - Settings Tab

    private async void OnBrowseMuseDashPathClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(CfgMuseDashPath, "뮤즈대쉬(Muse Dash) 설치 폴더 선택");

    private async void OnBrowseAssetStudioCliClick(object? sender, RoutedEventArgs e)
    {
        var file = await PickFileAsync("AssetStudioModCLI.exe 선택", "실행 파일 (*.exe)", "*.exe");
        if (file != null) CfgAssetStudioCli.Text = file;
    }

    private async void OnBrowseSpineHwaPathClick(object? sender, RoutedEventArgs e) =>
        await BrowseFolderIntoAsync(CfgSpineHwaPath, "spine-hwa 프로젝트/설치 폴더 선택");

    private async void OnBrowseWorkOutputDirClick(object? sender, RoutedEventArgs e)
    {
        if (await BrowseFolderIntoAsync(CfgWorkOutputDir, "작업 기본 출력 폴더 선택") is { } path)
        {
            UpdateConfigDerivedPaths(path);
        }
    }

    private async void OnBrowseBmsNoteSkinDirClick(object? sender, RoutedEventArgs e)
    {
        if (await BrowseFolderIntoAsync(CfgBmsNoteSkinDir, "BMS 에디터 노트 스킨 폴더 선택") is { } path)
        {
            TxtBmsTargetDir.Text = path;
        }
    }

    private void OnParallelJobsChanged(object? sender, NumericUpDownValueChangedEventArgs e) => UpdateParallelHint();

    private void OnSaveConfigClick(object? sender, RoutedEventArgs e)
    {
        var cfg = _configService.Config;
        cfg.MuseDashPath = CfgMuseDashPath.Text?.Trim() ?? cfg.MuseDashPath;
        cfg.AssetStudioCliPath = CfgAssetStudioCli.Text?.Trim() ?? cfg.AssetStudioCliPath;
        cfg.SpineHwaPath = CfgSpineHwaPath.Text?.Trim() ?? cfg.SpineHwaPath;
        cfg.WorkOutputDir = CfgWorkOutputDir.Text?.Trim() ?? cfg.WorkOutputDir;
        cfg.BmsNoteSkinDir = CfgBmsNoteSkinDir.Text?.Trim() ?? cfg.BmsNoteSkinDir;
        cfg.MaxParallelJobs = (int)(NumParallelJobs.Value ?? 0);
        cfg.SkipUpToDateRender = ChkSkipUpToDate.IsChecked ?? true;
        cfg.UseBatchWorker = ChkUseBatchWorker.IsChecked ?? true;
        var url = TxtGithubUrl.Text?.Trim();
        if (!string.IsNullOrEmpty(url)) cfg.GithubRepoUrl = url;

        bool saved = _configService.Save();
        RefreshSpineHwaStatus();
        _ = RefreshBundlesAsync();
        UpdateConfigDerivedPaths(cfg.WorkOutputDir);
        AppendLog(saved
            ? "[설정] 환경 설정이 성공적으로 저장되었습니다."
            : $"[설정] {_configService.LastError}");
    }

    private void OnResetConfigClick(object? sender, RoutedEventArgs e)
    {
        LoadConfigToUi(new AppConfig());
        AppendLog("[설정] 기본값으로 복원했습니다 (저장 버튼을 눌러 적용).");
    }

    #endregion
}
