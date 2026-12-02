using IMGX.App.Services;
using IMGX.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record StructureRowVm(StructureNode Node, string IndentedName, string StartHex, string SizeDisplay, Brush StatusBrush);

public sealed partial class StructureView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private StructureNode? _selectedNode;

    public StructureView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        ByteMapBar.NodeClicked += node =>
        {
            if (StructureListView.ItemsSource is IList<StructureRowVm> rows)
            {
                var match = rows.FirstOrDefault(r => r.Node.Id == node.Id);
                if (match is not null)
                {
                    StructureListView.SelectedItem = match;
                    StructureListView.ScrollIntoView(match);
                }
            }
        };
        _workspace.ActiveReportUpdated += () => DispatcherQueue.TryEnqueue(Refresh);
        _workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppWorkspaceService.ActiveTab))
                DispatcherQueue.TryEnqueue(Refresh);
        };
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(Refresh);
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        var r = _workspace.ActiveTab?.Report;
        if (r is null) return;

        TotalSizeLabel.Text = $"{r.Identity.FileSize:N0} bytes";
        var flat = new List<StructureRowVm>();
        Flatten(r.StructureTree, 0, flat);

        StructureListView.ItemsSource = flat;
        EmptyStructText.Visibility = flat.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ByteMapBar.Render(r.StructureTree, r.Identity.FileSize, _theme);

        ValidationListPanel.Children.Clear();
        if (r.ValidationFindings.Count == 0)
        {
            ValidationListPanel.Children.Add(new TextBlock { Text = "No structural anomalies detected.", FontSize = 12, Foreground = _theme.GetBrush(_theme.CurrentPalette.Success) });
        }
        else
        {
            foreach (var v in r.ValidationFindings)
            {
                var tb = new TextBlock
                {
                    Text = $"[{v.Status}] {v.Title}: {v.Description}",
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = v.Status is ValidationStatus.Malformed or ValidationStatus.Truncated
                        ? _theme.GetBrush(_theme.CurrentPalette.Error)
                        : _theme.GetBrush(_theme.CurrentPalette.Warning)
                };
                ValidationListPanel.Children.Add(tb);
            }
        }
    }

    private void Flatten(IEnumerable<StructureNode> nodes, int depth, List<StructureRowVm> list)
    {
        foreach (var n in nodes)
        {
            var pad = depth > 0 ? new string(' ', depth * 3) + "|- " : "";
            var statusBrush = n.Status switch
            {
                ValidationStatus.Valid => _theme.GetBrush(_theme.CurrentPalette.Success),
                ValidationStatus.Warning => _theme.GetBrush(_theme.CurrentPalette.Warning),
                _ => _theme.GetBrush(_theme.CurrentPalette.Error)
            };
            list.Add(new StructureRowVm(n, pad + n.Name, $"0x{n.StartOffset:X8}", $"{n.Length:N0} B", statusBrush));
            if (n.Children.Count > 0)
                Flatten(n.Children, depth + 1, list);
        }
    }

    private void OnNodeSelected(object sender, SelectionChangedEventArgs e)
    {
        if (StructureListView.SelectedItem is not StructureRowVm vm) return;
        _selectedNode = vm.Node;
        DetailTitle.Text = vm.Node.Name;
        DetailRanges.Text = $"Start: 0x{vm.Node.StartOffset:X8} ({vm.Node.StartOffset:N0})\nEnd:   0x{vm.Node.EndOffset:X8}\nSize:  {vm.Node.Length:N0} bytes";
        DetailDescription.Text = string.IsNullOrWhiteSpace(vm.Node.ValidationMessage)
            ? vm.Node.Description
            : $"{vm.Node.Description}\nNotice: {vm.Node.ValidationMessage}";
        JumpHexBtn.IsEnabled = true;

        var ds = _workspace.ActiveTab?.BinarySource;
        if (ds is not null)
        {
            var sample = ds.ReadBytes(vm.Node.StartOffset, (int)Math.Min(64, vm.Node.Length));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < sample.Length; i += 16)
                sb.AppendLine(HexFormatter.FormatRow(vm.Node.StartOffset + i, sample.AsSpan(i, Math.Min(16, sample.Length - i)), 16));
            MiniHexPreview.Text = sb.ToString();
        }
    }

    private void OnJumpClick(object sender, RoutedEventArgs e)
    {
        if (_selectedNode is not null)
            _workspace.JumpToBinaryOffset(_selectedNode.StartOffset, _selectedNode.Length);
    }
}
