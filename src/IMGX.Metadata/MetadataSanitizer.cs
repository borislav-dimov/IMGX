using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Metadata;

public sealed class MetadataSanitizer : IMetadataSanitizer
{
    private readonly IExternalToolLocator _tools;
    private readonly IBinaryReaderFactory _readerFactory;
    private readonly IFormatDetector _formatDetector;
    private readonly IEnumerable<IMetadataProvider> _providers;

    public MetadataSanitizer(
        IExternalToolLocator tools,
        IBinaryReaderFactory readerFactory,
        IFormatDetector formatDetector,
        IEnumerable<IMetadataProvider> providers)
    {
        _tools = tools;
        _readerFactory = readerFactory;
        _formatDetector = formatDetector;
        _providers = providers;
    }

    public async Task<SanitizationResult> SanitizeAsync(
        string sourcePath,
        string outputPath,
        SanitizationOptions options,
        CancellationToken cancellationToken)
    {
        if (Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            return new SanitizationResult
            {
                Success = false,
                SourcePath = sourcePath,
                OutputPath = outputPath,
                ErrorMessage = "Destination path must be separate from the source file."
            };
        }

        var beforeFields = await ExtractAllMetadataAsync(sourcePath, cancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);

        var warnings = new List<string>();
        bool usedLossless = false;
        bool executed = false;

        // 1. Prefer ExifTool lossless metadata removal when available
        if (!string.IsNullOrWhiteSpace(_tools.ExifToolPath) && File.Exists(_tools.ExifToolPath))
        {
            var args = BuildExifToolSanitizeArgs(sourcePath, outputPath, options);
            var (ok, err) = await RunExifToolWriteAsync(args, cancellationToken);
            if (ok && File.Exists(outputPath))
            {
                executed = true;
                usedLossless = true;
            }
            else if (!string.IsNullOrWhiteSpace(err))
            {
                warnings.Add($"ExifTool reported: {err.Trim()}");
            }
        }

        // 2. Pure C# lossless fallback for JPEG / PNG if ExifTool unavailable or could not write
        if (!executed)
        {
            using var ds = _readerFactory.OpenReadOnly(sourcePath);
            var identity = _formatDetector.InspectIdentity(sourcePath, ds);
            if (identity.DetectedFormat.FormatId == "JPEG")
            {
                await SanitizeJpegBinaryAsync(sourcePath, outputPath, options, cancellationToken);
                executed = true;
                usedLossless = true;
            }
            else if (identity.DetectedFormat.FormatId == "PNG")
            {
                await SanitizePngBinaryAsync(sourcePath, outputPath, options, cancellationToken);
                executed = true;
                usedLossless = true;
            }
            else
            {
                return new SanitizationResult
                {
                    Success = false,
                    SourcePath = sourcePath,
                    OutputPath = outputPath,
                    BeforeMetadataCount = beforeFields.Count,
                    ErrorMessage = $"Lossless sanitization for {identity.DetectedFormat.DisplayName} requires ExifTool or is unsupported without re-encoding."
                };
            }
        }

        // 3. Independent rescan verification
        var afterFields = await ExtractAllMetadataAsync(outputPath, cancellationToken);
        var afterKeys = afterFields.Select(f => $"{f.Group}:{f.Name}:{f.FormattedValue}").ToHashSet(StringComparer.OrdinalIgnoreCase);

        var removed = beforeFields
            .Where(b => !afterKeys.Contains($"{b.Group}:{b.Name}:{b.FormattedValue}"))
            .ToList();

        var unremovable = new List<string>();
        if (options.PreserveColorProfile)
            unremovable.Add("ICC color profile preserved per user configuration.");
        if (options.PreserveOrientation)
            unremovable.Add("Image orientation tag preserved to prevent visual rotation changes.");

        return new SanitizationResult
        {
            Success = true,
            SourcePath = sourcePath,
            OutputPath = outputPath,
            UsedLosslessMethod = usedLossless,
            RequiredReencoding = false,
            Warnings = warnings,
            BeforeMetadataCount = beforeFields.Count,
            AfterMetadataCount = afterFields.Count,
            RemovedFields = removed,
            RemainingFields = afterFields,
            UnremovableReasons = unremovable,
            VerificationScopeNote = "Output file was independently rescanned by IMGX metadata providers. Structural/format tags (e.g. image dimensions, bit depth) and preserved tags remain."
        };
    }

