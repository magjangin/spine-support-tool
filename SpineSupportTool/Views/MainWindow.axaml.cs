using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SpineSupportTool.Models;
using SpineSupportTool.Services;

namespace SpineSupportTool;

public partial class MainWindow : Window
{
    private const int MaxLogLines = 1000;
    private const int MaxLogLineLength = 2000;
    private const string ReadyStatus = "준비 완료";

    private readonly ConfigService _configService;
    private readonly SpineHwaService _spineHwaService;
    private readonly BundleExtractorService _bundleService;
    private readonly BmsSyncService _bmsService;
    private readonly RecipeService _recipeService;

    private readonly AvaloniaList<BundleItem> _bundles = new();
    private readonly AvaloniaList<RecipeEntry> _recipeEntries = new();
    private readonly ConcurrentQueue<string> _pendingLogs = new();
    private readonly Queue<string> _logLines = new();
    private readonly StringBuilder _logBuilder = new();
    private readonly DispatcherTimer _uiFlushTimer;
    private readonly Button[] _taskButtons;

    // 백그라운드 스레드가 마지막 진행률만 기록하고, UI 타이머가 100ms마다 한 번 반영한다.
    private readonly object _progressLock = new();
    private (int Current, int Total, double Percentage)? _pendingProgress;

    private CancellationTokenSource? _currentCts;
    private bool _isClosing;
    private bool _isScanningBundles;

    public MainWindow()
    {
        InitializeComponent();

        _configService = new ConfigService();
        _spineHwaService = new SpineHwaService(_configService);
        _bundleService = new BundleExtractorService(_configService);
        _bmsService = new BmsSyncService();
        _recipeService = new RecipeService();

        foreach (var service in new ServiceBase[] { _spineHwaService, _bundleService, _bmsService, _recipeService })
        {
            service.LogReceived += AppendLog;
            service.ProgressChanged += QueueProgress;
        }

        _taskButtons = new[]
        {
            BtnDownloadRelease, BtnBuildLocal, BtnTestCli, BtnStartExtractBundles,
            BtnStartBatchRender, BtnInspectSkeletons, BtnStartRecipeRender, BtnSyncBms
        };
        LstBundles.ItemsSource = _bundles;
        LstRecipeEntries.ItemsSource = _recipeEntries;

        // 로그/진행률을 100ms 간격으로 묶어서 반영해 대량 출력 시 UI 스레드 포화를 막는다.
        _uiFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _uiFlushTimer.Tick += (_, _) => FlushPendingUi();
        _uiFlushTimer.Start();

        Loaded += (_, _) => InitializeApp();
        Closing += OnWindowClosing;
    }

    private void InitializeApp()
    {
        LoadConfigToUi(_configService.Config);
        RefreshSpineHwaStatus();
        _ = RefreshBundlesAsync();
        _ = RestoreLastRecipeAsync(_configService.Config.LastRecipePath);
        if (_configService.LastError != null) AppendLog($"[설정] {_configService.LastError}");
        AppendLog("[시스템] Spine Support Tool v1.2.3 초기화 완료.");
    }

