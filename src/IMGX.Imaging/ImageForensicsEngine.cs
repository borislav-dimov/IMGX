using System.Buffers.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using SkiaSharp;

namespace IMGX.Imaging;

public enum ImageViewMode
{
    Original,
    RedChannel,
    GreenChannel,
    BlueChannel,
    AlphaChannel,
    Grayscale,
    BitPlane,
    ErrorLevelAnalysis
}

public sealed class ImageForensicsEngine : IImageForensicsEngine
{
    private readonly IBinaryReaderFactory _readerFactory;

    public ImageForensicsEngine(IBinaryReaderFactory readerFactory)
    {
        _readerFactory = readerFactory;
    }

    public bool CanAnalyze(FormatDescriptor format) =>
        format.FormatId is "JPEG" or "PNG" or "WEBP" or "BMP" or "GIF" or "ICO" or "TIFF" or "DNG";

    public Task<ImageForensicsSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        IReadOnlyList<MetadataField> metadata,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            if (!CanAnalyze(format))
                return null;

            using var bmp = DecodeBitmapSafely(filePath);
            if (bmp is null || bmp.Width <= 0 || bmp.Height <= 0)
                return null;

            var histR = new int[256];
            var histG = new int[256];
            var histB = new int[256];
            var histL = new int[256];

            long rLsbOnes = 0, gLsbOnes = 0, bLsbOnes = 0;
            long totalPixels = (long)bmp.Width * bmp.Height;

            // Sample stride if image is huge (> 16 MP) to keep UI snappy
            int stride = totalPixels > 16_000_000 ? 2 : 1;
            long sampled = 0;

            var pixels = bmp.Pixels;
            for (int y = 0; y < bmp.Height; y += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int rowOff = y * bmp.Width;
                for (int x = 0; x < bmp.Width; x += stride)
                {
                    var c = pixels[rowOff + x];
                    histR[c.Red]++;
                    histG[c.Green]++;
                    histB[c.Blue]++;
                    int lum = (int)Math.Clamp(0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue, 0, 255);
                    histL[lum]++;

                    if ((c.Red & 1) == 1) rLsbOnes++;
                    if ((c.Green & 1) == 1) gLsbOnes++;
                    if ((c.Blue & 1) == 1) bLsbOnes++;
                    sampled++;
                }
            }

            // Metadata dimension consistency check
            int? metaW = TryFindIntTag(metadata, "ExifImageWidth", "ImageWidth");
            int? metaH = TryFindIntTag(metadata, "ExifImageHeight", "ImageHeight");
            bool? dimMatch = metaW.HasValue && metaH.HasValue
                ? ((metaW == bmp.Width && metaH == bmp.Height) || (metaW == bmp.Height && metaH == bmp.Width))
                : null;

            // JPEG quantization tables & quality estimate
            var dqtSummaries = new List<string>();
            int? estQuality = null;
            byte[]? thumbBytes = null;
            int? thumbW = null, thumbH = null;

            if (format.FormatId == "JPEG")
            {
                (dqtSummaries, estQuality, thumbBytes) = InspectJpegTablesAndThumbnail(filePath);
            }
            if (thumbBytes is not null)
            {
                using var tb = SKBitmap.Decode(thumbBytes);
                if (tb is not null)
                {
                    thumbW = tb.Width;
                    thumbH = tb.Height;
                }
            }

            // Steganography statistical indicators (passive, non-conclusive)
            var stego = new List<StegoIndicator>();
            if (sampled > 0)
            {
                double rRatio = rLsbOnes / (double)sampled;
                double gRatio = gLsbOnes / (double)sampled;
                double bRatio = bLsbOnes / (double)sampled;
                stego.Add(new StegoIndicator
                {
                    IndicatorName = "LSB Bit-0 Balance (R/G/B)",
                    Observation = $"Ones ratio: R={rRatio:P2}, G={gRatio:P2}, B={bRatio:P2}",
                    Confidence = FindingConfidence.Experimental
                });

                if (Math.Abs(rRatio - 0.5) < 0.005 && Math.Abs(gRatio - 0.5) < 0.005 && Math.Abs(bRatio - 0.5) < 0.005 && format.FormatId == "PNG")
                {
                    stego.Add(new StegoIndicator
                    {
                        IndicatorName = "Near-Uniform LSB Distribution",
                        Observation = "All three RGB channels exhibit ~50.0% LSB distribution in lossless PNG data, which can occur in uniform noise, dithered graphics, or LSB embedding.",
                        Confidence = FindingConfidence.Experimental
                    });
                }
            }

