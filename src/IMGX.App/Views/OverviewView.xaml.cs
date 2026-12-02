using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record BreakdownLegendItem(string LabelText, Brush Brush);

public sealed partial class OverviewView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;

    public OverviewView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        _workspace.ActiveReportUpdated += () => DispatcherQueue.TryEnqueue(Refresh);
        _workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppWorkspaceService.ActiveTab))
                DispatcherQueue.TryEnqueue(Refresh);
        };
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(Refresh);
        Loaded += (_, _) => Refresh();
    }

    public async void Refresh()
    {
        var r = _workspace.ActiveTab?.Report;
        if (r is null) return;

        // Preview
        PreviewImage.Visibility = Visibility.Collapsed;
        NoPreviewPanel.Visibility = Visibility.Visible;
        if (r.Identity.DetectedFormat.SupportsPreview && r.Identity.DetectedFormat.Category == FileCategory.Image)
        {
            var img = await UiHelpers.LoadImageFromFileAsync(r.Identity.FilePath);
            if (img is not null)
            {
                PreviewImage.Source = img;
                PreviewImage.Visibility = Visibility.Visible;
                NoPreviewPanel.Visibility = Visibility.Collapsed;
            }
        }
        else if (r.Multimedia?.AttachedArtworkBytes is { Length: > 0 } art)
        {
            var img = await UiHelpers.LoadImageFromBytesAsync(art);
            if (img is not null)
            {
                PreviewImage.Source = img;
                PreviewImage.Visibility = Visibility.Visible;
                NoPreviewPanel.Visibility = Visibility.Collapsed;
            }
        }

        // Identity Grid
        PopulateRows(IdentityGrid, [
            ("Filename", r.Identity.FileName),
            ("Detected format", $"{r.Identity.DetectedFormat.DisplayName} ({r.Identity.DetectedFormat.SupportLevel})"),
            ("Extension", string.IsNullOrEmpty(r.Identity.Extension) ? "(none)" : r.Identity.Extension),
            ("File size", $"{UiHelpers.FormatBytes(r.Identity.FileSize)} ({r.Identity.FileSize:N0} B)"),
            ("Dimensions / Duration", FormatDimsOrDuration(r))
        ]);

        // Device & Timestamps (explicitly distinguishing FS vs embedded)
        PopulateRows(DeviceGrid, [
            ("FS Created (UTC)", r.Identity.FileSystemCreatedUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-"),
            ("FS Modified (UTC)", r.Identity.FileSystemModifiedUtc?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-"),
            ("Embedded Capture Date", r.PrimaryCaptureTimestamp ?? "-"),
            ("Manufacturer", r.DeviceManufacturer ?? r.Multimedia?.DeviceMake ?? "-"),
            ("Device Model", r.DeviceModel ?? r.Multimedia?.DeviceModel ?? "-"),
            ("Software / Tool", r.DetectedSoftware ?? r.Document?.CreatorTool ?? r.Multimedia?.EncodingSoftware ?? "-")
        ]);

        // Hashes
        HashesPanel.Children.Clear();
        if (r.Hashes is { } h)
        {
            AddHashRow("MD5", h.Md5);
            AddHashRow("SHA-1", h.Sha1);
            AddHashRow("SHA-256", h.Sha256);
            AddHashRow("CRC32", h.Crc32);
            if (!string.IsNullOrEmpty(h.PerceptualHash))
                AddHashRow("pHash", h.PerceptualHash);
        }
        else
        {
            HashesPanel.Children.Add(new TextBlock { Text = "Hash calculation disabled.", FontSize = 11, Foreground = _theme.GetBrush(_theme.CurrentPalette.MutedText) });
        }

        // Status strip
        var level = r.PrivacyAssessment?.OverallLevel ?? PrivacyExposureLevel.Minimal;
        PrivacyLevelText.Text = level.ToString();
        PrivacyLevelText.Foreground = level switch
        {
            PrivacyExposureLevel.High => _theme.GetBrush(_theme.CurrentPalette.Error),
            PrivacyExposureLevel.Moderate => _theme.GetBrush(_theme.CurrentPalette.Warning),
            _ => _theme.GetBrush(_theme.CurrentPalette.Success)
        };
        GpsStatusText.Text = r.GpsLocation?.HasAnyData == true ? "GPS detected" : "None";
        GpsStatusText.Foreground = r.GpsLocation?.HasAnyData == true
            ? _theme.GetBrush(_theme.CurrentPalette.Warning)
            : _theme.GetBrush(_theme.CurrentPalette.SecondaryText);
        MetadataCountText.Text = r.Metadata.Count.ToString("N0");
        EmbeddedCountText.Text = r.EmbeddedObjects.Count.ToString("N0");

        // Breakdown
        BreakdownBar.SetSegments(r.ContentBreakdown, _theme);
        BreakdownLegend.ItemsSource = r.ContentBreakdown
            .Select(s => new BreakdownLegendItem($"{s.Label} ({s.Percentage:F1}%)", _theme.GetBreakdownBrush(s.ColorKey)))
            .ToList();

        // Findings
        FindingsPanel.Children.Clear();
        foreach (var v in r.ValidationFindings.Take(6))
        {
            var tb = new TextBlock
            {
                Text = $"[{v.Status}] {v.Title}: {v.Description}",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = v.Status is ValidationStatus.Malformed or ValidationStatus.Truncated
                    ? _theme.GetBrush(_theme.CurrentPalette.Error)
                    : _theme.GetBrush(_theme.CurrentPalette.Warning)
            };
            FindingsPanel.Children.Add(tb);
        }
        foreach (var sf in r.SensitiveFindings.Take(6))
        {
            var btn = new HyperlinkButton
            {
                Content = $"[{sf.Severity}] {sf.InformationType}: {sf.DetectedValue}",
                Padding = new Thickness(0, 2, 0, 2),
                FontSize = 12
            };
            if (sf.ByteOffset.HasValue)
                btn.Click += (_, _) => _workspace.JumpToBinaryOffset(sf.ByteOffset.Value, sf.ByteLength ?? 1);
            else
                btn.Click += (_, _) => _workspace.NavigateTo(WorkspaceSection.Privacy);
            FindingsPanel.Children.Add(btn);
        }
        if (FindingsPanel.Children.Count == 0)
            FindingsPanel.Children.Add(new TextBlock { Text = "No anomalies or sensitive findings detected in initial scan.", FontSize = 12, Foreground = _theme.GetBrush(_theme.CurrentPalette.SecondaryText) });

        LimitationsText.Text = r.AnalysisLimitations.Count > 0
            ? "Limitations: " + string.Join(" ", r.AnalysisLimitations)
            : r.Identity.DetectedFormat.CapabilityNotes;
    }

    private static string FormatDimsOrDuration(FileAnalysisReport r)
    {
        if (r.ImageForensics is { } img) return $"{img.Width} x {img.Height} px ({img.BitsPerPixel} bpp)";
        if (r.Multimedia?.Duration is { } dur) return dur.ToString(@"hh\:mm\:ss\.ff");
        if (r.Document?.PageOrSheetCount is { } pg) return $"{pg} page(s)/sheet(s)";
        return "-";
    }

    private void PopulateRows(Grid grid, (string Key, string Value)[] rows)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Key, FontSize = 11, Foreground = _theme.GetBrush(_theme.CurrentPalette.SecondaryText) };
            var v = new TextBlock { Text = rows[i].Value, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Foreground = _theme.GetBrush(_theme.CurrentPalette.PrimaryText) };
            Grid.SetRow(k, i); Grid.SetColumn(k, 0);
            Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            grid.Children.Add(k);
            grid.Children.Add(v);
        }
    }

    private void AddHashRow(string label, string val)
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lbl = new TextBlock { Text = label, FontSize = 11, Foreground = _theme.GetBrush(_theme.CurrentPalette.SecondaryText), VerticalAlignment = VerticalAlignment.Center };
        var txt = new TextBlock { Text = val, FontSize = 11, FontFamily = (FontFamily)Application.Current.Resources["ImgxMonoFont"], TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true };
        var copy = new Button { Content = "Copy", Padding = new Thickness(6, 2, 6, 2), FontSize = 10 };
        copy.Click += (_, _) => UiHelpers.CopyText(val);
        Grid.SetColumn(lbl, 0); Grid.SetColumn(txt, 1); Grid.SetColumn(copy, 2);
        g.Children.Add(lbl); g.Children.Add(txt); g.Children.Add(copy);
        HashesPanel.Children.Add(g);
    }

    private void NavMetadataClick(object sender, RoutedEventArgs e) => _workspace.NavigateTo(WorkspaceSection.Metadata);
    private void NavLocationClick(object sender, RoutedEventArgs e) => _workspace.NavigateTo(WorkspaceSection.Location);
    private void NavStructureClick(object sender, RoutedEventArgs e) => _workspace.NavigateTo(WorkspaceSection.Structure);
    private void NavDeepScanClick(object sender, RoutedEventArgs e) => _workspace.NavigateTo(WorkspaceSection.DeepScan);
    private void NavPrivacyClick(object sender, RoutedEventArgs e) => _workspace.NavigateTo(WorkspaceSection.Privacy);
}
