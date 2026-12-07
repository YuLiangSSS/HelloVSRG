using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HelloVSRG.Core;

/// <summary>
/// 判定集仓库：内置预设 + 用户自定义，存到 user://judgesets.json。
///
/// 参考 YAVSRG 的做法：判定体系本身是可序列化的数据，档位数量不写死，
/// 增删档位时同步重映射权重与断连标记，避免错位。
/// </summary>
public static class JudgeSets
{
    private const string StorePath = "user://judgesets.json";
    private const string SelectedKey = "selected_judge_set";

    private static readonly List<JudgeSet> Custom = new();

    /// <summary>
    /// 当前选中的判定集 id。空串表示「跟随谱面 OD」。
    /// 直接读 <see cref="Settings.JudgeSetId"/>（settings.cfg 是唯一真源），
    /// 这样运行中切换判定集立即对所有界面 / 新对局生效，不必重启。
    /// </summary>
    public static string SelectedId => Settings.JudgeSetId;

    /// <summary>是否跟随谱面自带的 OD（osu 谱面有 OD 时）。</summary>
    public static bool FollowChartOd => string.IsNullOrEmpty(Settings.JudgeSetId);

    /// <summary>自定义判定集（不含内置）。</summary>
    public static IReadOnlyList<JudgeSet> CustomSets => Custom;

    /// <summary>全部可选判定集：第一项是「跟随谱面」，然后是内置，最后是自定义。</summary>
    public static List<JudgeSet> All()
    {
        var list = new List<JudgeSet>
        {
            // 特殊项：跟随谱面 OD
            new() { Id = "", Name = Loc.T("judge.followChart"), IsBuiltin = true, SourceOd = -1 },
        };

        list.AddRange(JudgeDefaults.Builtins());
        foreach (var set in Custom) list.Add(set);
        return list;
    }

    /// <summary>
    /// 解析出实际要用的判定集。
    /// 跟随谱面时用谱面 OD 生成 osu!mania 判定；谱面没有 OD 就退回默认 OD 8。
    /// </summary>
    public static JudgeSet Resolve(double chartOd)
    {
        if (FollowChartOd)
        {
            double od = chartOd > 0 ? chartOd : 8.0;
            return JudgeDefaults.OsuMania(od);
        }

        foreach (var set in Custom)
            if (set.Id == SelectedId) return set.Clone();

        foreach (var set in JudgeDefaults.Builtins())
            if (set.Id == SelectedId) return set.Clone();

        // 选中项已不存在（被删掉），退回跟随谱面
        double fallback = chartOd > 0 ? chartOd : 8.0;
        return JudgeDefaults.OsuMania(fallback);
    }

    public static void Select(string id)
    {
        Settings.SetJudgeSetId(id ?? "");
        Save();
    }

    /// <summary>
    /// 按 id 解析判定集（回放时用：还原当时的判定规则）。
    /// 空 id 或找不到时退回「跟随谱面 OD」。
    /// </summary>
    public static JudgeSet ResolveById(string? id, double chartOd)
    {
        if (!string.IsNullOrEmpty(id))
        {
            foreach (var set in Custom)
                if (set.Id == id) return set.Clone();

            foreach (var set in JudgeDefaults.Builtins())
                if (set.Id == id) return set.Clone();
        }

        double od = chartOd > 0 ? chartOd : 8.0;
        return JudgeDefaults.OsuMania(od);
    }

    /// <summary>把某个判定集复制成可编辑的自定义副本。</summary>
    public static JudgeSet Duplicate(JudgeSet source)
    {
        var copy = source.Clone();
        copy.Id = "custom_" + Guid.NewGuid().ToString("N")[..8];
        copy.Name = source.Name + " " + Loc.T("judge.copySuffix");
        copy.IsBuiltin = false;
        Custom.Add(copy);
        Save();
        return copy;
    }

