using System.Text;
using System.Text.RegularExpressions;
using IMGX.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Forensics;

public sealed partial class DeepScanner : IDeepScanner
{
    private static readonly (string Name, string Format, byte[] Signature, int HeaderOffset)[] EmbeddedSignatures =
    [
        ("JPEG Image", "JPEG", [0xFF, 0xD8, 0xFF], 0),
        ("PNG Image", "PNG", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 0),
        ("PDF Document", "PDF", "%PDF-"u8.ToArray(), 0),
        ("ZIP Archive", "ZIP", [0x50, 0x4B, 0x03, 0x04], 0),
        ("GIF Image", "GIF", "GIF89a"u8.ToArray(), 0),
        ("XMP Packet", "XMP", "<?xpacket begin="u8.ToArray(), 0),
        ("ICC Profile", "ICC", "acsp"u8.ToArray(), 36)
    ];

    public Task<IReadOnlyList<EmbeddedObjectInfo>> DetectEmbeddedObjectsAsync(
        IBinaryDataSource dataSource,
        FormatDescriptor format,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var results = new List<EmbeddedObjectInfo>();
            if (dataSource.Length < 16) return (IReadOnlyList<EmbeddedObjectInfo>)results;

            int idx = 0;
            foreach (var sig in EmbeddedSignatures)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pattern = sig.Signature.Select(b => (byte?)b).ToArray();
                var matches = BinarySearchService.Search(
                    dataSource,
                    Convert.ToHexString(sig.Signature),
                    BinarySearchMode.HexPattern,
                    caseSensitive: true,
                    maxResults: 64,
                    cancellationToken: cancellationToken);

                foreach (var match in matches)
                {
                    long realStart = match.Offset - sig.HeaderOffset;
                    if (realStart <= 0) continue; // Ignore primary file header at 0

                    // Validate / estimate size
                    var (estLen, status, desc) = ValidateEmbeddedCandidate(dataSource, sig.Format, realStart, cancellationToken);
                    if (sig.Format == "JPEG" && estLen < 64) continue; // Filter accidental 3-byte FF D8 FF inside compressed entropy streams unless validated with EOI

                    int previewLen = (int)Math.Min(65536, Math.Min(estLen, dataSource.Length - realStart));
                    results.Add(new EmbeddedObjectInfo
                    {
                        Id = $"emb-{idx++}",
                        ObjectType = sig.Name,
                        FormatName = sig.Format,
                        StartOffset = realStart,
                        Length = estLen,
                        Confidence = status == ValidationStatus.Valid ? FindingConfidence.Confirmed : FindingConfidence.PatternBased,
                        ValidationStatus = status,
                        Description = desc,
                        PreviewBytes = previewLen > 0 ? dataSource.ReadBytes(realStart, previewLen) : null
                    });
                }
            }