    private async Task RestoreLastRecipeAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || _isClosing) return;
        try
        {
            var fallbackDir = _configService.Config.ExtractedOutputDir;
            List<RecipeEntry>? loaded = await Task.Run(() =>
                File.Exists(path)
                    ? _recipeService.LoadFromFile(path, fallbackDir)
                    : (Directory.Exists(path) ? _recipeService.LoadFromDirectory(path, fallbackDir) : null));
            if (loaded == null || _isClosing || _recipeEntries.Count > 0) return;
            _recipeEntries.AddRange(loaded);
        }
        catch (Exception ex)
        {
            if (!_isClosing) AppendLog($"[레시피] 이전 레시피 복원 건너뜀: {ex.Message}");
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        _isClosing = true;
        // 창을 닫을 때 실행 중인 외부 프로세스(sv-cli, AssetStudio 등) 트리를 정리한다.
        try { _currentCts?.Cancel(); } catch (ObjectDisposedException) { }
        _uiFlushTimer.Stop();
    }

    #region Config <-> UI

    private void LoadConfigToUi(AppConfig cfg)
    {
        CfgMuseDashPath.Text = cfg.MuseDashPath;
        CfgAssetStudioCli.Text = cfg.AssetStudioCliPath;
        CfgSpineHwaPath.Text = cfg.SpineHwaPath;
        CfgWorkOutputDir.Text = cfg.WorkOutputDir;
        CfgBmsNoteSkinDir.Text = cfg.BmsNoteSkinDir;
        NumParallelJobs.Value = cfg.MaxParallelJobs;
        TxtGithubUrl.Text = cfg.GithubRepoUrl;
        TxtBmsTargetDir.Text = cfg.BmsNoteSkinDir;
        ChkSkipUpToDate.IsChecked = cfg.SkipUpToDateRender;
        ChkUseBatchWorker.IsChecked = cfg.UseBatchWorker;
        UpdateConfigDerivedPaths(cfg.WorkOutputDir);
        UpdateParallelHint();
    }

    private void UpdateConfigDerivedPaths(string? workDir)
    {
        var ext = AppConfig.GetExtractedDir(workDir);
        var render = AppConfig.GetRenderDir(workDir);
        TxtBundleTargetDir.Text = ext;
        TxtRenderInputDir.Text = ext;
        TxtRenderOutputDir.Text = render;
        TxtRecipeOutputDir.Text = render;
        TxtBmsSourceDir.Text = render;
    }

    private void UpdateParallelHint()
    {
        int requested = (int)(NumParallelJobs.Value ?? 0);
        TxtParallelHint.Text = $"(0 = 자동, 현재 적용값: {AppConfig.ResolveParallelJobs(requested)}개 / CPU {Environment.ProcessorCount}스레드)";
    }

    #endregion

    #region Status / Log / Progress

    private void RefreshSpineHwaStatus()
    {
        SetStatus(TxtViewerStatus, _spineHwaService.IsViewerInstalled(),
            "✅ 설치됨 (실행 가능)", "❌ 미설치 (bin\\SpineViewer.exe 없음)", Brushes.LightGreen, Brushes.IndianRed);
        SetStatus(TxtCliStatus, _spineHwaService.IsCliInstalled(),
            "✅ 준비 완료 (호출 가능)", "❌ 미설치 (bin\\sv-cli.exe 없음)", Brushes.LightGreen, Brushes.IndianRed);
        SetStatus(TxtSourceStatus, _spineHwaService.HasLocalSource(),
            "✅ 감지됨 (dist.ps1 컴파일 가능)", "⚠️ 소스 없음 (바이너리 모드로 사용)", Brushes.DodgerBlue, Brushes.Goldenrod);
    }

    private static void SetStatus(TextBlock target, bool ok, string okText, string failText, IBrush okBrush, IBrush failBrush)
    {
        target.Text = ok ? okText : failText;
        target.Foreground = ok ? okBrush : failBrush;
    }

    private async Task RefreshBundlesAsync()
    {
        if (_isScanningBundles || _isClosing) return;
        _isScanningBundles = true;
        try
        {
            var scanned = await Task.Run(() => _bundleService.ScanBundles());
            if (_isClosing) return;
            _bundles.Clear();
            _bundles.AddRange(scanned);
        }
        catch (Exception ex)
        {
            if (!_isClosing) AppendLog($"[번들추출] 번들 목록 스캔 실패: {ex.Message}");
        }
        finally
        {
            _isScanningBundles = false;
        }
    }

    /// <summary>스레드 안전: 어느 스레드에서든 호출 가능.</summary>
    public void AppendLog(string message)
    {
        if (message.Length > MaxLogLineLength)
        {
            message = message[..MaxLogLineLength] + $" …(+{message.Length - MaxLogLineLength}자 생략)";
        }
        _pendingLogs.Enqueue($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    /// <summary>스레드 안전: 최신 진행률만 보관하고 UI 반영은 타이머가 담당한다.</summary>
    private void QueueProgress(int current, int total, double percentage)
    {
        lock (_progressLock) _pendingProgress = (current, total, percentage);
    }

    private void FlushPendingUi()
    {
        if (_isClosing) return;
        FlushProgress();
        FlushLogs();
    }

    private void FlushProgress()
    {
        (int Current, int Total, double Percentage)? p;
        lock (_progressLock)
        {
            p = _pendingProgress;
            _pendingProgress = null;
        }
        if (p is not { } v || _currentCts == null) return;

        PrgTask.Value = Math.Clamp(v.Percentage, 0.0, 100.0);
        TxtProgressPercent.Text = $"{v.Percentage:F1}%";
        TxtStatusDetail.Text = v.Total > 0 ? $"({v.Current}/{v.Total})" : "";
    }

    private void FlushLogs()
    {
        if (_pendingLogs.IsEmpty) return;

        while (_pendingLogs.TryDequeue(out var line))
        {
            _logLines.Enqueue(line);
        }
        while (_logLines.Count > MaxLogLines)
        {
            _logLines.Dequeue();
        }

        _logBuilder.Clear();
        foreach (var line in _logLines)
        {
            if (_logBuilder.Length > 0) _logBuilder.AppendLine();
            _logBuilder.Append(line);
        }
        TxtLogConsole.Text = _logBuilder.ToString();
        TxtLogConsole.CaretIndex = TxtLogConsole.Text.Length;
    }

    private void OnClearLogClick(object? sender, RoutedEventArgs e)
    {
        while (_pendingLogs.TryDequeue(out _)) { }
        _logLines.Clear();
        TxtLogConsole.Text = "";
    }

    #endregion

    #region Task orchestration

    /// <summary>
    /// 장시간 작업 공통 실행기: 버튼 잠금, 취소 토큰 수명, 취소/예외 처리, 상태 표시를 한 곳에서 관리한다.
    /// </summary>
    /// <param name="work">작업 본문. 완료 시 상태 표시줄에 표시할 문구를 반환한다.</param>
    private async Task RunTaskAsync(string busyStatus, string logTag, Func<CancellationToken, Task<string>> work)
    {
        if (_currentCts != null) return; // 이미 실행 중

        using var cts = new CancellationTokenSource();
        _currentCts = cts;
        SetBusy(true, busyStatus);

        string finalStatus;
        try
        {
            finalStatus = await work(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            AppendLog($"[{logTag}] 작업이 사용자에 의해 취소되었습니다.");
            finalStatus = "작업 취소됨";
        }
        catch (Exception ex)
        {
            AppendLog($"[{logTag}] 예외 발생: {ex.Message}");
            finalStatus = "오류 발생";
        }
        finally
        {
            _currentCts = null;
        }

        if (!_isClosing) SetBusy(false, finalStatus);
    }

    private void SetBusy(bool isBusy, string status)
    {
        TxtStatusBar.Text = status;
        PnlProgress.IsVisible = isBusy;
        BtnCancelTask.IsEnabled = isBusy;

        // 실행 중 중복 클릭 방지
        foreach (var button in _taskButtons) button.IsEnabled = !isBusy;

        lock (_progressLock) _pendingProgress = null;
        TxtStatusDetail.Text = "";
        PrgTask.Value = 0;
        TxtProgressPercent.Text = "0.0%";
    }

    #endregion

    #region Event Handlers - Header & Top

    private void OnLaunchViewerClick(object? sender, RoutedEventArgs e) => _spineHwaService.LaunchViewer();

    private void OnOpenWorkDirClick(object? sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(_configService.Config.WorkOutputDir);

    private void OnCancelTaskClick(object? sender, RoutedEventArgs e)
    {
        if (_currentCts is { IsCancellationRequested: false } cts)
        {
            AppendLog("[시스템] 사용자가 작업 취소를 요청했습니다...");
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            BtnCancelTask.IsEnabled = false;
        }
    }

    #endregion

    #region Helpers

    private async Task<string?> BrowseFolderIntoAsync(TextBox target, string title)
    {
        var path = await PickFolderAsync(title);
        if (path != null) target.Text = path;
        return path;
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });
            return folders.Count > 0 ? folders[0].Path.LocalPath : null;
        }
        catch (Exception ex)
        {
            AppendLog($"폴더 선택 오류: {ex.Message}");
            return null;
        }
    }

    private async Task<string?> PickFileAsync(string title, string filterName, params string[] patterns)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType(filterName) { Patterns = patterns } }
            });
            return files.Count > 0 ? files[0].Path.LocalPath : null;
        }
        catch (Exception ex)
        {
            AppendLog($"파일 선택 오류: {ex.Message}");
            return null;
        }
    }

    private async Task<string?> SaveFileAsync(string title, string suggestedFileName, string filterName, params string[] patterns)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedFileName,
                FileTypeChoices = new[] { new FilePickerFileType(filterName) { Patterns = patterns } }
            });
            return file?.Path.LocalPath;
        }
        catch (Exception ex)
        {
            AppendLog($"파일 저장 대화상자 오류: {ex.Message}");
            return null;
        }
    }

    private void OpenFolderInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Directory.CreateDirectory(path);
            using var _ = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"폴더 열기 실패: {ex.Message}");
        }
    }

    #endregion
}
