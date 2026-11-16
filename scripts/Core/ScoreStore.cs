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

    /// <summary>回放文件 id（对应 user://replays/&lt;id&gt;.json）。空串 = 无回放。</summary>
    public string ReplayId { get; set; } = "";

    /// <summary>该成绩是否有可播放的回放。</summary>
    public bool HasReplay => !string.IsNullOrEmpty(ReplayId);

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

    /// <summary>
    /// 成绩文件结构版本。加入回放功能后，旧版（无回放）成绩不再兼容——
    /// 读取到旧版本时整体清空（连同旧回放），用户从新版本重新开始记录。
    /// 升到 2：每条成绩带 ReplayId。
    /// </summary>
    private const int SchemaVersion = 2;

    /// <summary>每个谱面保留多少条历史（防止无限增长）。</summary>
    private const int MaxHistory = 30;

    /// <summary>带版本号的存储容器。</summary>
    private sealed class StoreFile
    {
        public int Version { get; set; }
        public Dictionary<string, Entry> Data { get; set; } = new();
    }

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

            string json = File.ReadAllText(abs);

            // 先读版本号。旧版本（≤1 / 缺字段）不兼容回放功能：整体清空并删掉旧回放。
            int version = ReadVersion(json);
            if (version < SchemaVersion)
            {
                GD.Print($"[ScoreStore] 旧版成绩文件（v{version}）不兼容回放，已清空。");
                try { File.Delete(abs); } catch { /* 忽略 */ }
                ReplayStore.DeleteAll();
                return;
            }

            var model = JsonSerializer.Deserialize<StoreFile>(json);
            if (model?.Data == null) return;
            foreach (var pair in model.Data)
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

    /// <summary>只读文件里的 version 字段（容错旧格式）。</summary>
    private static int ReadVersion(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("Version", out var v)
                && v.TryGetInt32(out int ver))
                return ver;

            // 旧格式：顶层直接是 { 谱面路径: { History: [...] } }，没有 Version
            return 1;
        }
        catch
        {
            return 1;
        }
    }

    public static void Save()
    {
        if (!_dirty) return;
        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            var file = new StoreFile { Version = SchemaVersion, Data = Data };
            File.WriteAllText(abs, JsonSerializer.Serialize(file,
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

            // 被裁掉的历史记录，连同它的回放文件一起删除
            foreach (var dropped in entry.History)
            {
                if (!trimmed.Contains(dropped) && dropped.HasReplay)
                    ReplayStore.Delete(dropped.ReplayId);
            }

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
        ReplayStore.DeleteAll();
        Changed?.Invoke();
    }
}
