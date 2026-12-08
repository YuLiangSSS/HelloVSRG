using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>一首谱面的双算法星级结果。</summary>
public sealed class ChartStar
{
    /// <summary>Sunny Star（0 表示不可用，例如键数 &gt; 10）。</summary>
    public double Sunny;

    /// <summary>osu!mania Star。</summary>
    public double Osu;

    /// <summary>是否有 Sunny 结果（键数 &lt;= 10 才有）。</summary>
    public bool HasSunny;

    /// <summary>该谱面是否适用 Sunny（键数 &lt;= 10 且开启了 Sunny）。</summary>
    public bool SunnyApplicable;

    /// <summary>该结果对应的键数（含转谱 Mod）。</summary>
    public int Keys;

    /// <summary>计算时使用的 OD。</summary>
    public double Od;

    /// <summary>普通音符数。</summary>
    public int NoteCount;

    /// <summary>满准确率下的 osu!mania PP（预计算结果，避免列表反复计算）。</summary>
    public double FullPp;

    public ChartStar Clone() => (ChartStar)MemberwiseClone();
}

/// <summary>
/// 双难度算法（Sunny Star + osu!mania Star）的统一入口。
///
/// 持久化规则：
/// - 只持久化「谱面自带 OD + 无 Mod」的基准结果；
/// - 自定义 OD / 判定 OD / 带 Mod 的结果只放内存缓存，作为实时重算显示，绝不写库；
/// - 歌曲列表的其它歌曲始终回退到谱面 OD 的基准缓存，只有当前选中的谱包做实时重算。
/// </summary>
public static class ChartDifficulty
{
    private static readonly Dictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static int _revision;
    private static int _dataRevision;

    /// <summary>难度设置变化时递增；UI 据此重新触发计算。</summary>
    public static int Revision => _revision;

    /// <summary>SQLite/内存里的难度数据更新时递增；UI 据此刷新可见行。</summary>
    public static int DataRevision => System.Threading.Volatile.Read(ref _dataRevision);

    /// <summary>排序/推荐用的当前 Mod 快照（SongSelect 在筛选前写入）。</summary>
    public static GameMods SortMods = new();

    /// <summary>游玩中把后台预计算降速，避免抢 CPU 影响判定。</summary>
    public static volatile bool BackgroundLowPriority;

    /// <summary>调试用：当前内存缓存条目数。</summary>
    public static int CachedCount { get { lock (Gate) return Cache.Count; } }

    private sealed class CacheEntry
    {
        public long Mtime;
        public string Signature = "";
        public ChartStar Value = new();
    }

    /// <summary>
    /// 难度算法参数摘要。注意：OD 来源 / 自定义 OD 是实时重算参数，不进入签名，
    /// 因此切换 OD 不会污染或重写持久化难度库。
    /// </summary>
    public static string SettingsSignature =>
        $"{Settings.RequiresSunnyStar}|{Settings.SunnyHighThreshold:0.###}|{Settings.SunnyHighFactor:0.####}|" +
        $"{Settings.SunnyFinalScale:0.####}|{Settings.SunnyLengthBonus:0.##}";

    /// <summary>实时计算缓存键里的 OD 参数；持久化库永远只存谱面 OD 的基准结果。</summary>
    private static string OdCacheToken => Settings.DifficultyOdSource switch
    {
        Settings.DiffOdSource.Judge => "judge:" + Settings.JudgeSetId,
        Settings.DiffOdSource.Custom => $"custom:{Settings.DifficultyCustomOd:0.###}",
        _ => "chart",
    };

    /// <summary>当前是否使用谱面自带 OD（只有这种状态下才允许写难度库）。</summary>
    public static bool IsBaselineOdActive => Settings.DifficultyOdSource == Settings.DiffOdSource.Chart;

    public static double ChartOd(ChartInfo chart) => chart.OverallDifficulty > 0 ? chart.OverallDifficulty : 8.0;

    /// <summary>清空内存缓存（难度设置变化或重新扫描曲库时调用）。数据库保留，由后台增量刷新。</summary>
    public static void Invalidate()
    {
        lock (Gate) Cache.Clear();
        _revision++;
        _dataRevision++;
    }

