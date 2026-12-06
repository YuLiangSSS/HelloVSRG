using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 一段逐音符的判定原料：只记录「打出了什么」，不记录「判成几档」。
///
/// 有了它，同一个成绩可以在任意判定集下重新换算（判定档位、准确率、连击），
/// 这就是「切换判定集时历史成绩/结算成绩跟着换算」的数据基础。
/// 参考 YAVSRG：把每个音符的时间误差当作不可变事实，判定规则只是对事实的再解释。
/// </summary>
public sealed class NoteVerdict
{
    /// <summary>是否长条。</summary>
    public bool Hold { get; set; }

    /// <summary>是否命中（false = 完全没打到，即漏接）。</summary>
    public bool Hit { get; set; }

    /// <summary>面头 / 单点的命中误差（毫秒，正 = 偏晚）。</summary>
    public double Head { get; set; }

    /// <summary>长条面尾松手误差（毫秒，正 = 偏晚）。仅长条有意义。</summary>
    public double Tail { get; set; }

    /// <summary>长条是否中途松手（头尾结合机制用）。</summary>
    public bool Dropped { get; set; }

    /// <summary>长条是否按过头。</summary>
    public bool Overheld { get; set; }

    /// <summary>头尾分开机制下，这条判定来自「面头单独判定」。</summary>
    public bool SeparateHead { get; set; }

    /// <summary>头尾分开机制下，这条判定来自「面尾单独判定」。</summary>
    public bool SeparateTail { get; set; }

    /// <summary>这根长条面尾结算前断过手又续接过（尾判按「面尾续接上限」降级）。</summary>
    public bool Rebounded { get; set; }

    /// <summary>
    /// 这根长条在面尾结算前发生过「面身松开」（断面身）。
    /// 判定集开启「面身松开断连」时，这条判定会按断连结算（与实时游玩一致）。
    /// </summary>
    public bool BodyBroken { get; set; }

    /// <summary>面身松开断连的那一刻已经单独记过一条连击清零事件，最终判定不再重复清零。</summary>
    public bool BodyBreakComboHandled { get; set; }

    /// <summary>
    /// 一条只影响连击、不参与准确率/档位统计的事件记录（面身松开瞬间的断连）。
    /// 逐音符换算时会按顺序处理它，保证最大连击与实时游玩一致。
    /// </summary>
    public bool ComboReset { get; set; }

    /// <summary>这条长条判定来自新版「头尾结合」的加权均值算法（旧存档没有该标记）。</summary>
    public bool CombinedMean { get; set; }

    /// <summary>该音符所在红线区间的 BPM（BPM 关联判定换算用；绝对判定忽略）。</summary>
    public double Bpm { get; set; } = 120;

    /// <summary>当时实际判成的档位索引（换回原判定集时直接复用，保证与原始成绩一致）。</summary>
    public int Judge { get; set; }
}

/// <summary>一次游玩的成绩记录。</summary>
public sealed class ScoreRecord
{
    /// <summary>UTC 时间（ISO 8601）。</summary>
    public string At { get; set; } = "";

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

    /// <summary>游玩速率（1.0 = 原速）。旧存档没有这个字段，反序列化为 1.0。</summary>
    public double Rate { get; set; } = 1.0;

    /// <summary>是否开启镜像。</summary>
    public bool Mirrored { get; set; }

    /// <summary>是否开启随机列。</summary>
    public bool Randomized { get; set; }

    /// <summary>是否练习模式（练习成绩不计入最佳）。</summary>
    public bool Practice { get; set; }

    /// <summary>本局是否出现过会重置连击的判定事件。</summary>
    public bool BrokeCombo { get; set; }

    /// <summary>本局实际使用的滚速，供重试恢复。</summary>
    public double ScrollMs { get; set; } = 700;

    /// <summary>本局实际使用的总偏移，供重试恢复。</summary>
    public double OffsetMs { get; set; }

    /// <summary>本局使用的全局偏移，供重试精确恢复独立的全局和单曲设置。</summary>
    public double GlobalOffsetMs { get; set; }

    /// <summary>本局使用的单曲偏移，供重试精确恢复独立的全局和单曲设置。</summary>
    public double ChartOffsetMs { get; set; }

    /// <summary>重试参数版本，便于区分缺少拆分偏移字段的旧成绩。</summary>
    public int RetryParametersVersion { get; set; }

    /// <summary>练习模式重试所用区间起点。</summary>
    public double PracticeStartMs { get; set; }

    /// <summary>练习模式重试所用区间终点。</summary>
    public double PracticeEndMs { get; set; }

    /// <summary>练习模式重试是否循环区间。</summary>
    public bool PracticeLoop { get; set; }

