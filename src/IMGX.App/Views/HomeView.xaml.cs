using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace IMGX.App.Views;

public sealed record RecentRowItem(string FilePath, string FileName, string DetectedFormat, string SizeDisplay, string DateDisplay);

public sealed partial class HomeView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;

    public HomeView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        _workspace.RecentFiles.CollectionChanged += (_, _) => RefreshRecent();
        Loaded += (_, _) => RefreshRecent();
    }

    private void RefreshRecent()
    {
        var items = _workspace.RecentFiles
            .Select(r => new RecentRowItem(
                r.FilePath,
                r.FileName,
                r.DetectedFormat,
                UiHelpers.FormatBytes(r.FileSize),
                r.AnalyzedAtUtc.LocalDateTime.ToString("yyyy-MM-dd HH:mm")))
            .ToList();

        RecentListView.ItemsSource = items;
        EmptyRecentText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
            _workspace.NavigateTo(WorkspaceSection.BatchScan);
            BatchScanView.PendingFolderPath = folder;
        }
    }

    private async void OnPasteClipboardClick(object sender, RoutedEventArgs e)
    {
        var view = Clipboard.GetContent();
        if (view.Contains(StandardDataFormats.StorageItems))
        {
            var items = await view.GetStorageItemsAsync();
            var first = items.OfType<StorageFile>().FirstOrDefault();
            if (first is not null)
                await _workspace.OpenFileAsync(first.Path);
        }
        else if (view.Contains(StandardDataFormats.Bitmap))
        {
            var bmpRef = await view.GetBitmapAsync();
            using var stream = await bmpRef.OpenReadAsync();
            var tempDir = Path.Combine(Path.GetTempPath(), "IMGX_Clipboard");
            Directory.CreateDirectory(tempDir);
            var outPath = Path.Combine(tempDir, $"clipboard_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            await using var fs = File.Create(outPath);
            await stream.AsStreamForRead().CopyToAsync(fs);
            await _workspace.OpenFileAsync(outPath);
        }
        else if (view.Contains(StandardDataFormats.Text))
        {
            var txt = (await view.GetTextAsync()).Trim().Trim('"');
            if (File.Exists(txt))
                await _workspace.OpenFileAsync(txt);
        }
    }

    private async void OnRecentItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentRowItem row && File.Exists(row.FilePath))
            await _workspace.OpenFileAsync(row.FilePath);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            DropZoneBorder.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(_theme.AccentColor);
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropZoneBorder.BorderBrush = _theme.GetBrush(_theme.CurrentPalette.Border);
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var file in items.OfType<StorageFile>())
        {
            await _workspace.OpenFileAsync(file.Path);
        }
    }
}
