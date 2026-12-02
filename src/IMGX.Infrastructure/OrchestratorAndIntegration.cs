using System.Diagnostics;
using IMGX.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using IMGX.Imaging;
using IMGX.Metadata;
using Microsoft.Win32;

namespace IMGX.Infrastructure;

public sealed class AnalysisOrchestrator : IAnalysisOrchestrator
{
    private readonly IBinaryReaderFactory _readerFactory;
    private readonly IFormatDetector _formatDetector;
    private readonly IEnumerable<IMetadataProvider> _metadataProviders;
    private readonly IStructureParser _structureParser;
    private readonly IDeepScanner _deepScanner;
    private readonly IHashCalculator _hashCalculator;
    private readonly IImageForensicsEngine _imageEngine;
    private readonly IDocumentAnalyzer _documentAnalyzer;
    private readonly IMultimediaAnalyzer _multimediaAnalyzer;
    private readonly IPrivacyAnalyzer _privacyAnalyzer;
    private readonly IExternalToolLocator _tools;

    public AnalysisOrchestrator(
        IBinaryReaderFactory readerFactory,
        IFormatDetector formatDetector,
        IEnumerable<IMetadataProvider> metadataProviders,
        IStructureParser structureParser,
        IDeepScanner deepScanner,
        IHashCalculator hashCalculator,
        IImageForensicsEngine imageEngine,
        IDocumentAnalyzer documentAnalyzer,
        IMultimediaAnalyzer multimediaAnalyzer,
        IPrivacyAnalyzer privacyAnalyzer,
        IExternalToolLocator tools)
    {
        _readerFactory = readerFactory;
        _formatDetector = formatDetector;
        _metadataProviders = metadataProviders;
        _structureParser = structureParser;
        _deepScanner = deepScanner;
        _hashCalculator = hashCalculator;
        _imageEngine = imageEngine;
        _documentAnalyzer = documentAnalyzer;
        _multimediaAnalyzer = multimediaAnalyzer;
        _privacyAnalyzer = privacyAnalyzer;
        _tools = tools;
    }

    public async Task<FileAnalysisReport> RunInitialAnalysisAsync(
        string filePath,
        bool computeHashes,
        IProgress<string>? statusProgress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        using var ds = _readerFactory.OpenReadOnly(filePath);

        statusProgress?.Report("Detecting file signature...");
        var identity = _formatDetector.InspectIdentity(filePath, ds);

        var report = new FileAnalysisReport
        {
            AnalysisId = Guid.NewGuid().ToString("N")[..12],
            AnalyzedAtUtc = DateTimeOffset.UtcNow,
            Identity = identity,
            EngineVersions = new Dictionary<string, string>
            {
                ["IMGX.Core"] = "1.0.0",
                ["ExifTool"] = _tools.ExifToolVersion ?? "Not installed",
                ["FFprobe"] = _tools.FfprobeVersion ?? "Not installed"
            }
        };

        if (!identity.ExtensionMatchesSignature && !string.IsNullOrEmpty(identity.Extension))
        {
            report.ValidationFindings.Add(new ValidationFinding
            {
                Id = "ext-mismatch",
                Code = "EXTENSION_MISMATCH",
                Title = "Extension Mismatch",
                Description = $"File extension '{identity.Extension}' does not match detected signature '{identity.DetectedFormat.DisplayName}'.",
                Status = ValidationStatus.Warning,
                ByteOffset = 0
            });
        }

        if (identity.FileSize == 0)
        {
            report.ValidationFindings.Add(new ValidationFinding
            {
                Id = "empty-file",
                Code = "EMPTY_FILE",
                Title = "Empty File (0 bytes)",
                Description = "File contains zero bytes.",
                Status = ValidationStatus.Truncated
            });
            report.PrivacyAssessment = _privacyAnalyzer.AssessPrivacy(report, []);
            report.ScanDurationMs = sw.ElapsedMilliseconds;
            return report;
        }

        // Metadata extraction
        statusProgress?.Report("Extracting metadata...");
        var mergedMeta = new List<MetadataField>();
        foreach (var provider in _metadataProviders.Where(p => p.IsAvailable))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var items = await provider.ExtractAsync(filePath, identity.DetectedFormat, ds, cancellationToken);
            mergedMeta.AddRange(items);
        }

