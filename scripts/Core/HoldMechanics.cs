using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>
/// 长条（面）判定机制。参考 YAVSRG 的 HoldMechanics 可插拔设计。
/// </summary>
public enum HoldMechanicKind
{
    /// <summary>
    /// 头尾结合：头尾各自记误差，结算时取「|头| 与头尾加权均值」双重约束，
    /// 从好到差扫档。一个面只产生一条判定记录。
    /// 同时支持断面身续接、面身松开断连与面尾续接上限。
    /// </summary>
    Combined = 0,

    /// <summary>
    /// 头尾分开：面头按普通音符判定，面尾用「乘数」扩窗后再判。
    /// 一个面产生两条判定记录（头一条尾一条）。
    /// </summary>
    Separate = 1,

    /// <summary>
    /// 无尾判·计连击：只按面头判定准确率 / 分数（面尾不参与准确率）；
    /// 完整按住到尾部 → 连击 +1；中途松手就断连（连击清零）。
    /// 也就是「中间断了会断连、影响连击，但不影响准确率」。
    /// </summary>
    NoTailCombo = 2,

    /// <summary>
    /// 面身不计连击·只断连：只按面头判定准确率 / 分数；
    /// 哪怕完整按住，面身也不增加连击（连击保持不变）；
    /// 但中途松手会断连（连击清零）。面身只会断连、不会累加连击。
    /// </summary>
    BodyNoCombo = 3,

    /// <summary>
    /// 只判面头：只按面头这一下判定（准确率 / 分数 / 连击都等同一次普通单击）；
    /// 面身、面尾完全无判定——中途松手不影响任何结果（不断连、不影响准确率）。
    /// </summary>
    HeadOnly = 4,

    /// <summary>
    /// 断面身·可续接：按住中松手 = 断面身，长条变暗提示（可调）；
    /// 在面尾绝对时刻（0ms 误差）前接上可继续，面尾判定上限降到「面尾续接上限」；
    /// 到面尾绝对时刻仍未接上 → 直接判 Miss（不拖到最晚时刻，避免连崩）。
    /// </summary>
    BreakBody = 5,

    /// <summary>
    /// 头尾双重结合：面头机制、面尾机制、综合机制可分别开关。
    /// 每个开启的机制各算一条判定，最终取其中最差（最低）的一条；
    /// 全符合才能获得高判。
    /// </summary>
    DoubleCombined = 6,
}

/// <summary>
/// 面尾判定优先级：当同一列同时存在「等待续接的旧长条」与「可命中的新 note」时，
/// 按键事件先交给哪一方。TailFirst 用于复刻旧时代 Score v2 的连崩手感。
/// </summary>
public enum HoldTailPriority
{
    /// <summary>优先判定旧长条的尾判/续接（连崩风格）。</summary>
    TailFirst = 0,

    /// <summary>优先判定新 note（不连崩风格，默认）。</summary>
    NoteFirst = 1,
}

/// <summary>
/// 长条判定机制的参数。**每个判定集各有一份**（存在判定集里，不再是全局设置）。
///
/// 头尾分开的语义：
/// - 面头按普通音符判
/// - 面尾窗口 = 普通窗口 × TailWindowMultiplier（osu score v2 默认 1.5x），提前/延后松手都在窗口内判定
/// - 一直按着不松：超过「不松阈值」直接判为 OverholdJudge（默认 = Miss，也可选任意档位）
/// - 早于整个面尾窗口松手 = 断面身：面尾时刻前可续接，不续接判 Miss；
///   续接后的尾判受 ReboundMaxTier / ReboundCapsTail 限制
///
/// 头尾结合的语义：
/// - 面尾也参与计算，用 TailMultiplier 放大面尾误差的权重影响
///   （乘数 &gt; 1 时面尾更「宽容」，因为它把面尾误差缩小后再参与均值）
/// - 面尾窗口打开前松手会进入「断面身」状态，可以续接；
///   续接后的最终判定按 ReboundMaxTier / ReboundCapsTail 限制
/// - 断面身的瞬间可以按 BodyBreakBreaksCombo 立即断连
/// </summary>
public sealed class HoldMechanics
{
    /// <summary>当前机制种类（新的「头尾结合」即头尾双重结合判定）。</summary>
    public HoldMechanicKind Kind = HoldMechanicKind.DoubleCombined;

    /// <summary>面尾判定优先级：旧长条续接 vs 同列新 note，默认不连崩。</summary>
    public HoldTailPriority TailPriority = HoldTailPriority.NoteFirst;

    /// <summary>
    /// 面尾窗口乘数。
    /// - 头尾分开：面尾窗口 = 普通窗口 × 这个值（osu 默认 1.5x）
    /// - 头尾结合：面尾误差先除以这个值，再与头误差取均值参与判定
    /// </summary>
    public double TailWindowMultiplier = 1.5;

