using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Reporting;

public static class ReportRedactionHelper
{
    public static FileAnalysisReport PrepareForExport(FileAnalysisReport report, bool excludeSensitive)
    {
        if (!excludeSensitive) return report;

        return new FileAnalysisReport
        {
            AnalysisId = report.AnalysisId,
            AnalyzedAtUtc = report.AnalyzedAtUtc,
            ScanDurationMs = report.ScanDurationMs,
            Identity = report.Identity,
            Hashes = report.Hashes,
            Metadata = report.Metadata.Where(m => !m.IsSensitive).ToList(),
            SensitiveFindings = [],
            GpsLocation = null,
            StructureTree = report.StructureTree,
            ContentBreakdown = report.ContentBreakdown,
            ValidationFindings = report.ValidationFindings,
            EmbeddedObjects = report.EmbeddedObjects.Select(e => new EmbeddedObjectInfo
            {
                Id = e.Id,
                ObjectType = e.ObjectType,
                FormatName = e.FormatName,
                StartOffset = e.StartOffset,
                Length = e.Length,
                Confidence = e.Confidence,
                ValidationStatus = e.ValidationStatus,
                Description = e.Description,
                PreviewBytes = null
            }).ToList(),
            AppendedData = report.AppendedData,
            ExtractedStrings = [],
            Entropy = report.Entropy,
            AiMetadata = null,
            PrivacyAssessment = report.PrivacyAssessment is null ? null : new PrivacyAssessment
            {
                OverallLevel = report.PrivacyAssessment.OverallLevel,
                SummaryReason = report.PrivacyAssessment.SummaryReason,
                TriggeredRules = report.PrivacyAssessment.TriggeredRules.Select(tr => new PrivacyRuleEvaluation
                {
                    RuleId = tr.RuleId,
                    Category = tr.Category,
                    LevelContributed = tr.LevelContributed,
                    Title = tr.Title,
                    Explanation = tr.Explanation,
                    MatchedValues = ["[REDACTED]"],
                    ByteOffset = tr.ByteOffset
                }).ToList()
            },
            ImageForensics = report.ImageForensics,
            Multimedia = report.Multimedia,
            Document = report.Document,
            AnalysisLimitations = [.. report.AnalysisLimitations, "Sensitive fields were excluded from this export."],
            EngineVersions = report.EngineVersions,
            IsDeepScanCompleted = report.IsDeepScanCompleted
        };
    }
}

public sealed class JsonReportExporter : IReportExporter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ExportFormat Format => ExportFormat.Json;

    public async Task ExportAsync(FileAnalysisReport report, string outputPath, bool excludeSensitiveFields, CancellationToken cancellationToken)
    {
        var prepared = ReportRedactionHelper.PrepareForExport(report, excludeSensitiveFields);
        var json = JsonSerializer.Serialize(new
        {
            Application = "IMGX",
            ApplicationVersion = "1.0.0",
            prepared.AnalysisId,
            prepared.AnalyzedAtUtc,
            prepared.ScanDurationMs,
            prepared.Identity,
            prepared.Hashes,
            prepared.GpsLocation,
            prepared.PrivacyAssessment,
            prepared.SensitiveFindings,
            prepared.Metadata,
            prepared.StructureTree,
            prepared.EmbeddedObjects,
            prepared.AppendedData,
            prepared.ValidationFindings,
            prepared.AiMetadata,
            prepared.Document,
            prepared.Multimedia,
            prepared.AnalysisLimitations,
            prepared.EngineVersions
        }, JsonOpts);
        await File.WriteAllTextAsync(outputPath, json, Encoding.UTF8, cancellationToken);
    }
}

public sealed class CsvReportExporter : IReportExporter
{
    public ExportFormat Format => ExportFormat.Csv;

