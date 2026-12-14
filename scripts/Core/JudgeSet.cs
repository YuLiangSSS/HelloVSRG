using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HelloVSRG.Core;

/// <summary>同一个判定窗口内存在多个候选 note 时，按键应优先命中哪一个。</summary>
public enum NotePriority
{
    /// <summary>osu 风格：时间最早的 note 优先。</summary>
    Earliest = 0,

    /// <summary>raja 风格：距离当前按键时刻最近（绝对误差最小）的 note 优先。</summary>
    Duration = 1,

    /// <summary>LR2 风格：选择对分数最有利的判定（最佳判定档）的 note。</summary>
    Combo = 2,
}

/// <summary>
/// 一个判定档位。参考 YAVSRG 的设计：档位是一个有序数组，index 0 = 最好。
///
/// 窗口用「早/晚」两个值分开表示（early 为负数），这样能复刻 osu 那种
/// 「50 与 MISS 没有 late 窗口」之类的怪癖，也方便做非对称判定。
/// </summary>
public sealed class JudgeWindow
{
    /// <summary>档位内部标识，用于本地化与颜色区分（如 "perfect"）。</summary>
    public string Id = "judge";

    /// <summary>显示名（可被本地化覆盖）。</summary>
    public string Name = "";

    /// <summary>早窗口（毫秒，<= 0）。</summary>
    public double Early = -30;

    /// <summary>晚窗口（毫秒，>= 0）。</summary>
    public double Late = 30;

    /// <summary>该档位的准确率权重（0~1，允许负值做惩罚）。</summary>
    public double Weight = 1.0;

    /// <summary>命中该档位是否断连击。</summary>
    public bool BreaksCombo;

    /// <summary>该档位的颜色样式（纯色 / 未来渐变）。</summary>
    public JudgeColorStyle ColorStyle = JudgeColorStyle.Solid("#f2ede3");

    /// <summary>兼容旧代码 / 旧存档的单色入口。</summary>
    public string ColorHex
    {
        get => ColorStyle.PrimaryHex;
        set => ColorStyle = JudgeColorStyle.Solid(value);
    }

    public Color Color => ColorStyle.Primary;

    /// <summary>是否是最后一档（最差档 / Miss）。</summary>
    public bool IsWorst;

    /// <summary>
    /// BPM 关联判定时的「早系数」（大数）：实际早窗口(ms) = -EarlyCoef / BPM。
    /// 仅在该判定集为 BPM 关联时使用；绝对判定时忽略。
    /// </summary>
    public double EarlyCoef;

    /// <summary>BPM 关联判定时的「晚系数」（大数）：实际晚窗口(ms) = LateCoef / BPM。</summary>
    public double LateCoef;

    /// <summary>窗口总宽度（用于绘制色带与误差条归一化）。</summary>
    public double Span => Math.Max(Math.Abs(Early), Math.Abs(Late));

    public JudgeWindow Clone() => new()
    {
        Id = Id,
        Name = Name,
        Early = Early,
        Late = Late,
        Weight = Weight,
        BreaksCombo = BreaksCombo,
        ColorStyle = ColorStyle.Clone(),
        IsWorst = IsWorst,
        EarlyCoef = EarlyCoef,
        LateCoef = LateCoef,
    };

    /// <summary>偏移是否落在这个档位内。</summary>
    public bool Contains(double offsetMs)
        => offsetMs >= Early && offsetMs <= Late;
}

/// <summary>
/// 一整套判定规则。档位数量完全由数组长度决定，不设固定上限，
/// 因此可以做出 osu!mania 的 6 档、Quaver 的 6 档、DJMAX 的多档等任意体系。
/// 每个判定集还带自己的可判定范围（偏早/偏晚截止）与长条机制。
/// </summary>
public sealed class JudgeSet
{
    /// <summary>唯一标识（内置预设用固定 id，自定义用生成 id）。</summary>
    public string Id = "";

    public string Name = "";

    /// <summary>判定档位，index 0 = 最好，最后一个是最差（Miss）。</summary>
    public List<JudgeWindow> Windows = new();

    /// <summary>是否是内置预设（不可删除，但可以复制后改）。</summary>
    public bool IsBuiltin;

