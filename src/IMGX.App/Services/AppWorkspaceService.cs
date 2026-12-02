using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using IMGX.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.App.Services;

public sealed partial class WorkspaceTab : ObservableObject, IDisposable
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public required string FilePath { get; init; }
    public string FileName => Path.GetFileName(FilePath);

    [ObservableProperty] public partial FileAnalysisReport? Report { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string OperationStatus { get; set; } = "Ready";
    [ObservableProperty] public partial double? ProgressPercent { get; set; }
    [ObservableProperty] public partial long SelectedHexOffset { get; set; }
    [ObservableProperty] public partial long SelectedHexLength { get; set; } = 1;
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    public IBinaryDataSource? BinarySource { get; set; }
    public ObservableCollection<BinaryBookmark> Bookmarks { get; } = [];
    public CancellationTokenSource? ActiveCts { get; set; }

    public void Dispose()
    {
        ActiveCts?.Cancel();
        ActiveCts?.Dispose();
        BinarySource?.Dispose();
    }
}

public sealed partial class AppWorkspaceService : ObservableObject
{
    private readonly IAnalysisOrchestrator _orchestrator;
    private readonly IBinaryReaderFactory _readerFactory;
    private readonly IHistoryRepository _history;
    private readonly ISettingsRepository _settingsRepo;
    private readonly ThemeService _theme;

    public ObservableCollection<WorkspaceTab> Tabs { get; } = [];
    public ObservableCollection<HistoryEntry> RecentFiles { get; } = [];

