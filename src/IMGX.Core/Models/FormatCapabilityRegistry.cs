using IMGX.Core.Enums;

namespace IMGX.Core.Models;

public sealed record FormatDescriptor(
    string FormatId,
    string DisplayName,
    string MimeType,
    FileCategory Category,
    IReadOnlyList<string> KnownExtensions,
    AnalysisSupportLevel SupportLevel,
    bool SupportsMetadata,
    bool SupportsStructure,
    bool SupportsPreview,
    bool SupportsSanitization,
    bool SupportsImageForensics,
    bool SupportsMultimedia,
    bool SupportsDocumentAnalysis,
    string CapabilityNotes);

public static class FormatCapabilityRegistry
{
    private static readonly IReadOnlyList<FormatDescriptor> AllFormats =
    [
        // Images
        new("JPEG", "JPEG Image", "image/jpeg", FileCategory.Image, [".jpg", ".jpeg", ".jpe", ".jfif"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "Full EXIF/XMP/IPTC/ICC, marker structure, ELA, channels, lossless sanitization."),
        new("PNG", "PNG Image", "image/png", FileCategory.Image, [".png"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "Full chunk tree, textual/iTXt/AI chunks, channels, bit-planes, chunk sanitization."),
        new("WEBP", "WebP Image", "image/webp", FileCategory.Image, [".webp"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "RIFF chunk structure, EXIF/XMP/ICCP chunks, pixel channels."),
        new("HEIC", "HEIC Image", "image/heic", FileCategory.Image, [".heic", ".heif", ".hif"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "ISO BMFF box structure, ExifTool metadata & sanitization."),
        new("AVIF", "AVIF Image", "image/avif", FileCategory.Image, [".avif"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, true, true, false, false, "ISO BMFF box structure and metadata extraction."),
        new("TIFF", "TIFF Image", "image/tiff", FileCategory.Image, [".tif", ".tiff"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "IFD directory parsing, EXIF/XMP/IPTC/ICC, channels."),
        new("BMP", "Bitmap Image", "image/bmp", FileCategory.Image, [".bmp", ".dib"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, true, false, false, "DIB header inspection, pixel channels and bit-planes."),
        new("GIF", "GIF Image", "image/gif", FileCategory.Image, [".gif"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "GIF87a/89a block parsing, comment/application extensions, channels."),
        new("SVG", "SVG Vector", "image/svg+xml", FileCategory.Image, [".svg"], AnalysisSupportLevel.MetadataAndStructure, true, false, true, true, false, false, true, "XML metadata & embedded script detection; rendered safely without script execution."),
        new("ICO", "Windows Icon", "image/x-icon", FileCategory.Image, [".ico", ".cur"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, true, false, false, "ICONDIR directory entries and embedded PNG/BMP inspection."),
        new("DNG", "Adobe DNG RAW", "image/x-adobe-dng", FileCategory.Image, [".dng"], AnalysisSupportLevel.Full, true, true, true, true, true, false, false, "TIFF/IFD structure, camera EXIF/MakerNotes, embedded preview."),
        new("CR2", "Canon CR2 RAW", "image/x-canon-cr2", FileCategory.Image, [".cr2"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, false, false, false, "TIFF/IFD structure and Canon MakerNotes via ExifTool."),
        new("CR3", "Canon CR3 RAW", "image/x-canon-cr3", FileCategory.Image, [".cr3"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, false, false, false, "ISO BMFF box structure and Canon metadata via ExifTool."),
        new("NEF", "Nikon NEF RAW", "image/x-nikon-nef", FileCategory.Image, [".nef"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, false, false, false, "TIFF/IFD structure and Nikon MakerNotes via ExifTool."),
        new("ARW", "Sony ARW RAW", "image/x-sony-arw", FileCategory.Image, [".arw"], AnalysisSupportLevel.MetadataAndStructure, true, true, true, false, false, false, false, "TIFF/IFD structure and Sony MakerNotes via ExifTool."),
        new("ORF", "Olympus ORF RAW", "image/x-olympus-orf", FileCategory.Image, [".orf"], AnalysisSupportLevel.MetadataAndStructure, true, true, false, false, false, false, false, "TIFF-based RAW metadata via ExifTool."),
        new("RAF", "Fujifilm RAF RAW", "image/x-fuji-raf", FileCategory.Image, [".raf"], AnalysisSupportLevel.MetadataOnly, true, false, false, false, false, false, false, "Fuji RAF metadata via ExifTool and binary inspection."),
        new("RW2", "Panasonic RW2 RAW", "image/x-panasonic-rw2", FileCategory.Image, [".rw2"], AnalysisSupportLevel.MetadataAndStructure, true, true, false, false, false, false, false, "TIFF-based RAW metadata via ExifTool."),

        // Video
        new("MP4", "MP4 Video", "video/mp4", FileCategory.Video, [".mp4", ".m4v"], AnalysisSupportLevel.Full, true, true, true, true, false, true, false, "ISO BMFF box structure, FFprobe stream/HDR/GPS/chapters, ExifTool metadata."),
        new("MOV", "QuickTime Movie", "video/quicktime", FileCategory.Video, [".mov"], AnalysisSupportLevel.Full, true, true, true, true, false, true, false, "QuickTime atom tree, FFprobe streams & device tags, ExifTool metadata."),
        new("AVI", "AVI Video", "video/x-msvideo", FileCategory.Video, [".avi"], AnalysisSupportLevel.Full, true, true, false, true, false, true, false, "RIFF chunk structure and FFprobe stream analysis."),
        new("MKV", "Matroska Video", "video/x-matroska", FileCategory.Video, [".mkv"], AnalysisSupportLevel.MetadataAndStructure, true, false, false, true, false, true, false, "FFprobe stream, chapter, attachment and tag analysis."),
        new("WEBM", "WebM Video", "video/webm", FileCategory.Video, [".webm"], AnalysisSupportLevel.MetadataAndStructure, true, false, false, true, false, true, false, "FFprobe stream and container tag analysis."),
        new("MPEG", "MPEG Video", "video/mpeg", FileCategory.Video, [".mpg", ".mpeg"], AnalysisSupportLevel.MetadataOnly, true, false, false, false, false, true, false, "FFprobe stream analysis and binary inspection."),
        new("WMV", "Windows Media Video", "video/x-ms-wmv", FileCategory.Video, [".wmv"], AnalysisSupportLevel.MetadataOnly, true, false, false, false, false, true, false, "ASF metadata and FFprobe stream inspection."),

        // Audio
        new("MP3", "MP3 Audio", "audio/mpeg", FileCategory.Audio, [".mp3"], AnalysisSupportLevel.Full, true, false, true, true, false, true, false, "ID3v1/ID3v2 tags, artwork, waveform, FFprobe stream details."),
        new("WAV", "WAV Audio", "audio/wav", FileCategory.Audio, [".wav"], AnalysisSupportLevel.Full, true, true, true, true, false, true, false, "RIFF/WAVE chunks, BEXT/INFO metadata, waveform, FFprobe."),
        new("FLAC", "FLAC Audio", "audio/flac", FileCategory.Audio, [".flac"], AnalysisSupportLevel.Full, true, false, true, true, false, true, false, "Vorbis comments, artwork, waveform, FFprobe."),
        new("AAC", "AAC Audio", "audio/aac", FileCategory.Audio, [".aac"], AnalysisSupportLevel.MetadataOnly, true, false, true, false, false, true, false, "FFprobe stream analysis and binary inspection."),
        new("OGG", "Ogg Audio", "audio/ogg", FileCategory.Audio, [".ogg", ".oga", ".opus"], AnalysisSupportLevel.Full, true, false, true, true, false, true, false, "Vorbis/Opus comments, waveform, FFprobe."),
        new("M4A", "M4A Audio", "audio/mp4", FileCategory.Audio, [".m4a"], AnalysisSupportLevel.Full, true, true, true, true, false, true, false, "ISO BMFF box structure, iTunes/QuickTime tags, artwork, waveform."),

        // Documents
        new("PDF", "PDF Document", "application/pdf", FileCategory.Document, [".pdf"], AnalysisSupportLevel.Full, true, true, false, true, false, false, true, "PDF object structure, metadata, fonts, annotations, attachments, JS detection."),
        new("DOCX", "Word Document", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", FileCategory.Document, [".docx", ".docm"], AnalysisSupportLevel.Full, true, true, false, true, false, false, true, "Open XML & ZIP structure, comments, revisions, macros, embedded media."),
        new("XLSX", "Excel Workbook", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileCategory.Document, [".xlsx", ".xlsm"], AnalysisSupportLevel.Full, true, true, false, true, false, false, true, "Open XML & ZIP structure, hidden sheets, comments, external links, macros."),
        new("PPTX", "PowerPoint Presentation", "application/vnd.openxmlformats-officedocument.presentationml.presentation", FileCategory.Document, [".pptx", ".pptm"], AnalysisSupportLevel.Full, true, true, false, true, false, false, true, "Open XML & ZIP structure, speaker notes, comments, embedded media, macros."),
        new("ODT", "OpenDocument Text", "application/vnd.oasis.opendocument.text", FileCategory.Document, [".odt", ".ods", ".odp"], AnalysisSupportLevel.MetadataAndStructure, true, true, false, false, false, false, true, "ZIP container structure and ODF XML metadata inspection."),
        new("RTF", "Rich Text Format", "application/rtf", FileCategory.Document, [".rtf"], AnalysisSupportLevel.MetadataOnly, true, false, true, false, false, false, true, "RTF info group metadata and embedded object hex scanning."),
        new("TXT", "Plain Text", "text/plain", FileCategory.Text, [".txt", ".log", ".json", ".xml", ".csv", ".md"], AnalysisSupportLevel.BinaryOnly, false, false, true, false, false, false, true, "Text encoding inspection, strings, hashes, and raw binary view."),

        // Archives & Other
        new("ZIP", "ZIP Archive", "application/zip", FileCategory.Archive, [".zip"], AnalysisSupportLevel.MetadataAndStructure, true, true, false, false, false, false, true, "ZIP local headers, central directory, compression, comments, zip-bomb guards."),
        new("7Z", "7-Zip Archive", "application/x-7z-compressed", FileCategory.Archive, [".7z"], AnalysisSupportLevel.BinaryOnly, false, false, false, false, false, false, false, "Signature detection, hashes, entropy, strings, binary viewer."),
        new("UNKNOWN", "Binary / Unknown", "application/octet-stream", FileCategory.Unknown, [], AnalysisSupportLevel.BinaryOnly, false, false, false, false, false, false, false, "Full binary inspection, hashes, entropy, strings, and embedded object carving.")
    ];

    private static readonly Dictionary<string, FormatDescriptor> ById =
        AllFormats.ToDictionary(f => f.FormatId, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<FormatDescriptor> GetAll() => AllFormats;

    public static FormatDescriptor GetById(string? formatId)
    {
        if (!string.IsNullOrWhiteSpace(formatId) && ById.TryGetValue(formatId, out var desc))
            return desc;
        return ById["UNKNOWN"];
    }

    public static FormatDescriptor? FindByExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return null;
        var norm = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
        return AllFormats.FirstOrDefault(f => f.KnownExtensions.Contains(norm));
    }
}
