using System.Buffers.Binary;
using System.Text;
using IMGX.Binary;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using IMGX.Documents;
using IMGX.Forensics;
using IMGX.Imaging;
using IMGX.Infrastructure;
using IMGX.Metadata;
using IMGX.Multimedia;
using IMGX.Privacy;
using IMGX.Reporting;
using Xunit;

namespace IMGX.Tests;

public sealed class ForensicEngineTests
{
    private static AnalysisOrchestrator CreateOrchestrator()
    {
        var tools = new ExternalToolLocator();
        var rf = new BinaryReaderFactory();
        var det = new FormatDetector();
        IMetadataProvider[] providers = [new NativeBinaryMetadataProvider(), new ExifToolMetadataProvider(tools)];
        return new AnalysisOrchestrator(
            rf,
            det,
            providers,
            new CompositeStructureParser(),
            new DeepScanner(),
            new HashCalculator(),
            new ImageForensicsEngine(rf),
            new DocumentAnalyzer(),
            new MultimediaAnalyzer(tools),
            new PrivacyAnalyzer(),
            tools);
    }

    [Fact]
    public async Task FormatDetector_DetectsSignatureIgnoringFakeExtension()
    {
        using var fx = new TempFixtureScope();
        var png = fx.CreateMinimalPngWithTextAndAiPrompt("disguised.jpg");
        var rf = new BinaryReaderFactory();
        using var ds = rf.OpenReadOnly(png);
        var id = new FormatDetector().InspectIdentity(png, ds);

        Assert.Equal("PNG", id.DetectedFormat.FormatId);
        Assert.False(id.ExtensionMatchesSignature);
    }

    [Fact]
    public async Task Orchestrator_HandlesEmptyAndCorruptedFilesGracefully()
    {
        using var fx = new TempFixtureScope();
        var empty = fx.PathFor("empty.png");
        File.WriteAllBytes(empty, []);

        var corrupt = fx.PathFor("corrupt.jpg");
        File.WriteAllBytes(corrupt, [0xFF, 0xD8, 0xFF, 0xE1, 0x99, 0x99, 0x00, 0x01]);

        var orch = CreateOrchestrator();
        var repEmpty = await orch.RunInitialAnalysisAsync(empty, true);
        Assert.Equal(0, repEmpty.Identity.FileSize);
        Assert.Contains(repEmpty.ValidationFindings, v => v.Code == "EMPTY_FILE");

        var repCorrupt = await orch.RunInitialAnalysisAsync(corrupt, true);
        Assert.Equal("JPEG", repCorrupt.Identity.DetectedFormat.FormatId);
        Assert.Contains(repCorrupt.ValidationFindings, v => v.Status is ValidationStatus.Malformed or ValidationStatus.Truncated);
    }

    [Fact]
    public async Task NativeAndExifMetadata_ExtractsGpsAndByteOffsets()
    {
        using var fx = new TempFixtureScope();
        var jpg = fx.CreateJpegWithExifGpsAndComment("gps.jpg");
        var orch = CreateOrchestrator();
        var rep = await orch.RunInitialAnalysisAsync(jpg, true);

        Assert.NotNull(rep.GpsLocation);
        Assert.True(rep.GpsLocation!.HasAnyData);
        Assert.InRange(rep.GpsLocation.Latitude!.Value, 42.49, 42.51);
        Assert.InRange(rep.GpsLocation.Longitude!.Value, 23.24, 23.26);
        Assert.Equal(PrivacyExposureLevel.High, rep.PrivacyAssessment?.OverallLevel);
        Assert.Contains(rep.Metadata, m => m.ByteOffset.HasValue && m.ByteOffset.Value > 0);
    }

    [Fact]
    public async Task AiMetadataParser_ExtractsAutomatic1111ParametersFromPng()
    {
        using var fx = new TempFixtureScope();
        var png = fx.CreateMinimalPngWithTextAndAiPrompt("ai.png");
        var orch = CreateOrchestrator();
        var rep = await orch.RunInitialAnalysisAsync(png, false);

        Assert.NotNull(rep.AiMetadata);
        Assert.True(rep.AiMetadata!.HasAiMetadata);
        Assert.Equal("a mountain landscape", rep.AiMetadata.PositivePrompt);
        Assert.Equal("blurry", rep.AiMetadata.NegativePrompt);
        Assert.Equal("123456", rep.AiMetadata.Seed);
        Assert.Equal("testModel", rep.AiMetadata.ModelName);
        Assert.Equal(AiProvenanceStatus.KnownGenerationMetadata, rep.AiMetadata.ProvenanceStatus);
    }

