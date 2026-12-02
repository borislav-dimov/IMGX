using System.Buffers.Binary;
using System.Text;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Forensics;

public sealed class CompositeStructureParser : IStructureParser
{
    public bool CanParse(FormatDescriptor format) =>
        format.FormatId is "JPEG" or "PNG" or "TIFF" or "DNG" or "CR2" or "NEF" or "ARW" or "ORF" or "RW2"
            or "WEBP" or "WAV" or "AVI" or "MP4" or "MOV" or "HEIC" or "AVIF" or "CR3" or "M4A" or "M4V"
            or "GIF" or "ZIP" or "DOCX" or "XLSX" or "PPTX" or "ODT" or "PDF";

    public Task<(IReadOnlyList<StructureNode> Nodes, IReadOnlyList<ValidationFinding> Validations, IReadOnlyList<ContentBreakdownSegment> Breakdown)>
        ParseAsync(IBinaryDataSource dataSource, FormatDescriptor format, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var nodes = new List<StructureNode>();
            var validations = new List<ValidationFinding>();
            var breakdown = new List<ContentBreakdownSegment>();

            switch (format.FormatId)
            {
                case "JPEG":
                    ParseJpeg(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "PNG":
                    ParsePng(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "TIFF" or "DNG" or "CR2" or "NEF" or "ARW" or "ORF" or "RW2":
                    ParseTiff(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "WEBP" or "WAV" or "AVI":
                    ParseRiff(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "MP4" or "MOV" or "HEIC" or "AVIF" or "CR3" or "M4A" or "M4V":
                    ParseIsoBmff(dataSource, 0, dataSource.Length, nodes, validations, breakdown, 0, cancellationToken);
                    break;
                case "GIF":
                    ParseGif(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "ZIP" or "DOCX" or "XLSX" or "PPTX" or "ODT":
                    ParseZip(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
                case "PDF":
                    ParsePdf(dataSource, nodes, validations, breakdown, cancellationToken);
                    break;
            }

            if (breakdown.Count == 0 && dataSource.Length > 0)
            {
                breakdown.Add(new ContentBreakdownSegment("Unclassified", dataSource.Length, 100.0, "Unclassified"));
            }

            return ((IReadOnlyList<StructureNode>)nodes, (IReadOnlyList<ValidationFinding>)validations, (IReadOnlyList<ContentBreakdownSegment>)breakdown);
        }, cancellationToken);
    }

    private static void ParseJpeg(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        if (ds.Length < 2)
        {
            vals.Add(new ValidationFinding { Id = "jpeg-empty", Code = "JPEG_TRUNCATED", Title = "Truncated JPEG", Description = "File is smaller than 2 bytes.", Status = ValidationStatus.Truncated, ByteOffset = 0, ByteLength = ds.Length });
            return;
        }

        long headerBytes = 0, metaBytes = 0, imageBytes = 0, paddingBytes = 0;
        long pos = 0;
        bool sawEoi = false;

        var buf2 = new byte[2];
        ds.Read(0, buf2);
        if (buf2[0] != 0xFF || buf2[1] != 0xD8)
        {
            vals.Add(new ValidationFinding { Id = "jpeg-soi", Code = "JPEG_BAD_SOI", Title = "Missing SOI Marker", Description = "Expected FF D8 at byte 0.", Status = ValidationStatus.Malformed, ByteOffset = 0, ByteLength = 2 });
            return;
        }

        nodes.Add(new StructureNode { Id = "jpeg-soi", Name = "SOI (0xFFD8)", Description = "Start of Image", StartOffset = 0, Length = 2, ColorKey = "Header" });
        headerBytes += 2;
        pos = 2;

        while (pos < ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (ds.Read(pos, buf2) < 2)
                break;

            if (buf2[0] != 0xFF)
            {
                vals.Add(new ValidationFinding { Id = $"jpeg-sync-{pos}", Code = "JPEG_DESYNC", Title = "Unexpected Marker Alignment", Description = $"Expected 0xFF marker prefix at offset 0x{pos:X}.", Status = ValidationStatus.Warning, ByteOffset = pos, ByteLength = 1 });
                break;
            }

            // Skip fill 0xFF bytes
            if (buf2[1] == 0xFF)
            {
                pos++;
                paddingBytes++;
                continue;
            }

            byte marker = buf2[1];
            long segStart = pos;

            if (marker == 0xD9) // EOI
            {
                nodes.Add(new StructureNode { Id = $"jpeg-eoi-{segStart}", Name = "EOI (0xFFD9)", Description = "End of Image", StartOffset = segStart, Length = 2, ColorKey = "Header" });
                headerBytes += 2;
                pos += 2;
                sawEoi = true;
                break;
            }

            if (marker is 0x00 or (>= 0xD0 and <= 0xD7) or 0x01)
            {
                nodes.Add(new StructureNode { Id = $"jpeg-m-{segStart}", Name = $"Marker 0xFF{marker:X2}", Description = "Standalone Marker", StartOffset = segStart, Length = 2, ColorKey = "Header" });
                headerBytes += 2;
                pos += 2;
                continue;
            }

            if (pos + 4 > ds.Length)
            {
                vals.Add(new ValidationFinding { Id = $"jpeg-trunc-{segStart}", Code = "JPEG_TRUNCATED_SEG", Title = "Truncated Segment", Description = $"Segment 0xFF{marker:X2} length header truncated.", Status = ValidationStatus.Truncated, ByteOffset = segStart, ByteLength = ds.Length - segStart });
                break;
            }

            var lenBytes = ds.ReadBytes(pos + 2, 2);
            int segLen = BinaryPrimitives.ReadUInt16BigEndian(lenBytes);
            long totalLen = 2 + segLen;
            if (segLen < 2 || pos + totalLen > ds.Length)
            {
                long avail = Math.Max(2, ds.Length - pos);
                nodes.Add(new StructureNode { Id = $"jpeg-bad-{segStart}", Name = $"0xFF{marker:X2} (Invalid Length)", Description = $"Declared length {segLen} exceeds bounds.", StartOffset = segStart, Length = avail, Status = ValidationStatus.Malformed, ValidationMessage = "Segment overflows EOF", ColorKey = "Error" });
                vals.Add(new ValidationFinding { Id = $"jpeg-ovf-{segStart}", Code = "JPEG_LEN_OVERFLOW", Title = "Segment Length Overflow", Description = $"Marker 0xFF{marker:X2} declares {segLen} bytes past EOF.", Status = ValidationStatus.Malformed, ByteOffset = segStart, ByteLength = avail });
                break;
            }

            string desc = DescribeJpegMarker(ds, marker, segStart + 4, Math.Max(0, segLen - 2));
            bool isMeta = marker is >= 0xE0 and <= 0xEF or 0xFE;
            nodes.Add(new StructureNode
            {
                Id = $"jpeg-{marker:X2}-{segStart}",
                Name = $"{JpegMarkerName(marker)} (0xFF{marker:X2})",
                Description = desc,
                StartOffset = segStart,
                Length = totalLen,
                ColorKey = isMeta ? "Metadata" : "Header"
            });

            if (isMeta) metaBytes += totalLen;
            else headerBytes += totalLen;

            pos += totalLen;

            if (marker == 0xDA) // SOS -> entropy scan until next non-stuffed FF marker
            {
                long scanStart = pos;
                long scanEnd = FindJpegScanEnd(ds, scanStart, ct);
                long scanLen = scanEnd - scanStart;
                if (scanLen > 0)
                {
                    nodes.Add(new StructureNode
                    {
                        Id = $"jpeg-scan-{scanStart}",
                        Name = "Entropy-Coded Image Data",
                        Description = "Compressed MCU scan stream",
                        StartOffset = scanStart,
                        Length = scanLen,
                        ColorKey = "ImageData"
                    });
                    imageBytes += scanLen;
                }
                pos = scanEnd;
            }
        }

        if (!sawEoi)
        {
            vals.Add(new ValidationFinding { Id = "jpeg-no-eoi", Code = "JPEG_NO_EOI", Title = "Missing EOI Marker", Description = "File ended without FF D9 End-of-Image marker.", Status = ValidationStatus.Truncated, ByteOffset = pos });
        }
        else if (pos < ds.Length)
        {
            long trailing = ds.Length - pos;
            nodes.Add(new StructureNode { Id = "jpeg-trailing", Name = "Trailing Data", Description = $"{trailing:N0} bytes after EOI", StartOffset = pos, Length = trailing, Status = ValidationStatus.Warning, ValidationMessage = "Data present after logical EOI", ColorKey = "Embedded" });
            vals.Add(new ValidationFinding { Id = "jpeg-trailing-val", Code = "TRAILING_DATA", Title = "Appended Data After EOI", Description = $"{trailing:N0} bytes present after JPEG EOI marker.", Status = ValidationStatus.Warning, ByteOffset = pos, ByteLength = trailing });
        }

        BuildBreakdown(ds.Length, imageBytes, metaBytes, headerBytes, Math.Max(0, ds.Length - pos), paddingBytes, breakdown);
    }

    private static long FindJpegScanEnd(IBinaryDataSource ds, long start, CancellationToken ct)
    {
        const int bufLen = 64 * 1024;
        var buf = new byte[bufLen];
        long offset = start;
        while (offset < ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            int read = ds.Read(offset, buf);
            if (read <= 0) break;

            for (int i = 0; i < read; i++)
            {
                if (buf[i] == 0xFF)
                {
                    byte next;
                    if (i + 1 < read)
                        next = buf[i + 1];
                    else if (offset + i + 1 < ds.Length)
                        next = ds.ReadBytes(offset + i + 1, 1)[0];
                    else
                        return ds.Length;

                    // 0x00 is byte-stuffing; 0xD0..0xD7 are restart markers; 0xFF is fill
                    if (next != 0x00 && next != 0xFF && next is not (>= 0xD0 and <= 0xD7))
                    {
                        return offset + i;
                    }
                    if (next == 0x00 || next is >= 0xD0 and <= 0xD7)
                        i++;
                }
            }
            offset += read;
        }
        return ds.Length;
    }

    private static string JpegMarkerName(byte m) => m switch
    {
        0xC0 => "SOF0 Baseline DCT",
        0xC2 => "SOF2 Progressive DCT",
        0xC4 => "DHT Huffman Table",
        0xDA => "SOS Start of Scan",
        0xDB => "DQT Quantization Table",
        0xDD => "DRI Restart Interval",
        0xE0 => "APP0",
        0xE1 => "APP1",
        0xE2 => "APP2",
        >= 0xE3 and <= 0xEC => $"APP{m - 0xE0}",
        0xED => "APP13",
        0xEE => "APP14",
        0xEF => "APP15",
        0xFE => "COM Comment",
        _ => $"Marker 0xFF{m:X2}"
    };

    private static string DescribeJpegMarker(IBinaryDataSource ds, byte marker, long payloadOffset, int payloadLen)
    {
        if (payloadLen <= 0) return "Empty segment";
        var head = ds.ReadBytes(payloadOffset, Math.Min(32, payloadLen));
        var ascii = Encoding.ASCII.GetString(head);
        return marker switch
        {
            0xE0 when ascii.StartsWith("JFIF") => "JFIF Header",
            0xE1 when ascii.StartsWith("Exif") => "EXIF / TIFF Metadata Container",
            0xE1 when ascii.StartsWith("http://ns.adobe.com/xap/1.0/") => "Adobe XMP Metadata Packet",
            0xE2 when ascii.StartsWith("ICC_PROFILE") => "ICC Color Profile Chunk",
            0xED when ascii.StartsWith("Photoshop") => "Photoshop IRB / IPTC Metadata",
            0xEE when ascii.StartsWith("Adobe") => "Adobe Color Transform",
            0xFE => $"JPEG Comment ({payloadLen} bytes)",
            _ => $"{payloadLen:N0} bytes payload"
        };
    }

    private static void ParsePng(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        if (ds.Length < 8) return;
        nodes.Add(new StructureNode { Id = "png-sig", Name = "PNG Signature", Description = "89 50 4E 47 0D 0A 1A 0A", StartOffset = 0, Length = 8, ColorKey = "Header" });

        long pos = 8;
        long headerBytes = 8, metaBytes = 0, imageBytes = 0;
        bool sawIend = false;

        while (pos + 12 <= ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            var hdr = ds.ReadBytes(pos, 8);
            uint len = BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(0, 4));
            string type = Encoding.ASCII.GetString(hdr, 4, 4);
            long totalLen = 12L + len;

            if (pos + totalLen > ds.Length)
            {
                long avail = ds.Length - pos;
                nodes.Add(new StructureNode { Id = $"png-trunc-{pos}", Name = $"{type} (Truncated)", Description = $"Declared {len} bytes overflows EOF.", StartOffset = pos, Length = avail, Status = ValidationStatus.Truncated, ColorKey = "Error" });
                vals.Add(new ValidationFinding { Id = $"png-trunc-{pos}", Code = "PNG_TRUNCATED_CHUNK", Title = $"Truncated PNG Chunk '{type}'", Description = $"Chunk at 0x{pos:X} requires {totalLen:N0} bytes.", Status = ValidationStatus.Truncated, ByteOffset = pos, ByteLength = avail });
                pos = ds.Length;
                break;
            }

            // Validate chunk CRC32 over type + data (limit to 64MB single chunk for safety)
            var status = ValidationStatus.Valid;
            string? valMsg = null;
            if (len <= 64 * 1024 * 1024)
            {
                var crcBuf = ds.ReadBytes(pos + 4, (int)(4 + len));
                uint actualCrc = HashCalculator.ComputeCrc32(crcBuf);
                uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(ds.ReadBytes(pos + 8 + len, 4));
                if (actualCrc != expectedCrc)
                {
                    status = ValidationStatus.Malformed;
                    valMsg = $"CRC mismatch (actual 0x{actualCrc:X8}, expected 0x{expectedCrc:X8})";
                    vals.Add(new ValidationFinding { Id = $"png-crc-{pos}", Code = "PNG_BAD_CRC", Title = $"PNG CRC Mismatch in '{type}'", Description = valMsg, Status = ValidationStatus.Malformed, ByteOffset = pos, ByteLength = totalLen });
                }
            }

            bool isImage = type == "IDAT";
            bool isMeta = type is "tEXt" or "zTXt" or "iTXt" or "eXIf" or "iCCP" or "tIME" or "pHYs";
            if (isImage) imageBytes += totalLen;
            else if (isMeta) metaBytes += totalLen;
            else headerBytes += totalLen;

            nodes.Add(new StructureNode
            {
                Id = $"png-{type}-{pos}",
                Name = $"Chunk: {type}",
                Description = $"{len:N0} bytes data | CRC {(status == ValidationStatus.Valid ? "OK" : "FAIL")}",
                StartOffset = pos,
                Length = totalLen,
                Status = status,
                ValidationMessage = valMsg,
                ColorKey = isImage ? "ImageData" : isMeta ? "Metadata" : "Header"
            });

            pos += totalLen;
            if (type == "IEND")
            {
                sawIend = true;
                break;
            }
        }

        if (!sawIend)
            vals.Add(new ValidationFinding { Id = "png-no-iend", Code = "PNG_NO_IEND", Title = "Missing IEND Chunk", Description = "PNG stream ended without IEND terminator.", Status = ValidationStatus.Truncated, ByteOffset = pos });
        else if (pos < ds.Length)
            vals.Add(new ValidationFinding { Id = "png-trailing", Code = "TRAILING_DATA", Title = "Appended Data After IEND", Description = $"{ds.Length - pos:N0} bytes follow IEND.", Status = ValidationStatus.Warning, ByteOffset = pos, ByteLength = ds.Length - pos });

        BuildBreakdown(ds.Length, imageBytes, metaBytes, headerBytes, Math.Max(0, ds.Length - pos), 0, breakdown);
    }

    private static void ParseTiff(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        if (ds.Length < 8) return;
        var hdr = ds.ReadBytes(0, 8);
        bool bigEndian = hdr[0] == 'M' && hdr[1] == 'M';
        uint firstIfd = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(4, 4)) : BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(4, 4));
        nodes.Add(new StructureNode { Id = "tiff-hdr", Name = $"TIFF Header ({(bigEndian ? "Big-Endian MM" : "Little-Endian II")})", Description = $"First IFD at 0x{firstIfd:X}", StartOffset = 0, Length = 8, ColorKey = "Header" });

        long offset = firstIfd;
        int ifdIndex = 0;
        var visited = new HashSet<long>();
        long metaBytes = 0;

        while (offset > 0 && offset + 2 <= ds.Length && ifdIndex < 32 && visited.Add(offset))
        {
            ct.ThrowIfCancellationRequested();
            var cntBuf = ds.ReadBytes(offset, 2);
            ushort count = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(cntBuf) : BinaryPrimitives.ReadUInt16LittleEndian(cntBuf);
            long ifdLen = 2 + count * 12L + 4;
            if (offset + ifdLen > ds.Length)
            {
                vals.Add(new ValidationFinding { Id = $"tiff-ifd-{ifdIndex}", Code = "TIFF_IFD_OOB", Title = $"Truncated IFD{ifdIndex}", Description = "IFD directory exceeds EOF.", Status = ValidationStatus.Truncated, ByteOffset = offset });
                break;
            }

            nodes.Add(new StructureNode { Id = $"tiff-ifd-{ifdIndex}", Name = $"IFD{ifdIndex}", Description = $"{count} directory entries", StartOffset = offset, Length = ifdLen, ColorKey = "Metadata" });
            metaBytes += ifdLen;

            var nextBuf = ds.ReadBytes(offset + 2 + count * 12L, 4);
            offset = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(nextBuf) : BinaryPrimitives.ReadUInt32LittleEndian(nextBuf);
            ifdIndex++;
        }

        BuildBreakdown(ds.Length, Math.Max(0, ds.Length - 8 - metaBytes), metaBytes, 8, 0, 0, breakdown);
    }

    private static void ParseRiff(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        if (ds.Length < 12) return;
        var hdr = ds.ReadBytes(0, 12);
        uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(4, 4));
        string form = Encoding.ASCII.GetString(hdr, 8, 4);
        long logicalEnd = Math.Min(ds.Length, 8L + declaredSize);

        var root = new StructureNode
        {
            Id = "riff-root",
            Name = $"RIFF ({form})",
            Description = $"Declared size {declaredSize:N0} bytes",
            StartOffset = 0,
            Length = logicalEnd,
            Status = 8L + declaredSize > ds.Length ? ValidationStatus.Truncated : ValidationStatus.Valid,
            ColorKey = "Header"
        };

        long pos = 12;
        long metaBytes = 0, dataBytes = 0;
        while (pos + 8 <= logicalEnd)
        {
            ct.ThrowIfCancellationRequested();
            var ch = ds.ReadBytes(pos, 8);
            string id = Encoding.ASCII.GetString(ch, 0, 4);
            uint sz = BinaryPrimitives.ReadUInt32LittleEndian(ch.AsSpan(4, 4));
            long padded = sz + (sz % 2);
            long total = Math.Min(logicalEnd - pos, 8L + padded);
            bool isMeta = id is "EXIF" or "XMP " or "ICCP" or "INFO" or "LIST";
            bool isData = id is "VP8 " or "VP8L" or "data" or "movi";
            if (isMeta) metaBytes += total;
            else if (isData) dataBytes += total;

            root.Children.Add(new StructureNode
            {
                Id = $"riff-{id}-{pos}",
                Name = $"Chunk '{id}'",
                Description = $"{sz:N0} bytes payload",
                StartOffset = pos,
                Length = total,
                ColorKey = isData ? "ImageData" : isMeta ? "Metadata" : "Header"
            });

            pos += Math.Max(8, 8L + padded);
        }

        nodes.Add(root);
        if (8L + declaredSize < ds.Length)
            vals.Add(new ValidationFinding { Id = "riff-trailing", Code = "TRAILING_DATA", Title = "Trailing Data Beyond RIFF Size", Description = $"{ds.Length - (8L + declaredSize):N0} bytes follow RIFF end.", Status = ValidationStatus.Warning, ByteOffset = 8L + declaredSize, ByteLength = ds.Length - (8L + declaredSize) });

        BuildBreakdown(ds.Length, dataBytes, metaBytes, 12, Math.Max(0, ds.Length - logicalEnd), 0, breakdown);
    }