    /// <summary>头尾双重结合：面头机制的窗口乘数（越大越宽容）。</summary>
    public double HeadWindowMultiplier = 1.0;

    /// <summary>头尾双重结合：综合机制的窗口乘数（越大越宽容）。</summary>
    public double CombinedWindowMultiplier = 1.0;

    /// <summary>头尾双重结合：是否启用面头机制（默认关闭，只开综合机制）。</summary>
    public bool LayerHeadEnabled;

    /// <summary>头尾双重结合：是否启用面尾机制（默认关闭，只开综合机制）。</summary>
    public bool LayerTailEnabled;

    /// <summary>头尾双重结合：是否启用综合机制（默认开启）。</summary>
    public bool LayerCombinedEnabled = true;

    /// <summary>
    /// 「按住不松」手动阈值（毫秒）：仅当 <see cref="OverholdThresholdTier"/> = -1 时使用。
    /// 长条尾之后继续按住超过这个毫秒数就按 <see cref="OverholdJudge"/> 结算。
    /// </summary>
    public double OverholdMissMs = 120;

    /// <summary>
    /// 按住不松阈值选择的判定档位：
    /// -1 = 手动阈值（使用 <see cref="OverholdMissMs"/>）；0..N = 使用对应档位的晚窗口作为阈值。
    /// 用索引而不是固定 ms，改判定窗口或 BPM 关联判定时阈值会自动跟着档位走。
    /// </summary>
    public int OverholdThresholdTier = -1;

    /// <summary>
    /// 按住不松时直接结算到的判定（从最好档数起，0 = 最好档，越大越差）。
    /// -1 = Miss（最差档，默认）。超过阈值后不再看尾判，直接给这一档。
    /// </summary>
    public int OverholdJudge = -1;

    /// <summary>
    /// 「面尾续接上限」：断面身后在面尾时刻前重新接上，最终判定最高只能拿到这一档。
    /// 用「从最好档数起的索引」，0 = 最好档，1 = 第二档，依此类推。
    /// 头尾结合 / 头尾分开 / 断面身三种机制共用。
    /// </summary>
    public int ReboundMaxTier = 1;

    /// <summary>补按窗口（毫秒）：旧版「松手后补按」机制的遗留参数，现已不参与判定。</summary>
    public double ReboundWindowMs = 200;

    /// <summary>
    /// 断面身时是否直接强制判 Miss（当作提前尾判，整根立刻结算完毕）。
    /// 默认 false：断手后可续接，面尾时刻未接上才判 Miss。
    /// </summary>
    public bool BreakForceMiss;

    /// <summary>
    /// 面身松开（头尾结合 / 头尾分开 / 断面身下面尾窗口打开前松手）时是否立即断连。
    /// 与「影响尾判上限」互相独立：开了它，就算断手后续接成功、尾判拿到好档，连击也已经清零。
    /// 默认 false（断面身本身不断连，只有最终判定档位按断连规则结算）。
    /// </summary>
    public bool BodyBreakBreaksCombo;

    /// <summary>
    /// 面身松开后（断手续接 / 面尾时刻未接上）是否按「面尾续接上限」限制尾判档位。
    /// 关闭后续接不影响尾判，尾判按正常面尾窗口判。与「面身松开断连」互相独立。默认 true。
    /// 头尾结合 / 头尾分开 / 断面身三种机制共用。
    /// </summary>
    public bool ReboundCapsTail = true;

    public HoldMechanics Clone() => new()
    {
        Kind = Kind,
        TailPriority = TailPriority,
        TailWindowMultiplier = TailWindowMultiplier,
        HeadWindowMultiplier = HeadWindowMultiplier,
        CombinedWindowMultiplier = CombinedWindowMultiplier,
        LayerHeadEnabled = LayerHeadEnabled,
        LayerTailEnabled = LayerTailEnabled,
        LayerCombinedEnabled = LayerCombinedEnabled,
        OverholdMissMs = OverholdMissMs,
        OverholdThresholdTier = OverholdThresholdTier,
        OverholdJudge = OverholdJudge,
        ReboundMaxTier = ReboundMaxTier,
        ReboundWindowMs = ReboundWindowMs,
        BreakForceMiss = BreakForceMiss,
        BodyBreakBreaksCombo = BodyBreakBreaksCombo,
        ReboundCapsTail = ReboundCapsTail,
    };

    /// <summary>
    /// 头尾结合时，面尾误差按乘数折算后的值（乘数 &gt; 1 表示面尾更宽容）。
    /// 判定与界面说明共用同一套折算，保证显示数值就是实际参与计算的数值。
    /// </summary>
    public double ScaleTailErrorForCombined(double tailError)
    {
        double m = Math.Clamp(TailWindowMultiplier, 0.5, 4.0);
        return tailError / m;
    }