    /// <summary>来源谱面 OD（若是从谱面派生出来的）。</summary>
    public double SourceOd = -1;

    /// <summary>长条判定机制与参数（V1 头尾结合 / V2 头尾分开）。</summary>
    public HoldMechanics HoldMechanics = new();

    /// <summary>可判定范围：偏早 / 偏晚的截断档位与落判。</summary>
    public JudgeRange Range = new();

    /// <summary>面尾专用可判定范围：只作用于长条松手；-1 = 关闭（使用面尾窗口）。</summary>
    public JudgeRange TailRange = new();

    /// <summary>结算评级规则（SS/S/A/B/C/D 等，可按判定集自定义）。</summary>
    public GradeSet Grades = GradeSet.Default();

    /// <summary>多个候选 note 重叠时的判定优先级。</summary>
    public NotePriority Priority = NotePriority.Earliest;

    /// <summary>
    /// 是否「BPM 关联判定」（在创建判定集时确定，不能与绝对判定混用）。
    /// 为真时每个档位的实际窗口(ms) = 系数 / 该音符所在红线区间的 BPM。
    /// </summary>
    public bool BpmLinked;

    /// <summary>BPM 关联判定时用于换算的 BPM 下限（防止 BPM 过小导致窗口爆炸）。</summary>
    public double MinBpm = 60;

    /// <summary>BPM 关联判定时用于换算的 BPM 上限（防止 BPM 过大导致窗口趋近 0）。</summary>
    public double MaxBpm = 600;

    /// <summary>
    /// 固定 BPM（0 = 自动使用谱面 BPM）。大于 0 时直接按此 BPM 换算判定窗口，
    /// 不受 MinBpm / MaxBpm 限制。
    /// </summary>
    public double FixedBpm;

    /// <summary>显示/编辑时把系数换算成 ms 所用的参考 BPM（默认 120）。</summary>
    public double ReferenceBpm = 120;

    /// <summary>最差档的索引（通常是最后一位）。</summary>
    public int WorstIndex => Math.Max(0, Windows.Count - 1);

    /// <summary>最大判定窗口（用于「超过这个偏移就算 Miss」）。</summary>
    public double MaxWindow => Windows.Count == 0 ? 100 : Windows[WorstIndex].Span;

    public JudgeWindow Worst => Windows.Count == 0
        ? new JudgeWindow { Id = "miss", Name = "MISS", BreaksCombo = true, Weight = 0 }
        : Windows[WorstIndex];

    /// <summary>
    /// 偏移是否落在完整判定窗口内（以最差档的早/晚边界为准）。
    /// 用于过滤按键候选：窗口外的按下不应命中、也不应消费音符。
    /// </summary>
    public bool InJudgeWindow(double offsetMs)
    {
        if (Windows.Count == 0) return false;
        var worst = Windows[WorstIndex];
        return offsetMs >= worst.Early && offsetMs <= worst.Late;
    }

    /// <summary>
    /// 根据时间偏移判定档位：从好到差线性扫描，第一个包含该偏移的档位即结果。
    /// 都用「绝对值」比较，因此正负偏移对称的档位行为一致。
    /// </summary>
    public int Judge(double offsetMs)
    {
        for (int i = 0; i < Windows.Count; i++)
        {
            if (Windows[i].Contains(offsetMs)) return i;
        }

        return WorstIndex;
    }

    /// <summary>先按普通窗口判，再套用「可判定范围」的偏早/偏晚截止。</summary>
    public int JudgeWithRange(double offsetMs) => Range.ApplyToOffset(this, offsetMs, Judge(offsetMs));

    /// <summary>取档位显示名（缺省时回退到 Id 大写）。</summary>
    public string NameOf(int index)
    {
        if (index < 0 || index >= Windows.Count) return "?";
        var w = Windows[index];
        return w.Name.Length > 0 ? w.Name : w.Id.ToUpperInvariant();
    }

    public Color ColorOf(int index)
        => index >= 0 && index < Windows.Count ? Windows[index].ColorStyle.SampleAt(0f) : Colors.White;