    /// <summary>游玩时的谱面评级（等级），用于统计与成绩展示。</summary>
    public double ChartLevel { get; set; }

    /// <summary>游玩时的谱面 OD（用于把历史成绩换算到其它判定集时解析「跟随谱面」）。旧档为 0。</summary>
    public double ChartOd { get; set; }

    /// <summary>本局参与判定的音符总数（长条按 1 个算）。旧档为 0。</summary>
    public int NoteCount { get; set; }

    /// <summary>
    /// 逐音符判定原料（用于切换判定集时重新换算）。旧档为空 = 无法换算，
    /// 此时任何换算界面都会回退到原始存储值。
    /// </summary>
    public List<NoteVerdict> NoteVerdicts { get; set; } = new();

    /// <summary>是否携带足够的逐音符数据用于换算。</summary>
    public bool CanConvert => NoteVerdicts is { Count: > 0 };

    /// <summary>浅拷贝一份用于「换算预览」，不修改原记录（只替换聚合标量字段）。</summary>
    public ScoreRecord CloneForDisplay() => (ScoreRecord)MemberwiseClone();

    /// <summary>
    /// 打击误差直方图：41 个桶，覆盖 -200ms ~ +200ms，每桶 10ms。
    /// 结算页用于绘制「偏早/偏晚」分布图。
    /// </summary>
    public int[] HitHistogram { get; set; } = Array.Empty<int>();

    /// <summary>准确率随时间曲线（0~1，按固定间隔采样）。</summary>
    public double[] AccCurve { get; set; } = Array.Empty<double>();

    /// <summary>连击随时间曲线。</summary>
    public double[] ComboCurve { get; set; } = Array.Empty<double>();

    /// <summary>曲线采样时的总时长（毫秒）。</summary>
    public double CurveTotalMs { get; set; }

    /// <summary>本局使用的 Mod 文本（如 "1.2x MIR RND"），新版本写入；旧档为空时回退到旧字段拼装。</summary>
    public string ModsText { get; set; } = "";

    /// <summary>
    /// 本局完整的 Mod 状态（GameMods.StorageLabel：启用了哪些 Mod + 每个参数的值 + 速率）。
    /// 用于结算/统计里还原「用了什么 Mod、参数如何」。旧存档为空。
    /// </summary>
    public string ModsStorage { get; set; } = "";

    /// <summary>mod 短标签（如 "1.2x MIR"）。</summary>
    public string ModsLabel
    {
        get
        {
            if (!string.IsNullOrEmpty(ModsText)) return ModsText;

            var parts = new List<string>(4);
            if (Math.Abs(Rate - 1.0) > 0.0001) parts.Add($"{Rate:0.###}x");
            if (Mirrored) parts.Add("MIR");
            if (Randomized) parts.Add("RND");
            if (Practice) parts.Add("PRACTICE");
            return string.Join(" ", parts);
        }
    }

    /// <summary>成绩是否计入「最佳」（自动回放与练习都不计）。</summary>
    public bool Ranked => !Autoplay && !Practice;

    /// <summary>是否原速（用于「原速最佳」展示）。</summary>
    public bool IsOriginalRate => Math.Abs(Rate - 1.0) < 0.0001;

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
    /// 升到 3：清理遗留历史（含旧 AUTO 记录）；AUTO 之后默认不入库。
    /// 升到 4：增加对局重试所需参数。
    /// </summary>
    private const int SchemaVersion = 4;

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
            if (version < 3)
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
        // 自动回放（AUTO）默认不记成绩：既不进历史，也不参与最佳。
        // ModsStorage 里的 A 是同一信息的兜底，防止自动演示被误走 StartPlay 后混入排名。
        if (record == null || record.Autoplay || HasAutoplayFlag(record.ModsStorage)) return false;
        if (string.IsNullOrWhiteSpace(record.ModsStorage))
        {
            var legacyMods = new GameMods
            {
                Rate = Math.Clamp(record.Rate, GameMods.MinRate, GameMods.MaxRate),
                Mirror = record.Mirrored,
                Random = record.Randomized,
            };
            legacyMods.FreezeRandomSeeds();
            record.ModsStorage = legacyMods.StorageLabel();
        }
        if (!double.IsFinite(record.ScrollMs) || record.ScrollMs <= 0)
            record.ScrollMs = Settings.ScrollMs;
        record.ScrollMs = Math.Clamp(record.ScrollMs, Settings.MinScrollMs, Settings.MaxScrollMs);
        if (!double.IsFinite(record.OffsetMs)) record.OffsetMs = 0;
        record.OffsetMs = Math.Clamp(record.OffsetMs, Settings.MinOffsetMs * 2, Settings.MaxOffsetMs * 2);
        if (!double.IsFinite(record.GlobalOffsetMs)) record.GlobalOffsetMs = 0;
        record.GlobalOffsetMs = Math.Clamp(record.GlobalOffsetMs, Settings.MinOffsetMs, Settings.MaxOffsetMs);
        if (!double.IsFinite(record.ChartOffsetMs)) record.ChartOffsetMs = 0;
        record.ChartOffsetMs = Math.Clamp(record.ChartOffsetMs, Settings.MinOffsetMs, Settings.MaxOffsetMs);
        if (record.RetryParametersVersion < 0) record.RetryParametersVersion = 0;
        Load();

