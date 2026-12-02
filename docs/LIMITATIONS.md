# Analysis Limitations & Forensic Accuracy

- **Recovered vs. Removed Data:** IMGX cannot recover metadata that was never recorded or has been permanently stripped from a file.
- **Error-Level Analysis (ELA) & JPEG Quality:** ELA highlights differences in JPEG recompression residuals across regions. High-contrast edges naturally show brighter residuals; ELA and DQT estimates are experimental indicators, not proof of tampering.
- **Entropy & Steganography Indicators:** High Shannon entropy (~7.8–8.0 bits/byte) is normal for compressed media (JPEG, PNG, MP4, ZIP) and does not establish encryption or hidden payloads. LSB bit-plane statistics cannot prove or disprove steganography.
- **Pattern-Based String Matches:** Regex matches (`URL`, `Email`, `FilePath`, `Coordinate`) inside raw binary streams are labeled `PatternBased` and may occur by coincidence in binary data.
- **C2PA / Content Credentials:** IMGX detects embedded C2PA / JUMBF manifests and claims, and marks them `UnverifiedClaim` unless validated by an external cryptographic trust-list verifier.
- **Sanitization Scope:** Lossless container stripping removes standard metadata segments/chunks. Pixel-level watermarks, burned-in text, or proprietary undocumented binary blobs cannot be removed by metadata stripping alone.
