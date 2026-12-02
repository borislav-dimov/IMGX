using System.Globalization;
using System.Text;
using IMGX.Core.Interfaces;

namespace IMGX.Binary;

public enum BinarySearchMode
{
    HexPattern,
    Ascii,
    Utf8,
    Utf16Le,
    Utf16Be
}

public sealed record BinarySearchMatch(long Offset, int Length, string PreviewHex);

public static class BinarySearchService
{
    public static bool TryParseHexPattern(string input, out byte?[] pattern)
    {
        pattern = [];
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var tokens = input.Trim()
            .Replace("-", " ", StringComparison.Ordinal)
            .Replace("0x", "", StringComparison.OrdinalIgnoreCase)
            .Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length == 1 && tokens[0].Length > 2 && tokens[0].Length % 2 == 0)
        {
            var raw = tokens[0];
            tokens = Enumerable.Range(0, raw.Length / 2)
                .Select(i => raw.Substring(i * 2, 2))
                .ToArray();
        }

        var list = new List<byte?>(tokens.Length);
        foreach (var token in tokens)
        {
            if (token is "??" or "**" or "?")
            {
                list.Add(null);
            }
            else if (byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                list.Add(b);
            }
            else
            {
                return false;
            }
        }

        pattern = [.. list];
        return pattern.Length > 0;
    }

    public static IReadOnlyList<BinarySearchMatch> Search(
        IBinaryDataSource source,
        string query,
        BinarySearchMode mode,
        bool caseSensitive = false,
        int maxResults = 500,
        CancellationToken cancellationToken = default)
    {
        if (source.Length == 0 || string.IsNullOrEmpty(query))
            return [];

        if (mode == BinarySearchMode.HexPattern)
        {
            if (!TryParseHexPattern(query, out var pattern))
                return [];
            return SearchPattern(source, pattern, maxResults, cancellationToken);
        }

        Encoding enc = mode switch
        {
            BinarySearchMode.Ascii => Encoding.ASCII,
            BinarySearchMode.Utf8 => Encoding.UTF8,
            BinarySearchMode.Utf16Le => Encoding.Unicode,
            BinarySearchMode.Utf16Be => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8
        };

        var exactBytes = enc.GetBytes(query);
        if (exactBytes.Length == 0)
            return [];

        if (caseSensitive)
        {
            var p = exactBytes.Select(b => (byte?)b).ToArray();
            return SearchPattern(source, p, maxResults, cancellationToken);
        }

        // Case-insensitive search: compute lower and upper byte variants for ASCII-range characters
        var lower = enc.GetBytes(query.ToLowerInvariant());
        var upper = enc.GetBytes(query.ToUpperInvariant());
        if (lower.Length == upper.Length)
            return SearchDualPattern(source, lower, upper, maxResults, cancellationToken);

        return SearchPattern(source, exactBytes.Select(b => (byte?)b).ToArray(), maxResults, cancellationToken);
    }

    private static IReadOnlyList<BinarySearchMatch> SearchPattern(
        IBinaryDataSource source,
        byte?[] pattern,
        int maxResults,
        CancellationToken ct)
    {
        var results = new List<BinarySearchMatch>();
        const int chunkSize = 1024 * 1024;
        var overlap = Math.Max(0, pattern.Length - 1);
        var buffer = new byte[chunkSize + overlap];
        long offset = 0;

        while (offset < source.Length && results.Count < maxResults)
        {
            ct.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(buffer.Length, source.Length - offset);
            var read = source.Read(offset, buffer.AsSpan(0, toRead));
            if (read < pattern.Length)
                break;

            var limit = read - pattern.Length;
            for (var i = 0; i <= limit; i++)
            {
                var matched = true;
                for (var j = 0; j < pattern.Length; j++)
                {
                    var expected = pattern[j];
                    if (expected.HasValue && buffer[i + j] != expected.Value)
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                {
                    var slice = buffer.AsSpan(i, Math.Min(16, read - i));
                    results.Add(new BinarySearchMatch(offset + i, pattern.Length, Convert.ToHexString(slice)));
                    if (results.Count >= maxResults)
                        break;
                }
            }

            offset += chunkSize;
        }

        return results;
    }

    private static IReadOnlyList<BinarySearchMatch> SearchDualPattern(
        IBinaryDataSource source,
        byte[] lower,
        byte[] upper,
        int maxResults,
        CancellationToken ct)
    {
        var results = new List<BinarySearchMatch>();
        const int chunkSize = 1024 * 1024;
        var overlap = Math.Max(0, lower.Length - 1);
        var buffer = new byte[chunkSize + overlap];
        long offset = 0;

        while (offset < source.Length && results.Count < maxResults)
        {
            ct.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(buffer.Length, source.Length - offset);
            var read = source.Read(offset, buffer.AsSpan(0, toRead));
            if (read < lower.Length)
                break;

            var limit = read - lower.Length;
            for (var i = 0; i <= limit; i++)
            {
                var matched = true;
                for (var j = 0; j < lower.Length; j++)
                {
                    var b = buffer[i + j];
                    if (b != lower[j] && b != upper[j])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                {
                    var slice = buffer.AsSpan(i, Math.Min(16, read - i));
                    results.Add(new BinarySearchMatch(offset + i, lower.Length, Convert.ToHexString(slice)));
                    if (results.Count >= maxResults)
                        break;
                }
            }

            offset += chunkSize;
        }

        return results;
    }
}
