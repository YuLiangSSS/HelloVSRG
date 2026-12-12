using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>某一天的按键 / 游玩统计。</summary>
public sealed class DayStat
{
    public int Presses { get; set; }
    public int Plays { get; set; }
}

/// <summary>一个统计区间的结果。</summary>
public readonly struct RangeStat
{
    public readonly long Presses;
    public readonly int Plays;

    public RangeStat(long presses, int plays)
    {
        Presses = presses;
        Plays = plays;
    }
}

/// <summary>
/// 全局按键 / 游玩统计。记录：
/// - 累计按键数、累计游玩次数
/// - 分 key（按物理按键名）按键数
/// - 分键数（按实际生效键数）的各轨道按键数
/// - 每天按键/游玩数（用于今天 / 3 天 / 7 天 / 两周 / 本月 / 最高月）
/// - 本次运行（进程内）按键/游玩数
///
/// 文件：user://stats.json。按键计数只在内存累加，偶尔/结算时落盘，避免每次按键都写文件。
/// </summary>
public static class StatsStore
{
    private const string Path = "user://stats.json";

    /// <summary>统计文件版本。2 = 增加分键数/轨道统计；旧版本记录直接清空。</summary>
    private const int SchemaVersion = 2;

    private sealed class FileModel
    {
        /// <summary>缺省为 0，json 里没有 version 的旧文件会被识别出来并清空。</summary>
        public int Version { get; set; }
        public long TotalPresses { get; set; }
        public long TotalPlays { get; set; }
        public Dictionary<string, int> PressByKey { get; set; } = new();

        /// <summary>键数 → 各轨道按键数（下标 0 = 最左轨）。按实际生效键数记录，转键 Mod 计在转换后的键数上。</summary>
        public Dictionary<int, int[]> PressByMode { get; set; } = new();

        public Dictionary<string, DayStat> Days { get; set; } = new();
    }

    private static FileModel _data = new() { Version = SchemaVersion };
    private static bool _loaded;
    private static int _unsavedPresses;

    /// <summary>本次运行（进程内）的按键总数。</summary>
    public static long SessionPresses { get; private set; }

    /// <summary>本次运行（进程内）完成的游玩次数。</summary>
    public static long SessionPlays { get; private set; }

    public static event Action? Changed;

    public static long TotalPresses { get { Load(); return _data.TotalPresses; } }
    public static long TotalPlays { get { Load(); return _data.TotalPlays; } }
    public static IReadOnlyDictionary<string, int> PressByKey { get { Load(); return _data.PressByKey; } }

