using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;

namespace IMGX.Metadata;

public sealed class ExifToolMetadataProvider : IMetadataProvider
{
    private readonly IExternalToolLocator _tools;

    public ExifToolMetadataProvider(IExternalToolLocator tools) => _tools = tools;

    public string ProviderName => "ExifTool";
    public string? Version => _tools.ExifToolVersion;
    public bool IsAvailable => !string.IsNullOrWhiteSpace(_tools.ExifToolPath) && File.Exists(_tools.ExifToolPath);

    public async Task<IReadOnlyList<MetadataField>> ExtractAsync(
        string filePath,
        FormatDescriptor format,
        IBinaryDataSource dataSource,
        CancellationToken cancellationToken)
    {
        if (!IsAvailable)
            return [];

        // Run both formatted (-j -G1 -a -u) and numeric (-n) JSON extraction for raw + normalized values
        var formattedTask = RunExifToolJsonAsync(filePath, numeric: false, cancellationToken);
        var rawTask = RunExifToolJsonAsync(filePath, numeric: true, cancellationToken);
        await Task.WhenAll(formattedTask, rawTask);

        var formattedDoc = formattedTask.Result;
        var rawDoc = rawTask.Result;
        if (formattedDoc is null)
            return [];

        var rawMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rawDoc is not null)
        {
            foreach (var prop in rawDoc.RootElement[0].EnumerateObject())
                rawMap[prop.Name] = JsonElementToString(prop.Value);
        }

        var fields = new List<MetadataField>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in formattedDoc.RootElement[0].EnumerateObject())
        {
            if (prop.Name.Equals("SourceFile", StringComparison.OrdinalIgnoreCase))
                continue;

            var colon = prop.Name.IndexOf(':');
            string group = colon > 0 ? prop.Name[..colon] : "General";
            string name = colon > 0 ? prop.Name[(colon + 1)..] : prop.Name;
            if (group.Equals("System", StringComparison.OrdinalIgnoreCase) &&
                name is "FileName" or "Directory" or "FilePermissions")
                continue;

            string formatted = JsonElementToString(prop.Value);
            string raw = rawMap.TryGetValue(prop.Name, out var rv) ? rv : formatted;
            bool isDuplicate = !seenNames.Add(name);

            fields.Add(new MetadataField
            {
                Id = $"et-{group}-{name}-{fields.Count}",
                Name = name,
                Group = group,
                RawValue = raw,
                FormattedValue = formatted,
                Source = "ExifTool",
                Confidence = FindingConfidence.Confirmed,
                IsDuplicate = isDuplicate,
                IsUnknownTag = name.Contains("Unknown", StringComparison.OrdinalIgnoreCase) || name.StartsWith("0x")
            });
        }

        formattedDoc.Dispose();
        rawDoc?.Dispose();
        return fields;
    }

    private async Task<JsonDocument?> RunExifToolJsonAsync(string filePath, bool numeric, CancellationToken ct)
    {
        var args = new List<string> { "-charset", "utf8", "-j", "-G1", "-a", "-u", "-struct" };
        if (numeric) args.Add("-n");
        args.Add(filePath);

        var psi = new ProcessStartInfo
        {
            FileName = _tools.ExifToolPath!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi);
        if (proc is null) return null;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

        try
        {
            var output = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            if (string.IsNullOrWhiteSpace(output)) return null;
            var doc = JsonDocument.Parse(output);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                doc.Dispose();
                return null;
            }
            return doc;
        }
        catch
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }

    private static string JsonElementToString(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => el.GetString() ?? string.Empty,
        JsonValueKind.Number => el.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => string.Empty,
        _ => el.GetRawText()
    };
}
