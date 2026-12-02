using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SkiaSharp;

namespace IMGX.Tests;

internal sealed class TempFixtureScope : IDisposable
{
    public string RootDir { get; }

    public TempFixtureScope()
    {
        RootDir = Path.Combine(Path.GetTempPath(), "IMGX_Tests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(RootDir);
    }

    public string PathFor(string name) => Path.Combine(RootDir, name);

    public string CreateMinimalPngWithTextAndAiPrompt(string name = "sample.png", int width = 16, int height = 16)
    {
        var path = PathFor(name);
        using var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bmp.SetPixel(x, y, new SKColor((byte)(x * 15), (byte)(y * 15), 120, 255));

        using var img = SKImage.FromBitmap(bmp);
        using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
        var raw = encoded.ToArray();

        // Inject a valid tEXt chunk ("parameters" with A1111 prompt) right before IEND
        int iendPos = raw.Length - 12;
        var textPayload = Encoding.Latin1.GetBytes("parameters\0a mountain landscape\nNegative prompt: blurry\nSteps: 20, Sampler: Euler a, CFG scale: 7, Seed: 123456, Model: testModel");
        var chunk = BuildPngChunk("tEXt", textPayload);

        using var ms = new MemoryStream();
        ms.Write(raw, 0, iendPos);
        ms.Write(chunk, 0, chunk.Length);
        ms.Write(raw, iendPos, 12);
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    public string CreateJpegWithExifGpsAndComment(string name = "photo.jpg", byte[]? trailingBytes = null, bool includeEmbeddedThumbnail = false)
    {
        var path = PathFor(name);
        using var bmp = new SKBitmap(32, 24, SKColorType.Rgba8888, SKAlphaType.Opaque);
        bmp.Erase(new SKColor(40, 120, 200, 255));
        using var img = SKImage.FromBitmap(bmp);
        using var enc = img.Encode(SKEncodedImageFormat.Jpeg, 92);
        var jpeg = enc.ToArray();

        // Build a synthetic Little-Endian TIFF/EXIF APP1 with Make, Model, Artist, GPSLatitude, GPSLongitude
        var exif = BuildSyntheticExifApp1(includeEmbeddedThumbnail);
        var comText = "Test JPEG Comment"u8.ToArray();
        var comSeg = new byte[4 + comText.Length];
        comSeg[0] = 0xFF; comSeg[1] = 0xFE;
        BinaryPrimitives.WriteUInt16BigEndian(comSeg.AsSpan(2, 2), (ushort)(2 + comText.Length));
        comText.CopyTo(comSeg, 4);

        using var ms = new MemoryStream();
        ms.Write(jpeg, 0, 2); // FF D8
        ms.Write(exif, 0, exif.Length);
        ms.Write(comSeg, 0, comSeg.Length);
        ms.Write(jpeg, 2, jpeg.Length - 2);
        if (trailingBytes is not null)
            ms.Write(trailingBytes, 0, trailingBytes.Length);

        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    public string CreateDocxWithCommentsAndAuthor(string name = "doc.docx")
    {
        var path = PathFor(name);
        using (var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(new Paragraph(new Run(new Text("Hello IMGX")))));
            var commentsPart = main.AddNewPart<WordprocessingCommentsPart>();
            commentsPart.Comments = new Comments(
                new Comment { Id = "1", Author = "Reviewer Alice", InnerXml = "<w:p xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:r><w:t>Confidential note</w:t></w:r></w:p>" });
            doc.PackageProperties.Creator = "Alice Smith";
            doc.PackageProperties.LastModifiedBy = "Bob Jones";
            doc.PackageProperties.Revision = "4";
        }
        return path;
    }

    public string CreatePdfWithJavaScript(string name = "scripted.pdf")
    {
        var path = PathFor(name);
        const string pdf =
            "%PDF-1.4\n" +
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R /OpenAction << /S /JavaScript /JS (app.alert('test')) >> >>\nendobj\n" +
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>\nendobj\n" +
            "xref\n0 4\n0000000000 65535 f \n0000000009 00000 n \n0000000112 00000 n \n0000000169 00000 n \n" +
            "trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n240\n%%EOF\n";
        File.WriteAllText(path, pdf, Encoding.ASCII);
        return path;
    }

    public string CreateZipWithTraversalEntry(string name = "unsafe.zip")
    {
        var path = PathFor(name);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var e = zip.CreateEntry("../../evil.txt");
        using var w = new StreamWriter(e.Open());
        w.Write("payload");
        zip.Comment = "Test Archive Comment";
        return path;
    }

    private static byte[] BuildPngChunk(string type, byte[] data)
    {
        var typeAndData = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, typeAndData.AsSpan(0, 4));
        data.CopyTo(typeAndData, 4);
        uint crc = IMGX.Forensics.HashCalculator.ComputeCrc32(typeAndData);

        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(0, 4), (uint)data.Length);
        typeAndData.CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length, 4), crc);
        return chunk;
    }

    private static byte[] BuildSyntheticExifApp1(bool includeThumb)
    {
        // Build TIFF LE payload inside EXIF APP1
        using var tiff = new MemoryStream();
        using var bw = new BinaryWriter(tiff);
        bw.Write("II"u8.ToArray());
        bw.Write((ushort)42);
        bw.Write((uint)8); // IFD0 at offset 8

        // IFD0: 4 entries (Make, Model, Artist, GPSIFD)
        long ifd0Pos = 8;
        bw.Write((ushort)4);
        long entriesStart = ifd0Pos + 2;
        bw.Write(new byte[4 * 12 + 4]); // reserve IFD0 entries + next IFD ptr

        uint WriteAscii(string s)
        {
            uint off = (uint)tiff.Position;
            bw.Write(Encoding.ASCII.GetBytes(s + "\0"));
            return off;
        }
        void WriteEntry(int idx, ushort tag, ushort type, uint count, uint valOrOff)
        {
            long cur = tiff.Position;
            tiff.Position = entriesStart + idx * 12;
            bw.Write(tag); bw.Write(type); bw.Write(count); bw.Write(valOrOff);
            tiff.Position = cur;
        }

        uint makeOff = WriteAscii("TestCam");
        uint modelOff = WriteAscii("ModelX");
        uint artistOff = WriteAscii("Jane Doe");
        uint gpsIfdOff = (uint)tiff.Position;

        // GPS IFD: 4 entries (LatRef='N', Lat=42,30,0, LonRef='E', Lon=23,15,0)
        bw.Write((ushort)4);
        long gpsEntries = tiff.Position;
        bw.Write(new byte[4 * 12 + 4]);

        uint latValOff = (uint)tiff.Position;
        WriteRational(bw, 42, 1); WriteRational(bw, 30, 1); WriteRational(bw, 0, 1);
        uint lonValOff = (uint)tiff.Position;
        WriteRational(bw, 23, 1); WriteRational(bw, 15, 1); WriteRational(bw, 0, 1);

        void WriteGpsEntry(int idx, ushort tag, ushort type, uint count, uint valOrOff)
        {
            long cur = tiff.Position;
            tiff.Position = gpsEntries + idx * 12;
            bw.Write(tag); bw.Write(type); bw.Write(count); bw.Write(valOrOff);
            tiff.Position = cur;
        }

        WriteGpsEntry(0, 0x0001, 2, 2, BitConverter.ToUInt32([(byte)'N', 0, 0, 0]));
        WriteGpsEntry(1, 0x0002, 5, 3, latValOff);
        WriteGpsEntry(2, 0x0003, 2, 2, BitConverter.ToUInt32([(byte)'E', 0, 0, 0]));
        WriteGpsEntry(3, 0x0004, 5, 3, lonValOff);

        WriteEntry(0, 0x010F, 2, 8, makeOff);
        WriteEntry(1, 0x0110, 2, 7, modelOff);
        WriteEntry(2, 0x013B, 2, 9, artistOff);
        WriteEntry(3, 0x8825, 4, 1, gpsIfdOff);

        if (includeThumb)
        {
            // Append tiny valid JPEG markers FF D8 FF D9 at end of APP1
            tiff.Position = tiff.Length;
            bw.Write(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x02, 0xFF, 0xD9 });
        }

        var tiffBytes = tiff.ToArray();
        var seg = new byte[10 + tiffBytes.Length];
        seg[0] = 0xFF; seg[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(seg.AsSpan(2, 2), (ushort)(8 + tiffBytes.Length));
        Encoding.ASCII.GetBytes("Exif\0\0", seg.AsSpan(4, 6));
        tiffBytes.CopyTo(seg, 10);
        return seg;
    }

    private static void WriteRational(BinaryWriter bw, uint num, uint den)
    {
        bw.Write(num);
        bw.Write(den);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(RootDir)) Directory.Delete(RootDir, true); } catch { }
    }
}
