using IMGX.Core.Enums;

namespace IMGX.Core.Models;

public sealed class FileIdentity
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public required string Extension { get; init; }
    public long FileSize { get; init; }
    public required FormatDescriptor DetectedFormat { get; init; }
    public FormatDescriptor? ExtensionFormat { get; init; }
    public bool ExtensionMatchesSignature { get; init; }
    public DateTimeOffset? FileSystemCreatedUtc { get; init; }
    public DateTimeOffset? FileSystemModifiedUtc { get; init; }
    public DateTimeOffset? FileSystemAccessedUtc { get; init; }
    public bool IsReadOnly { get; init; }
    public bool IsSymLinkOrReparsePoint { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class HashSummary
{
    public string Md5 { get; init; } = string.Empty;
    public string Sha1 { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public string Sha512 { get; init; } = string.Empty;
    public string Crc32 { get; init; } = string.Empty;
    public string? AverageHash { get; init; }
    public string? DifferenceHash { get; init; }
    public string? PerceptualHash { get; init; }
    public long ElapsedMs { get; init; }
}

public sealed class MetadataField
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public required string RawValue { get; init; }
    public required string FormattedValue { get; init; }
    public required string Source { get; init; }
    public FindingConfidence Confidence { get; init; } = FindingConfidence.Confirmed;
    public long? ByteOffset { get; init; }
    public long? ByteLength { get; init; }
    public bool IsDuplicate { get; init; }
    public bool IsUnknownTag { get; init; }
    public bool IsSensitive { get; set; }
    public FindingSeverity Severity { get; set; } = FindingSeverity.Info;
}

public sealed class SensitiveFinding
{
    public required string Id { get; init; }
    public required PrivacyCategory Category { get; init; }
    public required string InformationType { get; init; }
    public required string DetectedValue { get; init; }
    public required string Source { get; init; }
    public FindingConfidence Confidence { get; init; }
    public FindingSeverity Severity { get; init; }
    public long? ByteOffset { get; init; }
    public long? ByteLength { get; init; }
    public required string PrivacyImplication { get; init; }
    public bool IsConfirmedMetadata { get; init; }
}

public sealed class GpsLocationData
{
    public bool HasAnyData => Latitude.HasValue && Longitude.HasValue;
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public double? AltitudeMeters { get; init; }
    public string? AltitudeRef { get; init; }
    public DateTimeOffset? GpsTimestampUtc { get; init; }
    public string? CoordinatePrecision { get; init; }
    public double? CameraDirectionDegrees { get; init; }
    public string? CameraDirectionRef { get; init; }
    public double? PositioningErrorMeters { get; init; }
    public double? MovementSpeed { get; init; }
    public string? MovementSpeedRef { get; init; }
    public string? ProcessingMethod { get; init; }
    public long? PrimaryByteOffset { get; init; }
    public IReadOnlyList<string> SourceTags { get; init; } = [];

    public string DecimalString =>
        HasAnyData ? $"{Latitude!.Value:F6}, {Longitude!.Value:F6}" : string.Empty;

    public string DmsString =>
        HasAnyData ? $"{FormatDms(Latitude!.Value, true)}  {FormatDms(Longitude!.Value, false)}" : string.Empty;

    private static string FormatDms(double decimalDegrees, bool isLatitude)
    {
        var hemi = isLatitude
            ? (decimalDegrees >= 0 ? "N" : "S")
            : (decimalDegrees >= 0 ? "E" : "W");
        var abs = Math.Abs(decimalDegrees);
        var deg = (int)Math.Floor(abs);
        var minFull = (abs - deg) * 60.0;
        var min = (int)Math.Floor(minFull);
        var sec = (minFull - min) * 60.0;
        return $"{deg}° {min:D2}' {sec:F2}\" {hemi}";
    }
}

public sealed class StructureNode
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public long StartOffset { get; init; }
    public long Length { get; init; }
    public long EndOffset => StartOffset + Math.Max(0, Length - 1);
    public ValidationStatus Status { get; init; } = ValidationStatus.Valid;
    public string? ValidationMessage { get; init; }
    public string ColorKey { get; init; } = "Header";
    public List<StructureNode> Children { get; init; } = [];
}