    /// <summary>新建一个空判定集。bpmLinked = true 时创建「BPM 关联判定」（窗口=系数/BPM）。</summary>
    public static JudgeSet CreateEmpty(bool bpmLinked = false)
    {
        var set = new JudgeSet
        {
            Id = "custom_" + Guid.NewGuid().ToString("N")[..8],
            Name = Loc.T(bpmLinked ? "judge.newSetBpm" : "judge.newSet"),
            IsBuiltin = false,
            BpmLinked = bpmLinked,
        };

        if (bpmLinked)
        {
            set.MinBpm = 60;
            set.MaxBpm = 600;
            set.ReferenceBpm = 120;
            // 参考 BPM 120：系数/120 = 窗口(ms)。3600 -> ±30ms；19200 -> ±160ms
            set.Windows.Add(new JudgeWindow { Id = "perfect", Name = "PERFECT", ColorHex = "#f2ede3", Weight = 1.0, EarlyCoef = 3600, LateCoef = 3600 });
            set.Windows.Add(new JudgeWindow { Id = "miss", Name = "MISS", ColorHex = "#ff6b6b", Weight = 0, BreaksCombo = true, EarlyCoef = 19200, LateCoef = 19200 });
        }
        else
        {
            set.Windows.Add(new JudgeWindow { Id = "perfect", Name = "PERFECT", ColorHex = "#f2ede3", Early = -30, Late = 30, Weight = 1.0 });
            set.Windows.Add(JudgeDefaults.MakeMiss());
        }
        set.Normalize();

        Custom.Add(set);
        Save();
        return set;
    }