            return new ImageForensicsSummary
            {
                Width = bmp.Width,
                Height = bmp.Height,
                BitsPerPixel = bmp.BytesPerPixel * 8,
                ColorType = bmp.ColorType.ToString(),
                HasAlpha = bmp.AlphaType != SKAlphaType.Opaque,
                MetadataWidth = metaW,
                MetadataHeight = metaH,
                DimensionsMatchMetadata = dimMatch,
                EmbeddedThumbnailBytes = thumbBytes,
                ThumbnailWidth = thumbW,
                ThumbnailHeight = thumbH,
                JpegQuantizationSummaries = dqtSummaries,
                EstimatedJpegQuality = estQuality,
                HistogramR = histR,
                HistogramG = histG,
                HistogramB = histB,
                HistogramLuma = histL,
                StegoIndicators = stego
            };
        }, cancellationToken);
    }

    public static (string AverageHash, string DifferenceHash, string PerceptualHash)? ComputePerceptualHashes(string filePath)
    {
        using var bmp = DecodeBitmapSafely(filePath);
        if (bmp is null || bmp.Width <= 0 || bmp.Height <= 0)
            return null;

        return (ComputeAverageHash(bmp), ComputeDifferenceHash(bmp), ComputeDctPerceptualHash(bmp));
    }

    public static int HammingDistanceHex(string hexA, string hexB)
    {
        if (hexA.Length != hexB.Length) return -1;
        var a = Convert.FromHexString(hexA);
        var b = Convert.FromHexString(hexB);
        int dist = 0;
        for (int i = 0; i < a.Length; i++)
            dist += System.Numerics.BitOperations.PopCount((uint)(a[i] ^ b[i]));
        return dist;
    }

    private static string ComputeAverageHash(SKBitmap src)
    {
        using var small = src.Resize(new SKImageInfo(8, 8, SKColorType.Bgra8888), SKSamplingOptions.Default);
        if (small is null) return string.Empty;
        var luma = new double[64];
        double sum = 0;
        var px = small.Pixels;
        for (int i = 0; i < 64; i++)
        {
            luma[i] = 0.2126 * px[i].Red + 0.7152 * px[i].Green + 0.0722 * px[i].Blue;
            sum += luma[i];
        }
        double avg = sum / 64.0;
        ulong hash = 0;
        for (int i = 0; i < 64; i++)
        {
            if (luma[i] >= avg) hash |= 1UL << i;
        }
        return hash.ToString("x16");
    }

    private static string ComputeDifferenceHash(SKBitmap src)
    {
        using var small = src.Resize(new SKImageInfo(9, 8, SKColorType.Bgra8888), SKSamplingOptions.Default);
        if (small is null) return string.Empty;
        var px = small.Pixels;
        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var c1 = px[y * 9 + x];
                var c2 = px[y * 9 + x + 1];
                double l1 = 0.2126 * c1.Red + 0.7152 * c1.Green + 0.0722 * c1.Blue;
                double l2 = 0.2126 * c2.Red + 0.7152 * c2.Green + 0.0722 * c2.Blue;
                if (l1 > l2) hash |= 1UL << bit;
                bit++;
            }
        }
        return hash.ToString("x16");
    }

    private static string ComputeDctPerceptualHash(SKBitmap src)
    {
        using var small = src.Resize(new SKImageInfo(32, 32, SKColorType.Bgra8888), SKSamplingOptions.Default);
        if (small is null) return string.Empty;
        var px = small.Pixels;
        var vals = new double[32, 32];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                var c = px[y * 32 + x];
                vals[y, x] = 0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue;
            }

        // Compute top-left 8x8 DCT coefficients
        var dct = new double[64];
        for (int u = 0; u < 8; u++)
        {
            for (int v = 0; v < 8; v++)
            {
                double sum = 0;
                for (int x = 0; x < 32; x++)
                {
                    double cosX = Math.Cos((2 * x + 1) * u * Math.PI / 64.0);
                    for (int y = 0; y < 32; y++)
                    {
                        sum += vals[y, x] * cosX * Math.Cos((2 * y + 1) * v * Math.PI / 64.0);
                    }
                }
                dct[u * 8 + v] = sum;
            }
        }

        // Median of 63 AC terms (excluding DC [0])
        var sorted = dct.Skip(1).OrderBy(d => d).ToArray();
        double median = sorted[sorted.Length / 2];

        ulong hash = 0;
        for (int i = 0; i < 64; i++)
        {
            if (i > 0 && dct[i] > median)
                hash |= 1UL << i;
        }
        return hash.ToString("x16");
    }

    public static SKBitmap? DecodeBitmapSafely(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return SKBitmap.Decode(fs);
        }
        catch
        {
            return null;
        }
    }

    private (List<string> Summaries, int? EstQuality, byte[]? Thumbnail) InspectJpegTablesAndThumbnail(string filePath)
    {
        var summaries = new List<string>();
        int? estQuality = null;
        byte[]? thumb = null;

        try
        {
            using var ds = _readerFactory.OpenReadOnly(filePath);
            long pos = 2;
            var buf2 = new byte[2];
            while (pos + 4 <= ds.Length)
            {
                ds.Read(pos, buf2);
                if (buf2[0] != 0xFF) break;
                if (buf2[1] == 0xFF) { pos++; continue; }
                byte m = buf2[1];
                if (m is 0xD9 or 0xDA) break;
                if (m is 0x00 or 0x01 or (>= 0xD0 and <= 0xD7)) { pos += 2; continue; }
                ushort segLen = BinaryPrimitives.ReadUInt16BigEndian(ds.ReadBytes(pos + 2, 2));
                if (segLen < 2 || pos + 2 + segLen > ds.Length) break;

                if (m == 0xDB && segLen >= 67) // DQT
                {
                    var dqt = ds.ReadBytes(pos + 4, Math.Min(segLen - 2, 260));
                    int p = 0;
                    while (p < dqt.Length)
                    {
                        byte pqTq = dqt[p++];
                        int precision = (pqTq >> 4) == 0 ? 8 : 16;
                        int tableId = pqTq & 0x0F;
                        int elemBytes = precision == 8 ? 64 : 128;
                        if (p + elemBytes > dqt.Length) break;

                        int sum = 0;
                        for (int k = 0; k < 64; k++)
                            sum += precision == 8 ? dqt[p + k] : BinaryPrimitives.ReadUInt16BigEndian(dqt.AsSpan(p + k * 2, 2));

                        double avgQ = sum / 64.0;
                        summaries.Add($"DQT Table {tableId} ({precision}-bit): mean coeff {avgQ:F1}");
                        if (tableId == 0 && precision == 8)
                        {
                            // Standard IJG approximation from luminance table mean
                            estQuality = Math.Clamp((int)Math.Round(100.0 - (avgQ - 1.0) * 1.15), 1, 100);
                        }
                        p += elemBytes;
                    }
                }
                else if (m == 0xE1 && segLen > 24 && thumb is null)
                {
                    // Search inside APP1 for an embedded EXIF thumbnail JPEG (FF D8 FF ... FF D9)
                    var app1 = ds.ReadBytes(pos + 4, Math.Min(segLen - 2, 65536));
                    for (int i = 6; i < app1.Length - 4; i++)
                    {
                        if (app1[i] == 0xFF && app1[i + 1] == 0xD8 && app1[i + 2] == 0xFF)
                        {
                            for (int j = i + 4; j < app1.Length - 1; j++)
                            {
                                if (app1[j] == 0xFF && app1[j + 1] == 0xD9)
                                {
                                    thumb = app1[i..(j + 2)];
                                    break;
                                }
                            }
                            if (thumb is not null) break;
                        }
                    }
                }

                pos += 2 + segLen;
            }
        }
        catch { }

        return (summaries, estQuality, thumb);
    }

    private static int? TryFindIntTag(IReadOnlyList<MetadataField> fields, params string[] names)
    {
        foreach (var n in names)
        {
            var f = fields.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (f is not null && int.TryParse(f.RawValue.Split(' ')[0], out var val) && val > 0)
                return val;
        }
        return null;
    }
}

