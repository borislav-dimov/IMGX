using IMGX.App.Services;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IMGX.App.Views;

public sealed record HistoryRowVm(HistoryEntry Entry, string AvailabilityDisplay, string SizeDisplay, string DateDisplay, string PinLabel);

public sealed partial class HistoryView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly IHistoryRepository _history;

    public HistoryView(AppWorkspaceService workspace, IHistoryRepository history)
    {
        _workspace = workspace;
        _history = history;
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    public async Task LoadAsync()
    {
        PrivacyNoticeBadge.Text = _workspace.Settings.PrivateSessionMode
            ? "Private session mode active (history disabled)"
            : "Sensitive metadata is not persisted in history";

        var entries = await _history.QueryAsync(
            SearchBox.Text,
            PinnedOnlyToggle.IsChecked == true,
            limit: 300);

        var rows = entries.Select(e => new HistoryRowVm(
            e,
            e.FileExistsOnDisk ? e.FilePath : $"(Unavailable on disk) {e.FilePath}",
            UiHelpers.FormatBytes(e.FileSize),
            e.AnalyzedAtUtc.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
            e.IsPinned ? "Unpin" : "Pin")).ToList();

        HistoryListView.ItemsSource = rows;
        EmptyHistoryText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnFilterChanged(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryRowVm vm && vm.Entry.FileExistsOnDisk)
            await _workspace.OpenFileAsync(vm.Entry.FilePath);
    }

    private async void OnTogglePinClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is HistoryEntry entry)
        {
            await _history.SetPinnedAsync(entry.Id, !entry.IsPinned);
            await LoadAsync();
        }
    }

    private async void OnDeleteEntryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is HistoryEntry entry)
        {
            await _history.DeleteAsync(entry.Id);
            await _workspace.RefreshRecentFilesAsync();
            await LoadAsync();
        }
    }

    private async void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        await _history.ClearAllAsync();
        await _workspace.RefreshRecentFilesAsync();
        await LoadAsync();
    }
}
