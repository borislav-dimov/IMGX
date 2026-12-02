using System.Globalization;
using System.Text;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Reporting;

public sealed class PdfReportExporter : IReportExporter
{
    public ExportFormat Format => ExportFormat.Pdf;

    public Task ExportAsync(FileAnalysisReport report, string outputPath, bool excludeSensitiveFields, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var r = ReportRedactionHelper.PrepareForExport(report, excludeSensitiveFields);
            var lines = BuildReportLines(r, cancellationToken);
            var pdfBytes = RenderSimplePdf(lines);
            File.WriteAllBytes(outputPath, pdfBytes);
        }, cancellationToken);
    }

    private static List<(string Text, bool IsHeading)> BuildReportLines(FileAnalysisReport r, CancellationToken ct)
    {
        var lines = new List<(string, bool)>
        {
            ($"IMGX Forensic Inspection Report - {r.Identity.FileName}", true),
            ($"Analyzed UTC: {r.AnalyzedAtUtc:O}  |  Format: {r.Identity.DetectedFormat.DisplayName}  |  Size: {r.Identity.FileSize:N0} B", false),
            ($"Privacy Exposure: {r.PrivacyAssessment?.OverallLevel}  |  App Version: 1.0.0", false),
            ("", false)
        };

        if (r.Hashes is { } h)
        {
            lines.Add(("CRYPTOGRAPHIC FINGERPRINTS", true));
            lines.Add(($"MD5:     {h.Md5}", false));
            lines.Add(($"SHA-1:   {h.Sha1}", false));
            lines.Add(($"SHA-256: {h.Sha256}", false));
            lines.Add(($"SHA-512: {h.Sha512[..Math.Min(64, h.Sha512.Length)]}...", false));
            lines.Add(($"CRC32:   {h.Crc32}", false));
            if (!string.IsNullOrEmpty(h.PerceptualHash))
                lines.Add(($"aHash: {h.AverageHash}  dHash: {h.DifferenceHash}  pHash: {h.PerceptualHash}", false));
            lines.Add(("", false));
        }

        if (r.GpsLocation?.HasAnyData == true)
        {
            lines.Add(("GEOGRAPHIC LOCATION", true));
            lines.Add(($"Decimal: {r.GpsLocation.DecimalString}  |  DMS: {r.GpsLocation.DmsString}", false));
            lines.Add(("", false));
        }

        lines.Add(($"SENSITIVE FINDINGS ({r.SensitiveFindings.Count})", true));
        if (r.SensitiveFindings.Count == 0)
            lines.Add(("No sensitive findings recorded.", false));
        else
            foreach (var sf in r.SensitiveFindings.Take(60))
                lines.Add(($"[{sf.Severity}] {sf.InformationType}: {sf.DetectedValue}", false));

        lines.Add(("", false));
        lines.Add(($"METADATA ({r.Metadata.Count} fields)", true));
        foreach (var m in r.Metadata.Take(400))
        {
            ct.ThrowIfCancellationRequested();
            var off = m.ByteOffset.HasValue ? $"0x{m.ByteOffset.Value:X}" : "-";
            lines.Add(($"{m.Group,-12} {m.Name,-24} {off,-10} {m.FormattedValue}", false));
        }

        if (r.AnalysisLimitations.Count > 0)
        {
            lines.Add(("", false));
            lines.Add(("ANALYSIS LIMITATIONS", true));
            foreach (var l in r.AnalysisLimitations)
                lines.Add(($"- {l}", false));
        }

        return lines;
    }

    private static byte[] RenderSimplePdf(List<(string Text, bool IsHeading)> lines)
    {
        const int linesPerPage = 54;
        var pages = new List<List<(string Text, bool IsHeading)>>();
        for (int i = 0; i < lines.Count; i += linesPerPage)
            pages.Add(lines.Skip(i).Take(linesPerPage).ToList());
        if (pages.Count == 0) pages.Add([("IMGX Empty Report", true)]);

        // Objects: 1=Catalog, 2=Pages, 3=FontRegular(Courier), 4=FontBold(Helvetica-Bold), then pairs of (Page, Content)
        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "" // placeholder for /Pages
        };

        objects.Add("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>\nendobj\n");
        objects.Add("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>\nendobj\n");

        var pageIds = new List<int>();
        foreach (var pg in pages)
        {
            int pageObjId = objects.Count + 1;
            int contentObjId = pageObjId + 1;
            pageIds.Add(pageObjId);

            var cs = new StringBuilder();
            cs.AppendLine("BT");
            double y = 760;
            foreach (var (rawText, isHeading) in pg)
            {
                var safe = SanitizePdfAscii(rawText, isHeading ? 92 : 102);
                cs.AppendLine(isHeading ? "/F2 10 Tf" : "/F1 8 Tf");
                cs.AppendLine(string.Create(CultureInfo.InvariantCulture, $"1 0 0 1 40 {y:F1} Tm"));
                cs.AppendLine($"({safe}) Tj");
                y -= 13;
            }
            cs.AppendLine("ET");

            var streamStr = cs.ToString();
            var streamLen = Encoding.ASCII.GetByteCount(streamStr);

            objects.Add($"{pageObjId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentObjId} 0 R >>\nendobj\n");
            objects.Add($"{contentObjId} 0 obj\n<< /Length {streamLen} >>\nstream\n{streamStr}endstream\nendobj\n");
        }

        objects[1] = $"2 0 obj\n<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>\nendobj\n";

        using var ms = new MemoryStream();
        void WriteAscii(string s) => ms.Write(Encoding.ASCII.GetBytes(s));

        WriteAscii("%PDF-1.4\n");
        var offsets = new List<long>();
        foreach (var obj in objects)
        {
            offsets.Add(ms.Position);
            WriteAscii(obj);
        }

        long xrefPos = ms.Position;
        WriteAscii($"xref\n0 {objects.Count + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        foreach (var off in offsets)
            WriteAscii($"{off:D10} 00000 n \n");

        WriteAscii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string SanitizePdfAscii(string s, int maxLen)
    {
        var sb = new StringBuilder(Math.Min(s.Length, maxLen));
        foreach (char c in s)
        {
            if (sb.Length >= maxLen) break;
            char clean = c is >= (char)32 and <= (char)126 ? c : '?';
            if (clean is '(' or ')' or '\\') sb.Append('\\');
            sb.Append(clean);
        }
        return sb.ToString();
    }
}
