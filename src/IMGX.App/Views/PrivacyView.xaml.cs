using System.Text;
using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record RuleRowVm(string Header, string Explanation);
public sealed record SensitiveRowVm(SensitiveFinding Finding, FindingSeverity Severity, Brush SeverityBrush, string InformationType, string DetectedValue, FindingConfidence Confidence, string OffsetDisplay);

public sealed partial class PrivacyView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly IMetadataSanitizer _sanitizer;

    public PrivacyView(AppWorkspaceService workspace, ThemeService theme, IMetadataSanitizer sanitizer)
    {
        _workspace = workspace;
        _theme = theme;
        _sanitizer = sanitizer;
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

    public void Refresh()
    {
        var r = _workspace.ActiveTab?.Report;
        if (r is null) return;

        var pa = r.PrivacyAssessment;
        var level = pa?.OverallLevel ?? PrivacyExposureLevel.Minimal;
        ExposureLevelBadge.Text = level.ToString();
        ExposureLevelBadge.Foreground = level switch
        {
            PrivacyExposureLevel.High => _theme.GetBrush(_theme.CurrentPalette.Error),
            PrivacyExposureLevel.Moderate => _theme.GetBrush(_theme.CurrentPalette.Warning),
            _ => _theme.GetBrush(_theme.CurrentPalette.Success)
        };
        ExposureSummaryText.Text = pa?.SummaryReason ?? "No assessment available.";

        TriggeredRulesList.ItemsSource = pa?.TriggeredRules
            .Select(rule => new RuleRowVm($"[{rule.LevelContributed}] {rule.Title} ({rule.RuleId})", rule.Explanation))
            .ToList();

        var rows = r.SensitiveFindings.Select(f =>
        {
            var sb = f.Severity switch
            {
                FindingSeverity.High => _theme.GetBrush(_theme.CurrentPalette.Error),
                FindingSeverity.Moderate => _theme.GetBrush(_theme.CurrentPalette.Warning),
                _ => _theme.GetBrush(_theme.CurrentPalette.SecondaryText)
            };
            return new SensitiveRowVm(
                f,
                f.Severity,
                sb,
                f.InformationType,
                f.DetectedValue,
                f.Confidence,
                f.ByteOffset.HasValue ? $"0x{f.ByteOffset.Value:X}" : "-");
        }).ToList();

        SensitiveListView.ItemsSource = rows;
        EmptySensitiveText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SanitizeBtn.IsEnabled = r.Identity.DetectedFormat.SupportsSanitization;
    }

    private void OnFindingClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SensitiveRowVm vm && vm.Finding.ByteOffset.HasValue)
            _workspace.JumpToBinaryOffset(vm.Finding.ByteOffset.Value, vm.Finding.ByteLength ?? 1);
    }

    private async void OnSanitizeClick(object sender, RoutedEventArgs e)
    {
        var r = _workspace.ActiveTab?.Report;
        if (r is null) return;

        var baseName = Path.GetFileNameWithoutExtension(r.Identity.FileName) + "_clean";
        var ext = string.IsNullOrEmpty(r.Identity.Extension) ? ".bin" : r.Identity.Extension;
        var outPath = await UiHelpers.PickSaveFileAsync(baseName, r.Identity.DetectedFormat.DisplayName, ext);
        if (string.IsNullOrWhiteSpace(outPath)) return;

        SanitizeBtn.IsEnabled = false;
        SanitizeResultText.Text = "Sanitizing copy and independently rescanning...";
        try
        {
            var opt = new SanitizationOptions
            {
                RemoveGps = ChkGps.IsChecked == true,
                RemoveDeviceInfo = ChkDevice.IsChecked == true,
                RemoveAuthorInfo = ChkAuthor.IsChecked == true,
                RemoveTimestamps = ChkTimestamps.IsChecked == true,
                RemoveSoftwareInfo = ChkSoftware.IsChecked == true,
                RemoveEmbeddedThumbnails = ChkThumbs.IsChecked == true,
                RemoveDocumentProperties = ChkDocProps.IsChecked == true,
                RemoveAllRemovableMetadata = ChkAll.IsChecked == true,
                PreserveColorProfile = ChkKeepIcc.IsChecked == true,
                PreserveOrientation = ChkKeepOrient.IsChecked == true
            };

            var res = await _sanitizer.SanitizeAsync(r.Identity.FilePath, outPath, opt, CancellationToken.None);
            if (!res.Success)
            {
                SanitizeResultText.Text = $"Failed: {res.ErrorMessage}";
            }
            else
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Saved clean copy: {res.OutputPath}");
                sb.AppendLine($"Method: {(res.UsedLosslessMethod ? "Lossless container strip" : "Standard")}");
                sb.AppendLine($"Before: {res.BeforeMetadataCount} fields  ->  After rescan: {res.AfterMetadataCount} fields");
                sb.AppendLine($"Removed: {res.RemovedFields.Count} field(s)");
                if (res.UnremovableReasons.Count > 0)
                    sb.AppendLine($"Notes: {string.Join(" ", res.UnremovableReasons)}");
                sb.AppendLine(res.VerificationScopeNote);
                SanitizeResultText.Text = sb.ToString();
            }
        }
        catch (Exception ex)
        {
            SanitizeResultText.Text = $"Error: {ex.Message}";
        }
        finally
        {
            SanitizeBtn.IsEnabled = true;
        }
    }
}
