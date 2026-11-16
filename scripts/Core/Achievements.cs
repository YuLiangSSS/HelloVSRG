using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 成就系统（参考 osu! 的 medal / Interlude 的目标感设计）。
///
/// 每个成就都是「当前进度 / 目标值」的形式，进度完全由现有成绩数据推导，
/// 不需要额外维护计数器；解锁时间单独存 user://achievements.json，
/// 这样只会在第一次达成时弹一次通知。
/// </summary>
public static class Achievements
{
    private const string Path = "user://achievements.json";

    /// <summary>一个成就定义。</summary>
    public sealed class Achievement
    {
        public string Id = "";
        public string NameKey = "";
        public string DescKey = "";
        public string Icon = "★";

        /// <summary>解锁所需的目标值。</summary>
        public int Target = 1;

        /// <summary>当前进度计算函数（由 Evaluate 注入统计数据）。</summary>
        public Func<Stats, int> Progress = _ => 0;
    }

    /// <summary>统计快照：一次遍历成绩后得到的数据，供所有成就复用。</summary>
    public sealed class Stats
    {
        public int TotalPlays;
        public int TotalChartsPlayed;
        public int FullCombos;
        public double MaxAccuracy;
        public int MaxChartLevel;
        public int Favorites;
        public int DistinctKeyModes;
        public int Playlists;
        public int Replays;
        public int RateModsPlayed;
        public int TopPlaysOver95;
    }

    public static readonly List<Achievement> All = new()
    {
        new Achievement
        {
            Id = "first_clear", Icon = "♪", NameKey = "ach.first.name", DescKey = "ach.first.desc",
            Target = 1, Progress = s => s.TotalChartsPlayed,
        },
        new Achievement
        {
            Id = "ten_clears", Icon = "♫", NameKey = "ach.ten.name", DescKey = "ach.ten.desc",
            Target = 10, Progress = s => s.TotalChartsPlayed,
        },
        new Achievement
        {
            Id = "hundred_plays", Icon = "⚡", NameKey = "ach.hundred.name", DescKey = "ach.hundred.desc",
            Target = 100, Progress = s => s.TotalPlays,
        },
        new Achievement
        {
            Id = "first_fc", Icon = "✓", NameKey = "ach.fc.name", DescKey = "ach.fc.desc",
            Target = 1, Progress = s => s.FullCombos,
        },
        new Achievement
        {
            Id = "acc_99_5", Icon = "◈", NameKey = "ach.acc995.name", DescKey = "ach.acc995.desc",
            Target = 1, Progress = s => s.MaxAccuracy >= 0.995 ? 1 : 0,
        },
        new Achievement
        {
            Id = "level_20", Icon = "▲", NameKey = "ach.lv20.name", DescKey = "ach.lv20.desc",
            Target = 1, Progress = s => s.MaxChartLevel >= 20 ? 1 : 0,
        },
        new Achievement
        {
            Id = "level_35", Icon = "◆", NameKey = "ach.lv35.name", DescKey = "ach.lv35.desc",
            Target = 1, Progress = s => s.MaxChartLevel >= 35 ? 1 : 0,
        },
        new Achievement
        {
            Id = "keys_all", Icon = "K", NameKey = "ach.keys.name", DescKey = "ach.keys.desc",
            Target = 3, Progress = s => s.DistinctKeyModes,
        },
        new Achievement
        {
            Id = "collector", Icon = "☆", NameKey = "ach.fav.name", DescKey = "ach.fav.desc",
            Target = 10, Progress = s => s.Favorites,
        },
        new Achievement
        {
            Id = "playlister", Icon = "≡", NameKey = "ach.playlist.name", DescKey = "ach.playlist.desc",
            Target = 3, Progress = s => s.Playlists,
        },
        new Achievement
        {
            Id = "rate_player", Icon = "»", NameKey = "ach.rate.name", DescKey = "ach.rate.desc",
            Target = 10, Progress = s => s.RateModsPlayed,
        },
        new Achievement
        {
            Id = "sharp_eye", Icon = "◎", NameKey = "ach.sharp.name", DescKey = "ach.sharp.desc",
            Target = 20, Progress = s => s.TopPlaysOver95,
        },
    };