    [ObservableProperty] public partial WorkspaceTab? ActiveTab { get; set; }
    [ObservableProperty] public partial WorkspaceSection CurrentSection { get; set; } = WorkspaceSection.Home;
    [ObservableProperty] public partial AppSettings Settings { get; set; } = new();
    [ObservableProperty] public partial string GlobalSearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsSidebarCollapsed { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = "Ready";

    public event Action<long, long>? HexNavigationRequested;
    public event Action? ActiveReportUpdated;

    public AppWorkspaceService(
        IAnalysisOrchestrator orchestrator,
        IBinaryReaderFactory readerFactory,
        IHistoryRepository history,
        ISettingsRepository settingsRepo,
        ThemeService theme)
    {
        _orchestrator = orchestrator;
        _readerFactory = readerFactory;
        _history = history;
        _settingsRepo = settingsRepo;
        _theme = theme;
    }

    public async Task InitializeAsync()
    {
        Settings = await _settingsRepo.LoadAsync();
        _theme.Apply(Settings);
        await RefreshRecentFilesAsync();
    }

    public async Task RefreshRecentFilesAsync()
    {
        var items = await _history.QueryAsync(limit: 12);
        RecentFiles.Clear();
        foreach (var item in items)
            RecentFiles.Add(item);
    }

    public async Task OpenFileAsync(string filePath, bool switchToOverview = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        var existing = Tabs.FirstOrDefault(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            ActiveTab = existing;
            if (switchToOverview && CurrentSection == WorkspaceSection.Home)
                CurrentSection = WorkspaceSection.Overview;
            return;
        }

        var tab = new WorkspaceTab
        {
            FilePath = filePath,
            IsBusy = true,
            OperationStatus = "Opening file..."
        };
        Tabs.Add(tab);
        ActiveTab = tab;

        if (switchToOverview)
            CurrentSection = WorkspaceSection.Overview;

        await AnalyzeTabAsync(tab, runDeepScan: Settings.AutoDeepScanOnOpen);
    }

    public async Task RescanActiveTabAsync()
    {
        if (ActiveTab is null) return;
        await AnalyzeTabAsync(ActiveTab, runDeepScan: ActiveTab.Report?.IsDeepScanCompleted == true);
    }

    public async Task RunDeepScanOnActiveTabAsync()
    {
        if (ActiveTab?.Report is null) return;
        var tab = ActiveTab;
        tab.ActiveCts?.Cancel();
        tab.ActiveCts?.Dispose();
        tab.ActiveCts = new CancellationTokenSource();
        var ct = tab.ActiveCts.Token;

        tab.IsBusy = true;
        tab.ProgressPercent = 0;
        tab.OperationStatus = "Starting deep scan...";

        var prog = new Progress<(string Message, double? Percent)>(p =>
        {
            tab.OperationStatus = p.Message;
            tab.ProgressPercent = p.Percent;
            StatusMessage = p.Message;
        });

        try
        {
            await _orchestrator.RunDeepScanAsync(
                tab.Report,
                Settings.MinStringLength,
                Settings.EntropyWindowSize,
                prog,
                ct);
            tab.OperationStatus = "Deep scan complete";
            tab.ProgressPercent = null;
            ActiveReportUpdated?.Invoke();
        }
        catch (OperationCanceledException)
        {
            tab.OperationStatus = "Deep scan cancelled";
            tab.ProgressPercent = null;
        }
        catch (Exception ex)
        {
            tab.ErrorMessage = ex.Message;
            tab.OperationStatus = "Deep scan failed";
            tab.ProgressPercent = null;
        }
        finally
        {
            tab.IsBusy = false;
            StatusMessage = tab.OperationStatus;
        }
    }

    public void CloseTab(WorkspaceTab? tab)
    {
        if (tab is null) return;
        int idx = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        tab.Dispose();

        if (ActiveTab == tab)
        {
            ActiveTab = Tabs.Count > 0 ? Tabs[Math.Clamp(idx - 1, 0, Tabs.Count - 1)] : null;
            if (ActiveTab is null) CurrentSection = WorkspaceSection.Home;
        }
    }

    public void JumpToBinaryOffset(long offset, long length = 1)
    {
        if (ActiveTab is null) return;
        ActiveTab.SelectedHexOffset = Math.Max(0, offset);
        ActiveTab.SelectedHexLength = Math.Max(1, length);
        CurrentSection = WorkspaceSection.Binary;
        HexNavigationRequested?.Invoke(ActiveTab.SelectedHexOffset, ActiveTab.SelectedHexLength);
    }

    public void NavigateTo(WorkspaceSection section) => CurrentSection = section;

    private async Task AnalyzeTabAsync(WorkspaceTab tab, bool runDeepScan)
    {
        tab.ActiveCts?.Cancel();
        tab.ActiveCts?.Dispose();
        tab.ActiveCts = new CancellationTokenSource();
        var ct = tab.ActiveCts.Token;

        tab.IsBusy = true;
        tab.ErrorMessage = null;
        tab.ProgressPercent = null;

        try
        {
            tab.BinarySource?.Dispose();
            tab.BinarySource = _readerFactory.OpenReadOnly(tab.FilePath);

            var statusProg = new Progress<string>(msg =>
            {
                tab.OperationStatus = msg;
                StatusMessage = msg;
            });

            var report = await _orchestrator.RunInitialAnalysisAsync(
                tab.FilePath,
                Settings.AutoCalculateHashesOnOpen,
                statusProg,
                ct);

            tab.Report = report;
            ActiveReportUpdated?.Invoke();

            if (Settings.SaveHistory && !Settings.PrivateSessionMode)
            {
                await _history.RecordAsync(report, ct);
                await RefreshRecentFilesAsync();
            }

            if (runDeepScan && report.Identity.FileSize <= Settings.MaxDeepScanSizeMb * 1024 * 1024)
            {
                await RunDeepScanOnActiveTabAsync();
            }
            else
            {
                tab.OperationStatus = $"Ready ({report.ScanDurationMs} ms)";
                StatusMessage = tab.OperationStatus;
            }
        }
        catch (OperationCanceledException)
        {
            tab.OperationStatus = "Cancelled";
            StatusMessage = "Analysis cancelled";
        }
        catch (Exception ex)
        {
            tab.ErrorMessage = ex.Message;
            tab.OperationStatus = "Error";
            StatusMessage = ex.Message;
        }
        finally
        {
            tab.IsBusy = false;
        }
    }
}