public sealed class EmbeddedObjectInfo
{
    public required string Id { get; init; }
    public required string ObjectType { get; init; }
    public required string FormatName { get; init; }
    public long StartOffset { get; init; }
    public long Length { get; init; }
    public FindingConfidence Confidence { get; init; }
    public ValidationStatus ValidationStatus { get; init; }
    public required string Description { get; init; }
    public byte[]? PreviewBytes { get; init; }
}

public sealed class AppendedDataInfo
{
    public long StartOffset { get; init; }
    public long Length { get; init; }
    public double Entropy { get; init; }
    public string? DetectedSignature { get; init; }
    public required string HexPreview { get; init; }
}

public sealed class ExtractedStringInfo
{
    public required string Value { get; init; }
    public StringEncodingKind Encoding { get; init; }
    public long ByteOffset { get; init; }
    public long ByteLength { get; init; }
    public StringPatternKind PatternKind { get; init; } = StringPatternKind.None;
}

public sealed record EntropyWindowPoint(long Offset, long Length, double Entropy, string Classification);

public sealed class EntropyAnalysisResult
{
    public int WindowSize { get; init; }
    public double OverallEntropy { get; init; }
    public IReadOnlyList<EntropyWindowPoint> Windows { get; init; } = [];
    public long[] ByteFrequencies { get; init; } = new long[256];
    public long NullByteCount { get; init; }
    public long PrintableAsciiCount { get; init; }
    public long TotalBytes { get; init; }
    public IReadOnlyList<string> RepeatingPatterns { get; init; } = [];
}

public sealed record ContentBreakdownSegment(string Label, long ByteCount, double Percentage, string ColorKey);

