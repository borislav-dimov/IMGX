namespace IMGX.Core.Enums;

public enum FileCategory
{
    Image,
    Video,
    Audio,
    Document,
    Archive,
    Binary,
    Text,
    Unknown
}

public enum AnalysisSupportLevel
{
    Full,
    MetadataAndStructure,
    MetadataOnly,
    BinaryOnly
}

public enum FindingConfidence
{
    Confirmed,
    PatternBased,
    Unverified,
    Experimental
}

public enum FindingSeverity
{
    Info,
    Low,
    Moderate,
    High
}

public enum PrivacyExposureLevel
{
    Minimal = 0,
    Low = 1,
    Moderate = 2,
    High = 3
}

public enum PrivacyCategory
{
    Geographic,
    PersonalIdentifier,
    DeviceIdentifier,
    Timestamp,
    EmbeddedThumbnail,
    HiddenDocumentContent,
    FilePath,
    AiGenerationPrompt,
    Other
}

public enum ValidationStatus
{
    Valid,
    Warning,
    Malformed,
    Truncated,
    Unverified
}

public enum CompareChangeKind
{
    Identical,
    Added,
    Removed,
    Modified
}

public enum ThemePreference
{
    Dark,
    Light,
    System
}

public enum InterfaceDensity
{
    Compact,
    Standard
}

public enum ExportFormat
{
    Json,
    Csv,
    Txt,
    Html,
    Pdf
}

public enum WorkspaceSection
{
    Home,
    Overview,
    Metadata,
    Location,
    Binary,
    Structure,
    DeepScan,
    Privacy,
    Compare,
    BatchScan,
    History,
    Settings,
    About
}

public enum StringEncodingKind
{
    Ascii,
    Utf8,
    Utf16Le,
    Utf16Be
}

public enum StringPatternKind
{
    None,
    Url,
    Email,
    FilePath,
    Date,
    Identifier,
    Coordinate
}

public enum AiProvenanceStatus
{
    CryptographicallyVerified,
    UnverifiedClaim,
    KnownGenerationMetadata,
    UnknownOrigin
}
