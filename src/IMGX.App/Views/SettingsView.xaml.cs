using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IMGX.App.Views;

public sealed partial class SettingsView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly ISettingsRepository _settingsRepo;
    private readonly IHistoryRepository _history;
    private readonly IExternalToolLocator _tools;
    private bool _loading;

    public SettingsView(
        AppWorkspaceService workspace,
        ThemeService theme,
        ISettingsRepository settingsRepo,
        IHistoryRepository history,
        IExternalToolLocator tools)
    {
        _workspace = workspace;
        _theme = theme;
        _settingsRepo = settingsRepo;
        _history = history;
        _tools = tools;
        InitializeComponent();
        Loaded += (_, _) => LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = _workspace.Settings;
        SelectByTag(ThemeCombo, s.Theme.ToString());
        SelectByTag(AccentCombo, s.AccentHex);
        SelectByTag(DensityCombo, s.Density.ToString());
        ReducedAnimToggle.IsOn = s.ReducedAnimations;
        SelectByTag(FontSizeCombo, ((int)s.BaseFontSize).ToString());

        AutoHashesToggle.IsOn = s.AutoCalculateHashesOnOpen;
        AutoDeepToggle.IsOn = s.AutoDeepScanOnOpen;
        SelectByTag(WorkersCombo, s.MaxWorkerThreads.ToString());
        SelectByTag(MinStrCombo, s.MinStringLength.ToString());
        SelectByTag(EntropyWinCombo, s.EntropyWindowSize.ToString());

        SaveHistoryToggle.IsOn = s.SaveHistory;
        PrivateSessionToggle.IsOn = s.PrivateSessionMode;
        OnlineMapsToggle.IsOn = s.AllowOnlineMapTiles;
        ReverseGeoToggle.IsOn = s.AllowReverseGeocoding;
        CleanTempToggle.IsOn = s.CleanTempFilesOnExit;

        ExplorerMenuToggle.IsOn = ExplorerContextMenuService.IsRegistered();
        SelectByTag(ExportFmtCombo, s.DefaultExportFormat.ToString());
        ExcludeSensitiveToggle.IsOn = s.ExcludeSensitiveFieldsByDefault;

        UpdateToolsText();
        _loading = false;
    }

    private void UpdateToolsText()
    {
        ToolVersionsText.Text =
            $"ExifTool: {(_tools.ExifToolPath is not null ? $"{_tools.ExifToolVersion} ({_tools.ExifToolPath})" : "Not detected")}\n" +
            $"FFprobe:  {(_tools.FfprobePath is not null ? $"{_tools.FfprobeVersion} ({_tools.FfprobePath})" : "Not detected")}\n" +
            $"FFmpeg:   {(_tools.FfmpegPath ?? "Not detected")}";
    }

    private async void OnSettingChanged(object sender, SelectionChangedEventArgs e) => await SaveAsync();
    private async void OnSettingToggled(object sender, RoutedEventArgs e) => await SaveAsync();

    private async Task SaveAsync()
    {
        if (_loading) return;
        var s = _workspace.Settings;

        if (GetTag(ThemeCombo) is { } th && Enum.TryParse<ThemePreference>(th, out var themeVal)) s.Theme = themeVal;
        if (GetTag(AccentCombo) is { } ac) s.AccentHex = ac;
        if (GetTag(DensityCombo) is { } dn && Enum.TryParse<InterfaceDensity>(dn, out var denVal)) s.Density = denVal;
        s.ReducedAnimations = ReducedAnimToggle.IsOn;
        if (double.TryParse(GetTag(FontSizeCombo), out double fs)) s.BaseFontSize = fs;

        s.AutoCalculateHashesOnOpen = AutoHashesToggle.IsOn;
        s.AutoDeepScanOnOpen = AutoDeepToggle.IsOn;
        if (int.TryParse(GetTag(WorkersCombo), out int w)) s.MaxWorkerThreads = w;
        if (int.TryParse(GetTag(MinStrCombo), out int ms)) s.MinStringLength = ms;
        if (int.TryParse(GetTag(EntropyWinCombo), out int ew)) s.EntropyWindowSize = ew;

        s.SaveHistory = SaveHistoryToggle.IsOn;
        s.PrivateSessionMode = PrivateSessionToggle.IsOn;
        s.AllowOnlineMapTiles = OnlineMapsToggle.IsOn;
        s.AllowReverseGeocoding = ReverseGeoToggle.IsOn;
        s.CleanTempFilesOnExit = CleanTempToggle.IsOn;

        if (GetTag(ExportFmtCombo) is { } ef && Enum.TryParse<ExportFormat>(ef, out var expVal)) s.DefaultExportFormat = expVal;
        s.ExcludeSensitiveFieldsByDefault = ExcludeSensitiveToggle.IsOn;

        _theme.Apply(s);
        await _settingsRepo.SaveAsync(s);
        SettingsStatusText.Text = "Saved";
    }

    private async void OnExplorerToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        try
        {
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "IMGX.exe");
            ExplorerContextMenuService.SetRegistered(ExplorerMenuToggle.IsOn, exe);
            _workspace.Settings.ExplorerContextMenuEnabled = ExplorerMenuToggle.IsOn;
            await _settingsRepo.SaveAsync(_workspace.Settings);
            SettingsStatusText.Text = ExplorerMenuToggle.IsOn ? "Explorer menu enabled (HKCU)" : "Explorer menu removed";
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = ex.Message;
        }
    }

    private void OnRefreshToolsClick(object sender, RoutedEventArgs e)
    {
        _tools.Refresh();
        UpdateToolsText();
    }

    private async void OnResetSettingsClick(object sender, RoutedEventArgs e)
    {
        _workspace.Settings = await _settingsRepo.ResetAsync();
        _theme.Apply(_workspace.Settings);
        LoadFromSettings();
        SettingsStatusText.Text = "Settings reset to defaults.";
    }

    private async void OnClearAllDataClick(object sender, RoutedEventArgs e)
    {
        await _history.ClearAllAsync();
        await _workspace.RefreshRecentFilesAsync();
        _workspace.Settings = await _settingsRepo.ResetAsync();
        _theme.Apply(_workspace.Settings);
        LoadFromSettings();
        SettingsStatusText.Text = "Local history and settings cleared.";
    }

    private static void SelectByTag(ComboBox cb, string tag)
    {
        foreach (var item in cb.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
    }

    private static string? GetTag(ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Tag?.ToString();
}
