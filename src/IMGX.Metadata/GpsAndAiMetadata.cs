using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Metadata;

public static partial class GpsExtractor
{
    public static GpsLocationData Extract(IReadOnlyList<MetadataField> fields)
    {
        double? lat = null, lon = null, alt = null, dir = null, hErr = null, speed = null;
        string? altRef = null, dirRef = null, speedRef = null, procMethod = null, precision = null;
        string? latRef = null, lonRef = null;
        DateTimeOffset? gpsTs = null;
        long? primaryOffset = null;
        var sourceTags = new List<string>();

        foreach (var f in fields)
        {
            switch (f.Name)
            {
                case "GPSLatitudeRef":
                    latRef = f.FormattedValue;
                    break;
                case "GPSLongitudeRef":
                    lonRef = f.FormattedValue;
                    break;
                case "GPSLatitude":
                    if (TryParseCoordinate(f.RawValue, isLat: true, latRef, out var parsedLat) ||
                        TryParseCoordinate(f.FormattedValue, isLat: true, latRef, out parsedLat))
                    {
                        lat = parsedLat;
                        primaryOffset ??= f.ByteOffset;
                        sourceTags.Add($"{f.Group}:{f.Name}");
                    }
                    break;
                case "GPSLongitude":
                    if (TryParseCoordinate(f.RawValue, isLat: false, lonRef, out var parsedLon) ||
                        TryParseCoordinate(f.FormattedValue, isLat: false, lonRef, out parsedLon))
                    {
                        lon = parsedLon;
                        primaryOffset ??= f.ByteOffset;
                        sourceTags.Add($"{f.Group}:{f.Name}");
                    }
                    break;
                case "GPSPosition" or "Location" or "ISO6709Location" or "com.apple.quicktime.location.ISO6709":
                    if ((!lat.HasValue || !lon.HasValue) && TryParsePair(f.RawValue, out var pLat, out var pLon))
                    {
                        lat ??= pLat;
                        lon ??= pLon;
                        primaryOffset ??= f.ByteOffset;
                        sourceTags.Add($"{f.Group}:{f.Name}");
                    }
                    break;
                case "GPSAltitude":
                    if (TryParseDouble(f.RawValue, out var a))
                    {
                        alt = a;
                        sourceTags.Add($"{f.Group}:{f.Name}");
                    }
                    break;
                case "GPSAltitudeRef":
                    altRef = f.FormattedValue;
                    break;
                case "GPSDateTime" or "GPSTimeStamp":
                    if (DateTimeOffset.TryParse(f.FormattedValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                        gpsTs = dt;
                    break;
                case "GPSDOP":
                    precision = f.FormattedValue;
                    break;
                case "GPSImgDirection":
                    if (TryParseDouble(f.RawValue, out var d)) dir = d;
                    break;
                case "GPSImgDirectionRef":
                    dirRef = f.FormattedValue;
                    break;
                case "GPSHPositioningError":
                    if (TryParseDouble(f.RawValue, out var he)) hErr = he;
                    break;
                case "GPSSpeed":
                    if (TryParseDouble(f.RawValue, out var sp)) speed = sp;
                    break;
                case "GPSSpeedRef":
                    speedRef = f.FormattedValue;
                    break;
                case "GPSProcessingMethod":
                    procMethod = f.FormattedValue;
                    break;
            }
        }

        if (alt.HasValue && altRef is not null && altRef.Contains("Below", StringComparison.OrdinalIgnoreCase) && alt > 0)
            alt = -alt;

        if (lat.HasValue && latRef is not null && latRef.StartsWith("S", StringComparison.OrdinalIgnoreCase) && lat > 0)
            lat = -lat;
        if (lon.HasValue && lonRef is not null && lonRef.StartsWith("W", StringComparison.OrdinalIgnoreCase) && lon > 0)
            lon = -lon;

        return new GpsLocationData
        {
            Latitude = lat,
            Longitude = lon,
            AltitudeMeters = alt,
            AltitudeRef = altRef,
            GpsTimestampUtc = gpsTs,
            CoordinatePrecision = precision,
            CameraDirectionDegrees = dir,
            CameraDirectionRef = dirRef,
            PositioningErrorMeters = hErr,
            MovementSpeed = speed,
            MovementSpeedRef = speedRef,
            ProcessingMethod = procMethod,
            PrimaryByteOffset = primaryOffset,
            SourceTags = sourceTags.Distinct().ToList()
        };
    }

    private static bool TryParseDouble(string input, out double value)
    {
        var cleaned = input.Replace(" m", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" Above Sea Level", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseCoordinate(string input, bool isLat, string? hemiRef, out double decimalDeg)
    {
        decimalDeg = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        // Direct decimal
        if (double.TryParse(input.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var direct))
        {
            if ((isLat && Math.Abs(direct) <= 90) || (!isLat && Math.Abs(direct) <= 180))
            {
                decimalDeg = direct;
                return true;
            }
        }

        // Comma-separated native TIFF rational tuple "42, 41, 51.2"
        var commaParts = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (commaParts.Length == 3 &&
            double.TryParse(commaParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var cd) &&
            double.TryParse(commaParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var cm) &&
            double.TryParse(commaParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var cs))
        {
            decimalDeg = cd + cm / 60.0 + cs / 3600.0;
            if (hemiRef is not null && (hemiRef.StartsWith("S", StringComparison.OrdinalIgnoreCase) || hemiRef.StartsWith("W", StringComparison.OrdinalIgnoreCase)))
                decimalDeg = -Math.Abs(decimalDeg);
            return true;
        }

        // DMS string: 42 deg 41' 51.20" N
        var m = DmsRegex().Match(input);
        if (m.Success)
        {
            double deg = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            double min = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double sec = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            var hemi = m.Groups[4].Value.ToUpperInvariant();
            decimalDeg = deg + min / 60.0 + sec / 3600.0;
            if (hemi is "S" or "W") decimalDeg = -decimalDeg;
            return true;
        }

        return false;
    }

    private static bool TryParsePair(string input, out double lat, out double lon)
    {
        lat = 0; lon = 0;
        var parts = input.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lon))
        {
            return Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
        }
        return false;
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(?:deg|°)\s*(\d+(?:\.\d+)?)'\s*(\d+(?:\.\d+)?)""\s*([NSEW])", RegexOptions.IgnoreCase)]
    private static partial Regex DmsRegex();
}

public static partial class AiMetadataParser
{
    public static AiMetadataInfo Parse(IReadOnlyList<MetadataField> fields, IBinaryDataSource dataSource)
    {
        string? software = null;
        string? positive = null;
        string? negative = null;
        string? model = null;
        string? modelHash = null;
        string? seed = null;
        string? sampler = null;
        string? steps = null;
        string? cfg = null;
        string? resolution = null;
        string? rawWorkflow = null;
        long? byteOffset = null;
        bool hasC2paClaim = false;
        string? c2paDetails = null;

        foreach (var f in fields)
        {
            if (f.Name.Equals("parameters", StringComparison.OrdinalIgnoreCase) ||
                (f.Name is "UserComment" or "ImageDescription" or "Description" or "Comment" &&
                 (f.FormattedValue.Contains("Steps:", StringComparison.OrdinalIgnoreCase) ||
                  f.FormattedValue.Contains("Negative prompt:", StringComparison.OrdinalIgnoreCase))))
            {
                byteOffset ??= f.ByteOffset;
                ParseAutomatic1111Parameters(f.FormattedValue, ref positive, ref negative, ref steps, ref sampler, ref cfg, ref seed, ref resolution, ref modelHash, ref model);
                software ??= "AUTOMATIC1111 / Stable Diffusion WebUI";
            }
            else if (f.Name.Equals("prompt", StringComparison.OrdinalIgnoreCase) && f.FormattedValue.TrimStart().StartsWith('{'))
            {
                byteOffset ??= f.ByteOffset;
                software ??= "ComfyUI";
                rawWorkflow ??= f.FormattedValue;
                ParseComfyPromptJson(f.FormattedValue, ref positive, ref negative, ref model, ref seed, ref sampler, ref steps, ref cfg);
            }
            else if (f.Name.Equals("workflow", StringComparison.OrdinalIgnoreCase) && f.FormattedValue.TrimStart().StartsWith('{'))
            {
                byteOffset ??= f.ByteOffset;
                software ??= "ComfyUI";
                rawWorkflow = f.FormattedValue;
            }
            else if (f.Name.Equals("Software", StringComparison.OrdinalIgnoreCase) &&
                     (f.FormattedValue.Contains("NovelAI", StringComparison.OrdinalIgnoreCase) ||
                      f.FormattedValue.Contains("InvokeAI", StringComparison.OrdinalIgnoreCase) ||
                      f.FormattedValue.Contains("Midjourney", StringComparison.OrdinalIgnoreCase)))
            {
                software ??= f.FormattedValue;
                byteOffset ??= f.ByteOffset;
            }
            else if (f.Name.Contains("c2pa", StringComparison.OrdinalIgnoreCase) ||
                     f.Group.Contains("JUMBF", StringComparison.OrdinalIgnoreCase) ||
                     f.FormattedValue.Contains("c2pa.", StringComparison.OrdinalIgnoreCase))
            {
                hasC2paClaim = true;
                c2paDetails ??= $"{f.Group}:{f.Name} = {f.FormattedValue}";
                byteOffset ??= f.ByteOffset;
            }
        }

        // Check raw file for JUMBF / C2PA box signature if not already seen
        if (!hasC2paClaim && dataSource.Length > 32)
        {
            var matches = IMGX.Binary.BinarySearchService.Search(dataSource, "c2pa", IMGX.Binary.BinarySearchMode.Ascii, caseSensitive: true, maxResults: 2);
            if (matches.Count > 0)
            {
                hasC2paClaim = true;
                c2paDetails = $"Embedded C2PA/JUMBF manifest marker at 0x{matches[0].Offset:X} (cryptographic signature verification requires a C2PA trust-list verifier).";
                byteOffset ??= matches[0].Offset;
            }
        }

        bool hasAi = positive is not null || negative is not null || rawWorkflow is not null || model is not null || seed is not null || software is not null;
        var provenance = hasC2paClaim
            ? AiProvenanceStatus.UnverifiedClaim
            : hasAi
                ? AiProvenanceStatus.KnownGenerationMetadata
                : AiProvenanceStatus.UnknownOrigin;

        return new AiMetadataInfo
        {
            HasAiMetadata = hasAi || hasC2paClaim,
            Software = software,
            PositivePrompt = positive,
            NegativePrompt = negative,
            ModelName = model,
            ModelHash = modelHash,
            Seed = seed,
            Sampler = sampler,
            Steps = steps,
            CfgScale = cfg,
            Resolution = resolution,
            RawWorkflowJson = rawWorkflow,
            ProvenanceStatus = provenance,
            C2PaSummary = c2paDetails,
            ByteOffset = byteOffset
        };
    }

    private static void ParseAutomatic1111Parameters(
        string text,
        ref string? positive,
        ref string? negative,
        ref string? steps,
        ref string? sampler,
        ref string? cfg,
        ref string? seed,
        ref string? size,
        ref string? modelHash,
        ref string? model)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        int negIdx = Array.FindIndex(lines, l => l.StartsWith("Negative prompt:", StringComparison.OrdinalIgnoreCase));
        int stepsIdx = Array.FindIndex(lines, l => l.Contains("Steps:", StringComparison.OrdinalIgnoreCase));

        int posEnd = negIdx >= 0 ? negIdx : (stepsIdx >= 0 ? stepsIdx : lines.Length);
        if (posEnd > 0)
            positive = string.Join("\n", lines[..posEnd]).Trim();

        if (negIdx >= 0)
        {
            int negEnd = stepsIdx > negIdx ? stepsIdx : lines.Length;
            var negBlock = string.Join("\n", lines[negIdx..negEnd]);
            negative = negBlock["Negative prompt:".Length..].Trim();
        }

        if (stepsIdx >= 0)
        {
            var kvLine = string.Join(", ", lines[stepsIdx..]);
            steps ??= ExtractKv(kvLine, "Steps");
            sampler ??= ExtractKv(kvLine, "Sampler");
            cfg ??= ExtractKv(kvLine, "CFG scale");
            seed ??= ExtractKv(kvLine, "Seed");
            size ??= ExtractKv(kvLine, "Size");
            modelHash ??= ExtractKv(kvLine, "Model hash");
            model ??= ExtractKv(kvLine, "Model");
        }
    }

    private static void ParseComfyPromptJson(
        string json,
        ref string? positive,
        ref string? negative,
        ref string? model,
        ref string? seed,
        ref string? sampler,
        ref string? steps,
        ref string? cfg)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var node in doc.RootElement.EnumerateObject())
            {
                if (!node.Value.TryGetProperty("class_type", out var ctEl)) continue;
                var ct = ctEl.GetString() ?? "";
                if (!node.Value.TryGetProperty("inputs", out var inputs)) continue;

                if (ct.Contains("CLIPTextEncode", StringComparison.OrdinalIgnoreCase) && inputs.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                {
                    var val = txt.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        if (positive is null) positive = val;
                        else negative ??= val;
                    }
                }
                else if (ct.Contains("CheckpointLoader", StringComparison.OrdinalIgnoreCase) && inputs.TryGetProperty("ckpt_name", out var ckpt))
                {
                    model ??= ckpt.GetString();
                }
                else if (ct.Contains("KSampler", StringComparison.OrdinalIgnoreCase))
                {
                    if (inputs.TryGetProperty("seed", out var s)) seed ??= s.ToString();
                    if (inputs.TryGetProperty("steps", out var st)) steps ??= st.ToString();
                    if (inputs.TryGetProperty("cfg", out var c)) cfg ??= c.ToString();
                    if (inputs.TryGetProperty("sampler_name", out var sm)) sampler ??= sm.GetString();
                }
            }
        }
        catch { }
    }

    private static string? ExtractKv(string line, string key)
    {
        var m = Regex.Match(line, $@"{Regex.Escape(key)}:\s*([^,\n]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }
}