    public static void MarkDataChanged() => System.Threading.Interlocked.Increment(ref _dataRevision);

    /// <summary>兼容旧调用：真实数据按文件夹分库后，启动时无需一次性读取全局 JSON。</summary>
    public static void LoadPersistentCache()
    {
        // 数据库按需加载；旧 JSON 在 PreloadAsync 里迁移。
    }

    /// <summary>兼容旧调用：写入在每次后台计算时即时完成。</summary>
    public static void SavePersistentCache()
    {
    }

    /// <summary>某个歌曲文件夹对应的 SQLite 路径（设置/调试界面展示用）。</summary>
    public static string DatabasePathFor(string sourceFolder) => DifficultyDatabase.FileFor(sourceFolder);

    /// <summary>
    /// 预加载曲库所涉及的所有 SQLite，并把旧版全局 JSON 缓存迁移过来。
    /// 必须在后台线程运行，否则几万条记录会卡住界面。
    /// </summary>
    public static Task PreloadAsync(IReadOnlyList<SongSet> songs)
    {
        return Task.Run(() =>
        {
            try
            {
                while (BackgroundLowPriority) System.Threading.Thread.Sleep(50);

                var sources = songs
                    .Select(s => s.SourceFolderPath)
                    .Concat(songs.SelectMany(s => s.Charts).Select(DifficultyDatabase.ResolveSource))
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(DifficultyDatabase.NormalizeSource)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                DifficultyDatabase.MigrateLegacyJson(sources, SettingsSignature);
                foreach (string source in sources)
                {
                    while (BackgroundLowPriority) System.Threading.Thread.Sleep(50);
                    DifficultyDatabase.LoadSnapshot(source);
                }
                MarkDataChanged();
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度缓存预加载失败：{e.Message}");
            }
        });
    }

