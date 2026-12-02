# Adding Format Parsers to IMGX

IMGX is designed around modular interfaces so new formats can be added cleanly:

1. **Register Format Capabilities:** Add a `FormatDescriptor` entry in `src/IMGX.Core/Models/FormatCapabilityRegistry.cs`.
2. **Add Signature Detection:** Update `FormatDetector.DetectFromBytes` in `src/IMGX.Forensics/FormatDetector.cs`.
3. **Add Structural Parsing (Optional):** Extend `CompositeStructureParser` (or register an additional `IStructureParser` in `App.xaml.cs`) returning `StructureNode` items with exact `StartOffset` and `Length` values.
4. **Add Native Metadata Offsets (Optional):** Extend `NativeBinaryMetadataProvider` in `src/IMGX.Metadata/NativeBinaryMetadataProvider.cs` so extracted tags include `ByteOffset` for 1-click navigation into `BinaryView`.
5. **Add Automated Tests:** Add synthetic fixtures and assertions to `tests/IMGX.Tests/ForensicEngineTests.cs`.
