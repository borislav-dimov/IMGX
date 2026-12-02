using System.Diagnostics;
using System.Security.Cryptography;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Forensics;

public sealed class HashCalculator : IHashCalculator
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public async Task<HashSummary> ComputeHashesAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();

        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        uint crc = 0xFFFFFFFFu;

        await using var fs = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 128 * 1024,
            useAsync: true);

        var buffer = new byte[128 * 1024];
        int bytesRead;
        while ((bytesRead = await fs.ReadAsync(buffer, cancellationToken)) > 0)
        {
            var span = buffer.AsSpan(0, bytesRead);
            md5.AppendData(span);
            sha1.AppendData(span);
            sha256.AppendData(span);
            sha512.AppendData(span);
            crc = UpdateCrc32(crc, span);
        }

        crc ^= 0xFFFFFFFFu;
        sw.Stop();

        return new HashSummary
        {
            Md5 = Convert.ToHexStringLower(md5.GetHashAndReset()),
            Sha1 = Convert.ToHexStringLower(sha1.GetHashAndReset()),
            Sha256 = Convert.ToHexStringLower(sha256.GetHashAndReset()),
            Sha512 = Convert.ToHexStringLower(sha512.GetHashAndReset()),
            Crc32 = crc.ToString("x8"),
            ElapsedMs = sw.ElapsedMilliseconds
        };
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
            crc = (crc >> 8) ^ Crc32Table[(crc ^ b) & 0xFF];
        return crc;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
