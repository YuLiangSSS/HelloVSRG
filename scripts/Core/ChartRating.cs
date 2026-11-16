using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面难度与「技能倾向」分析（参考 Interlude 的 skillset / Etterna 的 MSD 思路）。
///
/// 不追求和任何客户端数值对齐，只提供一个稳定、可解释的本地评级：
/// - 密度：取每 2 秒窗口 NPS 的 75 分位，代表持续密度而非单点爆发；
/// - 和弦：同时按下的音符比例越高越难；
/// - Jack：同列连续快速音符比例；
/// - 长条：影响体力与准度；
/// - 长度：长谱更难保持稳定。
///
/// 结果会缓存到 user://ratings.json，谱面文件修改时间变化时自动重算。
/// </summary>
public static class ChartRating
{
    /// <summary>技能维度索引。</summary>
    public enum Skill
    {
        Stream = 0,
        Jack = 1,
        Chordjack = 2,
        Tech = 3,
        Stamina = 4,
        Jumpstream = 5,
    }

    public static readonly string[] SkillKeys =
    {
        "rating.stream", "rating.jack", "rating.chordjack",
        "rating.tech", "rating.stamina", "rating.jumpstream",
    };

    public sealed class Data
    {
        /// <summary>综合难度（0~99，越大越难）。</summary>
        public double Rating { get; set; }

        /// <summary>显示用等级（1~99 整数）。</summary>
        public int Level { get; set; }

        /// <summary>主技能维度的索引。</summary>
        public int Primary { get; set; }

        /// <summary>六个技能维度的 0~1 强度。</summary>
        public double[] Skills { get; set; } = new double[6];

        /// <summary>持续密度（每秒音符数）。</summary>
        public double Nps { get; set; }

        public double ChordRatio { get; set; }
        public double JackRatio { get; set; }
        public double HoldRatio { get; set; }
        public double LengthSec { get; set; }

        /// <summary>主技能名（已本地化）。</summary>
        public string PrimaryName => Loc.T(SkillKeys[Math.Clamp(Primary, 0, SkillKeys.Length - 1)]);

        /// <summary>简短的难度标签，如 "LV 24 · Stream"。</summary>
        public string ShortTag => Loc.T("rating.shortTag", Level, PrimaryName);
    }

    private const string CachePath = "user://ratings.json";

    private sealed class CacheFile
    {
        public Dictionary<string, CacheEntry> Data { get; set; } = new();
    }

    private sealed class CacheEntry
    {
        public long Mtime { get; set; }
        public Data Value { get; set; } = new();
    }

    private static readonly Dictionary<string, CacheEntry> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool _loaded;
    private static bool _dirty;
    private static readonly object Gate = new();

