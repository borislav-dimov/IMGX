using System.Text;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Binary;

public sealed record BinaryBookmark(string Id, string Label, long Offset, int Length);

public static class HexFormatter
{
    public static string FormatRow(long rowOffset, ReadOnlySpan<byte> rowBytes, int bytesPerRow, bool showUtf8 = false)
    {
        var sb = new StringBuilder(128);
        sb.Append(rowOffset.ToString("X8"));
        sb.Append("  ");

        for (var i = 0; i < bytesPerRow; i++)
        {
            if (i < rowBytes.Length)
                sb.Append(rowBytes[i].ToString("X2")).Append(' ');
            else
                sb.Append("   ");

            if (i == bytesPerRow / 2 - 1)
                sb.Append(' ');
        }

        sb.Append(' ');
        if (showUtf8)
        {
            var str = Encoding.UTF8.GetString(rowBytes);
            foreach (var ch in str)
                sb.Append(char.IsControl(ch) ? '.' : ch);
        }
        else
        {
            for (var i = 0; i < rowBytes.Length; i++)
            {
                var b = rowBytes[i];
                sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
            }
        }

        return sb.ToString();
    }
}

public static class BinaryDiffService
{
    public static (bool ExactMatch, long DifferingByteCount, IReadOnlyList<BinaryDiffRegion> Regions) Compare(
        IBinaryDataSource left,
        IBinaryDataSource right,
        int maxRegions = 250,
        CancellationToken ct = default)
    {
        var minLen = Math.Min(left.Length, right.Length);
        var maxLen = Math.Max(left.Length, right.Length);
        long diffCount = Math.Abs(left.Length - right.Length);

        var regions = new List<BinaryDiffRegion>();
        const int chunkSize = 256 * 1024;
        var bufL = new byte[chunkSize];
        var bufR = new byte[chunkSize];

        long offset = 0;
        long? activeDiffStart = null;
        long activeDiffLen = 0;

        while (offset < minLen)
        {
            ct.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(chunkSize, minLen - offset);
            left.Read(offset, bufL.AsSpan(0, toRead));
            right.Read(offset, bufR.AsSpan(0, toRead));

            for (var i = 0; i < toRead; i++)
            {
                if (bufL[i] != bufR[i])
                {
                    diffCount++;
                    if (activeDiffStart is null)
                    {
                        activeDiffStart = offset + i;
                        activeDiffLen = 1;
                    }
                    else
                    {
                        activeDiffLen++;
                    }
                }
                else if (activeDiffStart.HasValue)
                {
                    if (regions.Count < maxRegions)
                        regions.Add(BuildRegion(left, right, activeDiffStart.Value, activeDiffLen));
                    activeDiffStart = null;
                    activeDiffLen = 0;
                }
            }

            offset += toRead;
        }

        if (activeDiffStart.HasValue && regions.Count < maxRegions)
            regions.Add(BuildRegion(left, right, activeDiffStart.Value, activeDiffLen));

        if (left.Length != right.Length && regions.Count < maxRegions)
        {
            regions.Add(new BinaryDiffRegion
            {
                StartOffset = minLen,
                Length = maxLen - minLen,
                LeftHexPreview = left.Length > minLen ? Convert.ToHexString(left.ReadBytes(minLen, 16)) : "(EOF)",
                RightHexPreview = right.Length > minLen ? Convert.ToHexString(right.ReadBytes(minLen, 16)) : "(EOF)"
            });
        }

        return (diffCount == 0, diffCount, regions);
    }

    private static BinaryDiffRegion BuildRegion(IBinaryDataSource left, IBinaryDataSource right, long start, long len)
    {
        var previewLen = (int)Math.Min(16, len);
        return new BinaryDiffRegion
        {
            StartOffset = start,
            Length = len,
            LeftHexPreview = Convert.ToHexString(left.ReadBytes(start, previewLen)),
            RightHexPreview = Convert.ToHexString(right.ReadBytes(start, previewLen))
        };
    }
}