    /// <summary>
    /// 断连上限（派生值）：「从最好档数起的档位索引」，该档及更差档命中即断连。
    /// - 最好档（index 0）永远不断连，所以上限最小是 1；
    /// - 最差档（Miss）永远断连；
    /// - 没有任何中间档勾断连时返回最差档索引（= 只有 Miss 断连）。
    /// </summary>
    public int ComboBreakCapIndex
    {
        get
        {
            int worst = WorstIndex;
            for (int i = 1; i < Windows.Count; i++)
            {
                if (Windows[i].BreaksCombo) return i;
            }
            return worst;
        }
    }

    /// <summary>设置断连上限：选中的档位及更差档全部标记断连，更好档全部取消（最好档永远不断连）。</summary>
    public void SetComboBreakCap(int capIndex)
    {
        int worst = WorstIndex;
        capIndex = Math.Clamp(capIndex, 1, worst);
        for (int i = 1; i < Windows.Count; i++)
            Windows[i].BreaksCombo = i >= capIndex;
    }

    /// <summary>该档位是否断连：最差档永远断连；其余按「断连上限」判定。</summary>
    public bool BreaksCombo(int index)
        => index < 0 || index >= Windows.Count || index == WorstIndex || index >= ComboBreakCapIndex;

    /// <summary>把 BPM 限制在判定的上下限内（防止 BPM 过小/过大让窗口失真）。</summary>
    public double ClampBpm(double bpm)
    {
        // 固定 BPM 优先，并且刻意不套用上下限：这是用户显式指定的换算值。
        if (FixedBpm > 0 && !double.IsNaN(FixedBpm) && !double.IsInfinity(FixedBpm))
            return FixedBpm;

        double refBpm = ReferenceBpm > 0 ? ReferenceBpm : 120.0;
        if (bpm <= 0 || double.IsNaN(bpm) || double.IsInfinity(bpm)) bpm = refBpm;

        double lo = Math.Max(1.0, Math.Min(MinBpm, MaxBpm));
        double hi = Math.Max(lo, Math.Max(MinBpm, MaxBpm));
        return Math.Clamp(bpm, lo, hi);
    }

    /// <summary>
    /// 按某个 BPM 把 BPM 关联判定「解析」成一份固定 ms 的判定集（BpmLinked=false）。
    /// 非 BPM 关联时直接返回自身。用于逐音符判定（每个音符用它所在红线的 BPM）。
    /// </summary>
    public JudgeSet ResolveForBpm(double bpm)
    {
        if (!BpmLinked) return this;

        double b = ClampBpm(bpm);
        var copy = Clone();
        copy.BpmLinked = false;
        foreach (var w in copy.Windows)
        {
            w.Early = -w.EarlyCoef / b;
            w.Late = w.LateCoef / b;
        }
        return copy;
    }

    /// <summary>某 BPM 下的最大窗口（ms）。</summary>
    public double MaxWindowAt(double bpm) => BpmLinked ? ResolveForBpm(bpm).MaxWindow : MaxWindow;

    /// <summary>把档位数组规整：排序窗口单调、标记最差档、补默认颜色。</summary>
    public void Normalize()
    {
        if (Windows.Count == 0) Windows.Add(JudgeDefaults.MakeMiss());

        if (BpmLinked)
        {
            // 系数（大数）必须从「最窄」到「最宽」单调递增；再把系数按参考 BPM 折算成 ms 供显示
            for (int i = 1; i < Windows.Count; i++)
            {
                var prev = Windows[i - 1];
                var cur = Windows[i];
                if (cur.LateCoef < prev.LateCoef) cur.LateCoef = prev.LateCoef;
                if (cur.EarlyCoef < prev.EarlyCoef) cur.EarlyCoef = prev.EarlyCoef;
            }

            double refBpm = ReferenceBpm > 0 ? ReferenceBpm : 120.0;
            foreach (var w in Windows)
            {
                w.Early = -w.EarlyCoef / refBpm;
                w.Late = w.LateCoef / refBpm;
            }
        }
        else
        {
            // 窗口必须从「最窄」到「最宽」单调递增，否则判定扫描会错乱
            for (int i = 1; i < Windows.Count; i++)
            {
                var prev = Windows[i - 1];
                var cur = Windows[i];

                // 晚窗口不能比上一档更窄
                if (cur.Late < prev.Late) cur.Late = prev.Late;
                // 早窗口要比上一档更早（更负）
                if (cur.Early > prev.Early) cur.Early = prev.Early;
            }
        }

        for (int i = 0; i < Windows.Count; i++)
        {
            var w = Windows[i];
            w.IsWorst = i == Windows.Count - 1;
            if (w.IsWorst)
            {
                w.BreaksCombo = true;
                w.Weight = Math.Min(w.Weight, 0);
            }
            if (w.Id.Length == 0) w.Id = $"j{i}";
        }

        Range.Normalize(Windows.Count);
        TailRange.Normalize(Windows.Count);
        HoldMechanics.EnsureLayerEnabled();
        Grades.Normalize();
    }

