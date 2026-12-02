using System.Text.Json;
using IMGX.Core.Enums;
using IMGX.Core.Interfaces;
using IMGX.Core.Models;
using Microsoft.Data.Sqlite;

namespace IMGX.Infrastructure;

public sealed class SqliteStorageService : IHistoryRepository, ISettingsRepository
{
    private readonly string _dbPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;

    public SqliteStorageService(string? customDbPath = null)
    {
        var appDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IMGX");
        Directory.CreateDirectory(appDir);
        _dbPath = customDbPath ?? Path.Combine(appDir, "imgx.db");
    }

    private SqliteConnection OpenConnection() => new($"Data Source={_dbPath};Mode=ReadWriteCreate;");

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS AnalysisHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FilePath TEXT NOT NULL,
                    FileName TEXT NOT NULL,
                    DetectedFormat TEXT NOT NULL,
                    FileSize INTEGER NOT NULL,
                    Sha256 TEXT,
                    AnalyzedAtUtc TEXT NOT NULL,
                    MetadataCount INTEGER NOT NULL,
                    PrivacyExposure INTEGER NOT NULL,
                    HasGpsFlag INTEGER NOT NULL,
                    IsPinned INTEGER NOT NULL DEFAULT 0,
                    NonSensitiveSummaryJson TEXT
                );
                CREATE INDEX IF NOT EXISTS IX_History_AnalyzedAt ON AnalysisHistory(AnalyzedAtUtc DESC);
                CREATE TABLE IF NOT EXISTS AppSettings (
                    Key TEXT PRIMARY KEY,
                    ValueJson TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordAsync(FileAnalysisReport report, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);

            // Never persist GPS coordinates, serial numbers, or personal identifiers in history!
            var nonSensitive = JsonSerializer.Serialize(new
            {
                Format = report.Identity.DetectedFormat.DisplayName,
                Size = report.Identity.FileSize,
                MetadataCount = report.Metadata.Count,
                PrivacyLevel = report.PrivacyAssessment?.OverallLevel.ToString() ?? "Minimal"
            });

            var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AnalysisHistory (FilePath, FileName, DetectedFormat, FileSize, Sha256, AnalyzedAtUtc, MetadataCount, PrivacyExposure, HasGpsFlag, IsPinned, NonSensitiveSummaryJson)
                VALUES ($fp, $fn, $fmt, $sz, $sha, $ts, $mc, $pe, $gps, 0, $sum);
                """;
            cmd.Parameters.AddWithValue("$fp", report.Identity.FilePath);
            cmd.Parameters.AddWithValue("$fn", report.Identity.FileName);
            cmd.Parameters.AddWithValue("$fmt", report.Identity.DetectedFormat.FormatId);
            cmd.Parameters.AddWithValue("$sz", report.Identity.FileSize);
            cmd.Parameters.AddWithValue("$sha", (object?)report.Hashes?.Sha256 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ts", report.AnalyzedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$mc", report.Metadata.Count);
            cmd.Parameters.AddWithValue("$pe", (int)(report.PrivacyAssessment?.OverallLevel ?? PrivacyExposureLevel.Minimal));
            cmd.Parameters.AddWithValue("$gps", report.GpsLocation?.HasAnyData == true ? 1 : 0);
            cmd.Parameters.AddWithValue("$sum", nonSensitive);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<HistoryEntry>> QueryAsync(string? search = null, bool pinnedOnly = false, int limit = 200, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (!string.IsNullOrWhiteSpace(search))
            {
                where.Add("(FileName LIKE $q OR FilePath LIKE $q OR DetectedFormat LIKE $q)");
                cmd.Parameters.AddWithValue("$q", $"%{search.Trim()}%");
            }
            if (pinnedOnly) where.Add("IsPinned = 1");

            var clause = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;
            cmd.CommandText = $"SELECT Id, FilePath, FileName, DetectedFormat, FileSize, Sha256, AnalyzedAtUtc, MetadataCount, PrivacyExposure, HasGpsFlag, IsPinned, NonSensitiveSummaryJson FROM AnalysisHistory {clause} ORDER BY IsPinned DESC, AnalyzedAtUtc DESC LIMIT $lim;";
            cmd.Parameters.AddWithValue("$lim", limit);

            var list = new List<HistoryEntry>();
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                list.Add(new HistoryEntry
                {
                    Id = r.GetInt64(0),
                    FilePath = r.GetString(1),
                    FileName = r.GetString(2),
                    DetectedFormat = r.GetString(3),
                    FileSize = r.GetInt64(4),
                    Sha256 = r.IsDBNull(5) ? null : r.GetString(5),
                    AnalyzedAtUtc = DateTimeOffset.Parse(r.GetString(6)),
                    MetadataCount = r.GetInt32(7),
                    PrivacyExposure = (PrivacyExposureLevel)r.GetInt32(8),
                    HasGpsFlag = r.GetInt32(9) == 1,
                    IsPinned = r.GetInt32(10) == 1,
                    NonSensitiveSummaryJson = r.IsDBNull(11) ? null : r.GetString(11)
                });
            }
            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetPinnedAsync(long id, bool pinned, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE AnalysisHistory SET IsPinned = $p WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$p", pinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM AnalysisHistory WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM AnalysisHistory;";
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key = 'GlobalSettings';";
            var val = await cmd.ExecuteScalarAsync(cancellationToken) as string;
            if (!string.IsNullOrWhiteSpace(val))
            {
                return JsonSerializer.Deserialize<AppSettings>(val) ?? new AppSettings();
            }
            return new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var conn = OpenConnection();
            await conn.OpenAsync(cancellationToken);
            var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO AppSettings (Key, ValueJson) VALUES ('GlobalSettings', $val);";
            cmd.Parameters.AddWithValue("$val", JsonSerializer.Serialize(settings));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<AppSettings> ResetAsync(CancellationToken cancellationToken = default)
    {
        var defaults = new AppSettings();
        await SaveAsync(defaults, cancellationToken);
        return defaults;
    }
}
