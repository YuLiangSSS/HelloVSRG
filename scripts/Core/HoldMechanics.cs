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
}

/// <summary>
/// 长条判定机制的参数。**每个判定集各有一份**（存在判定集里，不再是全局设置）。
///
/// 头尾分开的语义：
/// - 面头按普通音符判
/// - 面尾窗口 = 普通窗口 × TailWindowMultiplier（osu score v2 默认 1.5x），提前/延后松手都在窗口内判定
/// - 一直按着不松：超过「不松阈值」直接判为 OverholdJudge（默认 = Miss，也可选任意档位）
/// - 早于整个面尾窗口松手：先算 Miss；「补按窗口」内补按了，最多只能给到「补按档位」
///
/// 头尾结合的语义：
/// - 面尾也参与计算，用 TailMultiplier 放大面尾误差的权重影响
///   （乘数 &gt; 1 时面尾更「宽容」，因为它把面尾误差缩小后再参与均值）
/// </summary>
public sealed class HoldMechanics
{
    /// <summary>当前机制种类。</summary>
    public HoldMechanicKind Kind = HoldMechanicKind.Combined;

    /// <summary>
    /// 面尾窗口乘数。
    /// - 头尾分开：面尾窗口 = 普通窗口 × 这个值（osu 默认 1.5x）
    /// - 头尾结合：面尾误差先除以这个值，再与头误差取均值参与判定
    /// </summary>
    public double TailWindowMultiplier = 1.5;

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
    /// 「补按档位」：未到尾松手后如果补按了，最高只能判到这一档。
    /// 用「从最好档数起的索引」，0 = 最好档，1 = 倒第二档。
    /// </summary>
    public int ReboundMaxTier = 1;

    /// <summary>补按窗口（毫秒）：松手后多久之内补按算有效。</summary>
    public double ReboundWindowMs = 200;

    /// <summary>
    /// 断面身机制变色程度（0~1）：长条断手后变暗的比例。
    /// 0 = 不变色；默认 0.55（明显变灰但不消失）。
    /// </summary>
    public double BrokenBodyFade = 0.55;

    /// <summary>
    /// 断面身时是否直接强制判 Miss（当作提前尾判，整根立刻结算完毕）。
    /// 默认 false：断手后可续接，面尾时刻未接上才判 Miss。
    /// </summary>
    public bool BreakForceMiss;

    /// <summary>
    /// 面身松开（断面身 / 头尾分开下面尾窗口打开前松手）时是否立即断连。
    /// 与「影响尾判上限」互相独立：开了它，就算断手后续接成功、尾判拿到好档，连击也已经清零。
    /// 默认 false（断面身本身不断连，只有最终判定档位按断连规则结算）。
    /// </summary>
    public bool BodyBreakBreaksCombo;

    /// <summary>
    /// 面身松开后（断手续接 / 面尾时刻未接上）是否按「面尾续接上限」限制尾判档位。
    /// 关闭后续接不影响尾判，尾判按正常面尾窗口判。与「面身松开断连」互相独立。默认 true。
    /// </summary>
    public bool ReboundCapsTail = true;

    public HoldMechanics Clone() => new()
    {
        Kind = Kind,
        TailWindowMultiplier = TailWindowMultiplier,
        OverholdMissMs = OverholdMissMs,
        OverholdThresholdTier = OverholdThresholdTier,
        OverholdJudge = OverholdJudge,
        ReboundMaxTier = ReboundMaxTier,
        ReboundWindowMs = ReboundWindowMs,
        BrokenBodyFade = BrokenBodyFade,
        BreakForceMiss = BreakForceMiss,
        BodyBreakBreaksCombo = BodyBreakBreaksCombo,
        ReboundCapsTail = ReboundCapsTail,
    };

    /// <summary>
    /// 头尾结合时，面尾误差按乘数折算后的值（乘数 &gt; 1 表示面尾更宽容）。
    /// 展示用：让玩家看到实际参与计算的数值。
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

    /// <summary>解析当前配置下的按住不松阈值；判定集会按音符 BPM 传入实际窗口。</summary>
    public double EffectiveOverholdMs(JudgeSet set)
    {
        if (OverholdThresholdTier >= 0 && set.Windows.Count > OverholdThresholdTier)
            return Math.Max(0, set.Windows[OverholdThresholdTier].Late);
        return Math.Max(0, OverholdMissMs);
    }
}