public static class ImageTransformService
{
    public static byte[] RenderViewPng(
        string filePath,
        ImageViewMode mode,
        int bitPlaneChannel = 0, // 0=R, 1=G, 2=B, 3=Luma
        int bitIndex = 0,
        int elaGain = 12)
    {
        using var bmp = ImageForensicsEngine.DecodeBitmapSafely(filePath);
        if (bmp is null) return [];

        using var outBmp = new SKBitmap(bmp.Width, bmp.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var src = bmp.Pixels;
        var dst = new SKColor[src.Length];

        if (mode == ImageViewMode.ErrorLevelAnalysis)
        {
            // Experimental ELA: re-encode at JPEG quality 90 and compute scaled absolute difference
            using var img = SKImage.FromBitmap(bmp);
            using var encoded = img.Encode(SKEncodedImageFormat.Jpeg, 90);
            using var redecoded = SKBitmap.Decode(encoded);
            var rePx = redecoded.Pixels;
            for (int i = 0; i < src.Length; i++)
            {
                var a = src[i];
                var b = rePx[i];
                byte dr = (byte)Math.Clamp(Math.Abs(a.Red - b.Red) * elaGain, 0, 255);
                byte dg = (byte)Math.Clamp(Math.Abs(a.Green - b.Green) * elaGain, 0, 255);
                byte db = (byte)Math.Clamp(Math.Abs(a.Blue - b.Blue) * elaGain, 0, 255);
                dst[i] = new SKColor(dr, dg, db, 255);
            }
        }
        else
        {
            int mask = 1 << Math.Clamp(bitIndex, 0, 7);
            for (int i = 0; i < src.Length; i++)
            {
                var c = src[i];
                dst[i] = mode switch
                {
                    ImageViewMode.Original => c,
                    ImageViewMode.RedChannel => new SKColor(c.Red, 0, 0, 255),
                    ImageViewMode.GreenChannel => new SKColor(0, c.Green, 0, 255),
                    ImageViewMode.BlueChannel => new SKColor(0, 0, c.Blue, 255),
                    ImageViewMode.AlphaChannel => new SKColor(c.Alpha, c.Alpha, c.Alpha, 255),
                    ImageViewMode.Grayscale => ToGray(c),
                    ImageViewMode.BitPlane => ExtractBitPlane(c, bitPlaneChannel, mask),
                    _ => c
                };
            }
        }

        outBmp.Pixels = dst;
        using var outImg = SKImage.FromBitmap(outBmp);
        using var png = outImg.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public static (byte[] DiffPng, double SimilarityPercent) RenderPixelDiffPng(string leftPath, string rightPath, int gain = 8)
    {
        using var left = ImageForensicsEngine.DecodeBitmapSafely(leftPath);
        using var right = ImageForensicsEngine.DecodeBitmapSafely(rightPath);
        if (left is null || right is null) return ([], 0);

        int w = Math.Min(left.Width, right.Width);
        int h = Math.Min(left.Height, right.Height);
        using var outBmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var lPx = left.Pixels;
        var rPx = right.Pixels;
        var dst = new SKColor[w * h];

        double totalDiff = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var a = lPx[y * left.Width + x];
                var b = rPx[y * right.Width + x];
                int dr = Math.Abs(a.Red - b.Red);
                int dg = Math.Abs(a.Green - b.Green);
                int db = Math.Abs(a.Blue - b.Blue);
                totalDiff += (dr + dg + db) / (3.0 * 255.0);
                dst[y * w + x] = new SKColor(
                    (byte)Math.Clamp(dr * gain, 0, 255),
                    (byte)Math.Clamp(dg * gain, 0, 255),
                    (byte)Math.Clamp(db * gain, 0, 255),
                    255);
            }
        }

        outBmp.Pixels = dst;
        using var outImg = SKImage.FromBitmap(outBmp);
        using var png = outImg.Encode(SKEncodedImageFormat.Png, 100);
        double sim = Math.Max(0, (1.0 - totalDiff / (w * h)) * 100.0);
        return (png.ToArray(), Math.Round(sim, 2));
    }

    private static SKColor ToGray(SKColor c)
    {
        byte l = (byte)Math.Clamp(0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue, 0, 255);
        return new SKColor(l, l, l, 255);
    }

    private static SKColor ExtractBitPlane(SKColor c, int ch, int mask)
    {
        byte val = ch switch
        {
            0 => (c.Red & mask) != 0 ? (byte)255 : (byte)0,
            1 => (c.Green & mask) != 0 ? (byte)255 : (byte)0,
            2 => (c.Blue & mask) != 0 ? (byte)255 : (byte)0,
            _ => (((byte)(0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue)) & mask) != 0 ? (byte)255 : (byte)0
        };
        return new SKColor(val, val, val, 255);
    }
}
