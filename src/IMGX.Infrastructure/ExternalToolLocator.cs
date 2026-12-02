using System.Diagnostics;
using IMGX.Core.Interfaces;

namespace IMGX.Infrastructure;

public sealed class ExternalToolLocator : IExternalToolLocator
{
    public string? ExifToolPath { get; private set; }
    public string? ExifToolVersion { get; private set; }
    public string? FfprobePath { get; private set; }
    public string? FfprobeVersion { get; private set; }
    public string? FfmpegPath { get; private set; }

    public ExternalToolLocator() => Refresh();

    public void Refresh()
    {
        ExifToolPath = LocateExecutable(
            ["exiftool.exe", "ExifTool.exe"],
            [
                Path.Combine(AppContext.BaseDirectory, "tools", "exiftool"),
                Path.Combine(AppContext.BaseDirectory, "tools"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ExifTool"),
                @"C:\Program Files\ExifTool"
            ]);
        ExifToolVersion = ExifToolPath is not null ? ProbeFirstLine(ExifToolPath, "-ver") : null;

        FfprobePath = LocateExecutable(
            ["ffprobe.exe"],
            [
                Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg"),
                Path.Combine(AppContext.BaseDirectory, "tools"),
                FindWingetFfmpegBin()
            ]);
        FfprobeVersion = FfprobePath is not null ? ProbeFfprobeVersion(FfprobePath) : null;

        FfmpegPath = LocateExecutable(
            ["ffmpeg.exe"],
            [
                FfprobePath is not null ? Path.GetDirectoryName(FfprobePath) : null,
                Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg"),
                Path.Combine(AppContext.BaseDirectory, "tools"),
                FindWingetFfmpegBin()
            ]);
    }

    private static string? LocateExecutable(string[] names, string?[] preferredDirs)
    {
        foreach (var dir in preferredDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            foreach (var name in names)
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), name);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }
        return null;
    }

    private static string? FindWingetFfmpegBin()
    {
        try
        {
            var pkgRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WinGet", "Packages");
            if (!Directory.Exists(pkgRoot)) return null;
            foreach (var dir in Directory.GetDirectories(pkgRoot, "*FFmpeg*"))
            {
                var found = Directory.GetFiles(dir, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (found is not null) return Path.GetDirectoryName(found);
            }
        }
        catch { }
        return null;
    }

    private static string? ProbeFirstLine(string exe, string arg)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arg)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var line = p.StandardOutput.ReadLine()?.Trim();
            p.WaitForExit(3000);
            return string.IsNullOrWhiteSpace(line) ? null : line;
        }
        catch { return null; }
    }

    private static string? ProbeFfprobeVersion(string exe)
    {
        var line = ProbeFirstLine(exe, "-version");
        if (string.IsNullOrWhiteSpace(line)) return null;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[2] : line;
    }
}