    private static void ParseIsoBmff(IBinaryDataSource ds, long start, long end, List<StructureNode> target, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, int depth, CancellationToken ct)
    {
        if (depth > 8) return;
        long pos = start;
        long headerBytes = 0, metaBytes = 0, mediaBytes = 0;

        while (pos + 8 <= end)
        {
            ct.ThrowIfCancellationRequested();
            var hdr = ds.ReadBytes(pos, 8);
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(0, 4));
            string type = Encoding.ASCII.GetString(hdr, 4, 4);
            long headerSize = 8;
            long boxSize = size32;

            if (size32 == 1)
            {
                if (pos + 16 > end) break;
                boxSize = (long)BinaryPrimitives.ReadUInt64BigEndian(ds.ReadBytes(pos + 8, 8));
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                boxSize = end - pos;
            }

            if (boxSize < headerSize || pos + boxSize > end)
            {
                long avail = end - pos;
                target.Add(new StructureNode { Id = $"bmff-bad-{pos}", Name = $"Box '{type}' (Invalid Size)", Description = $"Declared {boxSize:N0} bytes out of bounds.", StartOffset = pos, Length = avail, Status = ValidationStatus.Malformed, ColorKey = "Error" });
                break;
            }

            bool isContainer = type is "moov" or "trak" or "mdia" or "minf" or "stbl" or "edts" or "udta" or "ilst" or "dinf" or "meta" or "iprp" or "ipco";
            bool isMeta = type is "meta" or "udta" or "Exif" or "uuid" or "XMP_" or "ilst" or "iinf";
            bool isMedia = type is "mdat";

            var node = new StructureNode
            {
                Id = $"bmff-{type}-{pos}",
                Name = $"Box '{type}'",
                Description = $"{boxSize:N0} bytes",
                StartOffset = pos,
                Length = boxSize,
                ColorKey = isMedia ? "ImageData" : isMeta ? "Metadata" : "Header"
            };

            if (depth == 0)
            {
                if (isMedia) mediaBytes += boxSize;
                else if (isMeta) metaBytes += boxSize;
                else headerBytes += boxSize;
            }

            if (isContainer && boxSize > headerSize + (type == "meta" ? 4 : 0))
            {
                long childStart = pos + headerSize + (type == "meta" ? 4 : 0);
                ParseIsoBmff(ds, childStart, pos + boxSize, node.Children, vals, breakdown, depth + 1, ct);
            }

            target.Add(node);
            pos += boxSize;
        }

