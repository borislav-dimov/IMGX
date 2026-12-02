using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Multimedia;

public sealed class MultimediaAnalyzer : IMultimediaAnalyzer
{
    private readonly IExternalToolLocator _tools;

    public MultimediaAnalyzer(IExternalToolLocator tools) => _tools = tools;

    public bool CanAnalyze(FormatDescriptor format) =>
        format.Category is FileCategory.Video or FileCategory.Audio;

    public async Task<MultimediaSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken)
    {
        if (!CanAnalyze(format))
            return null;

        if (string.IsNullOrWhiteSpace(_tools.FfprobePath) || !File.Exists(_tools.FfprobePath))
        {
            return new MultimediaSummary
            {
                IsAvailable = false,
                UnavailableReason = "FFprobe executable was not found. Run scripts/setup-tools.ps1 or install FFmpeg."
            };
        }

        var json = await RunFfprobeAsync(filePath, cancellationToken);
        if (json is null)
        {
            return new MultimediaSummary
            {
                IsAvailable = false,
                UnavailableReason = "FFprobe could not parse this media container."
            };
        }

        using var doc = json;
        var root = doc.RootElement;
        var streams = new List<MediaStreamInfo>();
        var chapters = new List<MediaChapterInfo>();
        var formatTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string? containerFmt = null, containerLong = null;
        TimeSpan? duration = null;
        long? bitrate = null;

        if (root.TryGetProperty("format", out var fmt))
        {
            containerFmt = GetStr(fmt, "format_name");
            containerLong = GetStr(fmt, "format_long_name");
            if (double.TryParse(GetStr(fmt, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var durSec))
                duration = TimeSpan.FromSeconds(durSec);
            if (long.TryParse(GetStr(fmt, "bit_rate"), out var br))
                bitrate = br;

            if (fmt.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in tags.EnumerateObject())
                    formatTags[p.Name] = p.Value.ToString();
            }
        }

        string? hdrSummary = null, colorSpace = null, colorRange = null;
        bool hasAttachedPic = false;
        bool hasAudioStream = false;

        if (root.TryGetProperty("streams", out var streamArr) && streamArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var st in streamArr.EnumerateArray())
            {
                var stTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (st.TryGetProperty("tags", out var tObj) && tObj.ValueKind == JsonValueKind.Object)
                    foreach (var p in tObj.EnumerateObject())
                        stTags[p.Name] = p.Value.ToString();

                int? rotation = null;
                if (stTags.TryGetValue("rotate", out var rotStr) && int.TryParse(rotStr, out var rVal))
                    rotation = rVal;

                if (st.TryGetProperty("disposition", out var disp) &&
                    disp.TryGetProperty("attached_pic", out var ap) &&
                    ap.GetInt32() == 1)
                {
                    hasAttachedPic = true;
                }

                if (st.TryGetProperty("side_data_list", out var sdl) && sdl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var sd in sdl.EnumerateArray())
                    {
                        if (sd.TryGetProperty("rotation", out var rotEl) && rotEl.TryGetInt32(out var sdRot))
                            rotation ??= sdRot;
                        if (GetStr(sd, "side_data_type")?.Contains("HDR", StringComparison.OrdinalIgnoreCase) == true ||
                            GetStr(sd, "side_data_type")?.Contains("Mastering display", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            hdrSummary ??= GetStr(sd, "side_data_type");
                        }
                    }
                }

                string codecType = GetStr(st, "codec_type") ?? "unknown";
                if (codecType == "audio") hasAudioStream = true;

                colorSpace ??= GetStr(st, "color_space");
                colorRange ??= GetStr(st, "color_range");
                string? transfer = GetStr(st, "color_transfer");
                string? primaries = GetStr(st, "color_primaries");
                if (hdrSummary is null && transfer is "smpte2084" or "arib-std-b67")
                    hdrSummary = $"HDR ({transfer}, {primaries})";

                streams.Add(new MediaStreamInfo
                {
                    Index = st.TryGetProperty("index", out var idxEl) ? idxEl.GetInt32() : 0,
                    CodecType = codecType,
                    CodecName = GetStr(st, "codec_name") ?? "unknown",
                    CodecLongName = GetStr(st, "codec_long_name"),
                    Profile = GetStr(st, "profile"),
                    Width = st.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : null,
                    Height = st.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : null,
                    FrameRate = GetStr(st, "r_frame_rate"),
                    SampleRate = int.TryParse(GetStr(st, "sample_rate"), out var sr) ? sr : null,
                    Channels = st.TryGetProperty("channels", out var chEl) ? chEl.GetInt32() : null,
                    BitDepth = int.TryParse(GetStr(st, "bits_per_raw_sample"), out var bd) ? bd : null,
                    Bitrate = long.TryParse(GetStr(st, "bit_rate"), out var sbr) ? sbr : null,
                    ColorSpace = GetStr(st, "color_space"),
                    ColorRange = GetStr(st, "color_range"),
                    ColorTransfer = transfer,
                    ColorPrimaries = primaries,
                    Rotation = rotation,
                    Language = stTags.GetValueOrDefault("language"),
                    Tags = stTags
                });
            }
        }

        if (root.TryGetProperty("chapters", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var ch in chArr.EnumerateArray())
            {
                string? title = null;
                if (ch.TryGetProperty("tags", out var ctObj) && ctObj.TryGetProperty("title", out var tEl))
                    title = tEl.GetString();

                chapters.Add(new MediaChapterInfo
                {
                    Id = ch.TryGetProperty("id", out var idEl) ? idEl.GetInt64() : 0,
                    StartSeconds = double.TryParse(GetStr(ch, "start_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var st) ? st : 0,
                    EndSeconds = double.TryParse(GetStr(ch, "end_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var et) ? et : 0,
                    Title = title
                });
            }
        }

        byte[]? artwork = null;
        float[] waveform = [];
        if (!string.IsNullOrWhiteSpace(_tools.FfmpegPath) && File.Exists(_tools.FfmpegPath))
        {
            if (hasAttachedPic)
                artwork = await ExtractArtworkAsync(filePath, cancellationToken);
            if (hasAudioStream && format.Category == FileCategory.Audio)
                waveform = await ExtractWaveformPeaksAsync(filePath, cancellationToken);
        }

        return new MultimediaSummary
        {
            IsAvailable = true,
            ContainerFormat = containerFmt,
            ContainerLongName = containerLong,
            Duration = duration,
            OverallBitrate = bitrate,
            CreationTime = FindTag(formatTags, "creation_time", "date", "TDRC"),
            DeviceMake = FindTag(formatTags, "com.apple.quicktime.make", "make"),
            DeviceModel = FindTag(formatTags, "com.apple.quicktime.model", "model"),
            EncodingSoftware = FindTag(formatTags, "encoder", "com.apple.quicktime.software", "writing_library"),
            HdrSummary = hdrSummary,
            Title = FindTag(formatTags, "title"),
            Artist = FindTag(formatTags, "artist", "album_artist"),
            Album = FindTag(formatTags, "album"),
            Comment = FindTag(formatTags, "comment", "description"),
            Streams = streams,
            Chapters = chapters,
            FormatTags = formatTags,
            AttachedArtworkBytes = artwork,
            AttachedArtworkMime = artwork is not null ? "image/png" : null,
            WaveformPeaks = waveform
        };
    }

    private async Task<JsonDocument?> RunFfprobeAsync(string filePath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _tools.FfprobePath!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add("-show_chapters");
        psi.ArgumentList.Add(filePath);

        using var proc = Process.Start(psi);
        if (proc is null) return null;
        using var tcs = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tcs.CancelAfter(TimeSpan.FromSeconds(20));

        try
        {
            var output = await proc.StandardOutput.ReadToEndAsync(tcs.Token);
            await proc.WaitForExitAsync(tcs.Token);
            return string.IsNullOrWhiteSpace(output) ? null : JsonDocument.Parse(output);
        }
        catch
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }

    private async Task<byte[]?> ExtractArtworkAsync(string filePath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _tools.FfmpegPath!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("png");
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-");

        using var proc = Process.Start(psi);
        if (proc is null) return null;
        using var ms = new MemoryStream();
        await proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        await proc.WaitForExitAsync(ct);
        return ms.Length > 0 ? ms.ToArray() : null;
    }

    private async Task<float[]> ExtractWaveformPeaksAsync(string filePath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _tools.FfmpegPath!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add("300"); // Cap waveform extraction at first 5 minutes for bounded memory
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add("2000");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("s16le");
        psi.ArgumentList.Add("-");

        using var proc = Process.Start(psi);
        if (proc is null) return [];
        using var ms = new MemoryStream();
        await proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        await proc.WaitForExitAsync(ct);

        var bytes = ms.ToArray();
        int sampleCount = bytes.Length / 2;
        if (sampleCount == 0) return [];

        const int bins = 160;
        var peaks = new float[bins];
        int perBin = Math.Max(1, sampleCount / bins);

        for (int b = 0; b < bins; b++)
        {
            int start = b * perBin;
            int end = Math.Min(sampleCount, start + perBin);
            float maxAbs = 0;
            for (int s = start; s < end; s++)
            {
                short val = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(s * 2, 2));
                float norm = Math.Abs(val / 32768f);
                if (norm > maxAbs) maxAbs = norm;
            }
            peaks[b] = maxAbs;
        }
        return peaks;
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) ? v.ToString() : null;

    private static string? FindTag(Dictionary<string, string> tags, params string[] keys)
    {
        foreach (var k in keys)
            if (tags.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                return val;
        return null;
    }
}