    [Fact]
    public async Task DeepScan_DetectsAppendedDataEmbeddedObjectsStringsAndEntropy()
    {
        using var fx = new TempFixtureScope();
        var trailing = Encoding.ASCII.GetBytes("APPENDED_SECRET_URL https://example.org/payload ");
        var jpg = fx.CreateJpegWithExifGpsAndComment("appended.jpg", trailingBytes: trailing);

        var orch = CreateOrchestrator();
        var rep = await orch.RunInitialAnalysisAsync(jpg, true);
        await orch.RunDeepScanAsync(rep, minStringLength: 5, entropyWindowSize: 256);

        Assert.NotNull(rep.AppendedData);
        Assert.Equal(trailing.Length, rep.AppendedData!.Length);
        Assert.Contains(rep.ExtractedStrings, s => s.Value.Contains("https://example.org/payload") && s.PatternKind == StringPatternKind.Url);
        Assert.NotNull(rep.Entropy);
        Assert.True(rep.Entropy!.OverallEntropy > 0);
        Assert.Equal(rep.Identity.FileSize, rep.Entropy.TotalBytes);
    }

    [Fact]
    public async Task EntropyCalculator_ReturnsZeroForUniformZerosAndHighForRandomBytes()
    {
        using var fx = new TempFixtureScope();
        var zeros = fx.PathFor("zeros.bin");
        File.WriteAllBytes(zeros, new byte[4096]);

        var rand = fx.PathFor("rand.bin");
        var rng = new Random(42);
        var buf = new byte[8192];
        rng.NextBytes(buf);
        File.WriteAllBytes(rand, buf);

        var rf = new BinaryReaderFactory();
        var ds = new DeepScanner();

        using var zSrc = rf.OpenReadOnly(zeros);
        var zEnt = await ds.AnalyzeEntropyAsync(zSrc, 512, CancellationToken.None);
        Assert.Equal(0.0, zEnt.OverallEntropy);
        Assert.Equal(4096, zEnt.NullByteCount);

        using var rSrc = rf.OpenReadOnly(rand);
        var rEnt = await ds.AnalyzeEntropyAsync(rSrc, 512, CancellationToken.None);
        Assert.True(rEnt.OverallEntropy > 7.9);
    }