        if (depth == 0)
            BuildBreakdown(ds.Length, mediaBytes, metaBytes, headerBytes, Math.Max(0, ds.Length - pos), 0, breakdown);
    }

    private static void ParseGif(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        if (ds.Length < 13) return;
        var hdr = ds.ReadBytes(0, 13);
        string sig = Encoding.ASCII.GetString(hdr, 0, 6);
        ushort w = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(6, 2));
        ushort h = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(8, 2));
        byte packed = hdr[10];
        bool hasGct = (packed & 0x80) != 0;
        int gctSize = hasGct ? 3 * (1 << ((packed & 0x07) + 1)) : 0;

        nodes.Add(new StructureNode { Id = "gif-hdr", Name = $"Header ({sig})", Description = $"{w}x{h}, GCT={(hasGct ? $"{gctSize}B" : "none")}", StartOffset = 0, Length = 13 + gctSize, ColorKey = "Header" });

        long pos = 13 + gctSize;
        long metaBytes = 0, imgBytes = 0;
        bool sawTrailer = false;

        while (pos < ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            byte intro = ds.ReadBytes(pos, 1)[0];
            if (intro == 0x3B)
            {
                nodes.Add(new StructureNode { Id = $"gif-end-{pos}", Name = "Trailer (0x3B)", Description = "End of GIF", StartOffset = pos, Length = 1, ColorKey = "Header" });
                pos++;
                sawTrailer = true;
                break;
            }
            if (intro == 0x21 && pos + 2 < ds.Length) // Extension
            {
                byte label = ds.ReadBytes(pos + 1, 1)[0];
                long extStart = pos;
                pos += 2;
                pos = SkipGifSubBlocks(ds, pos, ct);
                nodes.Add(new StructureNode { Id = $"gif-ext-{extStart}", Name = $"Extension 0x{label:X2}", Description = label == 0xFE ? "Comment Extension" : label == 0xFF ? "Application Extension" : "Control Extension", StartOffset = extStart, Length = pos - extStart, ColorKey = "Metadata" });
                metaBytes += pos - extStart;
            }
            else if (intro == 0x2C && pos + 10 <= ds.Length) // Image descriptor
            {
                long imgStart = pos;
                byte lp = ds.ReadBytes(pos + 9, 1)[0];
                int lct = (lp & 0x80) != 0 ? 3 * (1 << ((lp & 0x07) + 1)) : 0;
                pos += 10 + lct + 1; // + LZW min code size
                pos = SkipGifSubBlocks(ds, pos, ct);
                nodes.Add(new StructureNode { Id = $"gif-img-{imgStart}", Name = "Image Descriptor + LZW Data", Description = "Frame pixel data", StartOffset = imgStart, Length = pos - imgStart, ColorKey = "ImageData" });
                imgBytes += pos - imgStart;
            }
            else
            {
                vals.Add(new ValidationFinding { Id = $"gif-bad-{pos}", Code = "GIF_DESYNC", Title = "Unexpected GIF Block", Description = $"Unexpected byte 0x{intro:X2} at 0x{pos:X}.", Status = ValidationStatus.Malformed, ByteOffset = pos });
                break;
            }
        }

        if (!sawTrailer)
            vals.Add(new ValidationFinding { Id = "gif-no-end", Code = "GIF_NO_TRAILER", Title = "Missing GIF Trailer", Description = "Expected 0x3B trailer.", Status = ValidationStatus.Truncated, ByteOffset = pos });

        BuildBreakdown(ds.Length, imgBytes, metaBytes, 13 + gctSize, Math.Max(0, ds.Length - pos), 0, breakdown);
    }

    private static long SkipGifSubBlocks(IBinaryDataSource ds, long pos, CancellationToken ct)
    {
        while (pos < ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            byte sz = ds.ReadBytes(pos, 1)[0];
            pos++;
            if (sz == 0) break;
            pos = Math.Min(ds.Length, pos + sz);
        }
        return pos;
    }

    private static void ParseZip(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        // Scan up to first 300 Local File Headers + locate EOCD
        long pos = 0;
        int entries = 0;
        var sig = new byte[4];
        long dataBytes = 0, headerBytes = 0;

        while (pos + 30 <= ds.Length && entries < 300)
        {
            ct.ThrowIfCancellationRequested();
            ds.Read(pos, sig);
            if (sig[0] == 'P' && sig[1] == 'K' && sig[2] == 0x03 && sig[3] == 0x04)
            {
                var lfh = ds.ReadBytes(pos, 30);
                uint compSize = BinaryPrimitives.ReadUInt32LittleEndian(lfh.AsSpan(18, 4));
                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(26, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(28, 2));
                var name = pos + 30 + nameLen <= ds.Length
                    ? Encoding.UTF8.GetString(ds.ReadBytes(pos + 30, nameLen))
                    : "(truncated)";
                long hdrTotal = 30L + nameLen + extraLen;
                long entryTotal = Math.Min(ds.Length - pos, hdrTotal + compSize);
                headerBytes += hdrTotal;
                dataBytes += Math.Max(0, entryTotal - hdrTotal);

                nodes.Add(new StructureNode
                {
                    Id = $"zip-lfh-{pos}",
                    Name = $"Entry: {name}",
                    Description = $"Compressed {compSize:N0} bytes",
                    StartOffset = pos,
                    Length = entryTotal,
                    ColorKey = "ImageData"
                });

                if (compSize == 0 && (BinaryPrimitives.ReadUInt16LittleEndian(lfh.AsSpan(6, 2)) & 0x08) != 0)
                    break; // Data descriptor streaming entry; stop linear LFH walk cleanly

                pos += Math.Max(30, entryTotal);
                entries++;
            }
            else break;
        }

        // Find EOCD from tail (last 65KB)
        long tailStart = Math.Max(0, ds.Length - 65557);
        var tail = ds.ReadBytes(tailStart, (int)(ds.Length - tailStart));
        long eocdOffset = -1;
        for (int i = tail.Length - 22; i >= 0; i--)
        {
            if (tail[i] == 'P' && tail[i + 1] == 'K' && tail[i + 2] == 0x05 && tail[i + 3] == 0x06)
            {
                eocdOffset = tailStart + i;
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20, 2));
                long eocdTotal = 22L + commentLen;
                nodes.Add(new StructureNode { Id = "zip-eocd", Name = "End of Central Directory", Description = $"EOCD ({eocdTotal} bytes)", StartOffset = eocdOffset, Length = Math.Min(ds.Length - eocdOffset, eocdTotal), ColorKey = "Header" });
                if (eocdOffset + eocdTotal < ds.Length)
                    vals.Add(new ValidationFinding { Id = "zip-trailing", Code = "TRAILING_DATA", Title = "Appended Data After ZIP EOCD", Description = $"{ds.Length - (eocdOffset + eocdTotal):N0} bytes after ZIP end.", Status = ValidationStatus.Warning, ByteOffset = eocdOffset + eocdTotal, ByteLength = ds.Length - (eocdOffset + eocdTotal) });
                break;
            }
        }

        if (eocdOffset < 0)
            vals.Add(new ValidationFinding { Id = "zip-no-eocd", Code = "ZIP_NO_EOCD", Title = "Missing ZIP Central Directory End", Description = "Could not locate PK 05 06 EOCD record.", Status = ValidationStatus.Malformed });

        BuildBreakdown(ds.Length, dataBytes, 0, headerBytes, 0, 0, breakdown);
    }

    private static void ParsePdf(IBinaryDataSource ds, List<StructureNode> nodes, List<ValidationFinding> vals, List<ContentBreakdownSegment> breakdown, CancellationToken ct)
    {
        var head = Encoding.ASCII.GetString(ds.ReadBytes(0, (int)Math.Min(64, ds.Length)));
        var firstNl = head.IndexOfAny(['\r', '\n']);
        var verLine = firstNl > 0 ? head[..firstNl] : head;
        nodes.Add(new StructureNode { Id = "pdf-hdr", Name = "PDF Header", Description = verLine.Trim(), StartOffset = 0, Length = Math.Max(8, firstNl > 0 ? firstNl : 8), ColorKey = "Header" });

        // Scan for top-level objects (up to 400) and xref / %%EOF
        var objMatches = BinarySearch.FindAllAscii(ds, " obj", 500, ct);
        int count = 0;
        foreach (var off in objMatches)
        {
            ct.ThrowIfCancellationRequested();
            if (count >= 300) break;
            long lineStart = Math.Max(0, off - 12);
            var snippet = Encoding.ASCII.GetString(ds.ReadBytes(lineStart, (int)Math.Min(48, ds.Length - lineStart)));
            int idx = snippet.IndexOf(" obj", StringComparison.Ordinal);
            if (idx <= 0) continue;
            var prefix = snippet[..idx].TrimStart();
            var parts = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && int.TryParse(parts[^2], out int objNum) && int.TryParse(parts[^1], out int genNum))
            {
                long realStart = lineStart + snippet.IndexOf(parts[^2], StringComparison.Ordinal);
                nodes.Add(new StructureNode
                {
                    Id = $"pdf-obj-{objNum}-{realStart}",
                    Name = $"Object {objNum} {genNum}",
                    Description = $"Indirect PDF object at 0x{realStart:X}",
                    StartOffset = realStart,
                    Length = 16,
                    ColorKey = "Metadata"
                });
                count++;
            }
        }

        // Check tail for %%EOF
        int tailLen = (int)Math.Min(4096, ds.Length);
        var tailStr = Encoding.ASCII.GetString(ds.ReadBytes(ds.Length - tailLen, tailLen));
        int eofIdx = tailStr.LastIndexOf("%%EOF", StringComparison.Ordinal);
        if (eofIdx < 0)
        {
            vals.Add(new ValidationFinding { Id = "pdf-no-eof", Code = "PDF_NO_EOF", Title = "Missing %%EOF Marker", Description = "PDF trailer %%EOF marker not found near end of file.", Status = ValidationStatus.Warning });
        }
        else
        {
            long eofStart = ds.Length - tailLen + eofIdx;
            nodes.Add(new StructureNode { Id = "pdf-eof", Name = "%%EOF Trailer", Description = "PDF logical end marker", StartOffset = eofStart, Length = 5, ColorKey = "Header" });
        }

        BuildBreakdown(ds.Length, 0, count * 16L, 16, 0, 0, breakdown);
    }

    private static void BuildBreakdown(long total, long image, long meta, long headers, long embedded, long padding, List<ContentBreakdownSegment> output)
    {
        if (total <= 0) return;
        long accounted = image + meta + headers + embedded + padding;
        long unclassified = Math.Max(0, total - accounted);

        void Add(string label, long bytes, string key)
        {
            if (bytes > 0)
                output.Add(new ContentBreakdownSegment(label, bytes, Math.Round(bytes * 100.0 / total, 2), key));
        }

        Add("Image / Media Data", image, "ImageData");
        Add("Metadata", meta, "Metadata");
        Add("Headers & Structure", headers, "Header");
        Add("Embedded / Trailing", embedded, "Embedded");
        Add("Padding", padding, "Padding");
        Add("Unclassified", unclassified, "Unclassified");
    }

    internal static class BinarySearch
    {
        public static IReadOnlyList<long> FindAllAscii(IBinaryDataSource ds, string needle, int max, CancellationToken ct)
        {
            return IMGX.Binary.BinarySearchService.Search(ds, needle, IMGX.Binary.BinarySearchMode.Ascii, caseSensitive: true, maxResults: max, cancellationToken: ct)
                .Select(m => m.Offset)
                .ToList();
        }
    }
}