            return (IReadOnlyList<EmbeddedObjectInfo>)results.OrderBy(r => r.StartOffset).ToList();
        }, cancellationToken);
    }

    private static (long Length, ValidationStatus Status, string Description) ValidateEmbeddedCandidate(
        IBinaryDataSource ds, string format, long start, CancellationToken ct)
    {
        long maxScan = Math.Min(ds.Length - start, 16 * 1024 * 1024);
        switch (format)
        {
            case "JPEG":
            {
                // Look for valid JPEG APP/SOF marker after FF D8 FF (4th byte must be valid JPEG marker 0xC0..0xFE)
                if (start + 4 > ds.Length) return (0, ValidationStatus.Unverified, "Too short");
                byte m = ds.ReadBytes(start + 3, 1)[0];
                if (m is < 0xC0 or 0xFF) return (0, ValidationStatus.Unverified, "Invalid 4th byte");

                // Search for FF D9 within maxScan
                var slice = ds.ReadBytes(start, (int)Math.Min(maxScan, 4 * 1024 * 1024));
                for (int i = 4; i < slice.Length - 1; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (slice[i] == 0xFF && slice[i + 1] == 0xD9)
                    {
                        return (i + 2, ValidationStatus.Valid, $"Validated embedded JPEG stream ({i + 2:N0} bytes)");
                    }
                }
                return (0, ValidationStatus.Unverified, "No matching EOI marker");
            }
            case "PNG":
            {
                var slice = ds.ReadBytes(start, (int)Math.Min(maxScan, 4 * 1024 * 1024));
                var iend = "IEND"u8;
                for (int i = 8; i <= slice.Length - 8; i++)
                {
                    if (slice.AsSpan(i, 4).SequenceEqual(iend))
                    {
                        long len = i + 8;
                        return (len, ValidationStatus.Valid, $"Validated PNG with IEND ({len:N0} bytes)");
                    }
                }
                return (Math.Min(maxScan, 4096), ValidationStatus.Warning, "PNG header without visible IEND in scan window");
            }
            case "XMP":
            {
                var slice = ds.ReadBytes(start, (int)Math.Min(maxScan, 512 * 1024));
                var text = Encoding.UTF8.GetString(slice);
                int endIdx = text.IndexOf("<?xpacket end=", StringComparison.Ordinal);
                if (endIdx > 0)
                {
                    int close = text.IndexOf("?>", endIdx, StringComparison.Ordinal);
                    if (close > 0)
                    {
                        long byteLen = Encoding.UTF8.GetByteCount(text[..(close + 2)]);
                        return (byteLen, ValidationStatus.Valid, $"XMP XML Packet ({byteLen:N0} bytes)");
                    }
                }
                return (Math.Min(maxScan, 4096), ValidationStatus.Unverified, "Partial XMP header");
            }
            case "ICC":
            {
                if (start + 128 > ds.Length) return (0, ValidationStatus.Unverified, "Truncated ICC header");
                uint iccSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ds.ReadBytes(start, 4));
                if (iccSize is >= 128 and <= 16 * 1024 * 1024 && start + iccSize <= ds.Length)
                    return (iccSize, ValidationStatus.Valid, $"ICC Color Profile ({iccSize:N0} bytes)");
                return (128, ValidationStatus.Warning, "ICC signature 'acsp' with unusual declared size");
            }
            case "PDF":
            {
                var slice = ds.ReadBytes(start, (int)Math.Min(maxScan, 4 * 1024 * 1024));
                var txt = Encoding.ASCII.GetString(slice);
                int eof = txt.IndexOf("%%EOF", StringComparison.Ordinal);
                if (eof > 0)
                    return (eof + 5, ValidationStatus.Valid, $"PDF document ({eof + 5:N0} bytes)");
                return (Math.Min(maxScan, 4096), ValidationStatus.Unverified, "PDF header found");
            }
            default:
                return (Math.Min(maxScan, 1024), ValidationStatus.Unverified, $"{format} signature match");
        }
    }

    public Task<AppendedDataInfo?> DetectAppendedDataAsync(
        IBinaryDataSource dataSource,
        FormatDescriptor format,
        IReadOnlyList<StructureNode> structureNodes,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            if (dataSource.Length == 0 || structureNodes.Count == 0)
                return null;

            long logicalEnd = 0;
            if (format.FormatId == "JPEG")
            {
                var eoi = structureNodes.LastOrDefault(n => n.Name.StartsWith("EOI"));
                if (eoi is null) return null;
                logicalEnd = eoi.StartOffset + eoi.Length;
            }
            else if (format.FormatId == "PNG")
            {
                var iend = structureNodes.LastOrDefault(n => n.Name.Contains("IEND"));
                if (iend is null) return null;
                logicalEnd = iend.StartOffset + iend.Length;
            }
            else if (format.FormatId == "GIF")
            {
                var tr = structureNodes.LastOrDefault(n => n.Name.StartsWith("Trailer"));
                if (tr is null) return null;
                logicalEnd = tr.StartOffset + tr.Length;
            }
            else if (format.FormatId is "ZIP" or "DOCX" or "XLSX" or "PPTX" or "ODT")
            {
                var eocd = structureNodes.LastOrDefault(n => n.Id == "zip-eocd");
                if (eocd is null) return null;
                logicalEnd = eocd.StartOffset + eocd.Length;
            }
            else if (format.FormatId == "PDF")
            {
                var eof = structureNodes.LastOrDefault(n => n.Id == "pdf-eof");
                if (eof is null) return null;
                logicalEnd = eof.StartOffset + eof.Length;
                // Skip trailing CR/LF after %%EOF
                var rem = dataSource.ReadBytes(logicalEnd, (int)Math.Min(4, dataSource.Length - logicalEnd));
                foreach (var b in rem)
                {
                    if (b is (byte)'\r' or (byte)'\n') logicalEnd++;
                    else break;
                }
            }
            else
            {
                var last = structureNodes.Max(n => n.StartOffset + n.Length);
                logicalEnd = last;
            }

            if (logicalEnd <= 0 || logicalEnd >= dataSource.Length)
                return null;

            long len = dataSource.Length - logicalEnd;
            int sampleLen = (int)Math.Min(65536, len);
            var sample = dataSource.ReadBytes(logicalEnd, sampleLen);
            double entropy = ComputeShannonEntropy(sample);
            var detector = new FormatDetector();
            var detected = detector.DetectFromBytes(sample);

            return new AppendedDataInfo
            {
                StartOffset = logicalEnd,
                Length = len,
                Entropy = Math.Round(entropy, 4),
                DetectedSignature = detected.FormatId != "UNKNOWN" ? detected.DisplayName : null,
                HexPreview = Convert.ToHexString(sample.AsSpan(0, Math.Min(64, sample.Length)))
            };
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ExtractedStringInfo>> ExtractStringsAsync(
        IBinaryDataSource dataSource,
        int minLength,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            minLength = Math.Clamp(minLength, 3, 256);
            var results = new List<ExtractedStringInfo>(1024);
            const int maxStrings = 15000;
            const int chunkSize = 512 * 1024;
            var buffer = new byte[chunkSize];

            // 1. ASCII / UTF-8 pass
            var sb = new StringBuilder();
            long strStart = 0;
            long offset = 0;

            while (offset < dataSource.Length && results.Count < maxStrings)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = dataSource.Read(offset, buffer);
                if (read <= 0) break;

                for (int i = 0; i < read; i++)
                {
                    byte b = buffer[i];
                    bool printable = (b >= 0x20 && b <= 0x7E) || b == '\t';
                    if (printable)
                    {
                        if (sb.Length == 0) strStart = offset + i;
                        if (sb.Length < 2048) sb.Append((char)b);
                    }
                    else
                    {
                        if (sb.Length >= minLength)
                        {
                            var val = sb.ToString();
                            results.Add(new ExtractedStringInfo
                            {
                                Value = val,
                                Encoding = StringEncodingKind.Ascii,
                                ByteOffset = strStart,
                                ByteLength = (offset + i) - strStart,
                                PatternKind = ClassifyString(val)
                            });
                            if (results.Count >= maxStrings) break;
                        }
                        sb.Clear();
                    }
                }

                offset += read;
            }

            if (sb.Length >= minLength && results.Count < maxStrings)
            {
                var val = sb.ToString();
                results.Add(new ExtractedStringInfo
                {
                    Value = val,
                    Encoding = StringEncodingKind.Ascii,
                    ByteOffset = strStart,
                    ByteLength = dataSource.Length - strStart,
                    PatternKind = ClassifyString(val)
                });
            }

            // 2. UTF-16 LE pass (up to first 16 MB for bounded latency)
            long utf16Limit = Math.Min(dataSource.Length, 16 * 1024 * 1024);
            ExtractUtf16(dataSource, utf16Limit, minLength, littleEndian: true, results, maxStrings, cancellationToken);
            ExtractUtf16(dataSource, utf16Limit, minLength, littleEndian: false, results, maxStrings, cancellationToken);

            return (IReadOnlyList<ExtractedStringInfo>)results.OrderBy(r => r.ByteOffset).ToList();
        }, cancellationToken);
    }

    private static void ExtractUtf16(
        IBinaryDataSource ds, long limit, int minLength, bool littleEndian,
        List<ExtractedStringInfo> results, int maxTotal, CancellationToken ct)
    {
        const int chunkSize = 256 * 1024;
        var buf = new byte[chunkSize];
        var sb = new StringBuilder();
        long strStart = 0;
        long offset = 0;

        while (offset + 1 < limit && results.Count < maxTotal)
        {
            ct.ThrowIfCancellationRequested();
            int read = ds.Read(offset, buf.AsSpan(0, (int)Math.Min(chunkSize, limit - offset)));
            int even = read & ~1;
            if (even < 2) break;

            for (int i = 0; i < even; i += 2)
            {
                char ch = littleEndian
                    ? (char)(buf[i] | (buf[i + 1] << 8))
                    : (char)((buf[i] << 8) | buf[i + 1]);

                if (ch is >= (char)0x20 and <= (char)0x7E)
                {
                    if (sb.Length == 0) strStart = offset + i;
                    if (sb.Length < 1024) sb.Append(ch);
                }
                else
                {
                    if (sb.Length >= minLength)
                    {
                        var val = sb.ToString();
                        results.Add(new ExtractedStringInfo
                        {
                            Value = val,
                            Encoding = littleEndian ? StringEncodingKind.Utf16Le : StringEncodingKind.Utf16Be,
                            ByteOffset = strStart,
                            ByteLength = (offset + i) - strStart,
                            PatternKind = ClassifyString(val)
                        });
                        if (results.Count >= maxTotal) break;
                    }
                    sb.Clear();
                }
            }
            offset += even;
        }
    }

    public Task<EntropyAnalysisResult> AnalyzeEntropyAsync(
        IBinaryDataSource dataSource,
        int windowSize,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            windowSize = Math.Clamp(windowSize, 64, 1024 * 1024);
            var freq = new long[256];
            long nullBytes = 0;
            long printableAscii = 0;
            var windows = new List<EntropyWindowPoint>();
            var repeatingPatterns = new List<string>();

            var buf = new byte[windowSize];
            long offset = 0;
            int step = windowSize;

            // If file would yield > 2000 points, step proportionally so graph stays responsive while scanning entire file for byte histogram
            if (dataSource.Length / windowSize > 2000)
                step = (int)Math.Max(windowSize, dataSource.Length / 2000);

            var chunk = new byte[256 * 1024];
            long scanPos = 0;
            byte lastByte = 0;
            long runLen = 0;
            long runStart = 0;

            while (scanPos < dataSource.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = dataSource.Read(scanPos, chunk);
                if (read <= 0) break;

                for (int i = 0; i < read; i++)
                {
                    byte b = chunk[i];
                    freq[b]++;
                    if (b == 0) nullBytes++;
                    if (b is >= 0x20 and <= 0x7E) printableAscii++;

                    if (scanPos + i == 0 || b != lastByte)
                    {
                        if (runLen >= 256 && repeatingPatterns.Count < 25)
                            repeatingPatterns.Add($"0x{lastByte:X2} repeated {runLen:N0}x at 0x{runStart:X}");
                        lastByte = b;
                        runStart = scanPos + i;
                        runLen = 1;
                    }
                    else
                    {
                        runLen++;
                    }
                }
                scanPos += read;
            }
            if (runLen >= 256 && repeatingPatterns.Count < 25)
                repeatingPatterns.Add($"0x{lastByte:X2} repeated {runLen:N0}x at 0x{runStart:X}");

            while (offset < dataSource.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = dataSource.Read(offset, buf);
                if (read <= 0) break;

                double ent = ComputeShannonEntropy(buf.AsSpan(0, read));
                string cls = ent switch
                {
                    < 1.5 => "Low / Uniform",
                    < 4.5 => "Structured / Text",
                    < 7.2 => "Mixed / Code",
                    < 7.85 => "Compressed",
                    _ => "High Entropy"
                };
                windows.Add(new EntropyWindowPoint(offset, read, Math.Round(ent, 4), cls));
                offset += step;
            }

            double overall = ComputeEntropyFromHistogram(freq, dataSource.Length);
            return new EntropyAnalysisResult
            {
                WindowSize = windowSize,
                OverallEntropy = Math.Round(overall, 4),
                Windows = windows,
                ByteFrequencies = freq,
                NullByteCount = nullBytes,
                PrintableAsciiCount = printableAscii,
                TotalBytes = dataSource.Length,
                RepeatingPatterns = repeatingPatterns
            };
        }, cancellationToken);
    }

    public static double ComputeShannonEntropy(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return 0.0;
        Span<int> counts = stackalloc int[256];
        counts.Clear();
        foreach (var b in data) counts[b]++;

        double entropy = 0.0;
        double len = data.Length;
        for (int i = 0; i < 256; i++)
        {
            if (counts[i] == 0) continue;
            double p = counts[i] / len;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    private static double ComputeEntropyFromHistogram(long[] freq, long total)
    {
        if (total <= 0) return 0.0;
        double entropy = 0.0;
        for (int i = 0; i < 256; i++)
        {
            if (freq[i] == 0) continue;
            double p = (double)freq[i] / total;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    private static StringPatternKind ClassifyString(string value)
    {
        if (UrlRegex().IsMatch(value)) return StringPatternKind.Url;
        if (EmailRegex().IsMatch(value)) return StringPatternKind.Email;
        if (WinPathRegex().IsMatch(value) || UnixPathRegex().IsMatch(value)) return StringPatternKind.FilePath;
        if (CoordRegex().IsMatch(value)) return StringPatternKind.Coordinate;
        if (DateRegex().IsMatch(value)) return StringPatternKind.Date;
        if (UuidRegex().IsMatch(value)) return StringPatternKind.Identifier;
        return StringPatternKind.None;
    }

    [GeneratedRegex(@"https?://[^\s""'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\\/:*?""<>|\r\n]+\\)+[^\\/:*?""<>|\r\n]*")]
    private static partial Regex WinPathRegex();

    [GeneratedRegex(@"(?:^|\s)/(?:Users|home|var|etc|tmp|Volumes)/[^\s""']+")]
    private static partial Regex UnixPathRegex();

    [GeneratedRegex(@"-?\d{1,2}\.\d{4,}\s*,\s*-?\d{1,3}\.\d{4,}")]
    private static partial Regex CoordRegex();

    [GeneratedRegex(@"\b(?:19|20)\d{2}[-/:](?:0[1-9]|1[0-2])[-/:](?:0[1-9]|[12]\d|3[01])\b")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b", RegexOptions.IgnoreCase)]
    private static partial Regex UuidRegex();
}

internal static class ValidationExtensions
{
    public static ValidationStatus ToValidation(this FindingConfidence c) =>
        c == FindingConfidence.Confirmed ? ValidationStatus.Valid : ValidationStatus.Unverified;
}
