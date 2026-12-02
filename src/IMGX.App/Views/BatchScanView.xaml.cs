using System.Collections.Concurrent;
using System.Text;
using IMGX.App.Services;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IMGX.App.Views;

public sealed record BatchRowVm(BatchItemResult Item, string SizeDisplay, string GpsDisplay, string StatusDisplay, Brush PrivacyBrush);

public sealed partial class BatchScanView : UserControl
{
    public static string? PendingFolderPath { get; set; }

    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private readonly IAnalysisOrchestrator _orchestrator;
    private readonly IMetadataSanitizer _sanitizer;
    private readonly List<BatchItemResult> _allResults = [];
    private CancellationTokenSource? _cts;
    private volatile bool _paused;
    private bool _initialized;

    public BatchScanView(AppWorkspaceService workspace, ThemeService theme, IAnalysisOrchestrator orchestrator, IMetadataSanitizer sanitizer)
    {
        _workspace = workspace;
        _theme = theme;
        _orchestrator = orchestrator;
        _sanitizer = sanitizer;
        InitializeComponent();
        _initialized = true;
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(ApplyFilter);
        Loaded += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(PendingFolderPath))
            {
                FolderPathBox.Text = PendingFolderPath;
                PendingFolderPath = null;
            }
        };
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var f = await UiHelpers.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(f)) FolderPathBox.Text = f;
    }

    private async void OnStartClick(object sender, RoutedEventArgs e)
    {
        var root = FolderPathBox.Text?.Trim();
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _paused = false;
        _allResults.Clear();
        BatchListView.ItemsSource = null;

        StartBtn.IsEnabled = false;
        PauseBtn.IsEnabled = true;
        CancelBtn.IsEnabled = true;
        PauseBtn.Content = "Pause";
        BatchStatusText.Text = "Enumerating files (skipping junctions/symlinks)...";

        try
        {
            var extFilters = (ExtFilterBox.Text ?? "")
                .Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().TrimStart('*').ToLowerInvariant())
                .Where(x => !string.IsNullOrEmpty(x))
                .ToHashSet();

            var files = EnumerateFilesSafely(root, RecursiveCheck.IsChecked == true, extFilters, ct);
            int total = files.Count;
            int done = 0;
            var bag = new ConcurrentBag<BatchItemResult>();

            using var sem = new SemaphoreSlim(Math.Clamp(_workspace.Settings.MaxWorkerThreads, 1, 16));
            var tasks = files.Select(async file =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    while (_paused) await Task.Delay(150, ct);
                    ct.ThrowIfCancellationRequested();

                    BatchItemResult item;
                    try
                    {
                        var rep = await _orchestrator.RunInitialAnalysisAsync(file, computeHashes: true, null, ct);
                        item = new BatchItemResult
                        {
                            FilePath = file,
                            FileName = rep.Identity.FileName,
                            DetectedFormat = rep.Identity.DetectedFormat.FormatId,
                            FileSize = rep.Identity.FileSize,
                            MetadataCount = rep.Metadata.Count,
                            HasGps = rep.GpsLocation?.HasAnyData == true,
                            PrivacyExposure = rep.PrivacyAssessment?.OverallLevel ?? PrivacyExposureLevel.Minimal,
                            Sha256 = rep.Hashes?.Sha256 ?? "",
                            PerceptualHash = rep.Hashes?.PerceptualHash,
                            Status = "OK"
                        };
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        item = new BatchItemResult
                        {
                            FilePath = file,
                            FileName = Path.GetFileName(file),
                            DetectedFormat = "ERR",
                            Status = "Error",
                            ErrorMessage = ex.Message
                        };
                    }

                    bag.Add(item);
                    int curr = Interlocked.Increment(ref done);
                    if (curr % 3 == 0 || curr == total)
                    {
                        DispatcherQueue.TryEnqueue(() =>
                        {
                            BatchProgressBar.Value = total > 0 ? curr * 100.0 / total : 100;
                            BatchStatusText.Text = $"Scanned {curr} / {total} files";
                        });
                    }
                }
                finally { sem.Release(); }
            });

            await Task.WhenAll(tasks);
            _allResults.AddRange(bag.OrderBy(r => r.FileName));

            // Detect SHA-256 duplicates
            var dupGroups = _allResults.Where(r => !string.IsNullOrEmpty(r.Sha256))
                .GroupBy(r => r.Sha256)
                .Where(g => g.Count() > 1);
            int gId = 1;
            foreach (var grp in dupGroups)
            {
                var id = $"DUP-{gId++}";
                foreach (var item in grp)
                {
                    item.IsDuplicateOfAnother = true;
                    item.DuplicateGroupId = id;
                }
            }

            ApplyFilter();
            BatchStatusText.Text = $"Completed: {_allResults.Count} files ({_allResults.Count(x => x.HasGps)} with GPS, {_allResults.Count(x => x.IsDuplicateOfAnother)} duplicate files)";
        }
        catch (OperationCanceledException)
        {
            BatchStatusText.Text = "Batch scan cancelled.";
        }
        finally
        {
            StartBtn.IsEnabled = true;
            PauseBtn.IsEnabled = false;
            CancelBtn.IsEnabled = false;
        }
    }

    private static List<string> EnumerateFilesSafely(string root, bool recursive, HashSet<string> extFilters, CancellationToken ct)
    {
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            try
            {
                var di = new DirectoryInfo(dir);
                // Do not follow symlinks or filesystem junctions
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                foreach (var f in di.EnumerateFiles())
                {
                    if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (extFilters.Count == 0 || extFilters.Contains(f.Extension.ToLowerInvariant()))
                        results.Add(f.FullName);
                }

                if (recursive)
                {
                    foreach (var sub in di.EnumerateDirectories())
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub.FullName);
                    }
                }
            }
            catch { }
        }
        return results;
    }

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        PauseBtn.Content = _paused ? "Resume" : "Pause";
        BatchStatusText.Text = _paused ? "Paused" : "Resuming...";
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (!_initialized) return;
        int idx = ResultFilterCombo.SelectedIndex;
        var filtered = _allResults.Where(r => idx switch
        {
            1 => r.HasGps,
            2 => r.PrivacyExposure >= PrivacyExposureLevel.Moderate,
            3 => r.IsDuplicateOfAnother,
            _ => true
        });

        BatchListView.ItemsSource = filtered.Select(r =>
        {
            var pb = r.PrivacyExposure switch
            {
                PrivacyExposureLevel.High => _theme.GetBrush(_theme.CurrentPalette.Error),
                PrivacyExposureLevel.Moderate => _theme.GetBrush(_theme.CurrentPalette.Warning),
                _ => _theme.GetBrush(_theme.CurrentPalette.Success)
            };
            return new BatchRowVm(
                r,
                UiHelpers.FormatBytes(r.FileSize),
                r.HasGps ? "GPS" : "-",
                r.IsDuplicateOfAnother ? r.DuplicateGroupId! : r.Status,
                pb);
        }).ToList();
    }

    private async void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BatchRowVm vm && File.Exists(vm.Item.FilePath))
            await _workspace.OpenFileAsync(vm.Item.FilePath);
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        if (_allResults.Count == 0) return;
        var path = await UiHelpers.PickSaveFileAsync("imgx_batch_scan", "CSV", ".csv");
        if (string.IsNullOrWhiteSpace(path)) return;
        var sb = new StringBuilder();
        sb.AppendLine("FileName,Path,Format,SizeBytes,MetadataCount,HasGps,PrivacyExposure,Sha256,DuplicateGroup,Status");
        foreach (var r in _allResults)
            sb.AppendLine($"\"{r.FileName}\",\"{r.FilePath}\",\"{r.DetectedFormat}\",{r.FileSize},{r.MetadataCount},{r.HasGps},{r.PrivacyExposure},\"{r.Sha256}\",\"{r.DuplicateGroupId ?? ""}\",\"{r.Status}\"");
        await File.WriteAllTextAsync(path, sb.ToString());
    }

    private async void OnBatchSanitizeClick(object sender, RoutedEventArgs e)
    {
        if (_allResults.Count == 0) return;
        var outDir = await UiHelpers.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(outDir)) return;

        int ok = 0;
        var opts = new SanitizationOptions();
        foreach (var r in _allResults)
        {
            var dst = Path.Combine(outDir, Path.GetFileNameWithoutExtension(r.FileName) + "_clean" + Path.GetExtension(r.FileName));
            var res = await _sanitizer.SanitizeAsync(r.FilePath, dst, opts, CancellationToken.None);
            if (res.Success) ok++;
        }
        BatchStatusText.Text = $"Batch sanitized {ok} / {_allResults.Count} files to {outDir}";
    }
}