        // Enrich ExifTool entries with byte offsets discovered by native binary parser when names match
        var nativeOffsets = mergedMeta
            .Where(m => m.Source.StartsWith("Native", StringComparison.Ordinal) && m.ByteOffset.HasValue)
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var finalMeta = new List<MetadataField>();
        var seenExifTool = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mergedMeta.Where(x => x.Source == "ExifTool"))
        {
            if (nativeOffsets.TryGetValue(m.Name, out var nat))
            {
                finalMeta.Add(new MetadataField
                {
                    Id = m.Id,
                    Name = m.Name,
                    Group = m.Group,
                    RawValue = m.RawValue,
                    FormattedValue = m.FormattedValue,
                    Source = m.Source,
                    Confidence = m.Confidence,
                    ByteOffset = nat.ByteOffset,
                    ByteLength = nat.ByteLength,
                    IsDuplicate = m.IsDuplicate,
                    IsUnknownTag = m.IsUnknownTag
                });
            }
            else
            {
                finalMeta.Add(m);
            }
            seenExifTool.Add($"{m.Group}:{m.Name}");
        }
        foreach (var m in mergedMeta.Where(x => x.Source != "ExifTool"))
        {
            if (!seenExifTool.Contains($"{m.Group}:{m.Name}") &&
                !finalMeta.Any(f => f.Name.Equals(m.Name, StringComparison.OrdinalIgnoreCase) && f.FormattedValue == m.FormattedValue))
            {
                finalMeta.Add(m);
            }
        }
        report.Metadata = finalMeta;

        // GPS & AI Metadata
        report.GpsLocation = GpsExtractor.Extract(report.Metadata);
        report.AiMetadata = AiMetadataParser.Parse(report.Metadata, ds);

        // Structure parsing
        if (_structureParser.CanParse(identity.DetectedFormat))
        {
            statusProgress?.Report("Parsing internal structure...");
            var (nodes, vals, breakdown) = await _structureParser.ParseAsync(ds, identity.DetectedFormat, cancellationToken);
            report.StructureTree = [.. nodes];
            report.ValidationFindings.AddRange(vals);
            report.ContentBreakdown = [.. breakdown];
        }
        else
        {
            report.ContentBreakdown = [new ContentBreakdownSegment("Unclassified", identity.FileSize, 100.0, "Unclassified")];
            report.AnalysisLimitations.Add($"Structural container parser is not available for {identity.DetectedFormat.DisplayName}; full binary inspection remains available.");
        }

        // Image / Document / Multimedia specialized analysis
        if (_imageEngine.CanAnalyze(identity.DetectedFormat))
        {
            statusProgress?.Report("Analyzing image pixels and histograms...");
            report.ImageForensics = await _imageEngine.AnalyzeAsync(filePath, identity.DetectedFormat, report.Metadata, cancellationToken);
            if (report.ImageForensics?.DimensionsMatchMetadata == false)
            {
                report.ValidationFindings.Add(new ValidationFinding
                {
                    Id = "dim-mismatch",
                    Code = "DIMENSION_MISMATCH",
                    Title = "Metadata Dimension Mismatch",
                    Description = $"Decoded dimensions ({report.ImageForensics.Width}x{report.ImageForensics.Height}) differ from declared metadata ({report.ImageForensics.MetadataWidth}x{report.ImageForensics.MetadataHeight}).",
                    Status = ValidationStatus.Warning
                });
            }
        }

        if (_documentAnalyzer.CanAnalyze(identity.DetectedFormat))
        {
            statusProgress?.Report("Analyzing document internals...");
            report.Document = await _documentAnalyzer.AnalyzeAsync(filePath, identity.DetectedFormat, cancellationToken);
            if (report.Document is not null)
            {
                foreach (var w in report.Document.SecurityWarnings)
                {
                    report.ValidationFindings.Add(new ValidationFinding
                    {
                        Id = $"doc-warn-{report.ValidationFindings.Count}",
                        Code = "DOC_WARNING",
                        Title = "Document Inspection Notice",
                        Description = w,
                        Status = ValidationStatus.Warning
                    });
                }
            }
        }

        if (_multimediaAnalyzer.CanAnalyze(identity.DetectedFormat))
        {
            statusProgress?.Report("Analyzing multimedia streams...");
            report.Multimedia = await _multimediaAnalyzer.AnalyzeAsync(filePath, identity.DetectedFormat, cancellationToken);
            if (report.Multimedia is { IsAvailable: false, UnavailableReason: not null })
                report.AnalysisLimitations.Add(report.Multimedia.UnavailableReason);
        }

        // Hashes + Perceptual Hashes
        if (computeHashes)
        {
            statusProgress?.Report("Computing cryptographic hashes...");
            var hashes = await _hashCalculator.ComputeHashesAsync(filePath, identity.DetectedFormat, cancellationToken);
            if (_imageEngine.CanAnalyze(identity.DetectedFormat))
            {
                var p = ImageForensicsEngine.ComputePerceptualHashes(filePath);
                if (p.HasValue)
                {
                    hashes = new HashSummary
                    {
                        Md5 = hashes.Md5,
                        Sha1 = hashes.Sha1,
                        Sha256 = hashes.Sha256,
                        Sha512 = hashes.Sha512,
                        Crc32 = hashes.Crc32,
                        AverageHash = p.Value.AverageHash,
                        DifferenceHash = p.Value.DifferenceHash,
                        PerceptualHash = p.Value.PerceptualHash,
                        ElapsedMs = hashes.ElapsedMs
                    };
                }
            }
            report.Hashes = hashes;
        }

        // Privacy assessment
        statusProgress?.Report("Evaluating privacy exposure...");
        report.SensitiveFindings = [.. _privacyAnalyzer.DetectSensitiveInformation(report)];
        report.PrivacyAssessment = _privacyAnalyzer.AssessPrivacy(report, report.SensitiveFindings);

        sw.Stop();
        report.ScanDurationMs = sw.ElapsedMilliseconds;
        statusProgress?.Report("Ready");
        return report;
    }

    public async Task RunDeepScanAsync(
        FileAnalysisReport report,
        int minStringLength,
        int entropyWindowSize,
        IProgress<(string Message, double? Percent)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var ds = _readerFactory.OpenReadOnly(report.Identity.FilePath);

        progress?.Report(("Carving embedded objects...", 20));
        var embedded = await _deepScanner.DetectEmbeddedObjectsAsync(ds, report.Identity.DetectedFormat, cancellationToken);
        report.EmbeddedObjects = [.. embedded];

        progress?.Report(("Checking for appended data...", 40));
        report.AppendedData = await _deepScanner.DetectAppendedDataAsync(ds, report.Identity.DetectedFormat, report.StructureTree, cancellationToken);

        progress?.Report(("Extracting ASCII & Unicode strings...", 65));
        var strings = await _deepScanner.ExtractStringsAsync(ds, minStringLength, cancellationToken);
        report.ExtractedStrings = [.. strings];

        progress?.Report(("Calculating sliding-window entropy & byte distribution...", 85));
        report.Entropy = await _deepScanner.AnalyzeEntropyAsync(ds, entropyWindowSize, cancellationToken);

        // Re-evaluate privacy with newly extracted string patterns
        report.SensitiveFindings = [.. _privacyAnalyzer.DetectSensitiveInformation(report)];
        report.PrivacyAssessment = _privacyAnalyzer.AssessPrivacy(report, report.SensitiveFindings);
        report.IsDeepScanCompleted = true;

        progress?.Report(("Deep scan complete", 100));
    }
}

