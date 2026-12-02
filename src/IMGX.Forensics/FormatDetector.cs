using System.IO.Compression;
using System.Text;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Forensics;

public sealed class FormatDetector : IFormatDetector
{
    public FileIdentity InspectIdentity(string filePath, IBinaryDataSource dataSource)
    {
        var fi = new FileInfo(filePath);
        var ext = fi.Extension;
        var extFormat = FormatCapabilityRegistry.FindByExtension(ext);

        var headerLen = (int)Math.Min(4096, dataSource.Length);
        var header = headerLen > 0 ? dataSource.ReadBytes(0, headerLen) : [];
        var detected = DetectFromBytes(header, filePath);

        // Refine ZIP-based Office / ODT containers safely without trusting extension alone
        if (detected.FormatId == "ZIP")
        {
            detected = RefineZipContainer(filePath, detected);
        }

        // Refine TIFF-based RAW camera formats when extension provides model family
        if (detected.FormatId == "TIFF" && extFormat is { FormatId: "DNG" or "CR2" or "NEF" or "ARW" or "ORF" or "RW2" })
        {
            detected = extFormat;
        }

        var extMatches = string.IsNullOrEmpty(ext)
            ? detected.FormatId == "UNKNOWN"
            : detected.KnownExtensions.Contains(ext.ToLowerInvariant());

        return new FileIdentity
        {
            FilePath = filePath,
            FileName = fi.Name,
            Extension = ext,
            FileSize = dataSource.Length,
            DetectedFormat = detected,
            ExtensionFormat = extFormat,
            ExtensionMatchesSignature = extMatches,
            FileSystemCreatedUtc = fi.CreationTimeUtc,
            FileSystemModifiedUtc = fi.LastWriteTimeUtc,
            FileSystemAccessedUtc = fi.LastAccessTimeUtc,
            IsReadOnly = fi.IsReadOnly,
            IsSymLinkOrReparsePoint = (fi.Attributes & FileAttributes.ReparsePoint) != 0
        };
    }