    public JudgeSet Clone()
    {
        var copy = new JudgeSet
        {
            Id = Id,
            Name = Name,
            IsBuiltin = IsBuiltin,
            SourceOd = SourceOd,
            BpmLinked = BpmLinked,
            MinBpm = MinBpm,
            MaxBpm = MaxBpm,
            FixedBpm = FixedBpm,
            ReferenceBpm = ReferenceBpm,
            HoldMechanics = HoldMechanics.Clone(),
            Range = Range.Clone(),
            TailRange = TailRange.Clone(),
            Grades = Grades.Clone(),
            Priority = Priority,
        };
        foreach (var w in Windows) copy.Windows.Add(w.Clone());
        return copy;
    }
}

/// <summary>内置判定集与 osu OD 换算。</summary>
public static class JudgeDefaults
{
    /// <summary>
    /// osu!mania 的 OD → 判定窗口。
    /// 与 osu 官方一致：osu 会把输入取整到 1ms，所以这里加 0.5ms 补偿边界。
    /// </summary>
    public static JudgeSet OsuMania(double od)
    {
        od = Math.Clamp(Math.Round(od, 1), 0, 10);

        static double Clip(double v) => Math.Floor(v) + 0.5;
        static double Great(double o) => Clip(64 - 3 * o);
        static double Good(double o) => Clip(97 - 3 * o);
        static double Ok(double o) => Clip(127 - 3 * o);
        static double Meh(double o) => Clip(151 - 3 * o);
        static double Miss(double o) => Clip(188 - 3 * o);

        var set = new JudgeSet
        {
            Id = $"osu_mania_od{od:0.0}".Replace('.', '_'),
            Name = $"osu!mania (OD {od:0.0})",
            SourceOd = od,
        };

        // osu! 的 300g 固定 16ms
        set.Windows.Add(new JudgeWindow
        {
            Id = "p300", Name = "MAX", ColorHex = "#f2ede3",
            Early = -16, Late = 16, Weight = 1.0,
        });

        // 注意：osu 的 50/MISS 晚窗口比早窗口短 1ms，这是原版行为，照搬
        double g = Great(od), gd = Good(od), ok = Ok(od), meh = Meh(od), ms = Miss(od);

        set.Windows.Add(new JudgeWindow
        {
            Id = "p300k", Name = "300", ColorHex = "#9dff9d",
            Early = -g, Late = g, Weight = 1.0,
        });
        set.Windows.Add(new JudgeWindow
        {
            Id = "p200", Name = "200", ColorHex = "#ffd166",
            Early = -gd, Late = gd, Weight = 2.0 / 3.0,
        });
        set.Windows.Add(new JudgeWindow
        {
            Id = "p100", Name = "100", ColorHex = "#ff9f6b",
            Early = -ok, Late = ok - 1, Weight = 1.0 / 3.0,
        });
        set.Windows.Add(new JudgeWindow
        {
            Id = "p50", Name = "50", ColorHex = "#c78bff",
            Early = -meh, Late = meh - 1, Weight = 1.0 / 6.0,
        });
        set.Windows.Add(new JudgeWindow
        {
            Id = "miss", Name = "MISS", ColorHex = "#ff6b6b",
            Early = -ms, Late = ms - 1, Weight = 0, BreaksCombo = true,
        });

        set.Normalize();
        return set;
    }