    private static void Load()
    {
        if (_loaded) return;
        lock (Gate)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                string abs = ProjectSettings.GlobalizePath(CachePath);
                if (!File.Exists(abs)) return;
                var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(abs));
                if (file?.Data == null) return;
                foreach (var pair in file.Data) Cache[pair.Key] = pair.Value;
            }
            catch (Exception e)
            {
                GD.PushWarning($"难度缓存读取失败：{e.Message}");
            }
        }
    }

    public static void Save()
    {
        if (!_dirty) return;
        try
        {
            var file = new CacheFile { Data = Cache };
            File.WriteAllText(ProjectSettings.GlobalizePath(CachePath),
                JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = false }));
            _dirty = false;
        }
        catch (Exception e)
        {
            GD.PushWarning($"难度缓存保存失败：{e.Message}");
        }
    }

    /// <summary>取谱面评级（带缓存）。</summary>
    public static Data For(ChartInfo chart)
    {
        Load();

        long mtime = 0;
        try
        {
            if (File.Exists(chart.ChartPath)) mtime = File.GetLastWriteTimeUtc(chart.ChartPath).Ticks;
        }
        catch { /* 忽略 */ }

        if (Cache.TryGetValue(chart.ChartPath, out var entry) && entry.Mtime == mtime)
            return entry.Value;

        var data = Compute(chart);
        Cache[chart.ChartPath] = new CacheEntry { Mtime = mtime, Value = data };
        _dirty = true;
        return data;
    }

    /// <summary>只读取缓存（不算）。用于列表滚动等不想触发解析的场景。</summary>
    public static Data? Peek(string chartPath)
    {
        Load();
        return Cache.TryGetValue(chartPath, out var entry) ? entry.Value : null;
    }

    /// <summary>清空缓存（重新扫描曲库时回收）。</summary>
    public static void Invalidate()
    {
        Cache.Clear();
        _dirty = true;
    }

    // ---------- 计算 ----------

    private static Data Compute(ChartInfo chart)
    {
        var result = new Data();
        var notes = chart.Notes;
        if (notes.Length == 0)
        {
            result.Level = 1;
            return result;
        }

        // 按时间排序（谱面理论上已有序，防御性复制）
        var ordered = notes.OrderBy(n => n.Time).ToArray();
        double first = ordered[0].Time;
        double last = 0;
        foreach (var n in ordered) last = Math.Max(last, n.EndTime > 0 ? n.EndTime : n.Time);
        double lengthMs = Math.Max(1000, last - first);

        result.LengthSec = lengthMs / 1000.0;

        // 按「同一时刻（±3ms）」聚合成一个和弦组
        var groups = new List<(double time, int size)>();
        int i = 0;
        while (i < ordered.Length)
        {
            double t = ordered[i].Time;
            int count = 1;
            int j = i + 1;
            while (j < ordered.Length && Math.Abs(ordered[j].Time - t) <= 3.0)
            {
                count++;
                j++;
            }
            groups.Add((t, count));
            i = j;
        }

        // ---- 密度：2 秒滑动窗口的 NPS，取 75 分位 ----
        var npsSamples = new List<double>();
        int left = 0;
        for (int right = 0; right < groups.Count; right++)
        {
            while (groups[right].time - groups[left].time > 2000) left++;
            double span = Math.Max(500, groups[right].time - groups[left].time);
            double notesInWindow = 0;
            for (int k = left; k <= right; k++) notesInWindow += groups[k].size;
            npsSamples.Add(notesInWindow / (span / 1000.0));
        }
        double density = Percentile(npsSamples, 0.75);
        result.Nps = density;

        // ---- 和弦比例 ----
        int multiNotes = 0, allNotes = 0;
        foreach (var g in groups)
        {
            allNotes += g.size;
            if (g.size >= 2) multiNotes += g.size;
        }
        result.ChordRatio = allNotes == 0 ? 0 : multiNotes / (double)allNotes;

        // ---- Jack：同列、间隔 < 220ms 的连续音符 ----
        var lastTimeInColumn = new Dictionary<int, double>();
        int jackCount = 0, pairCount = 0;
        foreach (var n in ordered)
        {
            pairCount++;
            if (lastTimeInColumn.TryGetValue(n.Column, out double prev) && n.Time - prev < 220)
                jackCount++;
            lastTimeInColumn[n.Column] = n.Time;
        }
        result.JackRatio = pairCount == 0 ? 0 : jackCount / (double)pairCount;

        // ---- 长条比例 ----
        int holds = 0;
        foreach (var n in ordered) if (n.IsHold) holds++;
        result.HoldRatio = holds / (double)ordered.Length;

        // ---- 节奏规整度（越规整越像 Stream，越不规整越 Tech）----
        double intervalStd = 0;
        if (groups.Count > 2)
        {
            var intervals = new List<double>(groups.Count - 1);
            for (int k = 1; k < groups.Count; k++)
            {
                double dt = groups[k].time - groups[k - 1].time;
                if (dt > 40) intervals.Add(dt);
            }
            if (intervals.Count > 4)
            {
                double mean = intervals.Average();
                intervalStd = Math.Sqrt(intervals.Select(x => (x - mean) * (x - mean)).Average());
            }
        }
        double regularity = 1.0 / (1.0 + intervalStd / 90.0);

        // ---- 综合评级 ----
        double chordFactor = 1.0 + result.ChordRatio * 0.55;
        double jackFactor = 1.0 + result.JackRatio * 0.40;
        double lengthFactor = 1.0 + Math.Clamp(result.LengthSec / 300.0, 0, 0.45);
        double rating = 1.55 * Math.Pow(Math.Max(0.5, density), 0.82)
                        * chordFactor * jackFactor * lengthFactor;

        result.Rating = Math.Clamp(rating, 1, 99);
        result.Level = Math.Clamp((int)Math.Round(result.Rating), 1, 99);

        // ---- 技能维度（0~1）----
        double sStream = Math.Clamp(density / 12.0, 0, 1) * regularity;
        double sJack = Math.Clamp(result.JackRatio * 3.5, 0, 1);
        double sChordjack = Math.Clamp(result.JackRatio * result.ChordRatio * 8.0, 0, 1);
        double sTech = Math.Clamp((1.0 - regularity) * 1.6, 0, 1) * Math.Clamp(density / 8.0, 0, 1);
        double sStamina = Math.Clamp(result.LengthSec / 240.0, 0, 1) * Math.Clamp(density / 10.0, 0, 1);
        double sJumpstream = Math.Clamp(result.ChordRatio * 1.8, 0, 1) * Math.Clamp(density / 9.0, 0, 1);

        result.Skills = new[] { sStream, sJack, sChordjack, sTech, sStamina, sJumpstream };

        int primary = 0;
        for (int k = 1; k < result.Skills.Length; k++)
            if (result.Skills[k] > result.Skills[primary]) primary = k;
        result.Primary = primary;

        return result;
    }

    private static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        int index = (int)Math.Clamp(Math.Round((values.Count - 1) * p), 0, values.Count - 1);
        return values[index];
    }

    /// <summary>谱面评级（若还没算过则算一次）。</summary>
    public static int LevelOf(ChartInfo chart) => For(chart).Level;
}