    public FormatDescriptor DetectFromBytes(ReadOnlySpan<byte> header, string? fileNameHint = null)
    {
        if (header.Length == 0)
            return FormatCapabilityRegistry.GetById("UNKNOWN");

        // JPEG: FF D8 FF
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return FormatCapabilityRegistry.GetById("JPEG");

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header.Length >= 8 &&
            header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
            header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
            return FormatCapabilityRegistry.GetById("PNG");

        // GIF87a / GIF89a
        if (header.Length >= 6 &&
            header[0] == 'G' && header[1] == 'I' && header[2] == 'F' &&
            header[3] == '8' && (header[4] == '7' || header[4] == '9') && header[5] == 'a')
            return FormatCapabilityRegistry.GetById("GIF");

        // BMP: BM
        if (header.Length >= 2 && header[0] == 'B' && header[1] == 'M')
            return FormatCapabilityRegistry.GetById("BMP");

        // ICO / CUR: 00 00 01 00 or 00 00 02 00
        if (header.Length >= 4 && header[0] == 0x00 && header[1] == 0x00 && (header[2] == 0x01 || header[2] == 0x02) && header[3] == 0x00)
            return FormatCapabilityRegistry.GetById("ICO");

        // RIFF containers: WebP / WAV / AVI
        if (header.Length >= 12 &&
            header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F')
        {
            var form = Encoding.ASCII.GetString(header.Slice(8, 4));
            return form switch
            {
                "WEBP" => FormatCapabilityRegistry.GetById("WEBP"),
                "WAVE" => FormatCapabilityRegistry.GetById("WAV"),
                "AVI " => FormatCapabilityRegistry.GetById("AVI"),
                _ => FormatCapabilityRegistry.GetById("UNKNOWN")
            };
        }

        // TIFF (II 2A 00 or MM 00 2A)
        if (header.Length >= 4 &&
            ((header[0] == 'I' && header[1] == 'I' && header[2] == 0x2A && header[3] == 0x00) ||
             (header[0] == 'M' && header[1] == 'M' && header[2] == 0x00 && header[3] == 0x2A)))
            return FormatCapabilityRegistry.GetById("TIFF");

        // ISO BMFF: ftyp at offset 4
        if (header.Length >= 12 &&
            header[4] == 'f' && header[5] == 't' && header[6] == 'y' && header[7] == 'p')
        {
            var brand = Encoding.ASCII.GetString(header.Slice(8, 4));
            return brand switch
            {
                "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1" => FormatCapabilityRegistry.GetById("HEIC"),
                "avif" or "avis" => FormatCapabilityRegistry.GetById("AVIF"),
                "crx " => FormatCapabilityRegistry.GetById("CR3"),
                "qt  " => FormatCapabilityRegistry.GetById("MOV"),
                "M4A " or "M4B " => FormatCapabilityRegistry.GetById("M4A"),
                "M4V " => FormatCapabilityRegistry.GetById("M4V"),
                _ => FormatCapabilityRegistry.GetById("MP4")
            };
        }

        // PDF: %PDF-
        if (header.Length >= 5 &&
            header[0] == '%' && header[1] == 'P' && header[2] == 'D' && header[3] == 'F' && header[4] == '-')
            return FormatCapabilityRegistry.GetById("PDF");

        // ZIP: PK 03 04 or PK 05 06 (empty zip)
        if (header.Length >= 4 &&
            header[0] == 'P' && header[1] == 'K' &&
            ((header[2] == 0x03 && header[3] == 0x04) || (header[2] == 0x05 && header[3] == 0x06)))
            return FormatCapabilityRegistry.GetById("ZIP");

        // 7Z: 37 7A BC AF 27 1C
        if (header.Length >= 6 &&
            header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC &&
            header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C)
            return FormatCapabilityRegistry.GetById("7Z");

        // MKV / WebM (EBML 1A 45 DF A3)
        if (header.Length >= 4 &&
            header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3)
        {
            var str = Encoding.ASCII.GetString(header[..Math.Min(header.Length, 128)]);
            if (str.Contains("webm", StringComparison.OrdinalIgnoreCase))
                return FormatCapabilityRegistry.GetById("WEBM");
            return FormatCapabilityRegistry.GetById("MKV");
        }

        // FLAC: fLaC
        if (header.Length >= 4 &&
            header[0] == 'f' && header[1] == 'L' && header[2] == 'a' && header[3] == 'C')
            return FormatCapabilityRegistry.GetById("FLAC");

        // OGG: OggS
        if (header.Length >= 4 &&
            header[0] == 'O' && header[1] == 'g' && header[2] == 'g' && header[3] == 'S')
            return FormatCapabilityRegistry.GetById("OGG");

        // MP3: ID3 or MPEG sync FF FB / FF F3 / FF F2
        if ((header.Length >= 3 && header[0] == 'I' && header[1] == 'D' && header[2] == '3') ||
            (header.Length >= 2 && header[0] == 0xFF && (header[1] & 0xE6) == 0xE2))
            return FormatCapabilityRegistry.GetById("MP3");

        // AAC ADTS: FF F1 / FF F9
        if (header.Length >= 2 && header[0] == 0xFF && (header[1] == 0xF1 || header[1] == 0xF9))
            return FormatCapabilityRegistry.GetById("AAC");

        // WMV / ASF: 30 26 B2 75 8E 66 CF 11
        if (header.Length >= 8 &&
            header[0] == 0x30 && header[1] == 0x26 && header[2] == 0xB2 && header[3] == 0x75 &&
            header[4] == 0x8E && header[5] == 0x66 && header[6] == 0xCF && header[7] == 0x11)
            return FormatCapabilityRegistry.GetById("WMV");

        // MPEG PS/TS: 00 00 01 BA / 00 00 01 B3
        if (header.Length >= 4 && header[0] == 0x00 && header[1] == 0x00 && header[2] == 0x01 && (header[3] == 0xBA || header[3] == 0xB3))
            return FormatCapabilityRegistry.GetById("MPEG");

        // Fujifilm RAF: FUJIFILMCCD-RAW
        if (header.Length >= 15 && Encoding.ASCII.GetString(header[..15]) == "FUJIFILMCCD-RAW")
            return FormatCapabilityRegistry.GetById("RAF");

        // RTF: {\rtf
        if (header.Length >= 5 && Encoding.ASCII.GetString(header[..5]) == @"{\rtf")
            return FormatCapabilityRegistry.GetById("RTF");

        // Text / SVG check
        if (IsLikelyText(header))
        {
            var headText = Encoding.UTF8.GetString(header[..Math.Min(header.Length, 1024)]);
            if (headText.Contains("<svg", StringComparison.OrdinalIgnoreCase))
                return FormatCapabilityRegistry.GetById("SVG");
            return FormatCapabilityRegistry.GetById("TXT");
        }

        _ = fileNameHint;
        return FormatCapabilityRegistry.GetById("UNKNOWN");
    }

    private static FormatDescriptor RefineZipContainer(string filePath, FormatDescriptor fallback)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
            var hasContentTypes = false;
            var hasWord = false;
            var hasExcel = false;
            var hasPpt = false;
            var hasOdt = false;

            foreach (var entry in zip.Entries.Take(200))
            {
                var name = entry.FullName;
                if (name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) hasContentTypes = true;
                if (name.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) hasWord = true;
                if (name.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) hasExcel = true;
                if (name.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase)) hasPpt = true;
                if (name.Equals("mimetype", StringComparison.OrdinalIgnoreCase)) hasOdt = true;
            }

            if (hasContentTypes)
            {
                if (hasWord) return FormatCapabilityRegistry.GetById("DOCX");
                if (hasExcel) return FormatCapabilityRegistry.GetById("XLSX");
                if (hasPpt) return FormatCapabilityRegistry.GetById("PPTX");
            }
            if (hasOdt)
                return FormatCapabilityRegistry.GetById("ODT");
        }
        catch
        {
            // Keep ZIP fallback on malformed zip
        }

        return fallback;
    }

    private static bool IsLikelyText(ReadOnlySpan<byte> sample)
    {
        if (sample.IsEmpty) return false;
        int start = 0;
        if (sample.Length >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
            start = 3;

        int controlCount = 0;
        for (int i = start; i < sample.Length; i++)
        {
            byte b = sample[i];
            if (b == 0) return false;
            if (b < 0x20 && b is not ((byte)'\r' or (byte)'\n' or (byte)'\t'))
                controlCount++;
        }

        return controlCount <= sample.Length * 0.02;
    }
}