        if (!Data.TryGetValue(chartPath, out var entry))
        {
            entry = new Entry();
            Data[chartPath] = entry;
        }

        if (string.IsNullOrEmpty(record.At)) record.At = DateTime.UtcNow.ToString("O");

        var before = Best(chartPath, record.Rate);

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

        var after = Best(chartPath, record.Rate);
        bool improved = record.Ranked && (before == null || after == record);
        Changed?.Invoke();
        return improved;
    }

    private static bool HasAutoplayFlag(string? storage)
    {
        if (string.IsNullOrEmpty(storage)) return false;
        foreach (string part in storage.Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (string.Equals(part.Trim(), "A", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// 某谱面在指定速率下的最佳成绩（不含自动回放与练习）。
    /// rate 传 &lt;= 0 表示不限速率取全部最佳。
    /// </summary>
    public static ScoreRecord? Best(string chartPath, double rate = 1.0)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return null;

        ScoreRecord? best = null;
        foreach (var r in entry.History)
        {
            if (!r.Ranked) continue;
            if (rate > 0 && Math.Abs(r.Rate - rate) > 0.0001) continue;

            if (best == null) { best = r; continue; }

            // 最佳 = 准确率优先，同样准确率再比最大连击
            bool accBetter = Math.Abs(r.Accuracy - best.Accuracy) > 0.0000001
                ? r.Accuracy > best.Accuracy
                : r.MaxCombo > best.MaxCombo;

            if (accBetter) best = r;
        }
        return best;
    }

    /// <summary>不限速率的最佳成绩（用于选歌界面总览）。</summary>
    public static ScoreRecord? BestOverall(string chartPath) => Best(chartPath, -1);

    /// <summary>某谱面的历史（新到旧）。</summary>
    public static List<ScoreRecord> History(string chartPath)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return new List<ScoreRecord>();
        return entry.History.OrderByDescending(r => r.AtUtc).ToList();
    }

    /// <summary>该谱面是否已通过（有任何一条非回放、非练习成绩）。</summary>
    public static bool HasPlayed(string chartPath)
    {
        Load();
        if (!Data.TryGetValue(chartPath, out var entry)) return false;
        return entry.History.Any(r => r.Ranked);
    }

    /// <summary>最近若干条成绩（跨谱面，新到旧），用于统计页「最近游玩」与评分曲线。</summary>
    public static List<(string ChartPath, ScoreRecord Record)> RecentPlays(int count = 100)
    {
        Load();
        var all = new List<(string, ScoreRecord)>();
        foreach (var pair in Data)
        {
            foreach (var r in pair.Value.History)
            {
                if (!r.Ranked) continue;
                all.Add((pair.Key, r));
            }
        }
        return all
            .OrderByDescending(x => x.Item2.AtUtc)
            .Take(Math.Max(0, count))
            .ToList();
    }

    /// <summary>所有有成绩的谱面数量。</summary>
    public static int PlayedChartCount()
    {
        Load();
        int n = 0;
        foreach (var entry in Data.Values)
            if (entry.History.Any(r => r.Ranked)) n++;
        return n;
    }

    public static void Clear()
    {
        Data.Clear();
        _dirty = true;
        Save();
        ReplayStore.DeleteAll();
        Changed?.Invoke();
    }

    /// <summary>
    /// 删掉一组谱面的全部成绩（连同回放文件）。
    /// 谱面文件被删除后调用，避免 scores.json 里留下永远打不开的幽灵记录。
    /// </summary>
    public static void RemoveCharts(IEnumerable<string> chartPaths)
    {
        Load();
        bool removed = false;

        foreach (string path in chartPaths)
        {
            if (string.IsNullOrEmpty(path)) continue;
            if (!Data.TryGetValue(path, out var entry)) continue;

            // 先收走回放 id 再移除记录，回放文件一起清掉
            foreach (var rec in entry.History)
            {
                if (rec.HasReplay) ReplayStore.Delete(rec.ReplayId);
            }

            Data.Remove(path);
            removed = true;
        }

        if (!removed) return;
        _dirty = true;
        Save();
        Changed?.Invoke();
    }
}
