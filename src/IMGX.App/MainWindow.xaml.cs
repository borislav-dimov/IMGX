using FluentIcons.Common;
using FluentIcons.WinUI;
using IMGX.App.Services;
using IMGX.App.Views;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;
using WinRT.Interop;

namespace IMGX.App;

public sealed partial class MainWindow : Window
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly IServiceProvider _sp;
    private readonly IEnumerable<IReportExporter> _exporters;
    private readonly Dictionary<WorkspaceSection, (Button Btn, FluentIcons.WinUI.SymbolIcon Icon, TextBlock Label)> _navButtons = [];
    private readonly List<TextBlock> _navLabels = [];

    private static readonly (WorkspaceSection Section, string Label, FluentIcons.Common.Symbol Icon)[] TopNavItems =
    [
        (WorkspaceSection.Home, "Home", FluentIcons.Common.Symbol.Home),
        (WorkspaceSection.Overview, "Overview", FluentIcons.Common.Symbol.Board),
        (WorkspaceSection.Metadata, "Metadata", FluentIcons.Common.Symbol.Table),
        (WorkspaceSection.Location, "Location", FluentIcons.Common.Symbol.Location),
        (WorkspaceSection.Binary, "Binary", FluentIcons.Common.Symbol.Code),
        (WorkspaceSection.Structure, "Structure", FluentIcons.Common.Symbol.Organization),
        (WorkspaceSection.DeepScan, "Deep Scan", FluentIcons.Common.Symbol.Search),
        (WorkspaceSection.Privacy, "Privacy", FluentIcons.Common.Symbol.Shield),
        (WorkspaceSection.Compare, "Compare", FluentIcons.Common.Symbol.ColumnDoubleCompare),
        (WorkspaceSection.BatchScan, "Batch Scan", FluentIcons.Common.Symbol.FolderSearch),
        (WorkspaceSection.History, "History", FluentIcons.Common.Symbol.History)
    ];

    private static readonly (WorkspaceSection Section, string Label, FluentIcons.Common.Symbol Icon)[] BottomNavItems =
    [
        (WorkspaceSection.Settings, "Settings", FluentIcons.Common.Symbol.Settings),
        (WorkspaceSection.About, "About", FluentIcons.Common.Symbol.Info)
    ];

    public MainWindow(
        AppWorkspaceService workspace,
        ThemeService theme,
        IServiceProvider sp,
        IEnumerable<IReportExporter> exporters)
    {
        _workspace = workspace;
        _theme = theme;
        _sp = sp;
        _exporters = exporters;

        InitializeComponent();
        RootGrid.RequestedTheme = _theme.IsDarkActive ? ElementTheme.Dark : ElementTheme.Light;
        ConfigureWindowChrome();
        BuildSidebarNav();

        _workspace.PropertyChanged += (_, e) => DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName == nameof(AppWorkspaceService.CurrentSection))
                RenderCurrentSection();
            else if (e.PropertyName is nameof(AppWorkspaceService.ActiveTab) or nameof(AppWorkspaceService.StatusMessage))
                RefreshChromeAndStatus();
        });
        _workspace.Tabs.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(RenderTabsStrip);
        _workspace.ActiveReportUpdated += () => DispatcherQueue.TryEnqueue(RefreshChromeAndStatus);
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(() =>
        {
            RootGrid.RequestedTheme = _theme.IsDarkActive ? ElementTheme.Dark : ElementTheme.Light;
            ApplyTitleBarColors();
            UpdateNavHighlights();
            RenderTabsStrip();
        });

        RenderCurrentSection();
        RefreshChromeAndStatus();
    }

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);

        var hwnd = WindowNative.GetWindowHandle(this);
        var winId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWin = AppWindow.GetFromWindowId(winId);
        appWin.Resize(new SizeInt32(1380, 860));

        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "imgx.ico");
        if (File.Exists(icoPath)) appWin.SetIcon(icoPath);

        ApplyTitleBarColors();
    }

    private void ApplyTitleBarColors()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var winId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWin = AppWindow.GetFromWindowId(winId);
            var tb = appWin.TitleBar;
            var bg = ThemeService.ParseHex(_theme.CurrentPalette.SidebarBackground);
            var fg = ThemeService.ParseHex(_theme.CurrentPalette.PrimaryText);
            var hover = ThemeService.ParseHex(_theme.CurrentPalette.HoverSurface);
            tb.ButtonBackgroundColor = bg;
            tb.ButtonForegroundColor = fg;
            tb.ButtonHoverBackgroundColor = hover;
            tb.ButtonHoverForegroundColor = fg;
            tb.ButtonInactiveBackgroundColor = bg;
        }
        catch { }
    }

    private void BuildSidebarNav()
    {
        TopNavPanel.Children.Clear();
        BottomNavPanel.Children.Clear();
        _navButtons.Clear();
        _navLabels.Clear();

        foreach (var item in TopNavItems)
            TopNavPanel.Children.Add(CreateNavButton(item.Section, item.Label, item.Icon));

        foreach (var item in BottomNavItems)
            BottomNavPanel.Children.Add(CreateNavButton(item.Section, item.Label, item.Icon));

        UpdateNavHighlights();
    }

    private Button CreateNavButton(WorkspaceSection section, string label, FluentIcons.Common.Symbol icon)
    {
        var iconCtrl = new FluentIcons.WinUI.SymbolIcon { Symbol = icon, FontSize = 15 };
        var textCtrl = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        _navLabels.Add(textCtrl);

        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        sp.Children.Add(iconCtrl);
        sp.Children.Add(textCtrl);

        var btn = new Button
        {
            Content = sp,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 7, 10, 7),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Colors.Transparent)
        };
        ToolTipService.SetToolTip(btn, label);
        btn.Click += (_, _) => _workspace.NavigateTo(section);
        _navButtons[section] = (btn, iconCtrl, textCtrl);
        return btn;
    }

    private void UpdateNavHighlights()
    {
        foreach (var (sec, item) in _navButtons)
        {
            bool active = sec == _workspace.CurrentSection;
            var fg = active
                ? _theme.GetBrush(_theme.CurrentPalette.PrimaryText)
                : _theme.GetBrush(_theme.CurrentPalette.SecondaryText);
            item.Btn.Background = active
                ? _theme.GetBrush(_theme.CurrentPalette.SelectedSurface)
                : new SolidColorBrush(Colors.Transparent);
            item.Btn.Foreground = fg;
            item.Icon.Foreground = fg;
            item.Label.Foreground = fg;
        }
    }

    private void RenderCurrentSection()
    {
        UpdateNavHighlights();
        UserControl view = _workspace.CurrentSection switch
        {
            WorkspaceSection.Home => _sp.GetRequiredService<HomeView>(),
            WorkspaceSection.Overview => _sp.GetRequiredService<OverviewView>(),
            WorkspaceSection.Metadata => _sp.GetRequiredService<MetadataView>(),
            WorkspaceSection.Location => _sp.GetRequiredService<LocationView>(),
            WorkspaceSection.Binary => _sp.GetRequiredService<BinaryView>(),
            WorkspaceSection.Structure => _sp.GetRequiredService<StructureView>(),
            WorkspaceSection.DeepScan => _sp.GetRequiredService<DeepScanView>(),
            WorkspaceSection.Privacy => _sp.GetRequiredService<PrivacyView>(),
            WorkspaceSection.Compare => _sp.GetRequiredService<CompareView>(),
            WorkspaceSection.BatchScan => _sp.GetRequiredService<BatchScanView>(),
            WorkspaceSection.History => _sp.GetRequiredService<HistoryView>(),
            WorkspaceSection.Settings => _sp.GetRequiredService<SettingsView>(),
            WorkspaceSection.About => _sp.GetRequiredService<AboutView>(),
            _ => _sp.GetRequiredService<HomeView>()
        };
        WorkspaceContentHost.Content = view;
    }

    private void RenderTabsStrip()
    {
        TabsPanel.Children.Clear();
        TabsStripBorder.Visibility = _workspace.Tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var tab in _workspace.Tabs)
        {
            bool isActive = tab == _workspace.ActiveTab;
            var border = new Border
            {
                Background = isActive
                    ? _theme.GetBrush(_theme.CurrentPalette.SelectedSurface)
                    : _theme.GetBrush(_theme.CurrentPalette.SidebarBackground),
                BorderBrush = isActive
                    ? new SolidColorBrush(_theme.AccentColor)
                    : _theme.GetBrush(_theme.CurrentPalette.Border),
                BorderThickness = isActive ? new Thickness(0, 0, 0, 2) : new Thickness(0, 0, 1, 0),
                Padding = new Thickness(10, 4, 6, 4)
            };

            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var lbl = new TextBlock
            {
                Text = tab.FileName,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = isActive
                    ? _theme.GetBrush(_theme.CurrentPalette.PrimaryText)
                    : _theme.GetBrush(_theme.CurrentPalette.SecondaryText)
            };
            var closeBtn = new Button
            {
                Content = "x",
                FontSize = 10,
                Padding = new Thickness(4, 0, 4, 1),
                Foreground = _theme.GetBrush(_theme.CurrentPalette.SecondaryText),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0)
            };
            closeBtn.Click += (_, _) => _workspace.CloseTab(tab);

            sp.Children.Add(lbl);
            sp.Children.Add(closeBtn);
            border.Child = sp;
            border.PointerPressed += (_, _) =>
            {
                _workspace.ActiveTab = tab;
                if (_workspace.CurrentSection == WorkspaceSection.Home)
                    _workspace.NavigateTo(WorkspaceSection.Overview);
            };

            TabsPanel.Children.Add(border);
        }
    }

    private void RefreshChromeAndStatus()
    {
        var tab = _workspace.ActiveTab;
        TitleFileNameText.Text = tab is not null ? $"—  {tab.FileName}" : string.Empty;
        RenderTabsStrip();

        bool hasFile = tab is not null;
        ScanBtn.IsEnabled = hasFile;
        DeepScanBtn.IsEnabled = hasFile;
        ExportBtn.IsEnabled = tab?.Report is not null;

        if (tab?.Report is { } r)
        {
            StatusSizeText.Text = $"{UiHelpers.FormatBytes(r.Identity.FileSize)} ({r.Identity.FileSize:N0} B)";
            StatusFormatText.Text = r.Identity.DetectedFormat.DisplayName;
            StatusOffsetText.Text = $"Offset: 0x{tab.SelectedHexOffset:X8}";
            StatusMetaCountText.Text = $"Metadata: {r.Metadata.Count:N0}";
            StatusDurationText.Text = $"{r.ScanDurationMs} ms";
        }
        else
        {
            StatusSizeText.Text = "-";
            StatusFormatText.Text = "-";
            StatusOffsetText.Text = "Offset: -";
            StatusMetaCountText.Text = "Metadata: 0";
            StatusDurationText.Text = "-";
        }

        StatusOpText.Text = tab?.OperationStatus ?? _workspace.StatusMessage;
        if (tab?.IsBusy == true)
        {
            StatusProgressBar.Visibility = Visibility.Visible;
            StatusProgressBar.IsIndeterminate = !tab.ProgressPercent.HasValue;
            if (tab.ProgressPercent.HasValue)
                StatusProgressBar.Value = tab.ProgressPercent.Value;
        }
        else
        {
            StatusProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private void OnToggleSidebarClick(object sender, RoutedEventArgs e)
    {
        _workspace.IsSidebarCollapsed = !_workspace.IsSidebarCollapsed;
        SidebarColumn.Width = new GridLength(_workspace.IsSidebarCollapsed ? 48 : 192);
        foreach (var lbl in _navLabels)
            lbl.Visibility = _workspace.IsSidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnOpenFileClick(object sender, RoutedEventArgs e)
    {
        var path = await UiHelpers.PickSingleFileAsync("*");
        if (!string.IsNullOrWhiteSpace(path))
            await _workspace.OpenFileAsync(path);
    }

    private async void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder))
        {
            BatchScanView.PendingFolderPath = folder;
            _workspace.NavigateTo(WorkspaceSection.BatchScan);
        }
    }

    private async void OnRescanClick(object sender, RoutedEventArgs e) => await _workspace.RescanActiveTabAsync();
    private async void OnDeepScanClick(object sender, RoutedEventArgs e) => await _workspace.RunDeepScanOnActiveTabAsync();

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        var report = _workspace.ActiveTab?.Report;
        if (report is null) return;

        var formatBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = (int)_workspace.Settings.DefaultExportFormat };
        formatBox.Items.Add("JSON (.json)");
        formatBox.Items.Add("CSV (.csv)");
        formatBox.Items.Add("TXT (.txt)");
        formatBox.Items.Add("HTML (.html)");
        formatBox.Items.Add("PDF (.pdf)");

        var excludeChk = new CheckBox
        {
            Content = "Exclude sensitive fields (GPS, serials, personal identifiers, prompts)",
            IsChecked = _workspace.Settings.ExcludeSensitiveFieldsByDefault
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(formatBox);
        panel.Children.Add(excludeChk);

        var dlg = new ContentDialog
        {
            Title = "Export Analysis Report",
            Content = panel,
            PrimaryButtonText = "Export",
            CloseButtonText = "Cancel",
            RequestedTheme = RootGrid.RequestedTheme,
            XamlRoot = RootGrid.XamlRoot
        };

        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;

        var fmt = (ExportFormat)formatBox.SelectedIndex;
        var ext = fmt switch
        {
            ExportFormat.Json => ".json",
            ExportFormat.Csv => ".csv",
            ExportFormat.Txt => ".txt",
            ExportFormat.Html => ".html",
            ExportFormat.Pdf => ".pdf",
            _ => ".json"
        };

        var outPath = await UiHelpers.PickSaveFileAsync($"{Path.GetFileNameWithoutExtension(report.Identity.FileName)}_imgx_report", fmt.ToString(), ext);
        if (string.IsNullOrWhiteSpace(outPath)) return;

        var exporter = _exporters.First(x => x.Format == fmt);
        await exporter.ExportAsync(report, outPath, excludeChk.IsChecked == true, CancellationToken.None);
        _workspace.StatusMessage = $"Exported {fmt} report to {Path.GetFileName(outPath)}";
    }

    private void OnToolbarSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        var q = ToolbarSearchBox.Text?.Trim();
        if (string.IsNullOrEmpty(q)) return;
        _workspace.NavigateTo(WorkspaceSection.Metadata);
    }

    private void OnGlobalDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
            e.AcceptedOperation = DataPackageOperation.Copy;
    }

    private async void OnGlobalDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var item in items)
        {
            if (item is StorageFile f)
                await _workspace.OpenFileAsync(f.Path);
            else if (item is StorageFolder dir)
            {
                BatchScanView.PendingFolderPath = dir.Path;
                _workspace.NavigateTo(WorkspaceSection.BatchScan);
            }
        }
    }

    private async void OnGlobalKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (ctrl && !shift && e.Key == VirtualKey.O) { e.Handled = true; OnOpenFileClick(sender, new RoutedEventArgs()); }
        else if (ctrl && shift && e.Key == VirtualKey.O) { e.Handled = true; OnOpenFolderClick(sender, new RoutedEventArgs()); }
        else if (ctrl && !shift && e.Key == VirtualKey.W) { e.Handled = true; _workspace.CloseTab(_workspace.ActiveTab); }
        else if (ctrl && e.Key == VirtualKey.Tab && _workspace.Tabs.Count > 1)
        {
            e.Handled = true;
            int idx = _workspace.ActiveTab is not null ? _workspace.Tabs.IndexOf(_workspace.ActiveTab) : 0;
            _workspace.ActiveTab = _workspace.Tabs[(idx + 1) % _workspace.Tabs.Count];
        }
        else if (ctrl && shift && e.Key == VirtualKey.F) { e.Handled = true; ToolbarSearchBox.Focus(FocusState.Programmatic); }
        else if (ctrl && !shift && e.Key == VirtualKey.F)
        {
            e.Handled = true;
            if (_workspace.CurrentSection == WorkspaceSection.Binary) _sp.GetRequiredService<BinaryView>().FocusSearchBox();
            else if (_workspace.CurrentSection == WorkspaceSection.Metadata) _sp.GetRequiredService<MetadataView>().FocusSearch();
        }
        else if (ctrl && e.Key == VirtualKey.G)
        {
            e.Handled = true;
            _workspace.NavigateTo(WorkspaceSection.Binary);
            _sp.GetRequiredService<BinaryView>().FocusOffsetBox();
        }
        else if (ctrl && e.Key == VirtualKey.E) { e.Handled = true; OnExportClick(sender, new RoutedEventArgs()); }
        else if (ctrl && e.Key == (VirtualKey)188) { e.Handled = true; _workspace.NavigateTo(WorkspaceSection.Settings); } // Ctrl+,
        else if (e.Key == VirtualKey.F5) { e.Handled = true; await _workspace.RescanActiveTabAsync(); }
        else if (e.Key == VirtualKey.Escape) { _workspace.ActiveTab?.ActiveCts?.Cancel(); }
    }
}
