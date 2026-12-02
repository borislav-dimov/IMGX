using System.Text.RegularExpressions;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Privacy;

public sealed partial class PrivacyAnalyzer : IPrivacyAnalyzer
{
    private static readonly HashSet<string> GpsTagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "GPSLatitude", "GPSLongitude", "GPSPosition", "GPSAltitude", "GPSDateTime", "GPSTimeStamp",
        "GPSDateStamp", "GPSDOP", "GPSImgDirection", "GPSHPositioningError", "GPSSpeed",
        "GPSProcessingMethod", "Location", "ISO6709Location", "com.apple.quicktime.location.ISO6709"
    };

    private static readonly HashSet<string> DeviceSerialTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "SerialNumber", "InternalSerialNumber", "CameraSerialNumber", "LensSerialNumber",
        "BodySerialNumber", "DriveSerialNumber", "DeviceSerialNumber", "ImageUniqueID",
        "DocumentID", "InstanceID", "OriginalDocumentID", "HostComputer"
    };

    private static readonly HashSet<string> PersonalTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "Artist", "Author", "Creator", "OwnerName", "CameraOwnerName", "LastModifiedBy",
        "Company", "Organization", "Copyright", "Rights", "By-line", "Credit", "Contact",
        "Email", "Phone", "Username", "UserComment", "OriginalFileName", "RawFileName",
        "PreserveFileName", "HistorySoftwareAgent"
    };

    private static readonly HashSet<string> TimestampAndSoftwareTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "DateTimeOriginal", "CreateDate", "ModifyDate", "OffsetTime", "OffsetTimeOriginal",
        "TimeZone", "Software", "CreatorTool", "Producer", "ProcessingSoftware", "Encoder"
    };

    public IReadOnlyList<SensitiveFinding> DetectSensitiveInformation(FileAnalysisReport report)
    {
        var findings = new List<SensitiveFinding>();
        int idx = 0;

        foreach (var m in report.Metadata)
        {
            if (string.IsNullOrWhiteSpace(m.FormattedValue))
                continue;

            if (GpsTagNames.Contains(m.Name) || m.Group.Equals("GPS", StringComparison.OrdinalIgnoreCase))
            {
                Mark(m, FindingSeverity.High);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", PrivacyCategory.Geographic, $"GPS ({m.Name})", m, FindingSeverity.High,
                    "Reveals geographic coordinates, altitude, or movement metadata where the file was recorded."));
            }
            else if (DeviceSerialTags.Contains(m.Name))
            {
                Mark(m, FindingSeverity.Moderate);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", PrivacyCategory.DeviceIdentifier, m.Name, m, FindingSeverity.Moderate,
                    "Unique hardware or document identifier that can link multiple files to the same device or workspace."));
            }
            else if (PersonalTags.Contains(m.Name))
            {
                var sev = EmailRegex().IsMatch(m.FormattedValue) || PhoneRegex().IsMatch(m.FormattedValue) ||
                          m.Name is "OwnerName" or "CameraOwnerName" or "Author" or "Artist" or "LastModifiedBy"
                    ? FindingSeverity.Moderate
                    : FindingSeverity.Low;
                var cat = m.Name.Contains("FileName", StringComparison.OrdinalIgnoreCase)
                    ? PrivacyCategory.FilePath
                    : PrivacyCategory.PersonalIdentifier;
                Mark(m, sev);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", cat, m.Name, m, sev,
                    "Identifies author, owner, organization, contact details, or original local filename."));
            }
            else if (TimestampAndSoftwareTags.Contains(m.Name))
            {
                Mark(m, FindingSeverity.Low);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", PrivacyCategory.Timestamp, m.Name, m, FindingSeverity.Low,
                    "Exposes capture timeline, local timezone offset, or editing software fingerprint."));
            }
            else if (EmailRegex().IsMatch(m.FormattedValue))
            {
                Mark(m, FindingSeverity.Moderate);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", PrivacyCategory.PersonalIdentifier, $"Email in {m.Name}", m, FindingSeverity.Moderate,
                    "Email address embedded in metadata field."));
            }
            else if (WinPathRegex().IsMatch(m.FormattedValue) || UnixPathRegex().IsMatch(m.FormattedValue))
            {
                Mark(m, FindingSeverity.Moderate);
                findings.Add(CreateMetadataFinding($"sf-{idx++}", PrivacyCategory.FilePath, $"File Path in {m.Name}", m, FindingSeverity.Moderate,
                    "Embedded filesystem path can expose local usernames or directory layouts."));
            }
        }

        // Embedded thumbnail
        if (report.ImageForensics?.EmbeddedThumbnailBytes is { Length: > 0 })
        {
            findings.Add(new SensitiveFinding
            {
                Id = $"sf-{idx++}",
                Category = PrivacyCategory.EmbeddedThumbnail,
                InformationType = "Embedded EXIF Thumbnail",
                DetectedValue = $"{report.ImageForensics.ThumbnailWidth}x{report.ImageForensics.ThumbnailHeight} ({report.ImageForensics.EmbeddedThumbnailBytes.Length:N0} bytes)",
                Source = "JPEG APP1 / IFD1",
                Confidence = FindingConfidence.Confirmed,
                Severity = FindingSeverity.Low,
                PrivacyImplication = "Embedded thumbnails are sometimes not updated after cropping or redacting the primary image.",
                IsConfirmedMetadata = true
            });
        }

        // Document hidden content
        if (report.Document is { } doc)
        {
            if (doc.Comments.Count > 0)
                findings.Add(DocFinding($"sf-{idx++}", "Document Comments", $"{doc.Comments.Count} comment(s)", FindingSeverity.Moderate, "May contain internal review notes or reviewer identities."));
            if (doc.TrackedChanges.Count > 0)
                findings.Add(DocFinding($"sf-{idx++}", "Tracked Changes / Revisions", $"{doc.TrackedChanges.Count} tracked edit(s)", FindingSeverity.Moderate, "Deleted or inserted text may still be recoverable in document XML."));
            if (doc.HiddenSheets.Count > 0)
                findings.Add(DocFinding($"sf-{idx++}", "Hidden Worksheets", string.Join(", ", doc.HiddenSheets), FindingSeverity.Moderate, "Hidden sheets are not immediately visible in normal spreadsheet view."));
            if (doc.SpeakerNotes.Count > 0)
                findings.Add(DocFinding($"sf-{idx++}", "Speaker Notes", $"{doc.SpeakerNotes.Count} slide note(s)", FindingSeverity.Low, "Presentation speaker notes may contain internal talking points."));
            if (doc.Attachments.Count > 0)
                findings.Add(DocFinding($"sf-{idx++}", "Embedded Attachments", $"{doc.Attachments.Count} attachment entry(s)", FindingSeverity.Moderate, "Document embeds additional files."));
        }

        // AI prompts
        if (report.AiMetadata is { HasAiMetadata: true } ai && !string.IsNullOrWhiteSpace(ai.PositivePrompt))
        {
            findings.Add(new SensitiveFinding
            {
                Id = $"sf-{idx++}",
                Category = PrivacyCategory.AiGenerationPrompt,
                InformationType = "AI Generation Prompt / Workflow",
                DetectedValue = ai.PositivePrompt.Length > 120 ? ai.PositivePrompt[..120] + "..." : ai.PositivePrompt,
                Source = ai.Software ?? "Embedded Generation Metadata",
                Confidence = FindingConfidence.Confirmed,
                Severity = FindingSeverity.Low,
                ByteOffset = ai.ByteOffset,
                PrivacyImplication = "Exposes exact text prompts, seeds, model names, or node workflows used to generate the image.",
                IsConfirmedMetadata = true
            });
        }

        // Pattern-based extracted strings (only high-signal patterns, capped)
        foreach (var s in report.ExtractedStrings.Where(x => x.PatternKind is StringPatternKind.Email or StringPatternKind.FilePath or StringPatternKind.Coordinate).Take(50))
        {
            var cat = s.PatternKind switch
            {
                StringPatternKind.Email => PrivacyCategory.PersonalIdentifier,
                StringPatternKind.FilePath => PrivacyCategory.FilePath,
                _ => PrivacyCategory.Geographic
            };
            findings.Add(new SensitiveFinding
            {
                Id = $"sf-{idx++}",
                Category = cat,
                InformationType = $"Extracted String ({s.PatternKind})",
                DetectedValue = s.Value.Length > 140 ? s.Value[..140] + "..." : s.Value,
                Source = $"Deep Scan String ({s.Encoding})",
                Confidence = FindingConfidence.PatternBased,
                Severity = FindingSeverity.Low,
                ByteOffset = s.ByteOffset,
                ByteLength = s.ByteLength,
                PrivacyImplication = "Pattern match inside raw file bytes; verify context in Binary viewer.",
                IsConfirmedMetadata = false
            });
        }

        return findings;
    }

    public PrivacyAssessment AssessPrivacy(FileAnalysisReport report, IReadOnlyList<SensitiveFinding> findings)
    {
        var rules = new List<PrivacyRuleEvaluation>();

        if (report.GpsLocation?.HasAnyData == true || findings.Any(f => f.Category == PrivacyCategory.Geographic && f.IsConfirmedMetadata))
        {
            var vals = findings.Where(f => f.Category == PrivacyCategory.Geographic && f.IsConfirmedMetadata)
                .Select(f => $"{f.InformationType}: {f.DetectedValue}").Take(6).ToList();
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_GPS_LOCATION",
                Category = PrivacyCategory.Geographic,
                LevelContributed = PrivacyExposureLevel.High,
                Title = "Confirmed Geographic Location Data",
                Explanation = "File contains confirmed GPS coordinates or location metadata, classifying exposure as High.",
                MatchedValues = vals,
                ByteOffset = report.GpsLocation?.PrimaryByteOffset
            });
        }

        var personal = findings.Where(f => f.Category == PrivacyCategory.PersonalIdentifier && f.IsConfirmedMetadata).ToList();
        if (personal.Count > 0)
        {
            var level = personal.Any(p => p.Severity >= FindingSeverity.Moderate)
                ? PrivacyExposureLevel.Moderate
                : PrivacyExposureLevel.Low;
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_PERSONAL_IDENTIFIERS",
                Category = PrivacyCategory.PersonalIdentifier,
                LevelContributed = level,
                Title = "Author / Owner / Identity Metadata",
                Explanation = $"{personal.Count} confirmed personal or organizational metadata field(s) found.",
                MatchedValues = personal.Select(p => $"{p.InformationType}: {p.DetectedValue}").Take(8).ToList(),
                ByteOffset = personal[0].ByteOffset
            });
        }

        var device = findings.Where(f => f.Category == PrivacyCategory.DeviceIdentifier && f.IsConfirmedMetadata).ToList();
        if (device.Count > 0)
        {
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_DEVICE_IDENTIFIERS",
                Category = PrivacyCategory.DeviceIdentifier,
                LevelContributed = PrivacyExposureLevel.Moderate,
                Title = "Hardware or Unique Document Identifiers",
                Explanation = $"{device.Count} serial number or unique ID tag(s) found that can correlate files across sources.",
                MatchedValues = device.Select(d => $"{d.InformationType}: {d.DetectedValue}").Take(6).ToList(),
                ByteOffset = device[0].ByteOffset
            });
        }

        var hiddenDoc = findings.Where(f => f.Category == PrivacyCategory.HiddenDocumentContent).ToList();
        if (hiddenDoc.Count > 0)
        {
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_HIDDEN_DOCUMENT",
                Category = PrivacyCategory.HiddenDocumentContent,
                LevelContributed = PrivacyExposureLevel.Moderate,
                Title = "Hidden or Non-Rendered Document Content",
                Explanation = "Document contains comments, tracked revisions, hidden sheets, speaker notes, or attachments.",
                MatchedValues = hiddenDoc.Select(h => $"{h.InformationType}: {h.DetectedValue}").ToList()
            });
        }

        var paths = findings.Where(f => f.Category == PrivacyCategory.FilePath && f.IsConfirmedMetadata).ToList();
        if (paths.Count > 0)
        {
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_EMBEDDED_PATHS",
                Category = PrivacyCategory.FilePath,
                LevelContributed = PrivacyExposureLevel.Moderate,
                Title = "Embedded Local Paths or Original Filenames",
                Explanation = "Metadata exposes local directory structure or original source filename.",
                MatchedValues = paths.Select(p => $"{p.InformationType}: {p.DetectedValue}").Take(6).ToList(),
                ByteOffset = paths[0].ByteOffset
            });
        }

        if (findings.Any(f => f.Category == PrivacyCategory.EmbeddedThumbnail))
        {
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_EMBEDDED_THUMBNAIL",
                Category = PrivacyCategory.EmbeddedThumbnail,
                LevelContributed = PrivacyExposureLevel.Low,
                Title = "Embedded Thumbnail Present",
                Explanation = "Embedded thumbnail exists; verify visually against main image if cropped or redacted."
            });
        }

        var timestamps = findings.Where(f => f.Category == PrivacyCategory.Timestamp).ToList();
        if (timestamps.Count > 0)
        {
            rules.Add(new PrivacyRuleEvaluation
            {
                RuleId = "RULE_TIMESTAMPS_SOFTWARE",
                Category = PrivacyCategory.Timestamp,
                LevelContributed = PrivacyExposureLevel.Low,
                Title = "Capture Timestamps / Software Metadata",
                Explanation = $"{timestamps.Count} timestamp or software metadata tag(s) present.",
                MatchedValues = timestamps.Select(t => $"{t.InformationType}: {t.DetectedValue}").Take(6).ToList()
            });
        }

        var overall = rules.Count == 0
            ? PrivacyExposureLevel.Minimal
            : rules.Max(r => r.LevelContributed);

        // Escalate to High if 3+ Moderate rules fire simultaneously (composite identity + device + paths/hidden)
        if (overall == PrivacyExposureLevel.Moderate && rules.Count(r => r.LevelContributed == PrivacyExposureLevel.Moderate) >= 3)
            overall = PrivacyExposureLevel.High;

        string summary = rules.Count == 0
            ? "No sensitive metadata rules were triggered."
            : $"Classified as {overall} based on {rules.Count} deterministic rule(s): {string.Join("; ", rules.Select(r => r.Title))}.";

        return new PrivacyAssessment
        {
            OverallLevel = overall,
            TriggeredRules = rules,
            SummaryReason = summary
        };
    }

    private static void Mark(MetadataField m, FindingSeverity sev)
    {
        m.IsSensitive = true;
        m.Severity = sev;
    }

    private static SensitiveFinding CreateMetadataFinding(
        string id, PrivacyCategory cat, string infoType, MetadataField m, FindingSeverity sev, string implication) =>
        new()
        {
            Id = id,
            Category = cat,
            InformationType = infoType,
            DetectedValue = m.FormattedValue,
            Source = $"{m.Source} ({m.Group})",
            Confidence = m.Confidence,
            Severity = sev,
            ByteOffset = m.ByteOffset,
            ByteLength = m.ByteLength,
            PrivacyImplication = implication,
            IsConfirmedMetadata = true
        };

    private static SensitiveFinding DocFinding(string id, string type, string value, FindingSeverity sev, string implication) =>
        new()
        {
            Id = id,
            Category = PrivacyCategory.HiddenDocumentContent,
            InformationType = type,
            DetectedValue = value,
            Source = "Document Analyzer",
            Confidence = FindingConfidence.Confirmed,
            Severity = sev,
            PrivacyImplication = implication,
            IsConfirmedMetadata = true
        };

    [GeneratedRegex(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+?\d{1,3}[\s.-]?)?\(?\d{3}\)?[\s.-]?\d{3}[\s.-]?\d{4}(?!\d)")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\\/:*?""<>|\r\n]+\\)+")]
    private static partial Regex WinPathRegex();

    [GeneratedRegex(@"/(?:Users|home)/[^/\s""']+/")]
    private static partial Regex UnixPathRegex();
}
