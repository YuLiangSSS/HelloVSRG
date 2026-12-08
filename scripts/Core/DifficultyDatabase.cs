using Godot;

using Microsoft.Data.Sqlite;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>SQLite 里一行无 Mod 难度数据。</summary>
public sealed class StoredChartStar
{
    public string ChartPath = "";
    public long MtimeTicks;
    public long SizeBytes;
    public string Signature = "";
    public double Osu;
    public double Sunny;
    public bool HasSunny;
    public bool SunnyApplicable;
    public int Keys;
    public double Od;
    public int NoteCount;
    public double FullPp;
    public DateTime UpdatedUtc = DateTime.UtcNow;

    public ChartStar ToStar() => new()
    {
        Osu = Osu,
        Sunny = Sunny,
        HasSunny = HasSunny,
        SunnyApplicable = SunnyApplicable,
        Keys = Keys,
        Od = Od,
        NoteCount = NoteCount,
        FullPp = FullPp,
    };

    public StoredChartStar Clone() => (StoredChartStar)MemberwiseClone();
}

/// <summary>
/// 难度缓存的分库存储：每个歌曲文件夹（Mapset / 外部 osu 目录 / 一个 lazer realm）
/// 对应 Cache/Charts/Difficulty 下的一个独立 SQLite 文件。
///
/// 这里只存无 Mod 的谱面结果。Mod 计算只走 ChartDifficulty 的内存缓存，永远不写库。
/// </summary>
public static class DifficultyDatabase
{
    private const int SchemaVersion = 1;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, object> SourceLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Dictionary<string, StoredChartStar>> Snapshots =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Ready = new(StringComparer.OrdinalIgnoreCase);

    private static string LegacyJson => Path.Combine(AppPaths.ChartCachePath, "chart_stars.json");

