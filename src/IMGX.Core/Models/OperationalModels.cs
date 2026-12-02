using IMGX.Core.Enums;

namespace IMGX.Core.Models;

public sealed class SanitizationOptions
{
    public bool RemoveGps { get; init; } = true;
    public bool RemoveDeviceInfo { get; init; } = true;
    public bool RemoveAuthorInfo { get; init; } = true;
    public bool RemoveTimestamps { get; init; } = false;
    public bool RemoveSoftwareInfo { get; init; } = false;
    public bool RemoveEmbeddedThumbnails { get; init; } = true;
    public bool RemoveDocumentProperties { get; init; } = true;
    public bool RemoveAllRemovableMetadata { get; init; } = false;
    public bool PreserveColorProfile { get; init; } = true;
    public bool PreserveOrientation { get; init; } = true;
    public IReadOnlyList<string> SpecificTagNames { get; init; } = [];
}

public sealed class SanitizationResult
{
    public bool Success { get; init; }
    public required string SourcePath { get; init; }
    public required string OutputPath { get; init; }
    public string? ErrorMessage { get; init; }
    public bool UsedLosslessMethod { get; init; }
    public bool RequiredReencoding { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public int BeforeMetadataCount { get; init; }
    public int AfterMetadataCount { get; init; }
    public IReadOnlyList<MetadataField> RemovedFields { get; init; } = [];
    public IReadOnlyList<MetadataField> RemainingFields { get; init; } = [];
    public IReadOnlyList<string> UnremovableReasons { get; init; } = [];
    public string VerificationScopeNote { get; init; } = string.Empty;
}

public sealed class MetadataDiffEntry
{
    public required string Key { get; init; }
    public required string Group { get; init; }
    public string? LeftValue { get; init; }
    public string? RightValue { get; init; }
    public CompareChangeKind ChangeKind { get; init; }
}

public sealed class BinaryDiffRegion
{
    public long StartOffset { get; init; }
    public long Length { get; init; }
    public string LeftHexPreview { get; init; } = string.Empty;
    public string RightHexPreview { get; init; } = string.Empty;
}

public sealed class FileComparisonResult
{
    public required FileAnalysisReport LeftReport { get; init; }
    public required FileAnalysisReport RightReport { get; init; }
    public bool ExactBinaryMatch { get; init; }
    public long DifferingByteCount { get; init; }
    public double? ImageVisualSimilarityPercent { get; init; }
    public int? HammingDistancePerceptual { get; init; }
    public IReadOnlyList<MetadataDiffEntry> MetadataDiffs { get; init; } = [];
    public IReadOnlyList<BinaryDiffRegion> BinaryDiffRegions { get; init; } = [];
    public IReadOnlyList<string> StructureSummaryDiffs { get; init; } = [];
}

public sealed class BatchItemResult
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public required string DetectedFormat { get; init; }
    public long FileSize { get; init; }
    public int MetadataCount { get; init; }
    public bool HasGps { get; init; }
    public PrivacyExposureLevel PrivacyExposure { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public string? PerceptualHash { get; init; }
    public string Status { get; init; } = "Completed";
    public string? ErrorMessage { get; init; }
    public bool IsDuplicateOfAnother { get; set; }
    public string? DuplicateGroupId { get; set; }
}

public sealed class HistoryEntry
{
    public long Id { get; init; }
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public required string DetectedFormat { get; init; }
    public long FileSize { get; init; }
    public string? Sha256 { get; init; }
    public DateTimeOffset AnalyzedAtUtc { get; init; }
    public int MetadataCount { get; init; }
    public PrivacyExposureLevel PrivacyExposure { get; init; }
    public bool HasGpsFlag { get; init; }
    public bool IsPinned { get; init; }
    public string? NonSensitiveSummaryJson { get; init; }
    public bool FileExistsOnDisk => File.Exists(FilePath);
}

public sealed class AppSettings
{
    // Appearance
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;
    public string AccentHex { get; set; } = "#528BFF";
    public InterfaceDensity Density { get; set; } = InterfaceDensity.Compact;
    public bool ReducedAnimations { get; set; } = false;
    public double BaseFontSize { get; set; } = 13.0;

    // Analysis
    public bool AutoDeepScanOnOpen { get; set; } = false;
    public bool AutoCalculateHashesOnOpen { get; set; } = true;
    public int MaxWorkerThreads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);
    public long MaxDeepScanSizeMb { get; set; } = 512;
    public int MinStringLength { get; set; } = 5;
    public int EntropyWindowSize { get; set; } = 1024;
    public int HexBytesPerRow { get; set; } = 16;

    // Privacy
    public bool SaveHistory { get; set; } = true;
    public bool PrivateSessionMode { get; set; } = false;
    public bool AllowOnlineMapTiles { get; set; } = false;
    public bool AllowReverseGeocoding { get; set; } = false;
    public bool CleanTempFilesOnExit { get; set; } = true;

    // Integration
    public bool ExplorerContextMenuEnabled { get; set; } = false;

    // Export
    public ExportFormat DefaultExportFormat { get; set; } = ExportFormat.Json;
    public string DefaultExportDirectory { get; set; } =
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    public bool ExcludeSensitiveFieldsByDefault { get; set; } = false;
}