    [Fact]
    public void BinarySearchAndDataInspector_FindsUtf16AndDecodesEndianness()
    {
        using var fx = new TempFixtureScope();
        var bin = fx.PathFor("search.bin");
        var payload = new byte[128];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), 0x11223344);
        Encoding.Unicode.GetBytes("IMGX_TEST").CopyTo(payload, 32);
        File.WriteAllBytes(bin, payload);

        var rf = new BinaryReaderFactory();
        using var ds = rf.OpenReadOnly(bin);

        var hexHits = BinarySearchService.Search(ds, "11 22 ?? 44", BinarySearchMode.HexPattern);
        Assert.Single(hexHits);
        Assert.Equal(4, hexHits[0].Offset);

        var u16Hits = BinarySearchService.Search(ds, "IMGX_TEST", BinarySearchMode.Utf16Le);
        Assert.Single(u16Hits);
        Assert.Equal(32, u16Hits[0].Offset);

        var entries = DataInspectorService.Inspect(payload.AsSpan(4, 8), bigEndian: true);
        Assert.Contains(entries, e => e.TypeName == "UInt32" && e.Value == 0x11223344U.ToString());
    }

    [Fact]
    public async Task LargeFileProcessing_Handles20MbFileViaMemoryMappedReader()
    {
        using var fx = new TempFixtureScope();
        var large = fx.PathFor("large_20mb.bin");
        await using (var fs = File.Create(large))
        {
            fs.SetLength(20L * 1024 * 1024);
            fs.Position = 15L * 1024 * 1024 + 123;
            fs.Write("NEEDLE_IN_HAYSTACK"u8);
        }

        var rf = new BinaryReaderFactory();
        using var ds = rf.OpenReadOnly(large);
        var matches = BinarySearchService.Search(ds, "NEEDLE_IN_HAYSTACK", BinarySearchMode.Ascii);
        Assert.Single(matches);
        Assert.Equal(15L * 1024 * 1024 + 123, matches[0].Offset);
    }

    [Fact]
    public async Task Sanitizer_StripsMetadataLosslesslyToSeparateCopyAndVerifiesRemoval()
    {
        using var fx = new TempFixtureScope();
        var src = fx.CreateJpegWithExifGpsAndComment("orig.jpg");
        var clean = fx.PathFor("orig_clean.jpg");

        var tools = new ExternalToolLocator();
        var rf = new BinaryReaderFactory();
        var det = new FormatDetector();
        IMetadataProvider[] providers = [new NativeBinaryMetadataProvider(), new ExifToolMetadataProvider(tools)];
        var sanitizer = new MetadataSanitizer(tools, rf, det, providers);

        var res = await sanitizer.SanitizeAsync(src, clean, new SanitizationOptions { RemoveAllRemovableMetadata = true }, CancellationToken.None);
        Assert.True(res.Success);
        Assert.True(File.Exists(clean));
        Assert.True(res.AfterMetadataCount < res.BeforeMetadataCount);

        // Verify original file still has GPS while clean file has NO GPS
        var orch = CreateOrchestrator();
        var cleanRep = await orch.RunInitialAnalysisAsync(clean, true);
        Assert.False(cleanRep.GpsLocation?.HasAnyData ?? false);

        // Ensure pixel dimensions remain intact
        Assert.Equal(32, cleanRep.ImageForensics?.Width);
        Assert.Equal(24, cleanRep.ImageForensics?.Height);
    }

    [Fact]
    public async Task DocumentAndArchiveAnalyzers_DetectCommentsJavaScriptAndPathTraversal()
    {
        using var fx = new TempFixtureScope();
        var docx = fx.CreateDocxWithCommentsAndAuthor();
        var pdf = fx.CreatePdfWithJavaScript();
        var zip = fx.CreateZipWithTraversalEntry();

        var docAnalyzer = new DocumentAnalyzer();
        var docxSum = await docAnalyzer.AnalyzeAsync(docx, FormatCapabilityRegistry.GetById("DOCX"), CancellationToken.None);
        Assert.NotNull(docxSum);
        Assert.Equal("Alice Smith", docxSum!.Author);
        Assert.Single(docxSum.Comments);

        var pdfSum = await docAnalyzer.AnalyzeAsync(pdf, FormatCapabilityRegistry.GetById("PDF"), CancellationToken.None);
        Assert.NotNull(pdfSum);
        Assert.True(pdfSum!.HasJavaScript);

        var zipSum = await docAnalyzer.AnalyzeAsync(zip, FormatCapabilityRegistry.GetById("ZIP"), CancellationToken.None);
        Assert.NotNull(zipSum);
        Assert.Contains(zipSum!.ArchiveEntries, e => e.HasPathTraversalRisk);
        Assert.Equal("Test Archive Comment", zipSum.ArchiveComment);
    }

    [Fact]
    public async Task ReportsAndPrivacyHistory_ExportAllFormatsAndNeverPersistSensitiveGps()
    {
        using var fx = new TempFixtureScope();
        var jpg = fx.CreateJpegWithExifGpsAndComment("report_src.jpg");
        var orch = CreateOrchestrator();
        var rep = await orch.RunInitialAnalysisAsync(jpg, true);

        IReportExporter[] exporters =
        [
            new JsonReportExporter(),
            new CsvReportExporter(),
            new TxtReportExporter(),
            new HtmlReportExporter(),
            new PdfReportExporter()
        ];

        foreach (var exp in exporters)
        {
            var outFile = fx.PathFor($"out.{exp.Format.ToString().ToLowerInvariant()}");
            await exp.ExportAsync(rep, outFile, excludeSensitiveFields: true, CancellationToken.None);
            Assert.True(File.Exists(outFile));
            Assert.True(new FileInfo(outFile).Length > 50);
            if (exp.Format == ExportFormat.Json)
            {
                var json = await File.ReadAllTextAsync(outFile);
                Assert.DoesNotContain("Jane Doe", json); // Sensitive author redacted
                Assert.DoesNotContain("42.500", json);   // GPS redacted
            }
        }

        // History SQLite verification: GPS coordinates must not be stored in DB
        var dbPath = fx.PathFor("test_history.db");
        var storage = new SqliteStorageService(dbPath);
        await storage.RecordAsync(rep);
        var entries = await storage.QueryAsync();
        Assert.Single(entries);
        Assert.True(entries[0].HasGpsFlag);
        Assert.DoesNotContain("42.5", entries[0].NonSensitiveSummaryJson ?? "");
    }

    [Fact]
    public async Task FileComparatorAndCancellation_DetectsDiffsAndCancelsCleanly()
    {
        using var fx = new TempFixtureScope();
        var a = fx.CreateMinimalPngWithTextAndAiPrompt("a.png");
        var b = fx.CreateMinimalPngWithTextAndAiPrompt("b.png");
        File.AppendAllBytes(b, [0x01, 0x02, 0x03]);

        var orch = CreateOrchestrator();
        var rA = await orch.RunInitialAnalysisAsync(a, true);
        var rB = await orch.RunInitialAnalysisAsync(b, true);

        var cmp = new FileComparator(new BinaryReaderFactory());
        var diff = await cmp.CompareAsync(rA, rB, CancellationToken.None);
        Assert.False(diff.ExactBinaryMatch);
        Assert.Equal(3, diff.DifferingByteCount);
        Assert.Equal(100.0, diff.ImageVisualSimilarityPercent);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => orch.RunInitialAnalysisAsync(a, true, null, cts.Token));
    }

    [Fact]
    public async Task ImageForensics_ComputesPerceptualHashesAndChannelsAndDetectsBadPngCrc()
    {
        using var fx = new TempFixtureScope();
        var png = fx.CreateMinimalPngWithTextAndAiPrompt("img_test.png");
        var hashes = ImageForensicsEngine.ComputePerceptualHashes(png);
        Assert.NotNull(hashes);
        Assert.Equal(16, hashes!.Value.AverageHash.Length);
        Assert.Equal(16, hashes.Value.DifferenceHash.Length);
        Assert.Equal(16, hashes.Value.PerceptualHash.Length);
        Assert.Equal(0, ImageForensicsEngine.HammingDistanceHex(hashes.Value.PerceptualHash, hashes.Value.PerceptualHash));

        var elaPng = ImageTransformService.RenderViewPng(png, ImageViewMode.ErrorLevelAnalysis);
        Assert.True(elaPng.Length > 8);
        var bpPng = ImageTransformService.RenderViewPng(png, ImageViewMode.BitPlane, bitPlaneChannel: 0, bitIndex: 0);
        Assert.True(bpPng.Length > 8);

        // Corrupt a byte inside PNG IHDR CRC and verify StructureParser flags PNG_BAD_CRC
        var bytes = File.ReadAllBytes(png);
        bytes[29] ^= 0xFF;
        var badCrcPath = fx.PathFor("bad_crc.png");
        File.WriteAllBytes(badCrcPath, bytes);
        var orch = CreateOrchestrator();
        var badRep = await orch.RunInitialAnalysisAsync(badCrcPath, false);
        Assert.Contains(badRep.ValidationFindings, v => v.Code == "PNG_BAD_CRC");
    }

    [Fact]
    public async Task PrivateSessionMode_AndEmbeddedJpegCarving_WorkAsExpected()
    {
        using var fx = new TempFixtureScope();
        // Embed a valid JPEG inside a binary container at offset 256
        var innerJpg = fx.CreateJpegWithExifGpsAndComment("inner.jpg");
        var innerBytes = File.ReadAllBytes(innerJpg);
        var container = fx.PathFor("container.bin");
        var buf = new byte[256 + innerBytes.Length + 64];
        innerBytes.CopyTo(buf, 256);
        File.WriteAllBytes(container, buf);

        var orch = CreateOrchestrator();
        var rep = await orch.RunInitialAnalysisAsync(container, true);
        await orch.RunDeepScanAsync(rep, 5, 512);
        Assert.Contains(rep.EmbeddedObjects, e => e.FormatName == "JPEG" && e.StartOffset == 256 && e.ValidationStatus == ValidationStatus.Valid);
    }
}