    /// <summary>
    /// osu!mania ScoreV2 模板：6 档（305 / 300 / 200 / 100 / 50 / 0），
    /// 面尾独立分判、尾窗口 ×1.5、普通 note 晚于 100 档直接 Miss，默认开启面身松开断连。
    /// </summary>
    public static JudgeSet ScoreV2(double od)
    {
        od = Math.Clamp(Math.Round(od, 2), 0, 10);

        static double Lerp(double a, double b, double t) => a + (b - a) * t;
        double max = od <= 5
            ? Lerp(22.4, 19.4, od / 5.0)
            : Lerp(19.4, 13.9, (od - 5.0) / 5.0);
        double w300 = 64 - 3 * od;
        double w200 = 97 - 3 * od;
        double w100 = 127 - 3 * od;
        double w50 = 151 - 3 * od;
        double wMiss = 188 - 3 * od;

        var set = new JudgeSet
        {
            Id = $"osu_scorev2_od{od:0.00}".Replace('.', '_'),
            Name = $"osu!mania ScoreV2 (OD {od:0.00})",
            SourceOd = od,
            Priority = NotePriority.Earliest,
            Range = new JudgeRange
            {
                // 普通 note：晚于 100 档仍未按下 -> Miss
                LateCutoffTier = 3,
                LateFallbackTier = 5,
            },
        };

        void Add(string id, string name, double early, double late, double weight, string color, bool breaks = false)
        {
            set.Windows.Add(new JudgeWindow
            {
                Id = id,
                Name = name,
                Early = early,
                Late = late,
                Weight = weight,
                ColorHex = color,
                BreaksCombo = breaks,
            });
        }

        Add("sv2_max", "305", -max, max, 1.0, "#f2ede3");
        Add("sv2_300", "300", -w300, w300, 300.0 / 305.0, "#9dff9d");
        Add("sv2_200", "200", -w200, w200, 200.0 / 305.0, "#ffd166");
        Add("sv2_100", "100", -w100, w100, 100.0 / 305.0, "#ff9f6b");
        Add("sv2_50", "50", -w50, w50, 50.0 / 305.0, "#c78bff");
        Add("sv2_miss", "0", -wMiss, wMiss, 0, "#ff6b6b", true);

        set.HoldMechanics.Kind = HoldMechanicKind.Separate;
        set.HoldMechanics.TailWindowMultiplier = 1.5;
        set.HoldMechanics.TailPriority = HoldTailPriority.NoteFirst;
        set.HoldMechanics.ReboundMaxTier = 4; // 50 档
        set.HoldMechanics.ReboundCapsTail = true;
        set.HoldMechanics.BodyBreakBreaksCombo = true; // 断面身立即断连
        set.HoldMechanics.OverholdThresholdTier = 3; // 100 档 × 1.5
        set.HoldMechanics.OverholdJudge = -1; // Miss
        set.HoldMechanics.OverholdMissMs = Math.Max(0, w100 * 1.5);

        set.Normalize();
        return set;
    }

    /// <summary>Etterna/Interlude 风格的 SC 判定（J4 附近），6 档。</summary>
    public static JudgeSet Sc(int judge = 4)
    {
        double scale = (10 - judge) / 6.0;
        double w45 = 45 * scale;
        double w90 = 90 * scale;
        double w135 = 135 * scale;
        double w180 = 180 * scale;

        var set = new JudgeSet { Id = $"sc_j{judge}", Name = $"SC J{judge}" };

        set.Windows.Add(new JudgeWindow { Id = "marv", Name = "MARV", ColorHex = "#f2ede3", Early = -w45 * 0.5, Late = w45 * 0.5, Weight = 1.0 });
        set.Windows.Add(new JudgeWindow { Id = "perf", Name = "PERF", ColorHex = "#9dff9d", Early = -w45, Late = w45, Weight = 0.9 });
        set.Windows.Add(new JudgeWindow { Id = "great", Name = "GREAT", ColorHex = "#ffd166", Early = -w90, Late = w90, Weight = 0.5 });
        set.Windows.Add(new JudgeWindow { Id = "good", Name = "GOOD", ColorHex = "#ff9f6b", Early = -w135, Late = w135, Weight = -0.5 });
        set.Windows.Add(new JudgeWindow { Id = "bad", Name = "BAD", ColorHex = "#c78bff", Early = -w180, Late = w180, Weight = -1.0 });
        set.Windows.Add(new JudgeWindow { Id = "miss", Name = "MISS", ColorHex = "#ff6b6b", Early = -w180 - 1, Late = w180 + 1, Weight = -2.0, BreaksCombo = true });

        set.Normalize();
        return set;
    }

