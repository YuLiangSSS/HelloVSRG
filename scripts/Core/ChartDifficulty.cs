using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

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
}

/// <summary>
/// 双难度算法（Sunny Star + osu!mania Star）的统一入口：按谱面 + 当前 Mod 计算，
/// 结果带缓存（键含 mtime / 倍率 / 键数 / OD / 难度设置），供选歌列表与难度列表显示。
/// </summary>
public static class ChartDifficulty
{
    private static readonly Dictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static readonly object PersistentGate = new();
    private static bool _persistentLoaded;

    /// <summary>缓存版本号：设置变化 / 主动失效时递增，UI 可据此刷新。</summary>
    public static int Revision { get; private set; }

    /// <summary>排序/推荐用的当前 Mod 快照（SongSelect 在筛选前写入）。</summary>
    public static GameMods SortMods = new();

    /// <summary>游玩中把后台预计算降速，避免抢 CPU 影响判定。</summary>
    public static volatile bool BackgroundLowPriority;

    /// <summary>调试用：当前缓存条目数。</summary>
    public static int CachedCount { get { lock (Gate) return Cache.Count; } }

    /// <summary>全库预计算的断点（按当前 mods/设置 key 分开保存）。</summary>
    public sealed class PrefillCheckpoint
    {
        public string Key { get; set; } = "";
        public int OsuIndex { get; set; }
        public int SunnyIndex { get; set; }
    }

    private static string PrefillProgressFile => Path.Combine(AppPaths.ChartCachePath, "chart_progress.json");

    public static PrefillCheckpoint? LoadPrefillCheckpoint(string key)
    {
        try
        {
            string file = PrefillProgressFile;
            if (!File.Exists(file)) return null;
            var checkpoint = JsonSerializer.Deserialize<PrefillCheckpoint>(File.ReadAllText(file));
            return checkpoint != null && string.Equals(checkpoint.Key, key, StringComparison.Ordinal)
                ? checkpoint : null;
        }
        catch
        {
            return null;
        }
    }

