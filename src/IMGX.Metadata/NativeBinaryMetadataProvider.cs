using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Metadata;

public sealed class NativeBinaryMetadataProvider : IMetadataProvider
{
    public string ProviderName => "IMGX Native Binary Parser";
    public string? Version => "1.0.0";
    public bool IsAvailable => true;

    public Task<IReadOnlyList<MetadataField>> ExtractAsync(
        string filePath,
        FormatDescriptor format,
        IBinaryDataSource dataSource,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var fields = new List<MetadataField>();
            switch (format.FormatId)
            {
                case "JPEG":
                    ParseJpegMetadata(dataSource, fields, cancellationToken);
                    break;
                case "PNG":
                    ParsePngMetadata(dataSource, fields, cancellationToken);
                    break;
                case "TIFF" or "DNG" or "CR2" or "NEF" or "ARW" or "ORF" or "RW2":
                    ParseTiffIfd(dataSource, 0, dataSource.Length, "TIFF", fields, cancellationToken);
                    break;
                case "WEBP":
                    ParseWebpMetadata(dataSource, fields, cancellationToken);
                    break;
                case "MP3":
                    ParseId3Metadata(dataSource, fields, cancellationToken);
                    break;
                case "WAV":
                    ParseWavInfoMetadata(dataSource, fields, cancellationToken);
                    break;
                case "GIF":
                    ParseGifMetadata(dataSource, fields, cancellationToken);
                    break;
            }
            return (IReadOnlyList<MetadataField>)fields;
        }, cancellationToken);
    }

    private static void ParseJpegMetadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length < 4) return;
        long pos = 2;
        var buf2 = new byte[2];

        while (pos + 4 <= ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            ds.Read(pos, buf2);
            if (buf2[0] != 0xFF) break;
            if (buf2[1] == 0xFF) { pos++; continue; }
            byte marker = buf2[1];
            if (marker is 0xD9 or 0xDA) break;
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD7)) { pos += 2; continue; }

            ushort segLen = BinaryPrimitives.ReadUInt16BigEndian(ds.ReadBytes(pos + 2, 2));
            if (segLen < 2 || pos + 2 + segLen > ds.Length) break;

            long payloadStart = pos + 4;
            int payloadLen = segLen - 2;

            if (marker == 0xE0 && payloadLen >= 14) // JFIF
            {
                var p = ds.ReadBytes(payloadStart, Math.Min(16, payloadLen));
                if (Encoding.ASCII.GetString(p, 0, 4) == "JFIF")
                {
                    AddField(fields, "JFIFVersion", "JFIF", $"{p[5]}.{p[6]:D2}", $"{p[5]}.{p[6]:D2}", "Native JPEG APP0", payloadStart + 5, 2);
                    ushort xRes = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(8, 2));
                    ushort yRes = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(10, 2));
                    AddField(fields, "XResolution", "JFIF", xRes.ToString(), xRes.ToString(), "Native JPEG APP0", payloadStart + 8, 2);
                    AddField(fields, "YResolution", "JFIF", yRes.ToString(), yRes.ToString(), "Native JPEG APP0", payloadStart + 10, 2);
                }
            }
            else if (marker == 0xE1 && payloadLen > 6)
            {
                var head = ds.ReadBytes(payloadStart, Math.Min(32, payloadLen));
                if (head.Length >= 6 && Encoding.ASCII.GetString(head, 0, 6) == "Exif\0\0")
                {
                    ParseTiffIfd(ds, payloadStart + 6, payloadLen - 6, "EXIF", fields, ct);
                }
                else if (Encoding.ASCII.GetString(head).StartsWith("http://ns.adobe.com/xap/1.0/\0", StringComparison.Ordinal))
                {
                    int hdrLen = "http://ns.adobe.com/xap/1.0/\0".Length;
                    if (payloadLen > hdrLen)
                    {
                        var xmpBytes = ds.ReadBytes(payloadStart + hdrLen, Math.Min(payloadLen - hdrLen, 1024 * 1024));
                        ParseXmpXml(Encoding.UTF8.GetString(xmpBytes), payloadStart + hdrLen, fields);
                    }
                }
            }
            else if (marker == 0xE2 && payloadLen > 14)
            {
                var head = ds.ReadBytes(payloadStart, Math.Min(128, payloadLen));
                if (Encoding.ASCII.GetString(head, 0, 11) == "ICC_PROFILE")
                {
                    AddField(fields, "ICCProfilePresent", "ICC_Profile", "true", $"Present ({payloadLen - 14:N0} bytes)", "Native JPEG APP2", payloadStart, payloadLen);
                }
            }
            else if (marker == 0xFE && payloadLen > 0)
            {
                var comBytes = ds.ReadBytes(payloadStart, Math.Min(payloadLen, 65536));
                var text = Encoding.UTF8.GetString(comBytes).TrimEnd('\0');
                AddField(fields, "Comment", "File", text, text, "Native JPEG COM", payloadStart, payloadLen);
            }
            else if (marker is 0xC0 or 0xC2 && payloadLen >= 5)
            {
                var sof = ds.ReadBytes(payloadStart, 5);
                ushort h = BinaryPrimitives.ReadUInt16BigEndian(sof.AsSpan(1, 2));
                ushort w = BinaryPrimitives.ReadUInt16BigEndian(sof.AsSpan(3, 2));
                AddField(fields, "ImageWidth", "File", w.ToString(), $"{w} px", "Native JPEG SOF", payloadStart + 3, 2);
                AddField(fields, "ImageHeight", "File", h.ToString(), $"{h} px", "Native JPEG SOF", payloadStart + 1, 2);
            }

            pos += 2 + segLen;
        }
    }

    private static void ParsePngMetadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length < 8) return;
        long pos = 8;
        while (pos + 12 <= ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            var hdr = ds.ReadBytes(pos, 8);
            uint len = BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(0, 4));
            string type = Encoding.ASCII.GetString(hdr, 4, 4);
            long dataStart = pos + 8;
            if (dataStart + len + 4 > ds.Length) break;

            if (type == "IHDR" && len >= 13)
            {
                var d = ds.ReadBytes(dataStart, 13);
                uint w = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(0, 4));
                uint h = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(4, 4));
                AddField(fields, "ImageWidth", "PNG", w.ToString(), $"{w} px", "Native PNG IHDR", dataStart, 4);
                AddField(fields, "ImageHeight", "PNG", h.ToString(), $"{h} px", "Native PNG IHDR", dataStart + 4, 4);
                AddField(fields, "BitDepth", "PNG", d[8].ToString(), $"{d[8]} bit", "Native PNG IHDR", dataStart + 8, 1);
                AddField(fields, "ColorType", "PNG", d[9].ToString(), d[9].ToString(), "Native PNG IHDR", dataStart + 9, 1);
            }
            else if (type == "tEXt" && len > 0 && len <= 4 * 1024 * 1024)
            {
                var d = ds.ReadBytes(dataStart, (int)len);
                int nul = Array.IndexOf(d, (byte)0);
                if (nul > 0)
                {
                    string key = Encoding.Latin1.GetString(d, 0, nul);
                    string val = Encoding.Latin1.GetString(d, nul + 1, d.Length - nul - 1);
                    AddField(fields, key, "PNG", val, val, "Native PNG tEXt", dataStart, len);
                    if (key.Contains("xmp", StringComparison.OrdinalIgnoreCase))
                        ParseXmpXml(val, dataStart + nul + 1, fields);
                }
            }
            else if (type == "zTXt" && len > 2 && len <= 4 * 1024 * 1024)
            {
                var d = ds.ReadBytes(dataStart, (int)len);
                int nul = Array.IndexOf(d, (byte)0);
                if (nul > 0 && nul + 2 < d.Length)
                {
                    string key = Encoding.Latin1.GetString(d, 0, nul);
                    string? val = TryDecompressZlib(d.AsSpan(nul + 2));
                    if (val is not null)
                        AddField(fields, key, "PNG", val, val, "Native PNG zTXt", dataStart, len);
                }
            }
            else if (type == "iTXt" && len > 3 && len <= 8 * 1024 * 1024)
            {
                var d = ds.ReadBytes(dataStart, (int)len);
                int nul1 = Array.IndexOf(d, (byte)0);
                if (nul1 > 0 && nul1 + 3 < d.Length)
                {
                    string key = Encoding.UTF8.GetString(d, 0, nul1);
                    byte compFlag = d[nul1 + 1];
                    int cur = nul1 + 3;
                    int nulLang = Array.IndexOf(d, (byte)0, cur);
                    if (nulLang >= 0)
                    {
                        cur = nulLang + 1;
                        int nulTrans = Array.IndexOf(d, (byte)0, cur);
                        if (nulTrans >= 0)
                        {
                            cur = nulTrans + 1;
                            var payload = d.AsSpan(cur);
                            string? val = compFlag == 1 ? TryDecompressZlib(payload) : Encoding.UTF8.GetString(payload);
                            if (val is not null)
                            {
                                AddField(fields, key, "PNG", val, val, "Native PNG iTXt", dataStart, len);
                                if (key.Contains("xmp", StringComparison.OrdinalIgnoreCase))
                                    ParseXmpXml(val, dataStart + cur, fields);
                            }
                        }
                    }
                }
            }
            else if (type == "eXIf" && len >= 8)
            {
                ParseTiffIfd(ds, dataStart, len, "EXIF", fields, ct);
            }
            else if (type == "tIME" && len == 7)
            {
                var d = ds.ReadBytes(dataStart, 7);
                ushort yr = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(0, 2));
                var ts = $"{yr:D4}-{d[2]:D2}-{d[3]:D2} {d[4]:D2}:{d[5]:D2}:{d[6]:D2}";
                AddField(fields, "ModifyDate", "PNG", ts, ts, "Native PNG tIME", dataStart, 7);
            }

            pos += 12L + len;
            if (type == "IEND") break;
        }
    }

    private static void ParseWebpMetadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length < 12) return;
        long pos = 12;
        while (pos + 8 <= ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            var ch = ds.ReadBytes(pos, 8);
            string id = Encoding.ASCII.GetString(ch, 0, 4);
            uint sz = BinaryPrimitives.ReadUInt32LittleEndian(ch.AsSpan(4, 4));
            long dataStart = pos + 8;
            if (dataStart + sz > ds.Length) break;

            if (id == "EXIF" && sz >= 8)
            {
                long tiffStart = dataStart;
                var head = ds.ReadBytes(dataStart, Math.Min(6, (int)sz));
                if (head.Length == 6 && Encoding.ASCII.GetString(head) == "Exif\0\0")
                    tiffStart += 6;
                ParseTiffIfd(ds, tiffStart, sz - (tiffStart - dataStart), "EXIF", fields, ct);
            }
            else if (id == "XMP " && sz > 0 && sz <= 4 * 1024 * 1024)
            {
                var xml = Encoding.UTF8.GetString(ds.ReadBytes(dataStart, (int)sz));
                ParseXmpXml(xml, dataStart, fields);
            }

            pos += 8L + sz + (sz % 2);
        }
    }

    private static void ParseGifMetadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length < 13) return;
        var hdr = ds.ReadBytes(0, 13);
        ushort w = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(6, 2));
        ushort h = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(8, 2));
        AddField(fields, "ImageWidth", "GIF", w.ToString(), $"{w} px", "Native GIF Header", 6, 2);
        AddField(fields, "ImageHeight", "GIF", h.ToString(), $"{h} px", "Native GIF Header", 8, 2);

        byte packed = hdr[10];
        int gct = (packed & 0x80) != 0 ? 3 * (1 << ((packed & 0x07) + 1)) : 0;
        long pos = 13 + gct;
        while (pos < ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            byte b = ds.ReadBytes(pos, 1)[0];
            if (b == 0x3B) break;
            if (b == 0x21 && pos + 2 < ds.Length)
            {
                byte label = ds.ReadBytes(pos + 1, 1)[0];
                long extStart = pos + 2;
                pos += 2;
                var sb = new List<byte>();
                while (pos < ds.Length)
                {
                    byte sz = ds.ReadBytes(pos++, 1)[0];
                    if (sz == 0) break;
                    int read = (int)Math.Min(sz, ds.Length - pos);
                    if (sb.Count < 1024 * 1024) sb.AddRange(ds.ReadBytes(pos, read));
                    pos += read;
                }
                if (label == 0xFE && sb.Count > 0)
                {
                    var comment = Encoding.UTF8.GetString([.. sb]);
                    AddField(fields, "Comment", "GIF", comment, comment, "Native GIF Comment", extStart, pos - extStart);
                }
            }
            else if (b == 0x2C && pos + 10 <= ds.Length)
            {
                byte lp = ds.ReadBytes(pos + 9, 1)[0];
                int lct = (lp & 0x80) != 0 ? 3 * (1 << ((lp & 0x07) + 1)) : 0;
                pos += 10 + lct + 1;
                while (pos < ds.Length)
                {
                    byte sz = ds.ReadBytes(pos++, 1)[0];
                    if (sz == 0) break;
                    pos = Math.Min(ds.Length, pos + sz);
                }
            }
            else break;
        }
    }

    private static void ParseId3Metadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length >= 10 && Encoding.ASCII.GetString(ds.ReadBytes(0, 3)) == "ID3")
        {
            var hdr = ds.ReadBytes(0, 10);
            int size = ((hdr[6] & 0x7F) << 21) | ((hdr[7] & 0x7F) << 14) | ((hdr[8] & 0x7F) << 7) | (hdr[9] & 0x7F);
            long end = Math.Min(ds.Length, 10L + size);
            long pos = 10;
            while (pos + 10 <= end)
            {
                ct.ThrowIfCancellationRequested();
                var fh = ds.ReadBytes(pos, 10);
                if (fh[0] == 0) break;
                string frameId = Encoding.ASCII.GetString(fh, 0, 4);
                int fSize = hdr[3] >= 4
                    ? ((fh[4] & 0x7F) << 21) | ((fh[5] & 0x7F) << 14) | ((fh[6] & 0x7F) << 7) | (fh[7] & 0x7F)
                    : BinaryPrimitives.ReadInt32BigEndian(fh.AsSpan(4, 4));
                if (fSize <= 0 || pos + 10 + fSize > end) break;

                if (frameId.StartsWith('T') && fSize > 1)
                {
                    var payload = ds.ReadBytes(pos + 10, Math.Min(fSize, 65536));
                    string txt = DecodeId3String(payload);
                    AddField(fields, Id3FrameName(frameId), "ID3v2", txt, txt, "Native ID3v2", pos, 10 + fSize);
                }
                pos += 10 + fSize;
            }
        }
    }

    private static void ParseWavInfoMetadata(IBinaryDataSource ds, List<MetadataField> fields, CancellationToken ct)
    {
        if (ds.Length < 12) return;
        long pos = 12;
        while (pos + 8 <= ds.Length)
        {
            ct.ThrowIfCancellationRequested();
            var ch = ds.ReadBytes(pos, 8);
            string id = Encoding.ASCII.GetString(ch, 0, 4);
            uint sz = BinaryPrimitives.ReadUInt32LittleEndian(ch.AsSpan(4, 4));
            if (pos + 8 + sz > ds.Length) break;

            if (id == "LIST" && sz >= 4)
            {
                var listType = Encoding.ASCII.GetString(ds.ReadBytes(pos + 8, 4));
                if (listType == "INFO")
                {
                    long sub = pos + 12;
                    long listEnd = pos + 8 + sz;
                    while (sub + 8 <= listEnd)
                    {
                        var sch = ds.ReadBytes(sub, 8);
                        string sid = Encoding.ASCII.GetString(sch, 0, 4);
                        uint ssz = BinaryPrimitives.ReadUInt32LittleEndian(sch.AsSpan(4, 4));
                        if (sub + 8 + ssz > listEnd) break;
                        var val = Encoding.UTF8.GetString(ds.ReadBytes(sub + 8, (int)Math.Min(ssz, 65536))).TrimEnd('\0');
                        AddField(fields, sid, "RIFF_INFO", val, val, "Native WAV INFO", sub, 8 + ssz);
                        sub += 8 + ssz + (ssz % 2);
                    }
                }
            }
            pos += 8L + sz + (sz % 2);
        }
    }

    public static void ParseTiffIfd(IBinaryDataSource ds, long tiffBase, long maxLen, string groupPrefix, List<MetadataField> fields, CancellationToken ct)
    {
        if (tiffBase + 8 > ds.Length || maxLen < 8) return;
        var hdr = ds.ReadBytes(tiffBase, 8);
        bool be = hdr[0] == 'M' && hdr[1] == 'M';
        if (!(be && hdr[1] == 'M' && hdr[2] == 0 && hdr[3] == 0x2A) && !(hdr[0] == 'I' && hdr[1] == 'I' && hdr[2] == 0x2A && hdr[3] == 0))
            return;

        uint firstIfd = ReadU32(hdr.AsSpan(4, 4), be);
        var queue = new Queue<(uint Offset, string Group)>();
        queue.Enqueue((firstIfd, groupPrefix));
        var visited = new HashSet<uint>();

        while (queue.Count > 0 && visited.Count < 16)
        {
            ct.ThrowIfCancellationRequested();
            var (relOff, grp) = queue.Dequeue();
            if (relOff == 0 || !visited.Add(relOff)) continue;

            long absIfd = tiffBase + relOff;
            if (absIfd + 2 > ds.Length) continue;
            ushort count = ReadU16(ds.ReadBytes(absIfd, 2), be);
            if (absIfd + 2 + count * 12L > ds.Length) continue;

            for (int i = 0; i < count; i++)
            {
                long entryOff = absIfd + 2 + i * 12L;
                var e = ds.ReadBytes(entryOff, 12);
                ushort tag = ReadU16(e.AsSpan(0, 2), be);
                ushort type = ReadU16(e.AsSpan(2, 2), be);
                uint cnt = ReadU32(e.AsSpan(4, 4), be);
                uint valOrOff = ReadU32(e.AsSpan(8, 4), be);

                if (tag == 0x8769) { queue.Enqueue((valOrOff, "ExifIFD")); continue; }
                if (tag == 0x8825) { queue.Enqueue((valOrOff, "GPS")); continue; }

                int typeSize = TiffTypeSize(type);
                long totalBytes = (long)cnt * typeSize;
                if (typeSize == 0 || cnt > 65536) continue;

                byte[] rawBytes;
                long valueOffset;
                if (totalBytes <= 4)
                {
                    rawBytes = e.AsSpan(8, (int)totalBytes).ToArray();
                    valueOffset = entryOff + 8;
                }
                else
                {
                    long absVal = tiffBase + valOrOff;
                    if (absVal + totalBytes > ds.Length) continue;
                    rawBytes = ds.ReadBytes(absVal, (int)Math.Min(totalBytes, 8192));
                    valueOffset = absVal;
                }

                string tagName = LookupTiffTagName(grp, tag);
                string formatted = FormatTiffValue(type, cnt, rawBytes, be);
                AddField(fields, tagName, grp, formatted, formatted, "Native EXIF/TIFF", valueOffset, totalBytes);
            }

            long nextPtrOff = absIfd + 2 + count * 12L;
            if (nextPtrOff + 4 <= ds.Length)
            {
                uint nextIfd = ReadU32(ds.ReadBytes(nextPtrOff, 4), be);
                if (nextIfd > 0) queue.Enqueue((nextIfd, "IFD1"));
            }
        }
    }

    private static void ParseXmpXml(string xml, long baseOffset, List<MetadataField> fields)
    {
        try
        {
            var doc = XDocument.Parse(xml, LoadOptions.None);
            foreach (var elem in doc.Descendants())
            {
                if (!elem.HasElements && !string.IsNullOrWhiteSpace(elem.Value))
                {
                    AddField(fields, elem.Name.LocalName, "XMP", elem.Value.Trim(), elem.Value.Trim(), "Native XMP", baseOffset, xml.Length);
                }
                foreach (var attr in elem.Attributes())
                {
                    if (attr.IsNamespaceDeclaration) continue;
                    if (!string.IsNullOrWhiteSpace(attr.Value))
                        AddField(fields, attr.Name.LocalName, "XMP", attr.Value.Trim(), attr.Value.Trim(), "Native XMP", baseOffset, xml.Length);
                }
            }
        }
        catch
        {
            // Ignore malformed XMP XML
        }
    }

    private static string? TryDecompressZlib(ReadOnlySpan<byte> compressed)
    {
        try
        {
            using var ms = new MemoryStream(compressed.ToArray());
            using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
            using var sr = new StreamReader(zlib, Encoding.UTF8);
            return sr.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static string DecodeId3String(byte[] payload)
    {
        byte enc = payload[0];
        var body = payload.AsSpan(1);
        return enc switch
        {
            0 => Encoding.Latin1.GetString(body).TrimEnd('\0'),
            1 => Encoding.Unicode.GetString(body).Trim('\uFEFF', '\0'),
            2 => Encoding.BigEndianUnicode.GetString(body).TrimEnd('\0'),
            3 => Encoding.UTF8.GetString(body).TrimEnd('\0'),
            _ => Encoding.UTF8.GetString(body).TrimEnd('\0')
        };
    }

    private static string Id3FrameName(string id) => id switch
    {
        "TIT2" => "Title",
        "TPE1" => "Artist",
        "TALB" => "Album",
        "TRCK" => "Track",
        "TDRC" or "TYER" => "Year",
        "TCON" => "Genre",
        "TSSE" => "Encoder",
        "TPE2" => "AlbumArtist",
        _ => id
    };

    private static ushort ReadU16(ReadOnlySpan<byte> s, bool be) =>
        be ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);

    private static uint ReadU32(ReadOnlySpan<byte> s, bool be) =>
        be ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s);

    private static int TiffTypeSize(ushort t) => t switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 0
    };

    private static string FormatTiffValue(ushort type, uint count, byte[] raw, bool be)
    {
        if (type == 2) return Encoding.UTF8.GetString(raw).TrimEnd('\0', ' ');
        if (type == 3 && raw.Length >= 2)
        {
            var vals = new List<ushort>();
            for (int i = 0; i + 1 < raw.Length && vals.Count < 8; i += 2)
                vals.Add(ReadU16(raw.AsSpan(i, 2), be));
            return string.Join(", ", vals);
        }
        if (type == 4 && raw.Length >= 4)
            return ReadU32(raw.AsSpan(0, 4), be).ToString();
        if (type == 5 && raw.Length >= 8)
        {
            var rats = new List<string>();
            for (int i = 0; i + 7 < raw.Length && rats.Count < 6; i += 8)
            {
                uint num = ReadU32(raw.AsSpan(i, 4), be);
                uint den = ReadU32(raw.AsSpan(i + 4, 4), be);
                rats.Add(den == 0 ? "0" : (num / (double)den).ToString("G6"));
            }
            return string.Join(", ", rats);
        }
        if (type == 10 && raw.Length >= 8)
        {
            int num = be ? BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(0, 4)) : BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(0, 4));
            int den = be ? BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(4, 4)) : BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4, 4));
            return den == 0 ? "0" : (num / (double)den).ToString("G6");
        }
        return Convert.ToHexString(raw.AsSpan(0, Math.Min(raw.Length, 32)));
    }

    private static string LookupTiffTagName(string group, ushort tag)
    {
        if (group == "GPS")
        {
            return tag switch
            {
                0x0000 => "GPSVersionID",
                0x0001 => "GPSLatitudeRef",
                0x0002 => "GPSLatitude",
                0x0003 => "GPSLongitudeRef",
                0x0004 => "GPSLongitude",
                0x0005 => "GPSAltitudeRef",
                0x0006 => "GPSAltitude",
                0x0007 => "GPSTimeStamp",
                0x000B => "GPSDOP",
                0x000C => "GPSSpeedRef",
                0x000D => "GPSSpeed",
                0x0010 => "GPSImgDirectionRef",
                0x0011 => "GPSImgDirection",
                0x001B => "GPSProcessingMethod",
                0x001D => "GPSDateStamp",
                0x001F => "GPSHPositioningError",
                _ => $"GPSTag_0x{tag:X4}"
            };
        }

        return tag switch
        {
            0x010E => "ImageDescription",
            0x010F => "Make",
            0x0110 => "Model",
            0x0112 => "Orientation",
            0x011A => "XResolution",
            0x011B => "YResolution",
            0x0131 => "Software",
            0x0132 => "ModifyDate",
            0x013B => "Artist",
            0x8298 => "Copyright",
            0x829A => "ExposureTime",
            0x829D => "FNumber",
            0x8827 => "ISO",
            0x9003 => "DateTimeOriginal",
            0x9004 => "CreateDate",
            0x920A => "FocalLength",
            0x9286 => "UserComment",
            0xA002 => "ExifImageWidth",
            0xA003 => "ExifImageHeight",
            0xA430 => "OwnerName",
            0xA431 => "SerialNumber",
            0xA432 => "LensInfo",
            0xA433 => "LensMake",
            0xA434 => "LensModel",
            0xA435 => "LensSerialNumber",
            _ => $"Tag_0x{tag:X4}"
        };
    }

    private static void AddField(List<MetadataField> fields, string name, string group, string raw, string formatted, string source, long? offset, long? len)
    {
        fields.Add(new MetadataField
        {
            Id = $"nat-{group}-{name}-{offset ?? fields.Count}",
            Name = name,
            Group = group,
            RawValue = raw,
            FormattedValue = formatted,
            Source = source,
            Confidence = FindingConfidence.Confirmed,
            ByteOffset = offset,
            ByteLength = len,
            IsUnknownTag = name.StartsWith("Tag_0x") || name.StartsWith("GPSTag_0x")
        });
    }
}