    /// <summary>键数 → 各轨道按键数。没有记录的键数不会出现在这里。</summary>
    public static IReadOnlyDictionary<int, int[]> PressByMode { get { Load(); return _data.PressByMode; } }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;

            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(abs));
            if (model != null && model.Version >= SchemaVersion)
            {
                _data = model;
                _data.PressByKey ??= new Dictionary<string, int>();
                _data.PressByMode ??= new Dictionary<int, int[]>();
                _data.Days ??= new Dictionary<string, DayStat>();
            }
            else
            {
                // 旧版只有物理键统计，无法反推键数/轨道；按当前版本重置存档。
                GD.Print($"[StatsStore] 旧版统计文件（v{model?.Version ?? 0}）不兼容，已清空。");
                _data = new FileModel { Version = SchemaVersion };
                Save();
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"按键统计读取失败：{e.Message}");
            _data = new FileModel { Version = SchemaVersion };
        }
    }

    private static DayStat Today()
    {
        string key = DateTime.Now.ToString("yyyy-MM-dd");
        if (!_data.Days.TryGetValue(key, out var stat))
        {
            stat = new DayStat();
            _data.Days[key] = stat;
        }
        return stat;
    }

    /// <summary>记录一次按键（keyName = 物理按键名，如 "D"）。</summary>
    /// <param name="keyName">物理按键名。</param>
    /// <param name="keyCount">实际生效键数（Mod 转键后的键数）；&lt;=0 时只记物理键。</param>
    /// <param name="lane">轨道下标（0 起）；越界时只记物理键。</param>
    public static void RecordPress(string keyName, int keyCount = 0, int lane = -1)
    {
        Load();
        SessionPresses++;
        _data.TotalPresses++;

        keyName = string.IsNullOrWhiteSpace(keyName) ? "?" : keyName.Trim();
        _data.PressByKey.TryGetValue(keyName, out int existing);
        _data.PressByKey[keyName] = existing + 1;

        if (keyCount > 0 && lane >= 0 && lane < keyCount)
        {
            if (!_data.PressByMode.TryGetValue(keyCount, out var lanes) || lanes == null)
                lanes = new int[keyCount];
            if (lanes.Length < keyCount)
                Array.Resize(ref lanes, keyCount);
            lanes[lane]++;
            _data.PressByMode[keyCount] = lanes;
        }

        Today().Presses++;

        _unsavedPresses++;
        if (_unsavedPresses >= 400) Save();
    }

    /// <summary>记录完成一次游玩。</summary>
    public static void RecordPlay()
    {
        Load();
        SessionPlays++;
        _data.TotalPlays++;
        Today().Plays++;
        Save();
        Changed?.Invoke();
    }

    public static void Save()
    {
        if (!_loaded) return;
        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            File.WriteAllText(abs, JsonSerializer.Serialize(_data,
                new JsonSerializerOptions { WriteIndented = false }));
            _unsavedPresses = 0;
        }
        catch (Exception e)
        {
            GD.PushWarning($"按键统计保存失败：{e.Message}");
        }
    }

    /// <summary>退出时保底保存。</summary>
    public static void Flush() => Save();

    /// <summary>清空全部统计（本次运行计数也归零）。</summary>
    public static void ResetAll()
    {
        Load();
        _data = new FileModel { Version = SchemaVersion };
        SessionPresses = 0;
        SessionPlays = 0;
        Save();
        Changed?.Invoke();
    }

    // ---------- 区间查询 ----------

    public static RangeStat ForDays(int days)
    {
        Load();
        if (days <= 0) return new RangeStat(0, 0);

        string endKey = DateTime.Now.ToString("yyyy-MM-dd");
        string startKey = DateTime.Now.Date.AddDays(-(days - 1)).ToString("yyyy-MM-dd");

        long presses = 0;
        int plays = 0;
        foreach (var pair in _data.Days)
        {
            if (string.CompareOrdinal(pair.Key, startKey) < 0) continue;
            if (string.CompareOrdinal(pair.Key, endKey) > 0) continue;
            presses += pair.Value.Presses;
            plays += pair.Value.Plays;
        }
        return new RangeStat(presses, plays);
    }

    public static RangeStat ThisMonth()
    {
        Load();
        string prefix = DateTime.Now.ToString("yyyy-MM");
        long presses = 0;
        int plays = 0;
        foreach (var pair in _data.Days)
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            presses += pair.Value.Presses;
            plays += pair.Value.Plays;
        }
        return new RangeStat(presses, plays);
    }

    /// <summary>历史单月最高（按键数最多），返回月份标签（如 2026-11）与统计。</summary>
    public static (string Label, RangeStat Stat) BestMonth()
    {
        Load();
        var byMonth = new Dictionary<string, (long Presses, int Plays)>();
        foreach (var pair in _data.Days)
        {
            if (pair.Key.Length < 7) continue;
            string month = pair.Key[..7];
            byMonth.TryGetValue(month, out var agg);
            byMonth[month] = (agg.Presses + pair.Value.Presses, agg.Plays + pair.Value.Plays);
        }

        string best = "";
        (long, int) bestStat = (0, 0);
        foreach (var pair in byMonth)
        {
            if (pair.Value.Presses > bestStat.Item1)
            {
                best = pair.Key;
                bestStat = pair.Value;
            }
        }
        return (best, new RangeStat(bestStat.Item1, bestStat.Item2));
    }
}