public sealed class FileComparator : IFileComparator
{
    private readonly IBinaryReaderFactory _readerFactory;

    public FileComparator(IBinaryReaderFactory readerFactory) => _readerFactory = readerFactory;

    public Task<FileComparisonResult> CompareAsync(
        FileAnalysisReport left,
        FileAnalysisReport right,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var dsL = _readerFactory.OpenReadOnly(left.Identity.FilePath);
            using var dsR = _readerFactory.OpenReadOnly(right.Identity.FilePath);

            var (exact, diffBytes, regions) = BinaryDiffService.Compare(dsL, dsR, 250, cancellationToken);

            // Metadata diff
            var mapL = left.Metadata.GroupBy(m => $"{m.Group}:{m.Name}", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var mapR = right.Metadata.GroupBy(m => $"{m.Group}:{m.Name}", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var allKeys = mapL.Keys.Union(mapR.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k);
            var metaDiffs = new List<MetadataDiffEntry>();
            foreach (var k in allKeys)
            {
                bool hasL = mapL.TryGetValue(k, out var ml);
                bool hasR = mapR.TryGetValue(k, out var mr);
                var kind = (hasL, hasR) switch
                {
                    (true, false) => CompareChangeKind.Removed,
                    (false, true) => CompareChangeKind.Added,
                    (true, true) when ml!.FormattedValue == mr!.FormattedValue => CompareChangeKind.Identical,
                    _ => CompareChangeKind.Modified
                };

                metaDiffs.Add(new MetadataDiffEntry
                {
                    Key = ml?.Name ?? mr!.Name,
                    Group = ml?.Group ?? mr!.Group,
                    LeftValue = ml?.FormattedValue,
                    RightValue = mr?.FormattedValue,
                    ChangeKind = kind
                });
            }

            double? visualSim = null;
            int? hamming = null;
            if (left.Identity.DetectedFormat.SupportsImageForensics && right.Identity.DetectedFormat.SupportsImageForensics)
            {
                var (_, sim) = ImageTransformService.RenderPixelDiffPng(left.Identity.FilePath, right.Identity.FilePath);
                visualSim = sim;
                if (!string.IsNullOrEmpty(left.Hashes?.PerceptualHash) && !string.IsNullOrEmpty(right.Hashes?.PerceptualHash))
                    hamming = ImageForensicsEngine.HammingDistanceHex(left.Hashes.PerceptualHash, right.Hashes.PerceptualHash);
            }

            var structDiffs = new List<string>();
            if (left.StructureTree.Count != right.StructureTree.Count)
                structDiffs.Add($"Structure node count differs: {left.StructureTree.Count} vs {right.StructureTree.Count}");
            if (left.EmbeddedObjects.Count != right.EmbeddedObjects.Count)
                structDiffs.Add($"Embedded object count differs: {left.EmbeddedObjects.Count} vs {right.EmbeddedObjects.Count}");

            return new FileComparisonResult
            {
                LeftReport = left,
                RightReport = right,
                ExactBinaryMatch = exact,
                DifferingByteCount = diffBytes,
                ImageVisualSimilarityPercent = visualSim,
                HammingDistancePerceptual = hamming,
                MetadataDiffs = metaDiffs,
                BinaryDiffRegions = regions,
                StructureSummaryDiffs = structDiffs
            };
        }, cancellationToken);
    }
}

public static class ExplorerContextMenuService
{
    private const string KeyPath = @"Software\Classes\*\shell\IMGX";

    public static bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
            return k is not null;
        }
        catch { return false; }
    }

    public static void SetRegistered(bool enable, string executablePath)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (enable)
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            key.SetValue(null, "Inspect with IMGX");
            key.SetValue("Icon", executablePath);
            using var cmd = key.CreateSubKey("command");
            cmd.SetValue(null, $"\"{executablePath}\" \"%1\"");
        }
        else
        {
            Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
        }
    }
}
