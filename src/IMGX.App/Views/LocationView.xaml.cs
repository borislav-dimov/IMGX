using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using IMGX.App.Services;
using IMGX.Core.Interfaces;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace IMGX.App.Views;

public sealed partial class LocationView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly ISettingsRepository _settingsRepo;
    private bool _webViewReady;
    private bool _initialized;

    public LocationView(AppWorkspaceService workspace, ThemeService theme, ISettingsRepository settingsRepo)
    {
        _workspace = workspace;
        _theme = theme;
        _settingsRepo = settingsRepo;
        InitializeComponent();
        _initialized = true;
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
        var gps = _workspace.ActiveTab?.Report?.GpsLocation;
        if (gps is null || !gps.HasAnyData)
        {
            EmptyStateText.Visibility = Visibility.Visible;
            ContentGrid.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyStateText.Visibility = Visibility.Collapsed;
        ContentGrid.Visibility = Visibility.Visible;

        var rows = new List<(string, string)>
        {
            ("Decimal", gps.DecimalString),
            ("DMS", gps.DmsString),
            ("Latitude", $"{gps.Latitude!.Value:F6}"),
            ("Longitude", $"{gps.Longitude!.Value:F6}")
        };
        if (gps.AltitudeMeters.HasValue) rows.Add(("Altitude", $"{gps.AltitudeMeters.Value:F2} m ({gps.AltitudeRef ?? ""})".Trim()));
        if (gps.GpsTimestampUtc.HasValue) rows.Add(("GPS Timestamp", gps.GpsTimestampUtc.Value.ToString("yyyy-MM-dd HH:mm:ss 'UTC'")));
        if (!string.IsNullOrWhiteSpace(gps.CoordinatePrecision)) rows.Add(("Precision (DOP)", gps.CoordinatePrecision));
        if (gps.CameraDirectionDegrees.HasValue) rows.Add(("Camera Direction", $"{gps.CameraDirectionDegrees.Value:F1}° {gps.CameraDirectionRef}".Trim()));
        if (gps.PositioningErrorMeters.HasValue) rows.Add(("Positioning Error", $"{gps.PositioningErrorMeters.Value:F2} m"));
        if (gps.MovementSpeed.HasValue) rows.Add(("Movement Speed", $"{gps.MovementSpeed.Value:F2} {gps.MovementSpeedRef}".Trim()));
        if (!string.IsNullOrWhiteSpace(gps.ProcessingMethod)) rows.Add(("Processing Method", gps.ProcessingMethod));

        GpsFieldsGrid.Children.Clear();
        GpsFieldsGrid.RowDefinitions.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            GpsFieldsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Item1, FontSize = 11, Foreground = _theme.GetBrush(_theme.CurrentPalette.SecondaryText) };
            var v = new TextBlock { Text = rows[i].Item2, FontSize = 12, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["ImgxMonoFont"], IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(k, i); Grid.SetColumn(k, 0);
            Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            GpsFieldsGrid.Children.Add(k);
            GpsFieldsGrid.Children.Add(v);
        }

        JumpGpsBytesBtn.Visibility = gps.PrimaryByteOffset.HasValue ? Visibility.Visible : Visibility.Collapsed;
        OnlineMapToggle.IsChecked = _workspace.Settings.AllowOnlineMapTiles;
        ReverseGeocodeBtn.IsEnabled = _workspace.Settings.AllowReverseGeocoding || _workspace.Settings.AllowOnlineMapTiles;

        OfflineMapCanvas.Render(gps.Latitude!.Value, gps.Longitude!.Value, _theme);
        await UpdateMapModeAsync();
    }

    private async Task UpdateMapModeAsync()
    {
        var gps = _workspace.ActiveTab?.Report?.GpsLocation;
        if (gps is null || !gps.HasAnyData) return;

        if (OnlineMapToggle.IsChecked == true)
        {
            OfflineMapCanvas.Visibility = Visibility.Collapsed;
            LeafletWebView.Visibility = Visibility.Visible;
            MapModeLabel.Text = "OpenStreetMap Leaflet view (user-authorized)";

            if (!_webViewReady)
            {
                await LeafletWebView.EnsureCoreWebView2Async();
                var mapHtml = Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "map.html");
                if (File.Exists(mapHtml))
                {
                    LeafletWebView.NavigationCompleted += async (_, _) =>
                    {
                        var lat = gps.Latitude!.Value.ToString(CultureInfo.InvariantCulture);
                        var lon = gps.Longitude!.Value.ToString(CultureInfo.InvariantCulture);
                        await LeafletWebView.ExecuteScriptAsync($"window.setImgxLocation({lat}, {lon}, 'Extracted GPS');");
                    };
                    LeafletWebView.Source = new Uri(mapHtml);
                    _webViewReady = true;
                }
            }
            else
            {
                var lat = gps.Latitude!.Value.ToString(CultureInfo.InvariantCulture);
                var lon = gps.Longitude!.Value.ToString(CultureInfo.InvariantCulture);
                await LeafletWebView.ExecuteScriptAsync($"window.setImgxLocation({lat}, {lon}, 'Extracted GPS');");
            }
        }
        else
        {
            LeafletWebView.Visibility = Visibility.Collapsed;
            OfflineMapCanvas.Visibility = Visibility.Visible;
            MapModeLabel.Text = "Offline coordinate graticule (network disabled)";
        }
    }

    private async void OnPermissionChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        bool allowed = OnlineMapToggle.IsChecked == true;
        _workspace.Settings.AllowOnlineMapTiles = allowed;
        ReverseGeocodeBtn.IsEnabled = allowed || _workspace.Settings.AllowReverseGeocoding;
        await _settingsRepo.SaveAsync(_workspace.Settings);
        await UpdateMapModeAsync();
    }

    private async void OnReverseGeocodeClick(object sender, RoutedEventArgs e)
    {
        var gps = _workspace.ActiveTab?.Report?.GpsLocation;
        if (gps is null || !gps.HasAnyData) return;
        GeocodeResultText.Text = "Querying Nominatim...";
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IMGX-Forensics/1.0");
            var url = $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={gps.Latitude!.Value.ToString(CultureInfo.InvariantCulture)}&lon={gps.Longitude!.Value.ToString(CultureInfo.InvariantCulture)}";
            var json = await http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            GeocodeResultText.Text = doc.RootElement.TryGetProperty("display_name", out var dn)
                ? dn.GetString()
                : "No address found.";
        }
        catch (Exception ex)
        {
            GeocodeResultText.Text = $"Lookup failed: {ex.Message}";
        }
    }

    private void OnCopyDecimalClick(object sender, RoutedEventArgs e)
    {
        if (_workspace.ActiveTab?.Report?.GpsLocation is { HasAnyData: true } gps)
            UiHelpers.CopyText(gps.DecimalString);
    }

    private void OnCopyDmsClick(object sender, RoutedEventArgs e)
    {
        if (_workspace.ActiveTab?.Report?.GpsLocation is { HasAnyData: true } gps)
            UiHelpers.CopyText(gps.DmsString);
    }

    private void OnJumpBytesClick(object sender, RoutedEventArgs e)
    {
        if (_workspace.ActiveTab?.Report?.GpsLocation?.PrimaryByteOffset is { } off)
            _workspace.JumpToBinaryOffset(off, 24);
    }

    private async void OnOpenExternalMapClick(object sender, RoutedEventArgs e)
    {
        if (_workspace.ActiveTab?.Report?.GpsLocation is not { HasAnyData: true } gps) return;
        var uri = new Uri($"https://www.openstreetmap.org/?mlat={gps.Latitude!.Value.ToString(CultureInfo.InvariantCulture)}&mlon={gps.Longitude!.Value.ToString(CultureInfo.InvariantCulture)}#map=15/{gps.Latitude.Value.ToString(CultureInfo.InvariantCulture)}/{gps.Longitude.Value.ToString(CultureInfo.InvariantCulture)}");
        await Launcher.LaunchUriAsync(uri);
    }
}