    /// <summary>新建一个 osu!mania ScoreV2 模板判定集。</summary>
    public static JudgeSet CreateScoreV2(double od)
    {
        var set = JudgeDefaults.ScoreV2(od);
        set.Id = "custom_" + Guid.NewGuid().ToString("N")[..8];
        set.Name = Loc.T("judge.newSetScoreV2", od.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        set.IsBuiltin = false;
        Custom.Add(set);
        Save();
        return set;
    }

    public static bool Remove(JudgeSet set)
    {
        if (set.IsBuiltin) return false;
        if (!Custom.Remove(set)) return false;
        if (Settings.JudgeSetId == set.Id) Settings.SetJudgeSetId("");
        Save();
        return true;
    }

    /// <summary>
    /// 在某档之前插入一个新档位，并同步重映射后续档位的引用。
    /// （YAVSRG 的 WithDuplicatedJudgement 做的是同一件事，避免增删档位后权重错位）
    /// </summary>
    public static JudgeWindow InsertWindow(JudgeSet set, int at)
    {
        at = Math.Clamp(at, 0, Math.Max(0, set.Windows.Count - 1));
        var w = JudgeDefaults.NewWindow(set.Windows.Count);

        // 新档位窗口取相邻两档的中值，保证单调
        if (set.Windows.Count > 0)
        {
            var prev = at > 0 ? set.Windows[at - 1] : null;
            var next = at < set.Windows.Count ? set.Windows[at] : null;

            if (set.BpmLinked)
            {
                if (prev != null && next != null)
                {
                    w.EarlyCoef = (prev.EarlyCoef + next.EarlyCoef) * 0.5;
                    w.LateCoef = (prev.LateCoef + next.LateCoef) * 0.5;
                    w.Weight = (prev.Weight + next.Weight) * 0.5;
                }
                else if (next != null)
                {
                    w.EarlyCoef = next.EarlyCoef * 1.3;
                    w.LateCoef = next.LateCoef * 1.3;
                }
            }
            else if (prev != null && next != null)
            {
                w.Early = (prev.Early + next.Early) * 0.5;
                w.Late = (prev.Late + next.Late) * 0.5;
                w.Weight = (prev.Weight + next.Weight) * 0.5;
            }
            else if (next != null)
            {
                w.Early = next.Early * 1.3;
                w.Late = next.Late * 1.3;
            }
        }

        set.Windows.Insert(at, w);
        var range = set.Range;
        range.EarlyCutoffTier = RemapForInsert(range.EarlyCutoffTier, at);
        range.EarlyFallbackTier = RemapForInsert(range.EarlyFallbackTier, at);
        range.LateCutoffTier = RemapForInsert(range.LateCutoffTier, at);
        range.LateFallbackTier = RemapForInsert(range.LateFallbackTier, at);
        var tailRange = set.TailRange;
        tailRange.EarlyCutoffTier = RemapForInsert(tailRange.EarlyCutoffTier, at);
        tailRange.EarlyFallbackTier = RemapForInsert(tailRange.EarlyFallbackTier, at);
        tailRange.LateCutoffTier = RemapForInsert(tailRange.LateCutoffTier, at);
        tailRange.LateFallbackTier = RemapForInsert(tailRange.LateFallbackTier, at);
        set.Normalize();
        return w;
    }

    public static void RemoveWindow(JudgeSet set, JudgeWindow window)
    {
        // 至少保留 1 个档位（最后一个即 Miss）
        if (set.Windows.Count <= 1) return;
        int removedAt = set.Windows.IndexOf(window);
        set.Windows.Remove(window);
        if (removedAt >= 0)
        {
            var range = set.Range;
            range.EarlyCutoffTier = RemapForRemove(range.EarlyCutoffTier, removedAt);
            range.EarlyFallbackTier = RemapForRemove(range.EarlyFallbackTier, removedAt);
            range.LateCutoffTier = RemapForRemove(range.LateCutoffTier, removedAt);
            range.LateFallbackTier = RemapForRemove(range.LateFallbackTier, removedAt);
            var tailRange = set.TailRange;
            tailRange.EarlyCutoffTier = RemapForRemove(tailRange.EarlyCutoffTier, removedAt);
            tailRange.EarlyFallbackTier = RemapForRemove(tailRange.EarlyFallbackTier, removedAt);
            tailRange.LateCutoffTier = RemapForRemove(tailRange.LateCutoffTier, removedAt);
            tailRange.LateFallbackTier = RemapForRemove(tailRange.LateFallbackTier, removedAt);
        }
        set.Normalize();
    }

    /// <summary>把某一档上移 / 下移（delta = -1 / +1），保留档位对象本身。</summary>
    public static bool MoveWindow(JudgeSet set, int from, int delta)
    {
        int to = from + delta;
        if (from < 0 || from >= set.Windows.Count || to < 0 || to >= set.Windows.Count || delta == 0)
            return false;

        var window = set.Windows[from];
        set.Windows.RemoveAt(from);
        set.Windows.Insert(to, window);

        // 移动档位时同步修正所有「按索引指向某一档」的机制参数，
        // 避免移动后按住不松上限 / 续接上限指向了别的判定。
        var mech = set.HoldMechanics;
        mech.OverholdJudge = RemapWindowIndex(mech.OverholdJudge, from, to);
        mech.ReboundMaxTier = RemapWindowIndex(mech.ReboundMaxTier, from, to);
        mech.OverholdThresholdTier = RemapWindowIndex(mech.OverholdThresholdTier, from, to);

        var range = set.Range;
        range.EarlyCutoffTier = RemapWindowIndex(range.EarlyCutoffTier, from, to);
        range.EarlyFallbackTier = RemapWindowIndex(range.EarlyFallbackTier, from, to);
        range.LateCutoffTier = RemapWindowIndex(range.LateCutoffTier, from, to);
        range.LateFallbackTier = RemapWindowIndex(range.LateFallbackTier, from, to);
        var tailRange = set.TailRange;
        tailRange.EarlyCutoffTier = RemapWindowIndex(tailRange.EarlyCutoffTier, from, to);
        tailRange.EarlyFallbackTier = RemapWindowIndex(tailRange.EarlyFallbackTier, from, to);
        tailRange.LateCutoffTier = RemapWindowIndex(tailRange.LateCutoffTier, from, to);
        tailRange.LateFallbackTier = RemapWindowIndex(tailRange.LateFallbackTier, from, to);

        for (int i = 0; i < set.Windows.Count; i++)
            set.Windows[i].IsWorst = i == set.Windows.Count - 1;

        // 手动上移 / 下移只改行顺序，不改窗口数值。
        // 需要恢复严格顺序时使用「自动排序」，这里不能调用 Normalize()，
        // 否则 normalize 会按相邻窗口强制改写 ms / 系数。
        return true;
    }

    /// <summary>
    /// 按判定值自动排序：绝对判定按 ms，BPM 关联判定按系数。
    /// 排序后保持每个窗口的数值不变，并按旧索引重映射所有引用档位的机制参数。
    /// </summary>
    public static void AutoSort(JudgeSet set)
    {
        if (set.Windows.Count < 2) return;

        var old = new List<JudgeWindow>(set.Windows);
        var ordered = set.BpmLinked
            ? old.Select((w, i) => (w, i)).OrderBy(x => x.w.LateCoef).ThenBy(x => x.w.EarlyCoef).ToList()
            : old.Select((w, i) => (w, i)).OrderBy(x => x.w.Late).ThenBy(x => Math.Abs(x.w.Early)).ToList();

        var map = new int[old.Count];
        for (int i = 0; i < ordered.Count; i++) map[ordered[i].i] = i;

        set.Windows.Clear();
        foreach (var (w, _) in ordered) set.Windows.Add(w);
        for (int i = 0; i < set.Windows.Count; i++)
            set.Windows[i].IsWorst = i == set.Windows.Count - 1;

        var mech = set.HoldMechanics;
        mech.OverholdJudge = RemapByMap(mech.OverholdJudge, map);
        mech.ReboundMaxTier = RemapByMap(mech.ReboundMaxTier, map);
        mech.OverholdThresholdTier = RemapByMap(mech.OverholdThresholdTier, map);

        var range = set.Range;
        range.EarlyCutoffTier = RemapByMap(range.EarlyCutoffTier, map);
        range.EarlyFallbackTier = RemapByMap(range.EarlyFallbackTier, map);
        range.LateCutoffTier = RemapByMap(range.LateCutoffTier, map);
        range.LateFallbackTier = RemapByMap(range.LateFallbackTier, map);
        var tailRange = set.TailRange;
        tailRange.EarlyCutoffTier = RemapByMap(tailRange.EarlyCutoffTier, map);
        tailRange.EarlyFallbackTier = RemapByMap(tailRange.EarlyFallbackTier, map);
        tailRange.LateCutoffTier = RemapByMap(tailRange.LateCutoffTier, map);
        tailRange.LateFallbackTier = RemapByMap(tailRange.LateFallbackTier, map);
    }

    private static int RemapByMap(int index, int[] map)
    {
        if (index < 0) return index;
        return index < map.Length ? map[index] : -1;
    }

    private static int RemapWindowIndex(int index, int from, int to)
    {
        // -1 是「手动」/「最差档」的哨兵值，不跟随移动。
        if (index < 0) return index;
        if (index == from) return to;
        if (from < to && index > from && index <= to) return index - 1;
        if (to < from && index >= to && index < from) return index + 1;
        return index;
    }

    private static int RemapForInsert(int index, int at)
        => index < 0 ? index : index >= at ? index + 1 : index;

    private static int RemapForRemove(int index, int removedAt)
    {
        if (index < 0) return index;
        if (index == removedAt) return -1;
        return index > removedAt ? index - 1 : index;
    }

    // ---------- 存取 ----------

    private sealed class StoreModel
    {
        public string Selected { get; set; } = "";
        public List<SetModel> Sets { get; set; } = new();
    }

    private sealed class SetModel
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";

        // ---- BPM 关联判定 ----
        public bool BpmLinked { get; set; }
        public double MinBpm { get; set; } = 60;
        public double MaxBpm { get; set; } = 600;
        /// <summary>0 = 自动按谱面 BPM；>0 = 固定 BPM（不受 Min/Max 限制）。</summary>
        public double FixedBpm { get; set; }
        public double ReferenceBpm { get; set; } = 120;

        public List<WindowModel> Windows { get; set; } = new();

        // ---- 可判定范围（偏早 / 偏晚） ----
        public int EarlyCutoffTier { get; set; } = -1;
        public int EarlyFallbackTier { get; set; } = -1;
        public int LateCutoffTier { get; set; } = -1;
        public int LateFallbackTier { get; set; } = -1;

        // ---- 面尾专用可判定范围 ----
        public int TailEarlyCutoffTier { get; set; } = -1;
        public int TailEarlyFallbackTier { get; set; } = -1;
        public int TailLateCutoffTier { get; set; } = -1;
        public int TailLateFallbackTier { get; set; } = -1;

        // ---- 结算评级 ----
        public List<GradeModel> Grades { get; set; } = new();

        /// <summary>多个候选 note 重叠时的判定优先级。</summary>
        public int Priority { get; set; }

        // ---- 每个判定集自带的长条判定机制 ----
        public int HoldMechanic { get; set; }
        public int TailPriority { get; set; } = (int)HoldTailPriority.NoteFirst;
        public double TailMultiplier { get; set; } = 1.5;
        public double HeadMultiplier { get; set; } = 1.0;
        public double CombinedMultiplier { get; set; } = 1.0;
        public bool LayerHeadEnabled { get; set; }
        public bool LayerTailEnabled { get; set; }
        public bool LayerCombinedEnabled { get; set; } = true;
        public double OverholdMissMs { get; set; } = 120;
        public int OverholdThresholdTier { get; set; } = -1;
        /// <summary>新版「按住不松直接判定」；旧存档没有该字段时回退到 OverholdCap。</summary>
        public int? OverholdJudge { get; set; }
        /// <summary>旧版字段，仅用于读取旧存档 / 兼容旧版本。</summary>
        public int OverholdCap { get; set; } = -1;
        public int ReboundMaxTier { get; set; } = 1;
        public double ReboundWindowMs { get; set; } = 200;
        public bool BreakForceMiss { get; set; }

        // ---- 断面身 / 头尾分开的连击相关开关 ----
        public bool BodyBreakBreaksCombo { get; set; }
        public bool ReboundCapsTail { get; set; } = true;
    }

