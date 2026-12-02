using System.Text;
using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Models;
using IMGX.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;

namespace IMGX.App.Views;

public sealed record EmbeddedRowVm(EmbeddedObjectInfo Info, string ObjectType, string OffsetHex, string SizeDisplay, ValidationStatus ValidationStatus, string Description);
public sealed record StringRowVm(ExtractedStringInfo Info, string OffsetHex, string Encoding, StringPatternKind PatternKind, string Value);

public sealed partial class DeepScanView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private EmbeddedObjectInfo? _selectedEmbedded;
    private byte[] _currentRenderedPng = [];
    private SkiaSharp.SKBitmap? _currentSkBitmap;
    private int _activeSubTab;
    private bool _initialized;

    public DeepScanView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        _initialized = true;
        EntropyGraph.OffsetSelected += off => _workspace.JumpToBinaryOffset(off, 64);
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
        if (!_initialized) return;
        var r = _workspace.ActiveTab?.Report;
        if (r is null)
        {
            DeepScanStatusText.Text = "No file opened.";
            HighlightSubTab(_activeSubTab);
            return;
        }

        DeepScanStatusText.Text = r.IsDeepScanCompleted ? "Deep scan complete" : "Initial scan only (click Run deep scan)";

        // Embedded
        var embRows = r.EmbeddedObjects.Select(e => new EmbeddedRowVm(e, e.ObjectType, $"0x{e.StartOffset:X8}", $"{e.Length:N0} B", e.ValidationStatus, e.Description)).ToList();
        EmbeddedListView.ItemsSource = embRows;
        EmptyEmbeddedText.Visibility = embRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Appended
        if (r.AppendedData is { } app)
        {
            AppendedSummaryText.Text = $"Offset: 0x{app.StartOffset:X8} ({app.StartOffset:N0})  |  Length: {app.Length:N0} B  |  Entropy: {app.Entropy:F3} bits/byte  |  Signature: {app.DetectedSignature ?? "None"}";
            AppendedHexBox.Text = app.HexPreview;
            AppendedHexBox.Visibility = Visibility.Visible;
            AppendedActions.Visibility = Visibility.Visible;
        }
        else
        {
            AppendedSummaryText.Text = "No appended data detected after logical end of file.";
            AppendedHexBox.Visibility = Visibility.Collapsed;
            AppendedActions.Visibility = Visibility.Collapsed;
        }

        // Strings
        ApplyStringFilter();

        // Entropy & Bytes
        if (r.Entropy is { } ent)
        {
            OverallEntropyText.Text = $"Overall: {ent.OverallEntropy:F4} bits/B";
            RenderEntropyWindow();
            ByteFreqHistogram.Render(ent.ByteFrequencies, _theme.CurrentPalette.DefaultAccent, _theme);
            double nullPct = ent.TotalBytes > 0 ? ent.NullByteCount * 100.0 / ent.TotalBytes : 0;
            double asciiPct = ent.TotalBytes > 0 ? ent.PrintableAsciiCount * 100.0 / ent.TotalBytes : 0;
            ByteStatsText.Text = $"Total: {ent.TotalBytes:N0} B  |  Null bytes: {ent.NullByteCount:N0} ({nullPct:F2}%)  |  Printable ASCII: {ent.PrintableAsciiCount:N0} ({asciiPct:F2}%)" +
                (ent.RepeatingPatterns.Count > 0 ? $"\nRepeating runs: {string.Join("; ", ent.RepeatingPatterns.Take(5))}" : "");
        }

        // Image & AI
        await RenderImageAndAiPanelAsync(r);

        // Multimedia & Documents
        RenderMediaAndDocPanel(r);
        HighlightSubTab(_activeSubTab);
    }

    private async Task RenderImageAndAiPanelAsync(FileAnalysisReport r)
    {
        if (r.ImageForensics is { } img)
        {
            ImageLumaHistogram.Render(img.HistogramLuma, _theme.CurrentPalette.PrimaryText, _theme);
            var sb = new StringBuilder();
            sb.AppendLine($"Decoded: {img.Width} x {img.Height} px ({img.BitsPerPixel} bpp, {img.ColorType})");
            if (img.DimensionsMatchMetadata.HasValue)
                sb.AppendLine($"Metadata dims match: {(img.DimensionsMatchMetadata.Value ? "Yes" : $"Mismatch ({img.MetadataWidth}x{img.MetadataHeight})")}");
            if (img.EstimatedJpegQuality.HasValue)
                sb.AppendLine($"Estimated JPEG quality (from DQT): ~{img.EstimatedJpegQuality}");
            foreach (var q in img.JpegQuantizationSummaries) sb.AppendLine(q);
            ImageTechStatsText.Text = sb.ToString().TrimEnd();

            if (img.EmbeddedThumbnailBytes is { Length: > 0 })
            {
                ThumbCompareImage.Source = await UiHelpers.LoadImageFromBytesAsync(img.EmbeddedThumbnailBytes);
                ThumbCompareImage.Visibility = Visibility.Visible;
            }
            else
            {
                ThumbCompareImage.Visibility = Visibility.Collapsed;
            }

            StegoIndicatorsText.Text = img.StegoIndicators.Count > 0
                ? string.Join("\n", img.StegoIndicators.Select(s => $"{s.IndicatorName}: {s.Observation}"))
                : "No unusual statistical indicators.";

            await RenderSelectedImageModeAsync();
        }
        else
        {
            ForensicImageCanvas.Source = null;
            ImageTechStatsText.Text = "Image pixel forensics apply to decoded raster images.";
            StegoIndicatorsText.Text = "-";
        }

        if (r.AiMetadata is { HasAiMetadata: true } ai)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Provenance: {ai.ProvenanceStatus}");
            if (!string.IsNullOrWhiteSpace(ai.Software)) sb.AppendLine($"Software: {ai.Software}");
            if (!string.IsNullOrWhiteSpace(ai.ModelName)) sb.AppendLine($"Model: {ai.ModelName}");
            if (!string.IsNullOrWhiteSpace(ai.ModelHash)) sb.AppendLine($"Hash: {ai.ModelHash}");
            if (!string.IsNullOrWhiteSpace(ai.Seed)) sb.AppendLine($"Seed: {ai.Seed}  Steps: {ai.Steps}  CFG: {ai.CfgScale}  Sampler: {ai.Sampler}");
            if (!string.IsNullOrWhiteSpace(ai.PositivePrompt)) sb.AppendLine($"\nPositive Prompt:\n{ai.PositivePrompt}");
            if (!string.IsNullOrWhiteSpace(ai.NegativePrompt)) sb.AppendLine($"\nNegative Prompt:\n{ai.NegativePrompt}");
            if (!string.IsNullOrWhiteSpace(ai.C2PaSummary)) sb.AppendLine($"\nC2PA / Content Credentials:\n{ai.C2PaSummary}");
            AiMetadataText.Text = sb.ToString();
            ExportWorkflowBtn.Visibility = !string.IsNullOrWhiteSpace(ai.RawWorkflowJson) ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            AiMetadataText.Text = "No explicit AI generation metadata or C2PA provenance claims detected.";
            ExportWorkflowBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderMediaAndDocPanel(FileAnalysisReport r)
    {
        MultimediaCard.Visibility = r.Multimedia is not null ? Visibility.Visible : Visibility.Collapsed;
        DocumentCard.Visibility = r.Document is not null ? Visibility.Visible : Visibility.Collapsed;
        NoMediaDocText.Visibility = r.Multimedia is null && r.Document is null ? Visibility.Visible : Visibility.Collapsed;

        if (r.Multimedia is { } mm)
        {
            if (!mm.IsAvailable)
            {
                MultimediaSummaryText.Text = mm.UnavailableReason ?? "Multimedia analyzer unavailable.";
            }
            else
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Container: {mm.ContainerLongName} ({mm.ContainerFormat})");
                sb.AppendLine($"Duration: {mm.Duration:hh\\:mm\\:ss\\.ff}  |  Bitrate: {(mm.OverallBitrate.HasValue ? $"{mm.OverallBitrate / 1000:N0} kbps" : "-")}");
                if (!string.IsNullOrEmpty(mm.EncodingSoftware)) sb.AppendLine($"Encoder: {mm.EncodingSoftware}");
                if (!string.IsNullOrEmpty(mm.HdrSummary)) sb.AppendLine($"HDR: {mm.HdrSummary}");
                foreach (var st in mm.Streams)
                {
                    sb.AppendLine($"Stream #{st.Index} [{st.CodecType}]: {st.CodecName} {(st.Width.HasValue ? $"{st.Width}x{st.Height} @ {st.FrameRate}" : $"{st.SampleRate} Hz {st.Channels}ch")} {(st.Rotation.HasValue ? $"Rot={st.Rotation}°" : "")}");
                }
                if (mm.Chapters.Count > 0)
                    sb.AppendLine($"Chapters ({mm.Chapters.Count}): " + string.Join(", ", mm.Chapters.Select(c => c.Title ?? $"#{c.Id}")));
                MultimediaSummaryText.Text = sb.ToString().TrimEnd();
                AudioWaveform.Render(mm.WaveformPeaks, _theme);
                AudioWaveform.Visibility = mm.WaveformPeaks.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                try { LocalMediaPlayer.Source = MediaSource.CreateFromUri(new Uri(r.Identity.FilePath)); } catch { }
            }
        }

        if (r.Document is { } doc)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Kind: {doc.DocumentKind}  |  Pages/Sheets: {doc.PageOrSheetCount?.ToString() ?? "-"}");
            if (!string.IsNullOrEmpty(doc.Author)) sb.AppendLine($"Author: {doc.Author}");
            if (!string.IsNullOrEmpty(doc.LastModifiedBy)) sb.AppendLine($"Last Modified By: {doc.LastModifiedBy}");
            if (!string.IsNullOrEmpty(doc.Organization)) sb.AppendLine($"Organization: {doc.Organization}");
            if (!string.IsNullOrEmpty(doc.CreatorTool)) sb.AppendLine($"Creator: {doc.CreatorTool}  Producer: {doc.Producer}");
            if (doc.HasMacros) sb.AppendLine("MACROS PRESENT (VBA project found; not executed)");
            if (doc.HasJavaScript) sb.AppendLine("JAVASCRIPT PRESENT (PDF/SVG script entries found; not executed)");
            if (doc.HiddenSheets.Count > 0) sb.AppendLine($"Hidden Sheets: {string.Join(", ", doc.HiddenSheets)}");
            if (doc.Comments.Count > 0) sb.AppendLine($"Comments ({doc.Comments.Count}): {string.Join(" | ", doc.Comments.Take(5))}");
            if (doc.TrackedChanges.Count > 0) sb.AppendLine($"Tracked Changes ({doc.TrackedChanges.Count}): {string.Join(" | ", doc.TrackedChanges.Take(5))}");
            if (doc.SpeakerNotes.Count > 0) sb.AppendLine($"Speaker Notes ({doc.SpeakerNotes.Count})");
            if (doc.EmbeddedFonts.Count > 0) sb.AppendLine($"Embedded Fonts ({doc.EmbeddedFonts.Count}): {string.Join(", ", doc.EmbeddedFonts.Take(10))}");
            if (doc.ExternalReferences.Count > 0) sb.AppendLine($"External Refs ({doc.ExternalReferences.Count}): {string.Join(", ", doc.ExternalReferences.Take(5))}");
            DocumentSummaryText.Text = sb.ToString().TrimEnd();
            ArchiveEntriesList.ItemsSource = doc.ArchiveEntries;
            ArchiveEntriesList.Visibility = doc.ArchiveEntries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnSubTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int idx))
            HighlightSubTab(idx);
    }

    private void HighlightSubTab(int idx)
    {
        _activeSubTab = idx;
        PanelEmbedded.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelAppended.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelStrings.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PanelEntropy.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        PanelImageAi.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
        PanelMediaDoc.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;

        Button[] btns = [TabEmbeddedBtn, TabAppendedBtn, TabStringsBtn, TabEntropyBtn, TabImageBtn, TabMediaDocBtn];
        for (int i = 0; i < btns.Length; i++)
        {
            btns[i].Background = i == idx
                ? _theme.GetBrush(_theme.CurrentPalette.SelectedSurface)
                : _theme.GetBrush(_theme.CurrentPalette.SecondarySurface);
            btns[i].Foreground = i == idx
                ? _theme.GetBrush(_theme.CurrentPalette.PrimaryText)
                : _theme.GetBrush(_theme.CurrentPalette.SecondaryText);
        }
    }

    private async void OnRunDeepScanClick(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(MinStringLenBox.Text, out int minLen))
            _workspace.Settings.MinStringLength = Math.Clamp(minLen, 3, 128);
        await _workspace.RunDeepScanOnActiveTabAsync();
    }

    private async void OnEmbeddedSelected(object sender, SelectionChangedEventArgs e)
    {
        if (EmbeddedListView.SelectedItem is not EmbeddedRowVm vm) return;
        _selectedEmbedded = vm.Info;
        JumpEmbeddedBtn.IsEnabled = true;
        ExportEmbeddedBtn.IsEnabled = true;
        EmbeddedDetailsText.Text = $"{vm.ObjectType}\nOffset: {vm.OffsetHex}  Length: {vm.SizeDisplay}\nStatus: {vm.ValidationStatus}\n{vm.Description}";
        EmbeddedPreviewImg.Visibility = Visibility.Collapsed;
        if (vm.Info.FormatName is "JPEG" or "PNG" or "GIF" && vm.Info.PreviewBytes is { Length: > 0 })
        {
            var img = await UiHelpers.LoadImageFromBytesAsync(vm.Info.PreviewBytes);
            if (img is not null)
            {
                EmbeddedPreviewImg.Source = img;
                EmbeddedPreviewImg.Visibility = Visibility.Visible;
            }
        }
    }

    private void OnJumpEmbeddedClick(object sender, RoutedEventArgs e)
    {
        if (_selectedEmbedded is not null)
            _workspace.JumpToBinaryOffset(_selectedEmbedded.StartOffset, Math.Max(1, _selectedEmbedded.Length));
    }

    private async void OnExportEmbeddedClick(object sender, RoutedEventArgs e)
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null || _selectedEmbedded is null) return;
        string ext = _selectedEmbedded.FormatName.ToLowerInvariant() switch
        {
            "jpeg" => ".jpg",
            "png" => ".png",
            "pdf" => ".pdf",
            "zip" => ".zip",
            "gif" => ".gif",
            "xmp" => ".xmp",
            "icc" => ".icc",
            _ => ".bin"
        };
        var outPath = await UiHelpers.PickSaveFileAsync($"embedded_0x{_selectedEmbedded.StartOffset:X}", _selectedEmbedded.FormatName, ext);
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var len = (int)Math.Clamp(_selectedEmbedded.Length, 1, Math.Min(32 * 1024 * 1024, tab.BinarySource.Length - _selectedEmbedded.StartOffset));
        await File.WriteAllBytesAsync(outPath, tab.BinarySource.ReadBytes(_selectedEmbedded.StartOffset, len));
    }

    private void OnJumpAppendedClick(object sender, RoutedEventArgs e)
    {
        if (_workspace.ActiveTab?.Report?.AppendedData is { } app)
            _workspace.JumpToBinaryOffset(app.StartOffset, app.Length);
    }

    private async void OnExportAppendedClick(object sender, RoutedEventArgs e)
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null || tab.Report?.AppendedData is not { } app) return;
        var outPath = await UiHelpers.PickSaveFileAsync($"appended_0x{app.StartOffset:X}", "Binary", ".bin");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var bytes = tab.BinarySource.ReadBytes(app.StartOffset, (int)Math.Min(app.Length, 64 * 1024 * 1024));
        await File.WriteAllBytesAsync(outPath, bytes);
    }

    private void OnStringFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        ApplyStringFilter();
    }

    private void ApplyStringFilter()
    {
        var strings = _workspace.ActiveTab?.Report?.ExtractedStrings ?? [];
        string q = StringSearchBox.Text?.Trim() ?? "";
        var pat = StringPatternCombo.SelectedIndex switch
        {
            1 => (StringPatternKind?)StringPatternKind.Url,
            2 => StringPatternKind.Email,
            3 => StringPatternKind.FilePath,
            4 => StringPatternKind.Date,
            5 => StringPatternKind.Identifier,
            6 => StringPatternKind.Coordinate,
            _ => null
        };

        StringsListView.ItemsSource = strings
            .Where(s => (!pat.HasValue || s.PatternKind == pat.Value) &&
                        (string.IsNullOrEmpty(q) || s.Value.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Take(3000)
            .Select(s => new StringRowVm(s, $"0x{s.ByteOffset:X8}", s.Encoding.ToString(), s.PatternKind, s.Value))
            .ToList();
    }

    private void OnStringClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StringRowVm vm)
            _workspace.JumpToBinaryOffset(vm.Info.ByteOffset, vm.Info.ByteLength);
    }

    private async void OnEntropyWindowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        if (EntropyWindowCombo.SelectedItem is ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out int ws))
        {
            _workspace.Settings.EntropyWindowSize = ws;
            if (_workspace.ActiveTab?.Report?.IsDeepScanCompleted == true)
                await _workspace.RunDeepScanOnActiveTabAsync();
        }
    }

    private void OnEntropyZoomChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_initialized) return;
        RenderEntropyWindow();
    }

    private void RenderEntropyWindow()
    {
        if (!_initialized) return;
        var ent = _workspace.ActiveTab?.Report?.Entropy;
        if (ent is null) return;
        double start = (EntropyPanSlider?.Value ?? 0) / 100.0;
        double span = (EntropyZoomSlider?.Value ?? 100) / 100.0;
        EntropyGraph.Render(ent.Windows, _theme, start, Math.Min(1.0, start + span));
    }

    private async void OnImageRenderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        await RenderSelectedImageModeAsync();
    }

    private async Task RenderSelectedImageModeAsync()
    {
        if (!_initialized) return;
        var r = _workspace.ActiveTab?.Report;
        if (r is null || !r.Identity.DetectedFormat.SupportsImageForensics || ImageModeCombo.SelectedItem is not ComboBoxItem modeItem)
            return;

        var mode = Enum.Parse<ImageViewMode>(modeItem.Tag?.ToString() ?? "Original");
        int ch = BitChannelCombo.SelectedItem is ComboBoxItem c ? int.Parse(c.Tag?.ToString() ?? "0") : 0;
        int bit = BitPlaneCombo.SelectedItem is ComboBoxItem b ? int.Parse(b.Tag?.ToString() ?? "0") : 0;

        bool isBit = mode == ImageViewMode.BitPlane;
        BitChannelCombo.IsEnabled = isBit;
        BitPlaneCombo.IsEnabled = isBit;

        _currentRenderedPng = await Task.Run(() => ImageTransformService.RenderViewPng(r.Identity.FilePath, mode, ch, bit));
        if (_currentRenderedPng.Length > 0)
        {
            _currentSkBitmap?.Dispose();
            _currentSkBitmap = SkiaSharp.SKBitmap.Decode(_currentRenderedPng);
            ForensicImageCanvas.Source = await UiHelpers.LoadImageFromBytesAsync(_currentRenderedPng);
        }
    }

    private void OnZoomActualChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        ForensicImageCanvas.Stretch = ZoomActualToggle.IsChecked == true ? Stretch.None : Stretch.Uniform;
    }

    private void OnImagePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_currentSkBitmap is null || ForensicImageCanvas.ActualWidth <= 0 || ForensicImageCanvas.ActualHeight <= 0) return;
        var pt = e.GetCurrentPoint(ForensicImageCanvas).Position;
        int px = Math.Clamp((int)(pt.X / ForensicImageCanvas.ActualWidth * _currentSkBitmap.Width), 0, _currentSkBitmap.Width - 1);
        int py = Math.Clamp((int)(pt.Y / ForensicImageCanvas.ActualHeight * _currentSkBitmap.Height), 0, _currentSkBitmap.Height - 1);
        var color = _currentSkBitmap.GetPixel(px, py);
        PixelInspectorText.Text = $"Pixel ({px}, {py})  |  RGB({color.Red}, {color.Green}, {color.Blue})  |  #{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
    }

    private async void OnExportImageViewClick(object sender, RoutedEventArgs e)
    {
        if (_currentRenderedPng.Length == 0) return;
        var path = await UiHelpers.PickSaveFileAsync("image_analysis_view", "PNG Image", ".png");
        if (!string.IsNullOrWhiteSpace(path))
            await File.WriteAllBytesAsync(path, _currentRenderedPng);
    }

    private async void OnExportWorkflowClick(object sender, RoutedEventArgs e)
    {
        var json = _workspace.ActiveTab?.Report?.AiMetadata?.RawWorkflowJson;
        if (string.IsNullOrWhiteSpace(json)) return;
        var path = await UiHelpers.PickSaveFileAsync("ai_workflow", "JSON", ".json");
        if (!string.IsNullOrWhiteSpace(path))
            await File.WriteAllTextAsync(path, json);
    }
}