    public static void SavePrefillCheckpoint(string key, int osuIndex, int sunnyIndex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ChartCachePath);
            File.WriteAllText(PrefillProgressFile, JsonSerializer.Serialize(new PrefillCheckpoint
            {
                Key = key,
                OsuIndex = Math.Max(0, osuIndex),
                SunnyIndex = Math.Max(0, sunnyIndex),
            }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"预计算断点保存失败：{e.Message}");
        }
    }

    public static void ClearPrefillCheckpoint()
    {
        try
        {
            string file = PrefillProgressFile;
            if (File.Exists(file)) File.Delete(file);
        }
        catch { }
    }

    private sealed class CacheEntry
    {
        public long Mtime;
        public ChartStar Value = new();
    }

    /// <summary>清空内存缓存（难度设置变化或重新扫描曲库时调用）。</summary>
    public static void Invalidate()
    {
        lock (Gate) Cache.Clear();
        Revision++;
    }

    private static string PersistentFile => Path.Combine(AppPaths.ChartCachePath, "chart_stars.json");

    /// <summary>载入上一次全库计算的难度/PP 结果。放在游戏目录 Cache/Charts 下。</summary>
    public static void LoadPersistentCache()
    {
        lock (PersistentGate)
        {
            if (_persistentLoaded) return;
            _persistentLoaded = true;

            try
            {
                string file = PersistentFile;
                if (!File.Exists(file)) return;

                var model = JsonSerializer.Deserialize<Dictionary<string, PersistedStar>>(File.ReadAllText(file));
                if (model == null) return;

                lock (Gate)
                {
                    foreach (var pair in model)
                        Cache[pair.Key] = new CacheEntry { Mtime = pair.Value.Mtime, Value = pair.Value.ToStar() };
                }
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度缓存读取失败：{e.Message}");
            }
        }
    }

    /// <summary>把当前难度/PP 缓存写入游戏目录。可由后台预计算完成后调用。</summary>
    public static void SavePersistentCache()
    {
        try
        {
            LoadPersistentCache();

            var model = new Dictionary<string, PersistedStar>(StringComparer.OrdinalIgnoreCase);
            lock (Gate)
            {
                foreach (var pair in Cache)
                    model[pair.Key] = PersistedStar.From(pair.Value);
            }

            Directory.CreateDirectory(AppPaths.ChartCachePath);
            File.WriteAllText(PersistentFile, JsonSerializer.Serialize(model));
        }
        catch (Exception e)
        {
            GD.PushWarning($"难度缓存保存失败：{e.Message}");
        }
    }

    private sealed class PersistedStar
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

        public static PersistedStar From(CacheEntry entry)
        {
            var s = entry.Value;
            return new PersistedStar
            {
                Mtime = entry.Mtime,
                Sunny = s.Sunny,
                Osu = s.Osu,
                HasSunny = s.HasSunny,
                SunnyApplicable = s.SunnyApplicable,
                Keys = s.Keys,
                Od = s.Od,
                NoteCount = s.NoteCount,
                FullPp = s.FullPp,
            };
        }

        public ChartStar ToStar() => new()
        {
            Sunny = Sunny,
            Osu = Osu,
            HasSunny = HasSunny,
            SunnyApplicable = SunnyApplicable,
            Keys = Keys,
            Od = Od,
            NoteCount = NoteCount,
            FullPp = FullPp,
        };
    }

    /// <summary>计算（或取缓存）一首谱面的双星（osu + Sunny）。线程安全。</summary>
    public static ChartStar For(ChartInfo chart, GameMods mods)
    {
        var star = GetOrCreateBase(chart, mods);
        EnsureSunny(chart, mods, star);
        return star;
    }

    /// <summary>第一遍（很快）：只算 osu 星，先让列表出现 🌙 区间。</summary>
    public static ChartStar PrefillOsu(ChartInfo chart, GameMods mods) => GetOrCreateBase(chart, mods);

    /// <summary>第二遍：补算 Sunny 星（较重）。</summary>
    public static void PrefillSunny(ChartInfo chart, GameMods mods)
    {
        var star = GetOrCreateBase(chart, mods);
        EnsureSunny(chart, mods, star);
    }

    /// <summary>取缓存项；没有就计算 osu 基准并写入缓存。</summary>
    private static ChartStar GetOrCreateBase(ChartInfo chart, GameMods mods)
    {
        LoadPersistentCache();
        string key = BuildKey(chart, mods, out long mtime);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime)
                return entry.Value;
        }

        var value = ComputeBase(chart, mods);
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var entry2) && entry2.Mtime == mtime)
                return entry2.Value;
            Cache[key] = new CacheEntry { Mtime = mtime, Value = value };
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

    /// <summary>只读缓存（不触发计算）。没有缓存返回 null。可能只有 osu、Sunny 尚未补齐。</summary>
    public static ChartStar? TryPeek(ChartInfo chart, GameMods mods)
    {
        LoadPersistentCache();
        string key = BuildKey(chart, mods, out long mtime);
        lock (Gate)
            return Cache.TryGetValue(key, out var entry) && entry.Mtime == mtime ? entry.Value : null;
    }

    private static string BuildKey(ChartInfo chart, GameMods mods, out long mtime)
    {
        mtime = 0;
        try { if (File.Exists(chart.ChartPath)) mtime = File.GetLastWriteTimeUtc(chart.ChartPath).Ticks; }
        catch { /* ignore */ }

        // 难度设置摘要（任何一项变化都直接换 key，省去手动失效）
        string sig = $"{Settings.DifficultyOdSource}|{Settings.DifficultyCustomOd:0.###}|" +
                     $"{Settings.ShowSunnyStar}|{Settings.SunnyHighThreshold:0.###}|{Settings.SunnyHighFactor:0.####}|" +
                     $"{Settings.SunnyFinalScale:0.####}|{Settings.SunnyLengthBonus:0.##}";

        return $"{chart.ChartPath}|{mtime}|{mods.Rate:0.####}|{mods.StorageLabel()}|{sig}";
    }

    /// <summary>核心计算（只算 osu，并标记是否适用 Sunny）。</summary>
    private static ChartStar ComputeBase(ChartInfo chart, GameMods mods)
    {
        var result = new ChartStar();

        var notes = chart.Notes;
        result.Od = ResolveOd(chart);
        if (notes.Length == 0)
        {
            result.Keys = chart.KeyCount;
            return result;
        }

        // 应用 Mod（转谱 / 长条 / 列重排等会改变实际键数与音符）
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
        result.SunnyApplicable = Settings.ShowSunnyStar && keys <= SunnyStarRating.MaxKeys;
        result.Osu = ManiaStarRating.Compute(applied, keys, rate);
        result.FullPp = ManiaPerformance.Pp(result.Osu, result.NoteCount, 1.0);
        return result;
    }

    /// <summary>按设置解析用于难度计算的 OD。</summary>
    public static double ResolveOd(ChartInfo chart)
    {
        double chartOd = chart.OverallDifficulty > 0 ? chart.OverallDifficulty : 8.0;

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
