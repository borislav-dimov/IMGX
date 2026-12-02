using System.Text;
using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record MetadataRowVm(
    MetadataField Field,
    string Group,
    string Name,
    string DisplayValue,
    string Source,
    string OffsetDisplay,
    Brush GroupBrush,
    Brush NameBrush);

public sealed partial class MetadataView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private MetadataField? _selectedField;
    private bool _initialized;

    public MetadataView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        _initialized = true;
        _workspace.ActiveReportUpdated += () => DispatcherQueue.TryEnqueue(PopulateGroupsAndFilter);
        _workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppWorkspaceService.ActiveTab))
                DispatcherQueue.TryEnqueue(PopulateGroupsAndFilter);
        };
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(ApplyFilter);
        Loaded += (_, _) => PopulateGroupsAndFilter();
    }

    public void FocusSearch() => SearchBox.Focus(FocusState.Programmatic);

    private void PopulateGroupsAndFilter()
    {
        var fields = _workspace.ActiveTab?.Report?.Metadata ?? [];
        var groups = new List<string> { "All", "Sensitive", "Duplicates", "Unknown Tags" };
        groups.AddRange(fields.Select(f => f.Group).Distinct().OrderBy(g => g));
        var prev = GroupFilterCombo.SelectedItem as string;
        GroupFilterCombo.ItemsSource = groups;
        GroupFilterCombo.SelectedItem = prev is not null && groups.Contains(prev) ? prev : "All";
        ApplyFilter();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (!_initialized) return;
        var fields = _workspace.ActiveTab?.Report?.Metadata ?? [];
        string query = SearchBox.Text?.Trim() ?? string.Empty;
        string grp = GroupFilterCombo.SelectedItem as string ?? "All";
        bool showRaw = ShowRawToggle.IsChecked == true;

        var filtered = fields.Where(f =>
        {
            if (grp == "Sensitive" && !f.IsSensitive) return false;
            else if (grp == "Duplicates" && !f.IsDuplicate) return false;
            else if (grp == "Unknown Tags" && !f.IsUnknownTag) return false;
            else if (grp is not ("All" or "Sensitive" or "Duplicates" or "Unknown Tags") &&
                     !f.Group.Equals(grp, StringComparison.OrdinalIgnoreCase)) return false;

            if (!string.IsNullOrEmpty(query))
            {
                return f.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || f.Group.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || f.FormattedValue.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || f.RawValue.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        var rows = filtered.Select(f =>
        {
            var nameBrush = f.Severity switch
            {
                FindingSeverity.High => _theme.GetBrush(_theme.CurrentPalette.Error),
                FindingSeverity.Moderate => _theme.GetBrush(_theme.CurrentPalette.Warning),
                _ => _theme.GetBrush(_theme.CurrentPalette.PrimaryText)
            };
            var groupBrush = _theme.GetBrush(_theme.CurrentPalette.SecondaryText);
            return new MetadataRowVm(
                f,
                f.Group,
                f.Name,
                showRaw ? f.RawValue : f.FormattedValue,
                f.Source,
                f.ByteOffset.HasValue ? $"0x{f.ByteOffset.Value:X}" : "-",
                groupBrush,
                nameBrush);
        }).ToList();

        MetadataListView.ItemsSource = rows;
        EmptyStateText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MetadataListView.SelectedItem is MetadataRowVm vm)
        {
            _selectedField = vm.Field;
            InspectorEmpty.Visibility = Visibility.Collapsed;
            InspectorBody.Visibility = Visibility.Visible;
            InspName.Text = vm.Field.Name;
            InspMeta.Text = $"{vm.Field.Group}  |  {vm.Field.Source}  |  {vm.Field.Confidence}" +
                (vm.Field.IsDuplicate ? "  |  Duplicate" : "") +
                (vm.Field.IsUnknownTag ? "  |  Unknown tag" : "");
            InspFormatted.Text = vm.Field.FormattedValue;
            InspRaw.Text = vm.Field.RawValue;
            InspOffset.Text = vm.Field.ByteOffset.HasValue
                ? $"0x{vm.Field.ByteOffset.Value:X8} ({vm.Field.ByteOffset.Value:N0})  |  Length: {vm.Field.ByteLength ?? 0} B"
                : "Not mapped to a fixed byte offset";
            JumpBinaryBtn.Visibility = vm.Field.ByteOffset.HasValue ? Visibility.Visible : Visibility.Collapsed;
            InspSensitiveNote.Visibility = vm.Field.IsSensitive ? Visibility.Visible : Visibility.Collapsed;
            InspSensitiveNote.Text = vm.Field.IsSensitive ? $"Flagged sensitive ({vm.Field.Severity})" : string.Empty;
        }
    }

    private void OnCopySingleClick(object sender, RoutedEventArgs e)
    {
        if (_selectedField is not null)
            UiHelpers.CopyText(ShowRawToggle.IsChecked == true ? _selectedField.RawValue : _selectedField.FormattedValue);
    }

    private void OnJumpBinaryClick(object sender, RoutedEventArgs e)
    {
        if (_selectedField?.ByteOffset is { } off)
            _workspace.JumpToBinaryOffset(off, _selectedField.ByteLength ?? 1);
    }

    private void OnCopySelectedClick(object sender, RoutedEventArgs e)
    {
        var items = MetadataListView.SelectedItems.OfType<MetadataRowVm>().ToList();
        if (items.Count == 0) return;
        var sb = new StringBuilder();
        foreach (var it in items)
            sb.AppendLine($"{it.Group}:{it.Name}\t{it.DisplayValue}");
        UiHelpers.CopyText(sb.ToString());
    }

    private async void OnExportSelectedClick(object sender, RoutedEventArgs e)
    {
        var items = MetadataListView.SelectedItems.OfType<MetadataRowVm>().ToList();
        if (items.Count == 0) return;
        var path = await UiHelpers.PickSaveFileAsync("selected_metadata", "CSV", ".csv");
        if (string.IsNullOrWhiteSpace(path)) return;
        var sb = new StringBuilder();
        sb.AppendLine("Group,Name,FormattedValue,RawValue,Source,ByteOffset");
        foreach (var it in items)
            sb.AppendLine($"\"{it.Group}\",\"{it.Name}\",\"{it.Field.FormattedValue.Replace("\"", "\"\"")}\",\"{it.Field.RawValue.Replace("\"", "\"\"")}\",\"{it.Source}\",\"{it.OffsetDisplay}\"");
        await File.WriteAllTextAsync(path, sb.ToString());
    }
}