    public async Task ExportAsync(FileAnalysisReport report, string outputPath, bool excludeSensitiveFields, CancellationToken cancellationToken)
    {
        var prepared = ReportRedactionHelper.PrepareForExport(report, excludeSensitiveFields);
        var sb = new StringBuilder();
        sb.AppendLine("Group,Name,FormattedValue,RawValue,Source,Confidence,ByteOffset,ByteLength,IsSensitive");
        foreach (var m in prepared.Metadata)
        {
            sb.AppendLine(string.Join(',',
                Esc(m.Group), Esc(m.Name), Esc(m.FormattedValue), Esc(m.RawValue),
                Esc(m.Source), Esc(m.Confidence.ToString()),
                m.ByteOffset?.ToString() ?? "", m.ByteLength?.ToString() ?? "",
                m.IsSensitive.ToString()));
        }
        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, cancellationToken);
    }

    private static string Esc(string v) => "\"" + (v ?? string.Empty).Replace("\"", "\"\"") + "\"";
}

public sealed class TxtReportExporter : IReportExporter
{
    public ExportFormat Format => ExportFormat.Txt;

    public async Task ExportAsync(FileAnalysisReport report, string outputPath, bool excludeSensitiveFields, CancellationToken cancellationToken)
    {
        var r = ReportRedactionHelper.PrepareForExport(report, excludeSensitiveFields);
        var sb = new StringBuilder();
        sb.AppendLine("IMGX FORENSIC INSPECTION REPORT");
        sb.AppendLine(new string('=', 64));
        sb.AppendLine($"File:            {r.Identity.FileName}");
        sb.AppendLine($"Path:            {r.Identity.FilePath}");
        sb.AppendLine($"Detected Format: {r.Identity.DetectedFormat.DisplayName} ({r.Identity.DetectedFormat.FormatId})");
        sb.AppendLine($"Size:            {r.Identity.FileSize:N0} bytes");
        sb.AppendLine($"Analyzed UTC:    {r.AnalyzedAtUtc:O}");
        sb.AppendLine($"Privacy Level:   {r.PrivacyAssessment?.OverallLevel}");
        sb.AppendLine($"App Version:     1.0.0 | Engines: {string.Join(", ", r.EngineVersions.Select(kv => $"{kv.Key}={kv.Value}"))}");
        sb.AppendLine();

        if (r.Hashes is { } h)
        {
            sb.AppendLine("[CRYPTOGRAPHIC FINGERPRINTS]");
            sb.AppendLine($"MD5:     {h.Md5}");
            sb.AppendLine($"SHA-1:   {h.Sha1}");
            sb.AppendLine($"SHA-256: {h.Sha256}");
            sb.AppendLine($"SHA-512: {h.Sha512}");
            sb.AppendLine($"CRC32:   {h.Crc32}");
            if (!string.IsNullOrEmpty(h.PerceptualHash))
                sb.AppendLine($"pHash:   {h.PerceptualHash}");
            sb.AppendLine();
        }

        if (r.GpsLocation?.HasAnyData == true)
        {
            sb.AppendLine("[GEOGRAPHIC LOCATION]");
            sb.AppendLine($"Decimal: {r.GpsLocation.DecimalString}");
            sb.AppendLine($"DMS:     {r.GpsLocation.DmsString}");
            if (r.GpsLocation.AltitudeMeters.HasValue)
                sb.AppendLine($"Alt:     {r.GpsLocation.AltitudeMeters:F2} m");
            sb.AppendLine();
        }

        sb.AppendLine($"[SENSITIVE FINDINGS ({r.SensitiveFindings.Count})]");
        foreach (var s in r.SensitiveFindings)
            sb.AppendLine($"- [{s.Severity}] {s.InformationType}: {s.DetectedValue} ({s.Source})");
        sb.AppendLine();

        sb.AppendLine($"[METADATA ({r.Metadata.Count})]");
        foreach (var m in r.Metadata)
            sb.AppendLine($"{m.Group,-14} | {m.Name,-28} | {m.FormattedValue}");
        sb.AppendLine();

        if (r.AnalysisLimitations.Count > 0)
        {
            sb.AppendLine("[ANALYSIS LIMITATIONS]");
            foreach (var l in r.AnalysisLimitations) sb.AppendLine($"- {l}");
        }

        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, cancellationToken);
    }
}

