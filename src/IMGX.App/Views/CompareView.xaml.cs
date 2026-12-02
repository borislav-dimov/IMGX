using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using IMGX.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record MetaDiffRowVm(CompareChangeKind ChangeKind, Brush KindBrush, string Key, string LeftValue, string RightValue);
public sealed record BinaryDiffRowVm(BinaryDiffRegion Region, string OffsetHex, string LengthDisplay, string LeftHexPreview, string RightHexPreview);

public sealed partial class CompareView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly IAnalysisOrchestrator _orchestrator;
    private readonly IFileComparator _comparator;

    public CompareView(AppWorkspaceService workspace, ThemeService theme, IAnalysisOrchestrator orchestrator, IFileComparator comparator)
    {
        _workspace = workspace;
        _theme = theme;
        _orchestrator = orchestrator;
        _comparator = comparator;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(LeftPathBox.Text) && _workspace.ActiveTab is not null)
                LeftPathBox.Text = _workspace.ActiveTab.FilePath;
        };
    }

    private async void OnPickLeftClick(object sender, RoutedEventArgs e)
    {
        var p = await UiHelpers.PickSingleFileAsync("*");
        if (!string.IsNullOrWhiteSpace(p)) LeftPathBox.Text = p;
    }

    private async void OnPickRightClick(object sender, RoutedEventArgs e)
    {
        var p = await UiHelpers.PickSingleFileAsync("*");
        if (!string.IsNullOrWhiteSpace(p)) RightPathBox.Text = p;
    }

    private async void OnCompareClick(object sender, RoutedEventArgs e)
    {
        var leftPath = LeftPathBox.Text?.Trim();
        var rightPath = RightPathBox.Text?.Trim();
        if (string.IsNullOrEmpty(leftPath) || string.IsNullOrEmpty(rightPath) || !File.Exists(leftPath) || !File.Exists(rightPath))
            return;

        CompareSummaryText.Text = "Comparing...";
        var leftRep = await _orchestrator.RunInitialAnalysisAsync(leftPath, true);
        var rightRep = await _orchestrator.RunInitialAnalysisAsync(rightPath, true);
        var res = await _comparator.CompareAsync(leftRep, rightRep, CancellationToken.None);

        CompareSummaryText.Text = (res.ExactBinaryMatch ? "Exact Binary Match" : $"Diff bytes: {res.DifferingByteCount:N0}") +
            (res.ImageVisualSimilarityPercent.HasValue ? $"  |  Visual similarity: {res.ImageVisualSimilarityPercent:F2}%" : "") +
            (res.HammingDistancePerceptual.HasValue ? $"  |  pHash dist: {res.HammingDistancePerceptual}" : "");

        MetaDiffList.ItemsSource = res.MetadataDiffs.Select(d =>
        {
            var br = d.ChangeKind switch
            {
                CompareChangeKind.Added => _theme.GetBrush(_theme.CurrentPalette.Success),
                CompareChangeKind.Removed => _theme.GetBrush(_theme.CurrentPalette.Error),
                CompareChangeKind.Modified => _theme.GetBrush(_theme.CurrentPalette.Warning),
                _ => _theme.GetBrush(_theme.CurrentPalette.MutedText)
            };
            return new MetaDiffRowVm(d.ChangeKind, br, $"{d.Group}:{d.Key}", d.LeftValue ?? "-", d.RightValue ?? "-");
        }).ToList();

        BinaryDiffList.ItemsSource = res.BinaryDiffRegions
            .Select(b => new BinaryDiffRowVm(b, $"0x{b.StartOffset:X8}", $"{b.Length:N0} B", b.LeftHexPreview, b.RightHexPreview))
            .ToList();

        if (leftRep.Identity.DetectedFormat.SupportsImageForensics && rightRep.Identity.DetectedFormat.SupportsImageForensics)
        {
            LeftPreviewImg.Source = await UiHelpers.LoadImageFromFileAsync(leftPath);
            var rImg = await UiHelpers.LoadImageFromFileAsync(rightPath);
            RightPreviewImg.Source = rImg;
            RightOverlayImg.Source = rImg;
            var (diffBytes, sim) = await Task.Run(() => ImageTransformService.RenderPixelDiffPng(leftPath, rightPath));
            DiffPreviewImg.Source = await UiHelpers.LoadImageFromBytesAsync(diffBytes);
            VisualSimLabel.Text = $"Similarity: {sim:F2}%";
        }
    }

    private void OnOverlayChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (RightOverlayImg is not null)
            RightOverlayImg.Opacity = e.NewValue / 100.0;
    }

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int idx))
        {
            PanelMetaDiff.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            PanelImageDiff.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelBinaryDiff.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnBinaryDiffClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BinaryDiffRowVm vm && _workspace.ActiveTab is not null)
            _workspace.JumpToBinaryOffset(vm.Region.StartOffset, vm.Region.Length);
    }
}
