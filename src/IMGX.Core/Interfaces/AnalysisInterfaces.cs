using IMGX.Core.Enums;
using IMGX.Core.Models;

namespace IMGX.Core.Interfaces;

public interface IBinaryDataSource : IDisposable
{
    string FilePath { get; }
    long Length { get; }
    int Read(long offset, Span<byte> destination);
    byte[] ReadBytes(long offset, int count);
}

public interface IBinaryReaderFactory
{
    IBinaryDataSource OpenReadOnly(string filePath);
}

public interface IFormatDetector
{
    FileIdentity InspectIdentity(string filePath, IBinaryDataSource dataSource);
    FormatDescriptor DetectFromBytes(ReadOnlySpan<byte> headerBytes, string? fileNameHint = null);
}

public interface IMetadataProvider
{
    string ProviderName { get; }
    string? Version { get; }
    bool IsAvailable { get; }
    Task<IReadOnlyList<MetadataField>> ExtractAsync(
        string filePath,
        FormatDescriptor format,
        IBinaryDataSource dataSource,
        CancellationToken cancellationToken);
}

public interface IStructureParser
{
    bool CanParse(FormatDescriptor format);
    Task<(IReadOnlyList<StructureNode> Nodes, IReadOnlyList<ValidationFinding> Validations, IReadOnlyList<ContentBreakdownSegment> Breakdown)>
        ParseAsync(IBinaryDataSource dataSource, FormatDescriptor format, CancellationToken cancellationToken);
}

public interface IDeepScanner
{
    Task<IReadOnlyList<EmbeddedObjectInfo>> DetectEmbeddedObjectsAsync(
        IBinaryDataSource dataSource,
        FormatDescriptor format,
        CancellationToken cancellationToken);

    Task<AppendedDataInfo?> DetectAppendedDataAsync(
        IBinaryDataSource dataSource,
        FormatDescriptor format,
        IReadOnlyList<StructureNode> structureNodes,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ExtractedStringInfo>> ExtractStringsAsync(
        IBinaryDataSource dataSource,
        int minLength,
        CancellationToken cancellationToken);

    Task<EntropyAnalysisResult> AnalyzeEntropyAsync(
        IBinaryDataSource dataSource,
        int windowSize,
        CancellationToken cancellationToken);
}

public interface IHashCalculator
{
    Task<HashSummary> ComputeHashesAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken);
}

public interface IImageForensicsEngine
{
    bool CanAnalyze(FormatDescriptor format);
    Task<ImageForensicsSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        IReadOnlyList<MetadataField> metadata,
        CancellationToken cancellationToken);
}

public interface IDocumentAnalyzer
{
    bool CanAnalyze(FormatDescriptor format);
    Task<DocumentSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken);
}

public interface IMultimediaAnalyzer
{
    bool CanAnalyze(FormatDescriptor format);
    Task<MultimediaSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken);
}

public interface IPrivacyAnalyzer
{
    IReadOnlyList<SensitiveFinding> DetectSensitiveInformation(FileAnalysisReport report);
    PrivacyAssessment AssessPrivacy(FileAnalysisReport report, IReadOnlyList<SensitiveFinding> findings);
}

public interface IMetadataSanitizer
{
    Task<SanitizationResult> SanitizeAsync(
        string sourcePath,
        string outputPath,
        SanitizationOptions options,
        CancellationToken cancellationToken);
}

public interface IFileComparator
{
    Task<FileComparisonResult> CompareAsync(
        FileAnalysisReport left,
        FileAnalysisReport right,
        CancellationToken cancellationToken);
}

public interface IReportExporter
{
    ExportFormat Format { get; }
    Task ExportAsync(
        FileAnalysisReport report,
        string outputPath,
        bool excludeSensitiveFields,
        CancellationToken cancellationToken);
}

public interface IHistoryRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task RecordAsync(FileAnalysisReport report, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<HistoryEntry>> QueryAsync(string? search = null, bool pinnedOnly = false, int limit = 200, CancellationToken cancellationToken = default);
    Task SetPinnedAsync(long id, bool pinned, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
    Task ClearAllAsync(CancellationToken cancellationToken = default);
}

public interface ISettingsRepository
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<AppSettings> ResetAsync(CancellationToken cancellationToken = default);
}

public interface IExternalToolLocator
{
    string? ExifToolPath { get; }
    string? ExifToolVersion { get; }
    string? FfprobePath { get; }
    string? FfprobeVersion { get; }
    string? FfmpegPath { get; }
    void Refresh();
}

public interface IAnalysisOrchestrator
{
    Task<FileAnalysisReport> RunInitialAnalysisAsync(
        string filePath,
        bool computeHashes,
        IProgress<string>? statusProgress = null,
        CancellationToken cancellationToken = default);

    Task RunDeepScanAsync(
        FileAnalysisReport report,
        int minStringLength,
        int entropyWindowSize,
        IProgress<(string Message, double? Percent)>? progress = null,
        CancellationToken cancellationToken = default);
}