    private async Task<List<MetadataField>> ExtractAllMetadataAsync(string path, CancellationToken ct)
    {
        using var ds = _readerFactory.OpenReadOnly(path);
        var id = _formatDetector.InspectIdentity(path, ds);
        var list = new List<MetadataField>();
        foreach (var provider in _providers.Where(p => p.IsAvailable))
        {
            var items = await provider.ExtractAsync(path, id.DetectedFormat, ds, ct);
            list.AddRange(items);
        }
        // Deduplicate by Group + Name favoring ExifTool when both exist
        return list
            .GroupBy(f => $"{f.Group}:{f.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(x => x.Source == "ExifTool") ?? g.First())
            .ToList();
    }

    private static List<string> BuildExifToolSanitizeArgs(string src, string dst, SanitizationOptions opt)
    {
        var args = new List<string> { "-o", dst };

        if (opt.RemoveAllRemovableMetadata)
        {
            args.Add("-all=");
            if (opt.PreserveColorProfile)
            {
                args.Add("-TagsFromFile");
                args.Add(src);
                args.Add("-icc_profile");
            }
            if (opt.PreserveOrientation)
            {
                args.Add("-TagsFromFile");
                args.Add(src);
                args.Add("-Orientation");
            }
            args.Add(src);
            return args;
        }

        if (opt.RemoveGps) args.Add("-gps:all=");
        if (opt.RemoveDeviceInfo)
        {
            args.AddRange(["-Make=", "-Model=", "-SerialNumber=", "-InternalSerialNumber=", "-LensSerialNumber=", "-CameraSerialNumber=", "-LensModel=", "-LensMake=", "-UniqueCameraModel=", "-DeviceModel=", "-HostComputer="]);
        }
        if (opt.RemoveAuthorInfo)
        {
            args.AddRange(["-Artist=", "-Author=", "-Creator=", "-OwnerName=", "-Copyright=", "-Rights=", "-By-line=", "-Credit=", "-Contact="]);
        }
        if (opt.RemoveTimestamps)
        {
            args.AddRange(["-AllDates=", "-CreateDate=", "-ModifyDate=", "-DateTimeOriginal=", "-OffsetTime="]);
        }
        if (opt.RemoveSoftwareInfo)
        {
            args.AddRange(["-Software=", "-CreatorTool=", "-Producer=", "-ProcessingSoftware=", "-HistorySoftwareAgent="]);
        }
        if (opt.RemoveEmbeddedThumbnails)
        {
            args.AddRange(["-ThumbnailImage=", "-PreviewImage=", "-JpgFromRaw="]);
        }
        if (opt.RemoveDocumentProperties)
        {
            args.AddRange(["-XMP-dc:all=", "-XMP-xmp:all=", "-PDF:Author=", "-PDF:Creator=", "-PDF:Producer="]);
        }
        foreach (var tag in opt.SpecificTagNames)
        {
            if (!string.IsNullOrWhiteSpace(tag))
                args.Add($"-{tag.Trim()}=");
        }

        args.Add(src);
        return args;
    }

    private async Task<(bool Ok, string Error)> RunExifToolWriteAsync(List<string> args, CancellationToken ct)
    {
        if (File.Exists(args[1])) File.Delete(args[1]);
        var psi = new ProcessStartInfo
        {
            FileName = _tools.ExifToolPath!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null) return (false, "Failed to launch ExifTool.");
        var err = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode == 0, err);
    }

    private static async Task SanitizeJpegBinaryAsync(string src, string dst, SanitizationOptions opt, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(src, ct);
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
            throw new InvalidDataException("Invalid JPEG file.");

        await using var outFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        await outFs.WriteAsync(bytes.AsMemory(0, 2), ct);

        int pos = 2;
        while (pos + 2 <= bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (bytes[pos] != 0xFF) break;
            if (bytes[pos + 1] == 0xFF) { pos++; continue; }
            byte marker = bytes[pos + 1];

            if (marker == 0xDA) // SOS -> copy rest of scan & EOI
            {
                await outFs.WriteAsync(bytes.AsMemory(pos), ct);
                break;
            }
            if (marker == 0xD9)
            {
                await outFs.WriteAsync(bytes.AsMemory(pos, 2), ct);
                break;
            }
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                await outFs.WriteAsync(bytes.AsMemory(pos, 2), ct);
                pos += 2;
                continue;
            }

            if (pos + 4 > bytes.Length) break;
            int segLen = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 2, 2));
            int totalLen = 2 + segLen;
            if (pos + totalLen > bytes.Length) break;

            bool strip = marker switch
            {
                0xE1 or 0xED or 0xFE => true, // APP1 (EXIF/XMP), APP13 (IPTC/IRB), COM
                0xE2 => !opt.PreserveColorProfile,
                >= 0xE3 and <= 0xEC or 0xEF => opt.RemoveAllRemovableMetadata,
                _ => false
            };

            if (!strip)
                await outFs.WriteAsync(bytes.AsMemory(pos, totalLen), ct);

            pos += totalLen;
        }
    }

    private static async Task SanitizePngBinaryAsync(string src, string dst, SanitizationOptions opt, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(src, ct);
        if (bytes.Length < 8) throw new InvalidDataException("Invalid PNG file.");

        await using var outFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        await outFs.WriteAsync(bytes.AsMemory(0, 8), ct);

        int pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            uint len = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
            string type = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            long totalLen = 12L + len;
            if (pos + totalLen > bytes.Length) break;

            bool strip = type switch
            {
                "tEXt" or "zTXt" or "iTXt" or "eXIf" or "tIME" => true,
                "iCCP" => !opt.PreserveColorProfile,
                _ => false
            };

            if (!strip)
                await outFs.WriteAsync(bytes.AsMemory(pos, (int)totalLen), ct);

            pos += (int)totalLen;
            if (type == "IEND") break;
        }
    }
}