    /// <summary>Quaver 风格，6 档。</summary>
    public static JudgeSet Quaver()
    {
        var set = new JudgeSet { Id = "quaver", Name = "Quaver" };

        set.Windows.Add(new JudgeWindow { Id = "marv", Name = "MARV", ColorHex = "#f2ede3", Early = -23, Late = 23, Weight = 1.0 });
        set.Windows.Add(new JudgeWindow { Id = "perf", Name = "PERF", ColorHex = "#9dff9d", Early = -43, Late = 43, Weight = 0.9825 });
        set.Windows.Add(new JudgeWindow { Id = "great", Name = "GREAT", ColorHex = "#ffd166", Early = -76, Late = 76, Weight = 0.65 });
        set.Windows.Add(new JudgeWindow { Id = "good", Name = "GOOD", ColorHex = "#ff9f6b", Early = -106, Late = 106, Weight = 0.25 });
        set.Windows.Add(new JudgeWindow { Id = "bad", Name = "BAD", ColorHex = "#c78bff", Early = -127, Late = 127, Weight = -1.0 });
        set.Windows.Add(new JudgeWindow { Id = "miss", Name = "MISS", ColorHex = "#ff6b6b", Early = -164, Late = 164, Weight = -0.5, BreaksCombo = true });

        set.Normalize();
        return set;
    }

    /// <summary>DJMAX 风格，档位较多（10 档），演示任意档数的能力。</summary>
    public static JudgeSet Djmax()
    {
        var set = new JudgeSet { Id = "djmax", Name = "DJMAX" };

        (string id, string name, double w, string color)[] rows =
        {
            ("j10", "MAX", 14, "#f2ede3"),
            ("j9", "9", 22, "#8ee8f5"),
            ("j8", "8", 30, "#9dff9d"),
            ("j7", "7", 40, "#b6ff9d"),
            ("j6", "6", 52, "#ffd166"),
            ("j5", "5", 66, "#ffc266"),
            ("j4", "4", 82, "#ff9f6b"),
            ("j3", "3", 100, "#c78bff"),
            ("j2", "2", 120, "#d8a8ff"),
            ("j1", "1", 145, "#ff8fb0"),
        };

        foreach (var (id, name, w, color) in rows)
        {
            double weight = Math.Max(0, 1.0 - (rows.Length - 1 - Array.FindIndex(rows, r => r.id == id)) * 0.08);
            set.Windows.Add(new JudgeWindow
            {
                Id = id, Name = name, ColorHex = color,
                Early = -w, Late = w, Weight = weight,
            });
        }

        set.Windows.Add(new JudgeWindow
        {
            Id = "miss", Name = "MISS", ColorHex = "#ff6b6b",
            Early = -175, Late = 175, Weight = 0, BreaksCombo = true,
        });

        set.Normalize();
        return set;
    }

    /// <summary>所有内置预设。osu 需要 OD，这里用 8.0 作为占位，实际会按谱面替换。</summary>
    public static List<JudgeSet> Builtins()
    {
        var list = new List<JudgeSet> { OsuMania(8.0), Sc(4), Quaver(), Djmax() };

        // 让内置预设的判定图为空（不再使用皮肤里的判定文字图片）
        foreach (var set in list) set.IsBuiltin = true;
        return list;
    }

    /// <summary>新建一个空判定档（供编辑器插入用）。</summary>
    public static JudgeWindow NewWindow(int index)
        => new()
        {
            Id = $"custom{index}",
            Name = $"J{index}",
            Early = -40,
            Late = 40,
            Weight = 0.5,
            ColorHex = "#9dff9d",
        };

    public static JudgeWindow MakeMiss()
        => new()
        {
            Id = "miss", Name = "MISS", Early = -160, Late = 160,
            Weight = 0, BreaksCombo = true, ColorHex = "#ff6b6b", IsWorst = true,
        };
}