    /// <summary>已解锁：id → UTC 时间字符串。</summary>
    private static readonly Dictionary<string, string> Unlocked =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool _loaded;

    public static event Action<Achievement>? UnlockedNow;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;
            var model = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(abs));
            if (model == null) return;
            foreach (var pair in model) Unlocked[pair.Key] = pair.Value;
        }
        catch (Exception e)
        {
            GD.PushWarning($"成就读取失败：{e.Message}");
        }
    }

    private static void Save()
    {
        try
        {
            File.WriteAllText(ProjectSettings.GlobalizePath(Path),
                JsonSerializer.Serialize(Unlocked, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"成就保存失败：{e.Message}");
        }
    }

    public static bool IsUnlocked(string id)
    {
        Load();
        return Unlocked.ContainsKey(id);
    }

    public static DateTime UnlockedAt(string id)
    {
        Load();
        return Unlocked.TryGetValue(id, out var text) && DateTime.TryParse(text, out var t)
            ? t.ToLocalTime() : DateTime.MinValue;
    }

    public static int UnlockedCount
    {
        get { Load(); return Unlocked.Count; }
    }

    /// <summary>计算所有成就的当前进度。</summary>
    public static Dictionary<string, int> AllProgress()
    {
        var stats = CollectStats();
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in All)
            result[a.Id] = Math.Clamp(a.Progress(stats), 0, a.Target);
        return result;
    }

    /// <summary>检查并解锁新达成的成就，返回本次新解锁的列表。</summary>
    public static List<Achievement> Evaluate()
    {
        Load();

        // 全部解锁后不再扫描成绩，避免每次结算都遍历整个曲库
        if (Unlocked.Count >= All.Count) return new List<Achievement>();

        var stats = CollectStats();
        var newly = new List<Achievement>();

        foreach (var a in All)
        {
            if (Unlocked.ContainsKey(a.Id)) continue;
            if (a.Progress(stats) < a.Target) continue;

            Unlocked[a.Id] = DateTime.UtcNow.ToString("O");
            newly.Add(a);
            UnlockedNow?.Invoke(a);
        }

        if (newly.Count > 0) Save();
        return newly;
    }

    private static Stats CollectStats()
    {
        var stats = new Stats
        {
            Favorites = Collections.FavoriteCount,
            Playlists = Collections.PlaylistNames.Count,
        };

        // 需要谱面键数：先建一次路径 → 键数映射
        var keyByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in ChartLibrary.Scan())
            foreach (var chart in song.Charts)
                keyByPath[chart.ChartPath] = chart.KeyCount;

        var keyModes = new HashSet<int>();

        foreach (var pair in AllRecords())
        {
            var rec = pair.Record;
            stats.TotalPlays++;
            if (rec.MaxCombo > 0 && rec.JudgeCounts.Length > 0 && rec.JudgeCounts[^1] == 0
                && rec.Accuracy > 0.01)
                stats.FullCombos++;
            stats.MaxAccuracy = Math.Max(stats.MaxAccuracy, rec.Accuracy);
            stats.MaxChartLevel = Math.Max(stats.MaxChartLevel, (int)rec.ChartLevel);
            if (rec.Accuracy >= 0.95) stats.TopPlaysOver95++;
            if (Math.Abs(rec.Rate - 1.0) > 0.0001) stats.RateModsPlayed++;
            if (rec.HasReplay) stats.Replays++;

            if (keyByPath.TryGetValue(pair.Path, out int keys)) keyModes.Add(keys);
        }

        stats.DistinctKeyModes = keyModes.Count;
        stats.TotalChartsPlayed = ScoreStore.PlayedChartCount();
        return stats;
    }

    private static IEnumerable<(string Path, ScoreRecord Record)> AllRecords()
    {
        // 只取真实游玩（非自动/练习）
        foreach (var song in ChartLibrary.Scan())
            foreach (var chart in song.Charts)
                foreach (var rec in ScoreStore.History(chart.ChartPath))
                    if (rec.Ranked)
                        yield return (chart.ChartPath, rec);
    }
}
