using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>一次游玩的成绩记录。</summary>
public sealed class ScoreRecord
{
    /// <summary>UTC 时间（ISO 8601）。</summary>
    public string At { get; set; } = "";

    public int Score { get; set; }
    public double Accuracy { get; set; }
    public int MaxCombo { get; set; }

    /// <summary>是否自动回放打出来的成绩（回放不计入最佳）。</summary>
    public bool Autoplay { get; set; }

    /// <summary>判定集 id（展示名在界面上再解析）。</summary>
    public string JudgeSetId { get; set; } = "";

    /// <summary>各档计数（顺序与判定集档位一致）。</summary>
    public int[] JudgeCounts { get; set; } = Array.Empty<int>();

    public DateTime AtUtc =>
        DateTime.TryParse(At, out var t) ? t.ToLocalTime() : DateTime.MinValue;
}

/// <summary>
/// 成绩库：按 <c>谱面绝对路径</c> 记录每个难度的最佳成绩与历史。
/// 存到 user://scores.json。自动回放的成绩单独标记，不计入「最佳」。
/// </summary>
public static class ScoreStore
{
    private const string Path = "user://scores.json";

    /// <summary>每个谱面保留多少条历史（防止无限增长）。</summary>
    private const int MaxHistory = 30;

    private sealed class Entry
    {
        public List<ScoreRecord> History { get; set; } = new();
    }

    private static readonly Dictionary<string, Entry> Data =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool _loaded;
    private static bool _dirty;

    public static event Action? Changed;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        Data.Clear();

        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;

            var model = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(abs));
            if (model == null) return;
            foreach (var pair in model)
            {
                if (pair.Value?.History == null) continue;
                Data[pair.Key] = pair.Value;
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"成绩库读取失败：{e.Message}");
        }
    }

    public static void Save()
    {
        if (!_dirty) return;
        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            File.WriteAllText(abs, JsonSerializer.Serialize(Data,
                new JsonSerializerOptions { WriteIndented = false }));
            _dirty = false;
        }
        catch (Exception e)
        {
            GD.PushWarning($"成绩库保存失败：{e.Message}");
        }
    }

    /// <summary>记录一次游玩。返回是否刷新了最佳成绩。</summary>
    public static bool Submit(string chartPath, ScoreRecord record)
    {
        if (string.IsNullOrEmpty(chartPath)) return false;
        Load();

        if (!Data.TryGetValue(chartPath, out var entry))
        {
            entry = new Entry();
            Data[chartPath] = entry;
        }

        if (string.IsNullOrEmpty(record.At)) record.At = DateTime.UtcNow.ToString("O");

        var before = Best(chartPath);

        entry.History.Add(record);

        // 只保留最近的若干条，但始终保留最佳那条（非回放），避免最佳被历史淘汰
        if (entry.History.Count > MaxHistory)
        {
            var best = before;
            var trimmed = entry.History
                .OrderByDescending(r => r.AtUtc)
                .Take(MaxHistory)
                .ToList();

            if (best != null && !trimmed.Contains(best) && entry.History.Contains(best))
                trimmed.Add(best);

            entry.History = trimmed;
        }

        _dirty = true;
        Save();

        var after = Best(chartPath);
        bool improved = !record.Autoplay && (before == null || after == record);
        Changed?.Invoke();
        return improved;
    }

    /// <summary>某谱面的最佳成绩（不含自动回放）。没有则 null。</summary>
    public static ScoreRecord? Best(string chartPath)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return null;

        ScoreRecord? best = null;
        foreach (var r in entry.History)
        {
            if (r.Autoplay) continue;
            if (best == null
                || r.Score > best.Score
                || (r.Score == best.Score && r.Accuracy > best.Accuracy))
            {
                best = r;
            }
        }
        return best;
    }

    /// <summary>某谱面的历史（新到旧）。</summary>
    public static List<ScoreRecord> History(string chartPath)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return new List<ScoreRecord>();
        return entry.History.OrderByDescending(r => r.AtUtc).ToList();
    }

    /// <summary>某首歌（文件夹）下所有难度的最佳成绩，用于选歌界面显示。</summary>
    public static ScoreRecord? BestForSong(SongSet song)
    {
        ScoreRecord? best = null;
        foreach (var chart in song.Charts)
        {
            var r = Best(chart.ChartPath);
            if (r == null) continue;
            if (best == null || r.Score > best.Score) best = r;
        }
        return best;
    }

    /// <summary>该谱面是否已通过（有任何一条非回放成绩）。</summary>
    public static bool HasPlayed(string chartPath)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return false;
        return entry.History.Any(r => !r.Autoplay);
    }

    public static void Clear()
    {
        Data.Clear();
        _dirty = true;
        Save();
        Changed?.Invoke();
    }
}