    /// <summary>头尾结合的合成均值（供判定与界面说明共用）。</summary>
    public double CombinedMean(double headError, double tailError)
    {
        double scaledTail = ScaleTailErrorForCombined(tailError);
        return (Math.Abs(headError) + Math.Abs(scaledTail)) * 0.5;
    }

    /// <summary>
    /// 头尾结合的核心判定：面头误差与「面尾误差 ÷ 乘数」的均值双重约束，
    /// 从最好档往差档扫。按住不松 / 续接上限由调用方另外处理。
    /// </summary>
    public int JudgeCombined(JudgeSet set, double headError, double tailError)
    {
        var windows = set.Windows;
        if (windows.Count == 0) return 0;

        int worst = set.WorstIndex;
        double headAbs = Math.Abs(headError);
        double mean = CombinedMean(headError, tailError);

        for (int i = 0; i < worst; i++)
        {
            var w = windows[i];
            // 头误差有正负，按对应方向的窗口比较；均值恒为非负，取该档较宽的一侧。
            double headLimit = headError < 0 ? Math.Abs(w.Early) : w.Late;
            double meanLimit = Math.Max(Math.Abs(w.Early), w.Late);
            if (headAbs <= headLimit && mean <= meanLimit) return i;
        }

        return worst;
    }

    /// <summary>按乘数扩窗后的单事件判定（面头机制 / 面尾机制共用）。</summary>
    private static int JudgeScaled(JudgeSet set, double error, double multiplier)
    {
        var windows = set.Windows;
        int worst = set.WorstIndex;
        double abs = Math.Abs(error);
        double m = Math.Clamp(multiplier, 0.5, 4.0);

        for (int i = 0; i < worst; i++)
        {
            var w = windows[i];
            double limit = (error < 0 ? Math.Abs(w.Early) : w.Late) * m;
            if (abs <= limit) return i;
        }

        return worst;
    }

    /// <summary>
    /// 头尾双重结合：面头、面尾、综合三条机制分别判定，取其中最差的一档。
    /// 未启用的机制不参与；至少启用一条，全部关闭时按 Miss 处理。
    /// </summary>
    public int JudgeDoubleCombined(JudgeSet set, double headError, double tailError)
    {
        int worst = set.WorstIndex;
        int result = -1;

        void Take(int judge)
        {
            result = result < 0 ? judge : Math.Max(result, judge);
        }

        if (LayerHeadEnabled)
            Take(JudgeScaled(set, headError, HeadWindowMultiplier));

        if (LayerTailEnabled)
            Take(JudgeScaled(set, tailError, TailWindowMultiplier));

        if (LayerCombinedEnabled)
        {
            double mean = (Math.Abs(headError) + Math.Abs(tailError)) * 0.5;
            mean /= Math.Clamp(CombinedWindowMultiplier, 0.5, 4.0);
            Take(JudgeMean(set, mean));
        }

        return result < 0 ? worst : result;
    }

    /// <summary>综合机制：给定已算好的误差均值，按窗口逐档比较；均值恒为非负。</summary>
    private static int JudgeMean(JudgeSet set, double mean)
    {
        int worst = set.WorstIndex;

        for (int i = 0; i < worst; i++)
        {
            var w = set.Windows[i];
            double meanLimit = Math.Max(Math.Abs(w.Early), w.Late);
            if (mean <= meanLimit) return i;
        }

        return worst;
    }

    /// <summary>
    /// 断手续接过后的判定上限：返回不优于「面尾续接上限」的档位。
    /// <see cref="ReboundCapsTail"/> 关闭时不降级。索引从最好档数起，越大越差。
    /// </summary>
    public int CapRejoinedJudge(int judge, int worstIndex)
    {
        if (!ReboundCapsTail) return judge;
        return Math.Max(judge, Math.Clamp(ReboundMaxTier, 0, worstIndex));
    }

    /// <summary>头尾双重结合至少保留一条机制；全关时强制打开综合机制。</summary>
    public void EnsureLayerEnabled()
    {
        if (Kind != HoldMechanicKind.DoubleCombined) return;
        if (!LayerHeadEnabled && !LayerTailEnabled && !LayerCombinedEnabled)
            LayerCombinedEnabled = true;
    }

    /// <summary>
    /// 解析当前配置下的按住不松阈值；选择档位时是面尾阈值，需乘面尾窗口乘数，
    /// 手动毫秒值保持原样。判定集会按音符 BPM 传入实际窗口。
    /// </summary>
    public double EffectiveOverholdMs(JudgeSet set)
    {
        if (OverholdThresholdTier >= 0 && set.Windows.Count > OverholdThresholdTier)
        {
            double mult = Math.Max(0.01, TailWindowMultiplier);
            return Math.Max(0, set.Windows[OverholdThresholdTier].Late * mult);
        }
        return Math.Max(0, OverholdMissMs);
    }
}