    private sealed class WindowModel
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public double Early { get; set; }
        public double Late { get; set; }
        public double EarlyCoef { get; set; }
        public double LateCoef { get; set; }
        public double Weight { get; set; }
        public bool BreaksCombo { get; set; }
        public string ColorHex { get; set; } = "#ffffff";
        /// <summary>新格式颜色样式；旧存档没有该字段时回退到 ColorHex。</summary>
        public JudgeColorStyle? ColorStyle { get; set; }
    }

    private sealed class GradeModel
    {
        public string Name { get; set; } = "";
        public double MinAccuracy { get; set; }
        public bool RequiresFullCombo { get; set; }
        public string ColorHex { get; set; } = "#f2ede3";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Load()
    {
        Custom.Clear();

        try
        {
            string abs = ProjectSettings.GlobalizePath(StorePath);

            if (!File.Exists(abs)) return;
            var model = JsonSerializer.Deserialize<StoreModel>(File.ReadAllText(abs), JsonOptions);
            if (model == null) return;

            foreach (var sm in model.Sets)
            {
                var set = new JudgeSet
                {
                    Id = sm.Id,
                    Name = sm.Name,
                    IsBuiltin = false,
                    BpmLinked = sm.BpmLinked,
                    MinBpm = Math.Clamp(sm.MinBpm <= 0 ? 60 : sm.MinBpm, 1, 100000),
                    MaxBpm = Math.Clamp(sm.MaxBpm <= 0 ? 600 : sm.MaxBpm, 1, 100000),
                    FixedBpm = sm.FixedBpm > 0 ? Math.Clamp(sm.FixedBpm, 1, 1000000) : 0,
                    ReferenceBpm = sm.ReferenceBpm > 0 ? sm.ReferenceBpm : 120,
                    Range = new JudgeRange
                    {
                        EarlyCutoffTier = sm.EarlyCutoffTier,
                        EarlyFallbackTier = sm.EarlyFallbackTier,
                        LateCutoffTier = sm.LateCutoffTier,
                        LateFallbackTier = sm.LateFallbackTier,
                    },
                    TailRange = new JudgeRange
                    {
                        EarlyCutoffTier = sm.TailEarlyCutoffTier,
                        EarlyFallbackTier = sm.TailEarlyFallbackTier,
                        LateCutoffTier = sm.TailLateCutoffTier,
                        LateFallbackTier = sm.TailLateFallbackTier,
                    },
                    Grades = sm.Grades is { Count: > 0 }
                        ? new GradeSet
                        {
                            Rules = sm.Grades.Select(g => new GradeRule
                            {
                                Name = g.Name,
                                MinAccuracy = Math.Max(g.MinAccuracy, 0),
                                RequiresFullCombo = g.RequiresFullCombo,
                                ColorHex = g.ColorHex,
                            }).ToList(),
                        }
                        : GradeSet.Default(),
                    Priority = sm.Priority is >= 0 and <= 2
                        ? (NotePriority)sm.Priority
                        : NotePriority.Earliest,
                    HoldMechanics = new HoldMechanics
                    {
                        // 旧版的 0 = 旧「头尾结合」，现已统一迁移为头尾双重结合。
                        Kind = sm.HoldMechanic switch
                        {
                            0 => HoldMechanicKind.DoubleCombined,
                            >= 1 and <= 6 => (HoldMechanicKind)sm.HoldMechanic,
                            _ => HoldMechanicKind.DoubleCombined,
                        },
                        TailPriority = (HoldTailPriority)Math.Clamp(sm.TailPriority, 0, 1),
                        TailWindowMultiplier = Math.Clamp(sm.TailMultiplier, 0.5, 4.0),
                        HeadWindowMultiplier = Math.Clamp(sm.HeadMultiplier, 0.5, 4.0),
                        CombinedWindowMultiplier = Math.Clamp(sm.CombinedMultiplier, 0.5, 4.0),
                        LayerHeadEnabled = sm.LayerHeadEnabled,
                        LayerTailEnabled = sm.LayerTailEnabled,
                        LayerCombinedEnabled = sm.LayerCombinedEnabled,
                        OverholdMissMs = Math.Clamp(sm.OverholdMissMs, 0, 2000),
                        OverholdThresholdTier = sm.OverholdThresholdTier,
                        OverholdJudge = sm.OverholdJudge ?? sm.OverholdCap,
                        ReboundMaxTier = Math.Clamp(sm.ReboundMaxTier, 0, 20),
                        ReboundWindowMs = Math.Clamp(sm.ReboundWindowMs, 0, 2000),
                        BreakForceMiss = sm.BreakForceMiss,
                        BodyBreakBreaksCombo = sm.BodyBreakBreaksCombo,
                        ReboundCapsTail = sm.ReboundCapsTail,
                    },
                };

                foreach (var wm in sm.Windows)
                {
                    set.Windows.Add(new JudgeWindow
                    {
                        Id = wm.Id,
                        Name = wm.Name,
                        Early = wm.Early,
                        Late = wm.Late,
                        EarlyCoef = wm.EarlyCoef > 0 ? wm.EarlyCoef : Math.Abs(wm.Early) * (sm.ReferenceBpm > 0 ? sm.ReferenceBpm : 120),
                        LateCoef = wm.LateCoef > 0 ? wm.LateCoef : Math.Abs(wm.Late) * (sm.ReferenceBpm > 0 ? sm.ReferenceBpm : 120),
                        Weight = wm.Weight,
                        BreaksCombo = wm.BreaksCombo,
                        ColorStyle = wm.ColorStyle?.Clone() ?? JudgeColorStyle.Solid(wm.ColorHex),
                    });
                }

                // 老数据迁移：以前每档都有独立的「断连」勾选，最好档也能被勾上——
                // 那样每次命中（包括最好档）都会清零连击，最大连击永远是 0。
                // 最好档勾了断连的旧数据视为损坏，自动修成「只有最差档断连」，
                // 中间档的断连意图由新的「断连上限」继续承载。
                if (set.Windows.Count > 1 && set.Windows[0].BreaksCombo)
                {
                    for (int i = 0; i < set.Windows.Count - 1; i++)
                        set.Windows[i].BreaksCombo = false;
                }

                set.Normalize();
                Custom.Add(set);
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"判定集读取失败：{e.Message}");
        }
    }

    public static void Save()
    {
        try
        {
            var model = new StoreModel();

            foreach (var set in Custom)
            {
                var sm = new SetModel
                {
                    Id = set.Id,
                    Name = set.Name,
                    BpmLinked = set.BpmLinked,
                    MinBpm = set.MinBpm,
                    MaxBpm = set.MaxBpm,
                    FixedBpm = set.FixedBpm,
                    ReferenceBpm = set.ReferenceBpm,
                    EarlyCutoffTier = set.Range.EarlyCutoffTier,
                    EarlyFallbackTier = set.Range.EarlyFallbackTier,
                    LateCutoffTier = set.Range.LateCutoffTier,
                    LateFallbackTier = set.Range.LateFallbackTier,
                    TailEarlyCutoffTier = set.TailRange.EarlyCutoffTier,
                    TailEarlyFallbackTier = set.TailRange.EarlyFallbackTier,
                    TailLateCutoffTier = set.TailRange.LateCutoffTier,
                    TailLateFallbackTier = set.TailRange.LateFallbackTier,
                    Grades = set.Grades.Rules.Select(g => new GradeModel
                    {
                        Name = g.Name,
                        MinAccuracy = g.MinAccuracy,
                        RequiresFullCombo = g.RequiresFullCombo,
                        ColorHex = g.ColorHex,
                    }).ToList(),
                    Priority = (int)set.Priority,
                    HoldMechanic = (int)set.HoldMechanics.Kind,
                    TailPriority = (int)set.HoldMechanics.TailPriority,
                    TailMultiplier = set.HoldMechanics.TailWindowMultiplier,
                    HeadMultiplier = set.HoldMechanics.HeadWindowMultiplier,
                    CombinedMultiplier = set.HoldMechanics.CombinedWindowMultiplier,
                    LayerHeadEnabled = set.HoldMechanics.LayerHeadEnabled,
                    LayerTailEnabled = set.HoldMechanics.LayerTailEnabled,
                    LayerCombinedEnabled = set.HoldMechanics.LayerCombinedEnabled,
                    OverholdMissMs = set.HoldMechanics.OverholdMissMs,
                    OverholdThresholdTier = set.HoldMechanics.OverholdThresholdTier,
                    OverholdJudge = set.HoldMechanics.OverholdJudge,
                    // 旧字段同步写回，方便旧版本仍能读取「按住不松直接判定」。
                    OverholdCap = set.HoldMechanics.OverholdJudge,
                    ReboundMaxTier = set.HoldMechanics.ReboundMaxTier,
                    ReboundWindowMs = set.HoldMechanics.ReboundWindowMs,
                    BreakForceMiss = set.HoldMechanics.BreakForceMiss,
                    BodyBreakBreaksCombo = set.HoldMechanics.BodyBreakBreaksCombo,
                    ReboundCapsTail = set.HoldMechanics.ReboundCapsTail,
                };
                foreach (var w in set.Windows)
                {
                    sm.Windows.Add(new WindowModel
                    {
                        Id = w.Id,
                        Name = w.Name,
                        Early = w.Early,
                        Late = w.Late,
                        EarlyCoef = w.EarlyCoef,
                        LateCoef = w.LateCoef,
                        Weight = w.Weight,
                        BreaksCombo = w.BreaksCombo,
                        // 同时写旧字段，保证旧版本读取新存档时仍能拿到主颜色。
                        ColorHex = w.ColorStyle.PrimaryHex,
                        ColorStyle = w.ColorStyle.Clone(),
                    });
                }
                model.Sets.Add(sm);
            }

            string abs = ProjectSettings.GlobalizePath(StorePath);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            File.WriteAllText(abs, JsonSerializer.Serialize(model, JsonOptions));
            ChartDifficulty.Invalidate();
        }
        catch (Exception e)
        {
            GD.PushWarning($"判定集保存失败：{e.Message}");
        }
    }

    /// <summary>判定集里某档位的显示名（优先用本地化 key）。</summary>
    public static string DisplayNameOf(JudgeSet set, int index)
        => set.NameOf(index);

    public static string DescribeSummary(JudgeSet set)
    {
        if (set.Windows.Count == 0) return "";
        var worst = set.Windows[set.WorstIndex];
        return Loc.T("judge.summary", set.Windows.Count, $"{worst.Span:0.#}");
    }
}
