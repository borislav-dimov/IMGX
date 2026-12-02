using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;

namespace IMGX.Documents;

public sealed partial class DocumentAnalyzer : IDocumentAnalyzer
{
    public bool CanAnalyze(FormatDescriptor format) =>
        format.FormatId is "DOCX" or "XLSX" or "PPTX" or "PDF" or "ZIP" or "ODT" or "RTF" or "SVG" or "TXT";

    public Task<DocumentSummary?> AnalyzeAsync(
        string filePath,
        FormatDescriptor format,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            if (!CanAnalyze(format))
                return null;

            return format.FormatId switch
            {
                "DOCX" => AnalyzeWord(filePath),
                "XLSX" => AnalyzeExcel(filePath),
                "PPTX" => AnalyzePowerPoint(filePath),
                "PDF" => AnalyzePdf(filePath, cancellationToken),
                "ZIP" or "ODT" => AnalyzeArchive(filePath, format.FormatId, cancellationToken),
                "SVG" => AnalyzeSvg(filePath),
                "RTF" => AnalyzeRtf(filePath),
                "TXT" => AnalyzeText(filePath),
                _ => null
            };
        }, cancellationToken);
    }

    private static DocumentSummary AnalyzeWord(string filePath)
    {
        try
        {
            using var doc = WordprocessingDocument.Open(filePath, isEditable: false);
            var pkg = doc.PackageProperties;
            var app = doc.ExtendedFilePropertiesPart?.Properties;
            var comments = new List<string>();
            var tracked = new List<string>();
            var media = new List<string>();
            var extRefs = new List<string>();
            var rels = new List<string>();
            var customProps = ReadCustomProperties(doc.CustomFilePropertiesPart);
            var warnings = new List<string>();
            bool hasMacros = doc.MainDocumentPart?.VbaProjectPart is not null;

            if (doc.MainDocumentPart?.WordprocessingCommentsPart?.Comments is { } cmts)
            {
                foreach (var c in cmts.Elements<DocumentFormat.OpenXml.Wordprocessing.Comment>().Take(100))
                    comments.Add($"[{c.Author}] {c.InnerText}");
            }

            if (doc.MainDocumentPart?.Document?.Body is { } body)
            {
                foreach (var ins in body.Descendants<InsertedRun>().Take(50))
                    tracked.Add($"Inserted ({ins.Author}): {ins.InnerText}");
                foreach (var del in body.Descendants<DeletedRun>().Take(50))
                    tracked.Add($"Deleted ({del.Author}): {del.InnerText}");
            }

            if (doc.MainDocumentPart is { } main)
            {
                foreach (var img in main.ImageParts) media.Add(img.Uri.ToString());
                foreach (var emb in main.EmbeddedObjectParts) media.Add(emb.Uri.ToString());
                foreach (var pkgPart in main.EmbeddedPackageParts) media.Add(pkgPart.Uri.ToString());
                foreach (var er in main.ExternalRelationships) extRefs.Add($"{er.RelationshipType}: {er.Uri}");
                foreach (var r in main.Parts.Take(100)) rels.Add(r.OpenXmlPart.Uri.ToString());
            }

            if (hasMacros) warnings.Add("VBA macro project detected inside document (not executed).");
            if (extRefs.Count > 0) warnings.Add($"Document contains {extRefs.Count} external relationship reference(s).");

            int? rev = int.TryParse(pkg.Revision, out var rVal) ? rVal : null;
            int? pages = int.TryParse(app?.Pages?.Text, out var pVal) ? pVal : null;

            return new DocumentSummary
            {
                DocumentKind = "Office Word (DOCX)",
                Author = pkg.Creator,
                LastModifiedBy = pkg.LastModifiedBy,
                Organization = app?.Company?.Text,
                CreatorTool = app?.Application?.Text,
                CreatedUtc = pkg.Created,
                ModifiedUtc = pkg.Modified,
                RevisionCount = rev,
                PageOrSheetCount = pages,
                HasMacros = hasMacros,
                Comments = comments,
                TrackedChanges = tracked,
                EmbeddedMediaNames = media,
                ExternalReferences = extRefs,
                Relationships = rels,
                CustomProperties = customProps,
                ArchiveEntries = InspectZipEntriesOnly(filePath),
                SecurityWarnings = warnings
            };
        }
        catch (Exception ex)
        {
            return new DocumentSummary { DocumentKind = "Office Word (DOCX)", SecurityWarnings = [$"Open XML parse error: {ex.Message}"] };
        }
    }

    private static DocumentSummary AnalyzeExcel(string filePath)
    {
        try
        {
            using var doc = SpreadsheetDocument.Open(filePath, isEditable: false);
            var pkg = doc.PackageProperties;
            var app = doc.ExtendedFilePropertiesPart?.Properties;
            var hidden = new List<string>();
            var comments = new List<string>();
            var extRefs = new List<string>();
            var media = new List<string>();
            var warnings = new List<string>();
            bool hasMacros = doc.WorkbookPart?.VbaProjectPart is not null;

            var sheets = doc.WorkbookPart?.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? [];
            foreach (var s in sheets)
            {
                if (s.State is not null && (s.State.Value == SheetStateValues.Hidden || s.State.Value == SheetStateValues.VeryHidden))
                    hidden.Add($"{s.Name} ({s.State.Value})");
            }

            if (doc.WorkbookPart is { } wb)
            {
                foreach (var ws in wb.WorksheetParts)
                {
                    if (ws.WorksheetCommentsPart?.Comments?.CommentList is { } cl)
                    {
                        foreach (var c in cl.Elements<DocumentFormat.OpenXml.Spreadsheet.Comment>().Take(100))
                            comments.Add($"{c.Reference}: {c.InnerText}");
                    }
                }
                foreach (var er in wb.ExternalRelationships) extRefs.Add($"{er.RelationshipType}: {er.Uri}");
                foreach (var ext in wb.ExternalWorkbookParts) extRefs.Add(ext.Uri.ToString());
                foreach (var img in wb.GetPartsOfType<ImagePart>()) media.Add(img.Uri.ToString());
            }

            if (hasMacros) warnings.Add("VBA macro project detected inside workbook (not executed).");
            if (hidden.Count > 0) warnings.Add($"{hidden.Count} hidden worksheet(s) found.");

            int? rev = int.TryParse(pkg.Revision, out var rVal) ? rVal : null;
            return new DocumentSummary
            {
                DocumentKind = "Office Excel (XLSX)",
                Author = pkg.Creator,
                LastModifiedBy = pkg.LastModifiedBy,
                Organization = app?.Company?.Text,
                CreatorTool = app?.Application?.Text,
                CreatedUtc = pkg.Created,
                ModifiedUtc = pkg.Modified,
                RevisionCount = rev,
                PageOrSheetCount = sheets.Count,
                HasMacros = hasMacros,
                Comments = comments,
                HiddenSheets = hidden,
                EmbeddedMediaNames = media,
                ExternalReferences = extRefs,
                CustomProperties = ReadCustomProperties(doc.CustomFilePropertiesPart),
                ArchiveEntries = InspectZipEntriesOnly(filePath),
                SecurityWarnings = warnings
            };
        }
        catch (Exception ex)
        {
            return new DocumentSummary { DocumentKind = "Office Excel (XLSX)", SecurityWarnings = [$"Open XML parse error: {ex.Message}"] };
        }
    }

    private static DocumentSummary AnalyzePowerPoint(string filePath)
    {
        try
        {
            using var doc = PresentationDocument.Open(filePath, isEditable: false);
            var pkg = doc.PackageProperties;
            var app = doc.ExtendedFilePropertiesPart?.Properties;
            var notes = new List<string>();
            var comments = new List<string>();
            var media = new List<string>();
            var extRefs = new List<string>();
            var warnings = new List<string>();
            bool hasMacros = doc.PresentationPart?.VbaProjectPart is not null;
            int slideCount = 0;

            if (doc.PresentationPart is { } pres)
            {
                slideCount = pres.SlideParts.Count();
                int slideIdx = 1;
                foreach (var sp in pres.SlideParts)
                {
                    if (sp.NotesSlidePart?.NotesSlide is { } ns)
                    {
                        var txt = ns.InnerText?.Trim();
                        if (!string.IsNullOrWhiteSpace(txt))
                            notes.Add($"Slide {slideIdx}: {txt}");
                    }
                    if (sp.SlideCommentsPart?.CommentList is { } cl)
                    {
                        foreach (var c in cl.Elements<DocumentFormat.OpenXml.Presentation.Comment>().Take(50))
                            comments.Add($"Slide {slideIdx}: {c.InnerText}");
                    }
                    foreach (var img in sp.ImageParts) media.Add(img.Uri.ToString());
                    foreach (var er in sp.ExternalRelationships) extRefs.Add(er.Uri.ToString());
                    slideIdx++;
                }
            }

            if (hasMacros) warnings.Add("VBA macro project detected inside presentation (not executed).");

            int? rev = int.TryParse(pkg.Revision, out var rVal) ? rVal : null;
            return new DocumentSummary
            {
                DocumentKind = "Office PowerPoint (PPTX)",
                Author = pkg.Creator,
                LastModifiedBy = pkg.LastModifiedBy,
                Organization = app?.Company?.Text,
                CreatorTool = app?.Application?.Text,
                CreatedUtc = pkg.Created,
                ModifiedUtc = pkg.Modified,
                RevisionCount = rev,
                PageOrSheetCount = slideCount,
                HasMacros = hasMacros,
                Comments = comments,
                SpeakerNotes = notes,
                EmbeddedMediaNames = media,
                ExternalReferences = extRefs,
                CustomProperties = ReadCustomProperties(doc.CustomFilePropertiesPart),
                ArchiveEntries = InspectZipEntriesOnly(filePath),
                SecurityWarnings = warnings
            };
        }
        catch (Exception ex)
        {
            return new DocumentSummary { DocumentKind = "Office PowerPoint (PPTX)", SecurityWarnings = [$"Open XML parse error: {ex.Message}"] };
        }
    }

    private static DocumentSummary AnalyzePdf(string filePath, CancellationToken ct)
    {
        try
        {
            using var pdf = PdfDocument.Open(filePath, new ParsingOptions { UseLenientParsing = true });
            var info = pdf.Information;
            var fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var annotations = new List<string>();
            var attachments = new List<string>();
            var formFields = new List<string>();
            var images = new List<string>();
            var warnings = new List<string>();
            bool hasJs = false;

            int pageLimit = Math.Min(pdf.NumberOfPages, 200);
            for (int i = 1; i <= pageLimit; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = pdf.GetPage(i);
                foreach (var letter in page.Letters.Take(2000))
                {
                    if (!string.IsNullOrWhiteSpace(letter.FontName))
                        fonts.Add(letter.FontName);
                }
                foreach (var ann in page.GetAnnotations())
                {
                    annotations.Add($"Page {i} [{ann.Type}]: {ann.Content}".Trim());
                    if (ann.AnnotationDictionary.ContainsKey(NameToken.Create("JS")) ||
                        ann.AnnotationDictionary.ContainsKey(NameToken.Create("A")))
                    {
                        var dictStr = ann.AnnotationDictionary.ToString();
                        if (dictStr.Contains("/JS", StringComparison.Ordinal) || dictStr.Contains("/JavaScript", StringComparison.Ordinal))
                            hasJs = true;
                    }
                }
                int imgIdx = 0;
                foreach (var img in page.GetImages())
                {
                    imgIdx++;
                    images.Add($"Page {i} Image #{imgIdx}: {img.WidthInSamples}x{img.HeightInSamples}");
                }
            }

            // Inspect Catalog dictionary safely for JavaScript, AcroForm, and EmbeddedFiles
            var cat = pdf.Structure.Catalog.CatalogDictionary;
            if (cat.ContainsKey(NameToken.Create("OpenAction")) || cat.ContainsKey(NameToken.Create("AA")))
            {
                var raw = cat.ToString();
                if (raw.Contains("JavaScript", StringComparison.Ordinal) || raw.Contains("/JS", StringComparison.Ordinal))
                    hasJs = true;
            }
            if (cat.ContainsKey(NameToken.Create("Names")))
            {
                var namesToken = cat.Data[NameToken.Create("Names")];
                var resolvedNames = pdf.Structure.GetObject(namesToken is IndirectReferenceToken ir ? ir.Data : default)?.Data ?? namesToken;
                var namesStr = resolvedNames?.ToString() ?? "";
                if (namesStr.Contains("JavaScript", StringComparison.Ordinal))
                    hasJs = true;
                if (namesStr.Contains("EmbeddedFiles", StringComparison.Ordinal))
                    attachments.Add("EmbeddedFiles name tree present in PDF catalog");
            }
            if (cat.ContainsKey(NameToken.Create("AcroForm")))
            {
                formFields.Add("AcroForm interactive form dictionary present");
            }

            // Also scan raw PDF stream for /JavaScript or /JS markers safely
            if (!hasJs)
            {
                var rawText = Encoding.Latin1.GetString(ReadBounded(filePath, 4 * 1024 * 1024));
                if (rawText.Contains("/JavaScript", StringComparison.Ordinal) || rawText.Contains("/JS ", StringComparison.Ordinal))
                    hasJs = true;
            }

            if (hasJs)
                warnings.Add("PDF contains JavaScript action/name entries (never executed by IMGX).");

            return new DocumentSummary
            {
                DocumentKind = $"PDF {pdf.Version:0.0}",
                Author = info.Author,
                CreatorTool = info.Creator,
                Producer = info.Producer,
                CreatedUtc = ParsePdfDate(info.CreationDate),
                ModifiedUtc = ParsePdfDate(info.ModifiedDate),
                PageOrSheetCount = pdf.NumberOfPages,
                HasJavaScript = hasJs,
                EmbeddedFonts = fonts.OrderBy(x => x).ToList(),
                Annotations = annotations,
                Attachments = attachments,
                FormFields = formFields,
                EmbeddedMediaNames = images,
                SecurityWarnings = warnings
            };
        }
        catch (Exception ex)
        {
            return new DocumentSummary { DocumentKind = "PDF", SecurityWarnings = [$"PDF parse warning: {ex.Message}"] };
        }
    }

    private static DocumentSummary AnalyzeArchive(string filePath, string kind, CancellationToken ct)
    {
        var entries = new List<ArchiveEntrySummary>();
        var warnings = new List<string>();
        string? comment = null;

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            comment = string.IsNullOrEmpty(zip.Comment) ? null : zip.Comment;

            long totalUncompressed = 0;
            long totalCompressed = 0;
            foreach (var e in zip.Entries.Take(5000))
            {
                ct.ThrowIfCancellationRequested();
                bool traversal = e.FullName.Contains("..") || Path.IsPathRooted(e.FullName);
                if (traversal)
                    warnings.Add($"Path traversal sequence in entry: {e.FullName}");

                totalUncompressed += e.Length;
                totalCompressed += Math.Max(1, e.CompressedLength);

                entries.Add(new ArchiveEntrySummary
                {
                    FullName = e.FullName,
                    CompressedSize = e.CompressedLength,
                    UncompressedSize = e.Length,
                    CompressionMethod = e.CompressedLength == e.Length ? "Stored" : "Deflate/Compressed",
                    LastModifiedUtc = e.LastWriteTime,
                    Crc32 = e.Crc32.ToString("x8"),
                    IsDirectory = e.FullName.EndsWith('/'),
                    HasPathTraversalRisk = traversal,
                    DetectedNestedType = Path.GetExtension(e.Name)
                });
            }

            if (totalCompressed > 0 && (double)totalUncompressed / totalCompressed > 100.0 && totalUncompressed > 50 * 1024 * 1024)
            {
                warnings.Add($"High archive expansion ratio ({(double)totalUncompressed / totalCompressed:F1}:1) — potential decompression bomb; extraction is restricted.");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Archive inspection error: {ex.Message}");
        }

        return new DocumentSummary
        {
            DocumentKind = kind == "ODT" ? "OpenDocument (ODT)" : "ZIP Archive",
            ArchiveEntries = entries,
            ArchiveComment = comment,
            SecurityWarnings = warnings
        };
    }

    private static DocumentSummary AnalyzeSvg(string filePath)
    {
        var text = Encoding.UTF8.GetString(ReadBounded(filePath, 2 * 1024 * 1024));
        var warnings = new List<string>();
        var extRefs = new List<string>();
        bool hasJs = text.Contains("<script", StringComparison.OrdinalIgnoreCase) ||
                     Regex.IsMatch(text, @"\bon\w+\s*=", RegexOptions.IgnoreCase);

        if (hasJs) warnings.Add("SVG contains inline script or event handler attributes (script execution is disabled).");

        foreach (Match m in Regex.Matches(text, @"https?://[^\s""'<>]+", RegexOptions.IgnoreCase))
            extRefs.Add(m.Value);
        if (extRefs.Count > 0) warnings.Add($"SVG references {extRefs.Count} external URI(s) (external loading is disabled).");

        return new DocumentSummary
        {
            DocumentKind = "SVG Vector",
            HasJavaScript = hasJs,
            ExternalReferences = extRefs.Distinct().ToList(),
            SecurityWarnings = warnings
        };
    }

    private static DocumentSummary AnalyzeRtf(string filePath)
    {
        var text = Encoding.Latin1.GetString(ReadBounded(filePath, 2 * 1024 * 1024));
        string? author = MatchRtfField(text, "author");
        string? op = MatchRtfField(text, "operator");
        string? company = MatchRtfField(text, "company");
        var warnings = new List<string>();
        if (text.Contains(@"\objdata", StringComparison.OrdinalIgnoreCase))
            warnings.Add("RTF contains embedded OLE \\objdata block.");

        return new DocumentSummary
        {
            DocumentKind = "Rich Text Format (RTF)",
            Author = author,
            LastModifiedBy = op,
            Organization = company,
            SecurityWarnings = warnings
        };
    }

    private static DocumentSummary AnalyzeText(string filePath)
    {
        var bytes = ReadBounded(filePath, 256 * 1024);
        string enc = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? "UTF-8 (BOM)"
            : bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE ? "UTF-16 LE"
            : bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF ? "UTF-16 BE"
            : "UTF-8 / ASCII";
        return new DocumentSummary
        {
            DocumentKind = $"Plain Text ({enc})"
        };
    }

    private static Dictionary<string, string> ReadCustomProperties(CustomFilePropertiesPart? part)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (part?.Properties is null) return dict;
        foreach (var p in part.Properties.Elements<DocumentFormat.OpenXml.CustomProperties.CustomDocumentProperty>())
        {
            var name = p.Name?.Value;
            if (!string.IsNullOrWhiteSpace(name))
                dict[name] = p.InnerText;
        }
        return dict;
    }

    private static IReadOnlyList<ArchiveEntrySummary> InspectZipEntriesOnly(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            return zip.Entries.Take(300).Select(e => new ArchiveEntrySummary
            {
                FullName = e.FullName,
                CompressedSize = e.CompressedLength,
                UncompressedSize = e.Length,
                LastModifiedUtc = e.LastWriteTime,
                Crc32 = e.Crc32.ToString("x8"),
                IsDirectory = e.FullName.EndsWith('/')
            }).ToList();
        }
        catch
        {
            return [];
        }
    }

    private static byte[] ReadBounded(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int len = (int)Math.Min(maxBytes, fs.Length);
        var buf = new byte[len];
        int total = 0;
        while (total < len)
        {
            int r = fs.Read(buf, total, len - total);
            if (r == 0) break;
            total += r;
        }
        return total == len ? buf : buf[..total];
    }

    private static DateTimeOffset? ParsePdfDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var clean = s.StartsWith("D:") ? s[2..] : s;
        if (clean.Length >= 14 &&
            int.TryParse(clean[..4], out int y) &&
            int.TryParse(clean[4..6], out int m) &&
            int.TryParse(clean[6..8], out int d) &&
            int.TryParse(clean[8..10], out int hh) &&
            int.TryParse(clean[10..12], out int mm) &&
            int.TryParse(clean[12..14], out int ss))
        {
            try { return new DateTimeOffset(y, m, d, hh, mm, ss, TimeSpan.Zero); } catch { }
        }
        return DateTimeOffset.TryParse(s, out var parsed) ? parsed : null;
    }

    private static string? MatchRtfField(string rtf, string field)
    {
        var m = Regex.Match(rtf, $@"\\{field}\s+([^}}]+)\}}", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }
}
