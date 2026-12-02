using System.Buffers.Binary;
using System.Text;

namespace IMGX.Binary;

public sealed record DataInspectorEntry(string TypeName, string Value, string? Note = null);

public static class DataInspectorService
{
    public static IReadOnlyList<DataInspectorEntry> Inspect(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        if (bytes.IsEmpty)
            return [];

        var entries = new List<DataInspectorEntry>();

        // 1 byte
        var b0 = bytes[0];
        entries.Add(new("Binary (8-bit)", Convert.ToString(b0, 2).PadLeft(8, '0')));
        entries.Add(new("Int8", ((sbyte)b0).ToString()));
        entries.Add(new("UInt8", b0.ToString()));
        entries.Add(new("ASCII", b0 >= 32 && b0 <= 126 ? $"'{(char)b0}'" : $"0x{b0:X2} (non-printable)"));

        // 2 bytes
        if (bytes.Length >= 2)
        {
            short i16 = bigEndian ? BinaryPrimitives.ReadInt16BigEndian(bytes) : BinaryPrimitives.ReadInt16LittleEndian(bytes);
            ushort u16 = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : BinaryPrimitives.ReadUInt16LittleEndian(bytes);
            entries.Add(new("Int16", i16.ToString()));
            entries.Add(new("UInt16", u16.ToString()));
            var u16Char = bigEndian ? Encoding.BigEndianUnicode.GetString(bytes[..2]) : Encoding.Unicode.GetString(bytes[..2]);
            entries.Add(new("UTF-16 Char", char.IsControl(u16Char[0]) ? $"U+{u16:X4}" : $"'{u16Char}' (U+{u16:X4})"));
        }

        // 3 bytes RGB
        if (bytes.Length >= 3)
        {
            entries.Add(new("RGB", $"#{bytes[0]:X2}{bytes[1]:X2}{bytes[2]:X2} ({bytes[0]}, {bytes[1]}, {bytes[2]})"));
        }

        // 4 bytes
        if (bytes.Length >= 4)
        {
            int i32 = bigEndian ? BinaryPrimitives.ReadInt32BigEndian(bytes) : BinaryPrimitives.ReadInt32LittleEndian(bytes);
            uint u32 = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            float f32 = bigEndian ? BinaryPrimitives.ReadSingleBigEndian(bytes) : BinaryPrimitives.ReadSingleLittleEndian(bytes);
            entries.Add(new("Int32", i32.ToString()));
            entries.Add(new("UInt32", u32.ToString()));
            entries.Add(new("Float32", float.IsFinite(f32) ? f32.ToString("G7") : f32.ToString()));
            entries.Add(new("RGBA", $"#{bytes[0]:X2}{bytes[1]:X2}{bytes[2]:X2}{bytes[3]:X2} ({bytes[0]}, {bytes[1]}, {bytes[2]}, {bytes[3]})"));

            // Unix 32-bit epoch
            if (u32 is >= 315532800 and <= 2524608000) // 1980..2050
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds(u32);
                entries.Add(new("Unix Timestamp (32s)", dt.ToString("yyyy-MM-dd HH:mm:ss 'UTC'")));
            }
            else
            {
                entries.Add(new("Unix Timestamp (32s)", "Out of typical range (1980–2050)"));
            }

            // DOS DateTime (2 bytes time + 2 bytes date)
            var dosTime = BinaryPrimitives.ReadUInt16LittleEndian(bytes[..2]);
            var dosDate = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..4]);
            if (TryDecodeDosDateTime(dosDate, dosTime, out var dosStr))
                entries.Add(new("MS-DOS DateTime", dosStr));
        }

        // 8 bytes
        if (bytes.Length >= 8)
        {
            long i64 = bigEndian ? BinaryPrimitives.ReadInt64BigEndian(bytes) : BinaryPrimitives.ReadInt64LittleEndian(bytes);
            ulong u64 = bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(bytes) : BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            double f64 = bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(bytes) : BinaryPrimitives.ReadDoubleLittleEndian(bytes);
            entries.Add(new("Int64", i64.ToString()));
            entries.Add(new("UInt64", u64.ToString()));
            entries.Add(new("Float64", double.IsFinite(f64) ? f64.ToString("G15") : f64.ToString()));

            if (i64 is >= 315532800000 and <= 2524608000000)
            {
                entries.Add(new("Unix Timestamp (ms)", DateTimeOffset.FromUnixTimeMilliseconds(i64).ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'")));
            }

            if (i64 is >= 116444736000000000L and <= 150000000000000000L)
            {
                try
                {
                    var ft = DateTimeOffset.FromFileTime(i64).ToUniversalTime();
                    entries.Add(new("Windows FILETIME", ft.ToString("yyyy-MM-dd HH:mm:ss 'UTC'")));
                }
                catch { }
            }
        }

        // UTF-8 preview
        var utf8Len = Math.Min(bytes.Length, 16);
        var utf8Preview = Encoding.UTF8.GetString(bytes[..utf8Len]).Replace('\0', '.');
        entries.Add(new("UTF-8 Preview", utf8Preview));

        return entries;
    }

    private static bool TryDecodeDosDateTime(ushort dosDate, ushort dosTime, out string formatted)
    {
        formatted = string.Empty;
        int day = dosDate & 0x1F;
        int month = (dosDate >> 5) & 0x0F;
        int year = ((dosDate >> 9) & 0x7F) + 1980;
        int sec = (dosTime & 0x1F) * 2;
        int min = (dosTime >> 5) & 0x3F;
        int hour = (dosTime >> 11) & 0x1F;
        if (month is < 1 or > 12 || day is < 1 or > 31 || hour > 23 || min > 59 || sec > 59)
            return false;
        try
        {
            var dt = new DateTime(year, month, day, hour, min, sec);
            formatted = dt.ToString("yyyy-MM-dd HH:mm:ss");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