public sealed class HtmlReportExporter : IReportExporter
{
    public ExportFormat Format => ExportFormat.Html;

    public async Task ExportAsync(FileAnalysisReport report, string outputPath, bool excludeSensitiveFields, CancellationToken cancellationToken)
    {
        var r = ReportRedactionHelper.PrepareForExport(report, excludeSensitiveFields);
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>IMGX Report - {WebUtility.HtmlEncode(r.Identity.FileName)}</title>");
        sb.AppendLine("<style>");
        // Strictly solid colors, zero gradients
        sb.AppendLine("body{font-family:'Segoe UI',sans-serif;background:#101010;color:#EEEEEE;margin:24px;font-size:13px;line-height:1.4;}");
        sb.AppendLine("h1{font-size:18px;font-weight:500;margin:0 0 12px 0;} h2{font-size:14px;font-weight:500;margin:20px 0 8px 0;color:#999999;text-transform:uppercase;letter-spacing:0.5px;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;background:#191919;border:1px solid #282828;margin-bottom:16px;}");
        sb.AppendLine("th,td{text-align:left;padding:6px 10px;border-bottom:1px solid #282828;vertical-align:top;} th{background:#141414;color:#999999;font-weight:500;}");
        sb.AppendLine(".mono{font-family:'JetBrains Mono',Consolas,monospace;font-size:12px;}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<h1>IMGX Forensic Report — {WebUtility.HtmlEncode(r.Identity.FileName)}</h1>");
        sb.AppendLine($"<p class=\"mono\">Analyzed: {r.AnalyzedAtUtc:O} | Format: {WebUtility.HtmlEncode(r.Identity.DetectedFormat.DisplayName)} | Size: {r.Identity.FileSize:N0} B | Privacy: {r.PrivacyAssessment?.OverallLevel}</p>");

        if (r.Hashes is { } h)
        {
            sb.AppendLine("<h2>Cryptographic Fingerprints</h2><table>");
            Row(sb, "MD5", h.Md5, true);
            Row(sb, "SHA-1", h.Sha1, true);
            Row(sb, "SHA-256", h.Sha256, true);
            Row(sb, "SHA-512", h.Sha512, true);
            Row(sb, "CRC32", h.Crc32, true);
            sb.AppendLine("</table>");
        }

        sb.AppendLine($"<h2>Metadata ({r.Metadata.Count})</h2><table><tr><th>Group</th><th>Field</th><th>Value</th><th>Source</th><th>Offset</th></tr>");
        foreach (var m in r.Metadata)
        {
            sb.AppendLine($"<tr><td>{Enc(m.Group)}</td><td>{Enc(m.Name)}</td><td class=\"mono\">{Enc(m.FormattedValue)}</td><td>{Enc(m.Source)}</td><td class=\"mono\">{(m.ByteOffset.HasValue ? $"0x{m.ByteOffset.Value:X}" : "-")}</td></tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine($"<h2>Validation & Structure ({r.StructureTree.Count} nodes, {r.ValidationFindings.Count} notices)</h2><table><tr><th>Element</th><th>Offset</th><th>Size</th><th>Status</th></tr>");
        foreach (var n in r.StructureTree.Take(200))
        {
            sb.AppendLine($"<tr><td>{Enc(n.Name)}</td><td class=\"mono\">0x{n.StartOffset:X}</td><td class=\"mono\">{n.Length:N0}</td><td>{n.Status}</td></tr>");
        }
        sb.AppendLine("</table></body></html>");
        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, cancellationToken);
    }

    private static void Row(StringBuilder sb, string k, string v, bool mono = false) =>
        sb.AppendLine($"<tr><th style=\"width:160px\">{Enc(k)}</th><td class=\"{(mono ? "mono" : "")}\">{Enc(v)}</td></tr>");

    private static string Enc(string s) => WebUtility.HtmlEncode(s ?? string.Empty);
}