public sealed class ValidationFinding
{
    public required string Id { get; init; }
    public required string Code { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public ValidationStatus Status { get; init; }
    public long? ByteOffset { get; init; }
    public long? ByteLength { get; init; }
}

public sealed class AiMetadataInfo
{
    public bool HasAiMetadata { get; init; }
    public string? Software { get; init; }
    public string? PositivePrompt { get; init; }
    public string? NegativePrompt { get; init; }
    public string? ModelName { get; init; }
    public string? ModelHash { get; init; }
    public string? Seed { get; init; }
    public string? Sampler { get; init; }
    public string? Steps { get; init; }
    public string? CfgScale { get; init; }
    public string? Resolution { get; init; }
    public string? RawWorkflowJson { get; init; }
    public AiProvenanceStatus ProvenanceStatus { get; init; } = AiProvenanceStatus.UnknownOrigin;
    public string? C2PaSummary { get; init; }
    public long? ByteOffset { get; init; }
}

public sealed class PrivacyRuleEvaluation
{
    public required string RuleId { get; init; }
    public required PrivacyCategory Category { get; init; }
    public required PrivacyExposureLevel LevelContributed { get; init; }
    public required string Title { get; init; }
    public required string Explanation { get; init; }
    public IReadOnlyList<string> MatchedValues { get; init; } = [];
    public long? ByteOffset { get; init; }
}

public sealed class PrivacyAssessment
{
    public PrivacyExposureLevel OverallLevel { get; init; } = PrivacyExposureLevel.Minimal;
    public IReadOnlyList<PrivacyRuleEvaluation> TriggeredRules { get; init; } = [];
    public required string SummaryReason { get; init; }
}

public sealed class StegoIndicator
{
    public required string IndicatorName { get; init; }
    public required string Observation { get; init; }
    public FindingConfidence Confidence { get; init; } = FindingConfidence.Experimental;
    public string LimitationNote { get; init; } = "Statistical indicators do not prove hidden data or steganography.";
}

public sealed class ImageForensicsSummary
{
    public int Width { get; init; }
    public int Height { get; init; }
    public int BitsPerPixel { get; init; }
    public string ColorType { get; init; } = string.Empty;
    public bool HasAlpha { get; init; }
    public int? MetadataWidth { get; init; }
    public int? MetadataHeight { get; init; }
    public bool? DimensionsMatchMetadata { get; init; }
    public byte[]? EmbeddedThumbnailBytes { get; init; }
    public int? ThumbnailWidth { get; init; }
    public int? ThumbnailHeight { get; init; }
    public IReadOnlyList<string> JpegQuantizationSummaries { get; init; } = [];
    public int? EstimatedJpegQuality { get; init; }
    public int[] HistogramR { get; init; } = new int[256];
    public int[] HistogramG { get; init; } = new int[256];
    public int[] HistogramB { get; init; } = new int[256];
    public int[] HistogramLuma { get; init; } = new int[256];
    public IReadOnlyList<StegoIndicator> StegoIndicators { get; init; } = [];
}

public sealed class MediaStreamInfo
{
    public int Index { get; init; }
    public required string CodecType { get; init; }
    public required string CodecName { get; init; }
    public string? CodecLongName { get; init; }
    public string? Profile { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public string? FrameRate { get; init; }
    public int? SampleRate { get; init; }
    public int? Channels { get; init; }
    public int? BitDepth { get; init; }
    public long? Bitrate { get; init; }
    public string? ColorSpace { get; init; }
    public string? ColorRange { get; init; }
    public string? ColorTransfer { get; init; }
    public string? ColorPrimaries { get; init; }
    public int? Rotation { get; init; }
    public string? Language { get; init; }
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();
}

public sealed class MediaChapterInfo
{
    public long Id { get; init; }
    public double StartSeconds { get; init; }
    public double EndSeconds { get; init; }
    public string? Title { get; init; }
}

public sealed class MultimediaSummary
{
    public bool IsAvailable { get; init; }
    public string? UnavailableReason { get; init; }
    public string? ContainerFormat { get; init; }
    public string? ContainerLongName { get; init; }
    public TimeSpan? Duration { get; init; }
    public long? OverallBitrate { get; init; }
    public string? CreationTime { get; init; }
    public string? DeviceMake { get; init; }
    public string? DeviceModel { get; init; }
    public string? EncodingSoftware { get; init; }
    public string? HdrSummary { get; init; }
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? Comment { get; init; }
    public IReadOnlyList<MediaStreamInfo> Streams { get; init; } = [];
    public IReadOnlyList<MediaChapterInfo> Chapters { get; init; } = [];
    public IReadOnlyDictionary<string, string> FormatTags { get; init; } = new Dictionary<string, string>();
    public byte[]? AttachedArtworkBytes { get; init; }
    public string? AttachedArtworkMime { get; init; }
    public float[] WaveformPeaks { get; init; } = [];
}

public sealed class ArchiveEntrySummary
{
    public required string FullName { get; init; }
    public long CompressedSize { get; init; }
    public long UncompressedSize { get; init; }
    public string CompressionMethod { get; init; } = string.Empty;
    public DateTimeOffset? LastModifiedUtc { get; init; }
    public string? Crc32 { get; init; }
    public bool IsDirectory { get; init; }
    public bool IsEncrypted { get; init; }
    public bool HasPathTraversalRisk { get; init; }
    public string? DetectedNestedType { get; init; }
}

public sealed class DocumentSummary
{
    public required string DocumentKind { get; init; }
    public string? Author { get; init; }
    public string? LastModifiedBy { get; init; }
    public string? Organization { get; init; }
    public string? CreatorTool { get; init; }
    public string? Producer { get; init; }
    public DateTimeOffset? CreatedUtc { get; init; }
    public DateTimeOffset? ModifiedUtc { get; init; }
    public int? RevisionCount { get; init; }
    public int? PageOrSheetCount { get; init; }
    public int? PdfObjectCount { get; init; }
    public bool HasMacros { get; init; }
    public bool HasJavaScript { get; init; }
    public IReadOnlyList<string> Comments { get; init; } = [];
    public IReadOnlyList<string> TrackedChanges { get; init; } = [];
    public IReadOnlyList<string> HiddenSheets { get; init; } = [];
    public IReadOnlyList<string> SpeakerNotes { get; init; } = [];
    public IReadOnlyList<string> EmbeddedMediaNames { get; init; } = [];
    public IReadOnlyList<string> ExternalReferences { get; init; } = [];
    public IReadOnlyList<string> Relationships { get; init; } = [];
    public IReadOnlyList<string> EmbeddedFonts { get; init; } = [];
    public IReadOnlyList<string> Annotations { get; init; } = [];
    public IReadOnlyList<string> Attachments { get; init; } = [];
    public IReadOnlyList<string> FormFields { get; init; } = [];
    public IReadOnlyDictionary<string, string> CustomProperties { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<ArchiveEntrySummary> ArchiveEntries { get; init; } = [];
    public string? ArchiveComment { get; init; }
    public IReadOnlyList<string> SecurityWarnings { get; init; } = [];
}

public sealed class FileAnalysisReport
{
    public required string AnalysisId { get; init; }
    public DateTimeOffset AnalyzedAtUtc { get; set; }
    public long ScanDurationMs { get; set; }
    public required FileIdentity Identity { get; set; }
    public HashSummary? Hashes { get; set; }
    public List<MetadataField> Metadata { get; set; } = [];
    public List<SensitiveFinding> SensitiveFindings { get; set; } = [];
    public GpsLocationData? GpsLocation { get; set; }
    public List<StructureNode> StructureTree { get; set; } = [];
    public List<ContentBreakdownSegment> ContentBreakdown { get; set; } = [];
    public List<ValidationFinding> ValidationFindings { get; set; } = [];
    public List<EmbeddedObjectInfo> EmbeddedObjects { get; set; } = [];
    public AppendedDataInfo? AppendedData { get; set; }
    public List<ExtractedStringInfo> ExtractedStrings { get; set; } = [];
    public EntropyAnalysisResult? Entropy { get; set; }
    public AiMetadataInfo? AiMetadata { get; set; }
    public PrivacyAssessment? PrivacyAssessment { get; set; }
    public ImageForensicsSummary? ImageForensics { get; set; }
    public MultimediaSummary? Multimedia { get; set; }
    public DocumentSummary? Document { get; set; }
    public List<string> AnalysisLimitations { get; set; } = [];
    public Dictionary<string, string> EngineVersions { get; set; } = [];
    public bool IsDeepScanCompleted { get; set; }

    // Derived convenience fields for Overview
    public string? PrimaryCaptureTimestamp =>
        Metadata.FirstOrDefault(m => m.Name.Contains("DateTimeOriginal", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("CreateDate", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("MediaCreateDate", StringComparison.OrdinalIgnoreCase))?.FormattedValue;

    public string? DeviceManufacturer =>
        Metadata.FirstOrDefault(m => m.Name.Equals("Make", StringComparison.OrdinalIgnoreCase))?.FormattedValue;

    public string? DeviceModel =>
        Metadata.FirstOrDefault(m => m.Name.Equals("Model", StringComparison.OrdinalIgnoreCase))?.FormattedValue;

    public string? DetectedSoftware =>
        Metadata.FirstOrDefault(m => m.Name.Equals("Software", StringComparison.OrdinalIgnoreCase)
            || m.Name.Equals("CreatorTool", StringComparison.OrdinalIgnoreCase)
            || m.Name.Equals("Producer", StringComparison.OrdinalIgnoreCase)
            || m.Name.Equals("Encoder", StringComparison.OrdinalIgnoreCase))?.FormattedValue;
}