    public static string NormalizeSource(string sourceFolder)
    {
        if (string.IsNullOrWhiteSpace(sourceFolder)) return "";
        try { return Path.GetFullPath(sourceFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return sourceFolder.Trim(); }
    }

    /// <summary>规范化谱面路径，兼容旧缓存中混用正斜杠与反斜杠的记录。</summary>
    public static string NormalizeChartPath(string chartPath)
    {
        if (string.IsNullOrWhiteSpace(chartPath)) return "";
        try { return Path.GetFullPath(chartPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return chartPath.Trim(); }
    }

    /// <summary>某个歌曲文件夹对应的 SQLite 文件名（按绝对路径取稳定哈希）。</summary>
    public static string FileFor(string sourceFolder)
    {
        string normalized = NormalizeSource(sourceFolder);
        if (normalized.Length == 0) normalized = "unknown";

        string leaf = "";
        try { leaf = Path.GetFileName(normalized); } catch { }
        if (string.IsNullOrWhiteSpace(leaf)) leaf = "library";
        foreach (char c in Path.GetInvalidFileNameChars()) leaf = leaf.Replace(c, '_');
        if (leaf.Length > 42) leaf = leaf[..42];

        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized.ToLowerInvariant())))
            .ToLowerInvariant()[..12];
        return Path.Combine(AppPaths.DifficultyDbPath, $"{leaf}_{hash}.sqlite");
    }

    /// <summary>根据谱面路径反推所属歌曲文件夹（兼容旧扫描对象或缺字段的 lazer 缓存）。</summary>
    public static string ResolveSource(ChartInfo chart)
    {
        if (!string.IsNullOrWhiteSpace(chart.SourceFolderPath)) return chart.SourceFolderPath;

        string path = chart.ChartPath;
        if (path.Length > 0)
        {
            foreach (var folder in SongFolders.Entries)
            {
                string root = folder.Path;
                if (folder.Type == SongFolderType.Lazer)
                {
                    string? dir = Path.GetDirectoryName(folder.Path);
                    if (!string.IsNullOrEmpty(dir)) root = Path.Combine(dir, "files");
                }
                if (IsUnder(path, root))
                {
                    chart.SourceFolderPath = folder.Path;
                    return folder.Path;
                }
            }
            if (IsUnder(path, ChartLibrary.MapsetPath))
            {
                chart.SourceFolderPath = ChartLibrary.MapsetPath;
                return chart.SourceFolderPath;
            }
        }
        return "";
    }

    private static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase)
                   || fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static object GateFor(string source)
    {
        string key = NormalizeSource(source);
        lock (Gate)
        {
            if (!SourceLocks.TryGetValue(key, out var gate))
                SourceLocks[key] = gate = new object();
            return gate;
        }
    }

    private static SqliteConnection Open(string source)
    {
        Directory.CreateDirectory(AppPaths.DifficultyDbPath);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = FileFor(source),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private static void EnsureSchema(string source)
    {
        string key = NormalizeSource(source);
        lock (Gate)
        {
            if (Ready.Contains(key)) return;
        }

        lock (GateFor(source))
        {
            lock (Gate)
            {
                if (Ready.Contains(key)) return;
            }

            try
            {
                CreateSchema(source);
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度数据库损坏，重建 {FileFor(source)}：{e.Message}");
                try
                {
                    SqliteConnection.ClearAllPools();
                    string file = FileFor(source);
                    if (File.Exists(file)) File.Move(file, file + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                    foreach (string suffix in new[] { "-wal", "-shm" })
                        if (File.Exists(file + suffix)) File.Delete(file + suffix);
                }
                catch { }
                CreateSchema(source);
            }

            lock (Gate) Ready.Add(key);
        }
    }

    private static void CreateSchema(string source)
    {
        using var conn = Open(source);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS meta (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chart_stars (
                chart_path TEXT PRIMARY KEY COLLATE NOCASE,
                mtime_ticks INTEGER NOT NULL,
                size_bytes INTEGER NOT NULL,
                signature TEXT NOT NULL,
                osu REAL NOT NULL,
                sunny REAL NOT NULL,
                has_sunny INTEGER NOT NULL,
                sunny_applicable INTEGER NOT NULL,
                keys INTEGER NOT NULL,
                od REAL NOT NULL,
                note_count INTEGER NOT NULL,
                full_pp REAL NOT NULL,
                updated_utc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_chart_stars_signature ON chart_stars(signature);
            """;
        cmd.ExecuteNonQuery();

        using var meta = conn.CreateCommand();
        meta.CommandText = "INSERT OR REPLACE INTO meta(key, value) VALUES('schema_version', $v)";
        meta.Parameters.AddWithValue("$v", SchemaVersion.ToString());
        meta.ExecuteNonQuery();
    }

    /// <summary>读取一个歌曲文件夹的全部难度行（一次查询，之后由内存快照服务 UI）。</summary>
    public static IReadOnlyDictionary<string, StoredChartStar> LoadSnapshot(string source)
    {
        string key = NormalizeSource(source);
        lock (Gate)
        {
            if (Snapshots.TryGetValue(key, out var existing)) return existing;
        }

        EnsureSchema(source);
        var map = new Dictionary<string, StoredChartStar>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var conn = Open(source);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT chart_path, mtime_ticks, size_bytes, signature, osu, sunny, has_sunny,
                       sunny_applicable, keys, od, note_count, full_pp, updated_utc
                FROM chart_stars
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var row = new StoredChartStar
                {
                    ChartPath = reader.GetString(0),
                    MtimeTicks = reader.GetInt64(1),
                    SizeBytes = reader.GetInt64(2),
                    Signature = reader.GetString(3),
                    Osu = reader.GetDouble(4),
                    Sunny = reader.GetDouble(5),
                    HasSunny = reader.GetInt64(6) != 0,
                    SunnyApplicable = reader.GetInt64(7) != 0,
                    Keys = reader.GetInt32(8),
                    Od = reader.GetDouble(9),
                    NoteCount = reader.GetInt32(10),
                    FullPp = reader.GetDouble(11),
                    UpdatedUtc = DateTime.TryParse(reader.GetString(12), out var when) ? when : DateTime.UtcNow,
                };
                string normalizedPath = NormalizeChartPath(row.ChartPath);
                if (!map.TryGetValue(normalizedPath, out var existing) || row.UpdatedUtc >= existing.UpdatedUtc)
                    map[normalizedPath] = row;
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"难度数据库读取失败 {FileFor(source)}：{e.Message}");
        }

        lock (Gate) Snapshots[key] = map;
        return map;
    }

    public static StoredChartStar? TryGet(string source, string chartPath)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(chartPath)) return null;
        var snapshot = LoadSnapshot(source);
        lock (Gate)
            return snapshot.TryGetValue(NormalizeChartPath(chartPath), out var row) ? row : null;
    }

    public static bool Put(string source, StoredChartStar row)
        => PutMany(source, new[] { row }, overwrite: true);

    /// <summary>批量写入。SQLite 的事务把整批更新压成一次 fsync。返回是否成功。</summary>
    public static bool PutMany(string source, IEnumerable<StoredChartStar> rows, bool overwrite = true)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        var data = rows.ToList();
        if (data.Count == 0) return true;

        EnsureSchema(source);
        lock (GateFor(source))
        {
            try
            {
                using var conn = Open(source);
                using var tx = conn.BeginTransaction();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = overwrite
                    ? """
                      INSERT INTO chart_stars
                        (chart_path, mtime_ticks, size_bytes, signature, osu, sunny, has_sunny,
                         sunny_applicable, keys, od, note_count, full_pp, updated_utc)
                      VALUES
                        ($path, $mtime, $size, $sig, $osu, $sunny, $hasSunny,
                         $sunnyApplicable, $keys, $od, $notes, $pp, $updated)
                      ON CONFLICT(chart_path) DO UPDATE SET
                        mtime_ticks=excluded.mtime_ticks, size_bytes=excluded.size_bytes,
                        signature=excluded.signature, osu=excluded.osu, sunny=excluded.sunny,
                        has_sunny=excluded.has_sunny, sunny_applicable=excluded.sunny_applicable,
                        keys=excluded.keys, od=excluded.od, note_count=excluded.note_count,
                        full_pp=excluded.full_pp, updated_utc=excluded.updated_utc
                      """
                    : """
                      INSERT OR IGNORE INTO chart_stars
                        (chart_path, mtime_ticks, size_bytes, signature, osu, sunny, has_sunny,
                         sunny_applicable, keys, od, note_count, full_pp, updated_utc)
                      VALUES
                        ($path, $mtime, $size, $sig, $osu, $sunny, $hasSunny,
                         $sunnyApplicable, $keys, $od, $notes, $pp, $updated)
                      """;

                var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
                var pMtime = cmd.Parameters.Add("$mtime", SqliteType.Integer);
                var pSize = cmd.Parameters.Add("$size", SqliteType.Integer);
                var pSig = cmd.Parameters.Add("$sig", SqliteType.Text);
                var pOsu = cmd.Parameters.Add("$osu", SqliteType.Real);
                var pSunny = cmd.Parameters.Add("$sunny", SqliteType.Real);
                var pHasSunny = cmd.Parameters.Add("$hasSunny", SqliteType.Integer);
                var pSunnyApplicable = cmd.Parameters.Add("$sunnyApplicable", SqliteType.Integer);
                var pKeys = cmd.Parameters.Add("$keys", SqliteType.Integer);
                var pOd = cmd.Parameters.Add("$od", SqliteType.Real);
                var pNotes = cmd.Parameters.Add("$notes", SqliteType.Integer);
                var pPp = cmd.Parameters.Add("$pp", SqliteType.Real);
                var pUpdated = cmd.Parameters.Add("$updated", SqliteType.Text);

                foreach (var row in data)
                {
                    pPath.Value = NormalizeChartPath(row.ChartPath);
                    pMtime.Value = row.MtimeTicks;
                    pSize.Value = row.SizeBytes;
                    pSig.Value = row.Signature;
                    pOsu.Value = row.Osu;
                    pSunny.Value = row.Sunny;
                    pHasSunny.Value = row.HasSunny ? 1 : 0;
                    pSunnyApplicable.Value = row.SunnyApplicable ? 1 : 0;
                    pKeys.Value = row.Keys;
                    pOd.Value = row.Od;
                    pNotes.Value = row.NoteCount;
                    pPp.Value = row.FullPp;
                    pUpdated.Value = row.UpdatedUtc.ToString("O");
                    cmd.ExecuteNonQuery();
                }

                tx.Commit();
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度数据库写入失败 {FileFor(source)}：{e.Message}");
                return false;
            }

            string key = NormalizeSource(source);
            lock (Gate)
            {
                if (!Snapshots.TryGetValue(key, out var snapshot))
                    Snapshots[key] = snapshot = new Dictionary<string, StoredChartStar>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in data)
                {
                    string normalizedPath = NormalizeChartPath(row.ChartPath);
                    if (!overwrite && snapshot.ContainsKey(normalizedPath)) continue;
                    var snapshotRow = row.Clone();
                    snapshotRow.ChartPath = normalizedPath;
                    snapshot[normalizedPath] = snapshotRow;
                }
            }
            return true;
        }
    }

    public static int Count(string source)
    {
        var snapshot = LoadSnapshot(source);
        lock (Gate) return snapshot.Count;
    }

    public static void Clear(string source)
    {
        EnsureSchema(source);
        lock (GateFor(source))
        {
            try
            {
                using var conn = Open(source);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM chart_stars";
                cmd.ExecuteNonQuery();
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度数据库清空失败 {FileFor(source)}：{e.Message}");
            }
            lock (Gate)
            {
                Snapshots[NormalizeSource(source)] = new Dictionary<string, StoredChartStar>(StringComparer.OrdinalIgnoreCase);
                Ready.Remove(NormalizeSource(source));
            }
        }
    }

    /// <summary>读取 meta 表（断点续传、旧缓存迁移状态都放这里）。</summary>
    public static bool TryGetMeta(string source, string key, out string value)
    {
        value = "";
        if (string.IsNullOrWhiteSpace(source)) return false;
        EnsureSchema(source);
        lock (GateFor(source))
        {
            try
            {
                using var conn = Open(source);
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT value FROM meta WHERE key=$k";
                cmd.Parameters.AddWithValue("$k", key);
                var result = cmd.ExecuteScalar();
                if (result is not string text) return false;
                value = text;
                return true;
            }
            catch { return false; }
        }
    }

    public static void SetMeta(string source, string key, string value)
        => SetMetaMany(source, new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value });

    /// <summary>一次事务写入多条 meta，用于断点状态（运行中 / 游标 / 时间）。</summary>
    public static void SetMetaMany(string source, IReadOnlyDictionary<string, string> values)
    {
        if (string.IsNullOrWhiteSpace(source) || values.Count == 0) return;
        EnsureSchema(source);
        lock (GateFor(source))
        {
            try
            {
                using var conn = Open(source);
                using var tx = conn.BeginTransaction();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR REPLACE INTO meta(key, value) VALUES($k, $v)";
                var key = cmd.Parameters.Add("$k", SqliteType.Text);
                var val = cmd.Parameters.Add("$v", SqliteType.Text);
                foreach (var pair in values)
                {
                    key.Value = pair.Key;
                    val.Value = pair.Value;
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度数据库 meta 写入失败 {FileFor(source)}：{e.Message}");
            }
        }
    }

    private sealed class LegacyStar
    {
        public long Mtime { get; set; }
        public double Sunny { get; set; }
        public double Osu { get; set; }
        public bool HasSunny { get; set; }
        public bool SunnyApplicable { get; set; }
        public int Keys { get; set; }
        public double Od { get; set; }
        public int NoteCount { get; set; }
        public double FullPp { get; set; }
    }

    /// <summary>
    /// 把旧版全局 chart_stars.json 迁移到各歌曲文件夹的 SQLite。
    /// 只迁移无 Mod（Rate=1、StorageLabel 为空）且当前难度设置一致的行。
    /// </summary>
    public static int MigrateLegacyJson(IReadOnlyList<string> sourceFolders, string currentSignature)
    {
        try
        {
            string file = LegacyJson;
            if (!File.Exists(file) || sourceFolders.Count == 0) return 0;

            // 已经迁移过就不要再解析 4MB+ JSON（每次打开选歌都会走这里）。
            bool allMigrated = true;
            foreach (string source in sourceFolders)
            {
                EnsureSchema(source);
                if (!TryGetMeta(source, "legacy_json_imported", out string done) || done != "1")
                {
                    allMigrated = false;
                    break;
                }
            }
            if (allMigrated) return 0;

            var model = JsonSerializer.Deserialize<Dictionary<string, LegacyStar>>(File.ReadAllText(file));
            if (model == null) return 0;

            var bySource = new Dictionary<string, List<StoredChartStar>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in model)
            {
                string[] parts = pair.Key.Split('|');
                if (parts.Length < 11) continue;
                if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double rate) || Math.Abs(rate - 1.0) > 0.0001)
                    continue;
                if (parts[3].Length > 0) continue;

                string signature = string.Join('|', parts, 4, parts.Length - 4);
                if (!string.Equals(signature, currentSignature, StringComparison.Ordinal)) continue;

                string chartPath = parts[0];
                string normalizedChartPath = NormalizeChartPath(chartPath);
                string? source = FindSource(chartPath, sourceFolders);
                if (source == null) continue;
                if (!long.TryParse(parts[1], out long mtime)) continue;

                long size = 0;
                try { var info = new FileInfo(chartPath); if (info.Exists) size = info.Length; } catch { }

                string normalizedSource = NormalizeSource(source);
                if (LoadSnapshot(source).TryGetValue(normalizedChartPath, out var existing)
                    && existing.MtimeTicks == mtime
                    && existing.SizeBytes == size
                    && string.Equals(existing.Signature, currentSignature, StringComparison.Ordinal))
                    continue;

                if (!bySource.TryGetValue(normalizedSource, out var rows))
                    bySource[normalizedSource] = rows = new List<StoredChartStar>();

                rows.Add(new StoredChartStar
                {
                    ChartPath = normalizedChartPath,
                    MtimeTicks = mtime,
                    SizeBytes = size,
                    Signature = currentSignature,
                    Osu = pair.Value.Osu,
                    Sunny = pair.Value.Sunny,
                    HasSunny = pair.Value.HasSunny,
                    SunnyApplicable = pair.Value.SunnyApplicable,
                    Keys = pair.Value.Keys,
                    Od = pair.Value.Od,
                    NoteCount = pair.Value.NoteCount,
                    FullPp = pair.Value.FullPp,
                    UpdatedUtc = DateTime.UtcNow,
                });
            }

            int imported = 0;
            foreach (string source in sourceFolders)
            {
                EnsureSchema(source);
                if (TryGetMeta(source, "legacy_json_imported", out string done) && done == "1") continue;
                string normalizedSource = NormalizeSource(source);
                if (bySource.TryGetValue(normalizedSource, out var rows))
                {
                    PutMany(source, rows, overwrite: false);
                    imported += rows.Count;
                }
                SetMeta(source, "legacy_json_imported", "1");
            }
            return imported;
        }
        catch (Exception e)
        {
            GD.PushWarning($"旧难度缓存迁移失败：{e.Message}");
            return 0;
        }
    }

    private static string? FindSource(string chartPath, IReadOnlyList<string> sourceFolders)
    {
        string? best = null;
        int bestLength = -1;
        foreach (string source in sourceFolders)
        {
            string root = source;
            if (source.EndsWith(".realm", StringComparison.OrdinalIgnoreCase))
            {
                string? dir = Path.GetDirectoryName(source);
                if (!string.IsNullOrEmpty(dir)) root = Path.Combine(dir, "files");
            }

            if (!IsUnder(chartPath, root)) continue;
            if (root.Length > bestLength)
            {
                best = source;
                bestLength = root.Length;
            }
        }
        return best;
    }
}