    /// <summary>计算（或取缓存）一首谱面的双星（osu + Sunny）。线程安全。</summary>
    public static ChartStar For(ChartInfo chart, GameMods mods)
    {
        long mtime = GetMtime(chart);
        string signature = SettingsSignature;
        string key = BuildKey(chart, mods, signature);

        ChartStar? needsSunny = null;
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime &&
                string.Equals(entry.Signature, signature, StringComparison.Ordinal))
            {
                if (mods.IsVanilla && entry.Value.SunnyApplicable && !entry.Value.HasSunny)
                    needsSunny = entry.Value.Clone();
                else
                    return entry.Value;
            }
        }

        if (needsSunny != null)
        {
            EnsureSunny(chart, mods, needsSunny);
            lock (Gate)
                Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = needsSunny };
            return needsSunny;
        }

        if (IsBaselineOdActive && mods.IsVanilla && GetPersisted(chart) is { } persisted)
        {
            if (persisted.SunnyApplicable && !persisted.HasSunny) EnsureSunny(chart, mods, persisted);
            lock (Gate)
                Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = persisted };
            return persisted;
        }

        var star = GetOrCreateBase(chart, mods);
        EnsureSunny(chart, mods, star);
        return star;
    }

    /// <summary>第一遍（很快）：只算 osu 星。保留给旧的预计算调用。</summary>
    public static ChartStar PrefillOsu(ChartInfo chart, GameMods mods) => GetOrCreateBase(chart, mods);

    /// <summary>第二遍：补算 Sunny 星。保留给旧的预计算调用。</summary>
    public static void PrefillSunny(ChartInfo chart, GameMods mods)
    {
        var star = GetOrCreateBase(chart, mods);
        EnsureSunny(chart, mods, star);
    }

    /// <summary>从数据库读取该谱面的无 Mod 结果；不存在或过期返回 null。</summary>
    public static ChartStar? GetPersisted(ChartInfo chart)
    {
        string source = DifficultyDatabase.ResolveSource(chart);
        if (source.Length == 0) return null;

        var row = DifficultyDatabase.TryGet(source, chart.ChartPath);
        if (row == null) return null;
        if (row.MtimeTicks != GetMtime(chart)) return null;
        if (row.SizeBytes != GetSize(chart)) return null;
        if (!string.Equals(row.Signature, SettingsSignature, StringComparison.Ordinal)) return null;
        return row.ToStar();
    }

    /// <summary>该谱面是否已有当前设置下的无 Mod 持久化结果。</summary>
    public static bool HasValidPersisted(ChartInfo chart) => GetPersisted(chart) != null;

    /// <summary>数据库结果是否完整（需要显示 Sunny 时也必须已经算过 Sunny）。</summary>
    public static bool HasCompletePersisted(ChartInfo chart)
    {
        var star = GetPersisted(chart);
        if (star == null) return false;
        if (Settings.RequiresSunnyStar && chart.KeyCount <= SunnyStarRating.MaxKeys
            && star.SunnyApplicable && !star.HasSunny)
            return false;
        return true;
    }

    /// <summary>当前 OD 与 Mod 下是否已有足够完整的难度结果。</summary>
    public static bool HasCompleteCurrent(ChartInfo chart, GameMods mods)
    {
        if (IsBaselineOdActive && mods.IsVanilla) return HasCompletePersisted(chart);

        var star = TryPeekCurrent(chart, mods);
        if (star == null) return false;
        if (Settings.RequiresSunnyStar && chart.KeyCount <= SunnyStarRating.MaxKeys
            && star.SunnyApplicable && !star.HasSunny)
            return false;
        return true;
    }

    /// <summary>取缓存项；没有就计算 osu 基准并写入内存缓存。</summary>
    private static ChartStar GetOrCreateBase(ChartInfo chart, GameMods mods)
    {
        long mtime = GetMtime(chart);
        string signature = SettingsSignature;
        string key = BuildKey(chart, mods, signature);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime &&
                string.Equals(entry.Signature, signature, StringComparison.Ordinal))
                return entry.Value;
        }

        if (IsBaselineOdActive && mods.IsVanilla && GetPersisted(chart) is { } persisted)
        {
            lock (Gate)
            {
                Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = persisted };
                return persisted;
            }
        }

        var value = ComputeBase(chart, mods, ResolveOd(chart));
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry2) && entry2.Mtime == mtime &&
                string.Equals(entry2.Signature, signature, StringComparison.Ordinal))
                return entry2.Value;
            Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = value };
            return value;
        }
    }

    /// <summary>补齐 Sunny 星（就地写入同一 ChartStar 引用）。</summary>
    private static void EnsureSunny(ChartInfo chart, GameMods mods, ChartStar star)
    {
        if (!star.SunnyApplicable || star.HasSunny) return;

        var notes = chart.Notes;
        if (notes.Length == 0) return;

        ChartNote[] applied = notes;
        int outKeys = chart.KeyCount;
        try { applied = mods.Apply(chart, notes, out outKeys); }
        catch { applied = notes; outKeys = chart.KeyCount; }

        int keys = Math.Max(1, outKeys);
        double rate = mods.Rate > 0 ? mods.Rate : 1.0;
        if (keys > SunnyStarRating.MaxKeys) return;

        var opt = new SunnyStarRating.Options
        {
            Od = star.Od,
            HighRescaleThreshold = Settings.SunnyHighThreshold,
            HighRescaleFactor = Settings.SunnyHighFactor,
            FinalScale = Settings.SunnyFinalScale,
            LengthBonus = Settings.SunnyLengthBonus,
        };
        star.Sunny = SunnyStarRating.Compute(applied, keys, rate, opt);
        star.HasSunny = true;
    }

    /// <summary>
    /// 只读缓存（不触发计算）。用于歌曲列表这类“先显示已有结果”的场景：
    /// 无 Mod 时即使当前是自定义/判定 OD，也回退到难度库里按谱面 OD 算好的基准值。
    /// 没有缓存返回 null。
    /// </summary>
    public static ChartStar? TryPeek(ChartInfo chart, GameMods mods)
    {
        long mtime = GetMtime(chart);
        string signature = SettingsSignature;
        string key = BuildKey(chart, mods, signature);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime &&
                string.Equals(entry.Signature, signature, StringComparison.Ordinal))
                return entry.Value;
        }

        if (!mods.IsVanilla) return null;
        return GetPersisted(chart);
    }

    /// <summary>
    /// 只读当前 OD 设置的实时结果。用于当前选中谱包：
    /// 自定义/判定 OD 尚未算完时返回 null（界面显示“计算中”），绝不拿谱面 OD 的旧值冒充。
    /// </summary>
    public static ChartStar? TryPeekCurrent(ChartInfo chart, GameMods mods)
    {
        long mtime = GetMtime(chart);
        string signature = SettingsSignature;
        string key = BuildKey(chart, mods, signature);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime &&
                string.Equals(entry.Signature, signature, StringComparison.Ordinal))
                return entry.Value;
        }

        if (IsBaselineOdActive && mods.IsVanilla) return GetPersisted(chart);
        return null;
    }

    private static string BuildKey(ChartInfo chart, GameMods mods, string? signature = null)
        => $"{chart.ChartPath}|{GetMtime(chart)}|{mods.Rate:0.####}|{mods.StorageLabel()}|{signature ?? SettingsSignature}|{OdCacheToken}";

    private static long GetMtime(ChartInfo chart)
    {
        if (chart.HasFileMetadata) return chart.FileMtimeTicks;
        try
        {
            if (File.Exists(chart.ChartPath))
            {
                var info = new FileInfo(chart.ChartPath);
                chart.FileMtimeTicks = info.LastWriteTimeUtc.Ticks;
                chart.FileSizeBytes = info.Length;
                chart.HasFileMetadata = true;
                return chart.FileMtimeTicks;
            }
        }
        catch { }
        return 0;
    }

    private static long GetSize(ChartInfo chart)
    {
        if (chart.HasFileMetadata) return chart.FileSizeBytes;
        try
        {
            if (File.Exists(chart.ChartPath))
            {
                var info = new FileInfo(chart.ChartPath);
                chart.FileSizeBytes = info.Length;
                chart.FileMtimeTicks = info.LastWriteTimeUtc.Ticks;
                chart.HasFileMetadata = true;
                return chart.FileSizeBytes;
            }
        }
        catch { }
        return 0;
    }

    /// <summary>核心计算（只算 osu，并标记是否适用 Sunny）。</summary>
    private static ChartStar ComputeBase(ChartInfo chart, GameMods mods, double? odOverride = null)
    {
        var result = new ChartStar();

        var notes = chart.Notes;
        result.Od = odOverride ?? ResolveOd(chart);
        if (notes.Length == 0)
        {
            result.Keys = chart.KeyCount;
            return result;
        }

        ChartNote[] applied = notes;
        int outKeys = chart.KeyCount;
        try
        {
            applied = mods.Apply(chart, notes, out outKeys);
        }
        catch
        {
            applied = notes;
            outKeys = chart.KeyCount;
        }

        int keys = Math.Max(1, outKeys);
        double rate = mods.Rate > 0 ? mods.Rate : 1.0;

        result.Keys = keys;
        result.NoteCount = applied.Length;
        result.SunnyApplicable = Settings.RequiresSunnyStar && keys <= SunnyStarRating.MaxKeys;
        result.Osu = ManiaStarRating.Compute(applied, keys, rate);
        result.FullPp = ManiaPerformance.Pp(result.Osu, result.NoteCount, 1.0);
        return result;
    }

    /// <summary>
    /// 完整重算一张谱并写回内存。persistIfVanilla 仅在无 Mod 时允许写 SQLite；
    /// force=false 时若已有当前设置下的数据库结果则直接复用。
    /// </summary>
    public static ChartStar Recompute(ChartInfo chart, GameMods mods, bool persistIfVanilla, bool force)
    {
        long mtime = GetMtime(chart);
        string signature = SettingsSignature;
        string key = BuildKey(chart, mods, signature);

        if (!force)
        {
            if (IsBaselineOdActive && mods.IsVanilla && GetPersisted(chart) is { } persisted)
            {
                if (persisted.SunnyApplicable && !persisted.HasSunny)
                {
                    EnsureSunny(chart, mods, persisted);
                    if (persistIfVanilla) Store(chart, persisted);
                }
                return persisted;
            }
            ChartStar? cachedNeedingSunny = null;
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var cached) && cached.Mtime == mtime &&
                    string.Equals(cached.Signature, signature, StringComparison.Ordinal))
                {
                    if (cached.Value.SunnyApplicable && !cached.Value.HasSunny)
                        cachedNeedingSunny = cached.Value.Clone();
                    else
                        return cached.Value;
                }
            }

            if (cachedNeedingSunny != null)
            {
                EnsureSunny(chart, mods, cachedNeedingSunny);
                lock (Gate)
                    Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = cachedNeedingSunny };
                if (persistIfVanilla && mods.IsVanilla && IsBaselineOdActive)
                    Store(chart, cachedNeedingSunny);
                return cachedNeedingSunny;
            }
        }

        var value = ComputeBase(chart, mods, ResolveOd(chart));
        EnsureSunny(chart, mods, value);

        lock (Gate)
            Cache[key] = new CacheEntry { Mtime = mtime, Signature = signature, Value = value };

        if (persistIfVanilla && mods.IsVanilla && IsBaselineOdActive)
            Store(chart, value);
        return value;
    }

    /// <summary>
    /// 给持久化难度库用的基准计算：始终使用谱面自带 OD，不受当前临时 OD 来源影响。
    /// 只返回结果，由调用方批量入库。
    /// </summary>
    public static ChartStar ComputeForDatabase(ChartInfo chart)
    {
        var value = ComputeBase(chart, new GameMods(), ChartOd(chart));
        EnsureSunny(chart, new GameMods(), value);
        return value;
    }

    /// <summary>把结果整理成 SQLite 行（调用方批量 PutMany，避免一张谱开一次连接）。</summary>
    public static StoredChartStar MakeStored(ChartInfo chart, ChartStar star) => new()
    {
        ChartPath = DifficultyDatabase.NormalizeChartPath(chart.ChartPath),
        MtimeTicks = GetMtime(chart),
        SizeBytes = GetSize(chart),
        Signature = SettingsSignature,
        Osu = star.Osu,
        Sunny = star.Sunny,
        HasSunny = star.HasSunny,
        SunnyApplicable = star.SunnyApplicable,
        Keys = star.Keys,
        Od = star.Od,
        NoteCount = star.NoteCount,
        FullPp = star.FullPp,
        UpdatedUtc = DateTime.UtcNow,
    };

    /// <summary>把无 Mod 结果写入所属歌曲文件夹的 SQLite。</summary>
    public static void Store(ChartInfo chart, ChartStar star)
    {
        string source = DifficultyDatabase.ResolveSource(chart);
        if (source.Length == 0) return;
        DifficultyDatabase.Put(source, MakeStored(chart, star));
    }

    /// <summary>按设置解析用于难度计算的 OD。</summary>
    public static double ResolveOd(ChartInfo chart)
    {
        double chartOd = ChartOd(chart);

        switch (Settings.DifficultyOdSource)
        {
            case Settings.DiffOdSource.Judge:
            {
                var set = JudgeSets.Resolve(chartOd);
                return set.SourceOd >= 0 ? set.SourceOd : chartOd;
            }
            case Settings.DiffOdSource.Custom:
                return Math.Clamp(Settings.DifficultyCustomOd, 0, 10);
            default:
                return chartOd;
        }
    }

    /// <summary>便捷：osu 星（四舍五入为整数，供旧 UI 复用；只算 osu，不触发 Sunny）。</summary>
    public static int OsuStarInt(ChartInfo chart, GameMods? mods = null)
        => (int)Math.Round(GetOrCreateBase(chart, mods ?? new GameMods()).Osu);

    /// <summary>只算 osu 星（不触发 Sunny，很快）。</summary>
    public static double OsuStar(ChartInfo chart, GameMods? mods = null)
        => GetOrCreateBase(chart, mods ?? new GameMods()).Osu;

    // ---- 显示格式化 ----

    public static string FormatOsu(double v) => $"{v:0.00}🌙";
    public static string FormatSunny(double v) => $"{v:0.00}☀️";

    /// <summary>谱面行里的双星文本（键数 &gt;10 或关闭 Sunny 时只显示 osu）。</summary>
    public static string FormatStars(ChartStar star)
    {
        if (!Settings.ShowOsuStar && !star.HasSunny) return "";
        var parts = new List<string>(2);
        if (star.HasSunny && Settings.ShowSunnyStar) parts.Add(FormatSunny(star.Sunny));
        if (Settings.ShowOsuStar) parts.Add(FormatOsu(star.Osu));
        return string.Join("  ", parts);
    }
}
