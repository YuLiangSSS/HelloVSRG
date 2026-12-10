using System;

namespace HelloVSRG.Core;

/// <summary>
/// 可判定范围：玩家自选「偏早 / 偏晚」的判定截止档位与落判。
///
/// - 偏晚：到所选档位的晚窗口结束仍未按下（漏键）时，直接结算为所选落判。
/// - 偏早：按键早于所选档位的早窗口时，直接结算为所选落判。
///
/// 档位索引从最好档数起（0 = 最好，worst = Miss）。
/// 落判不能高于（好于）截止档位：选到 100 档时，只能落 100 / 50 / Miss。
/// </summary>
public sealed class JudgeRange
{
    /// <summary>偏早截止档位；-1 = 关闭（使用完整判定窗口）。</summary>
    public int EarlyCutoffTier = -1;

    /// <summary>偏早截止时的落判档位；-1 = Miss。有效时不得好于 EarlyCutoffTier。</summary>
    public int EarlyFallbackTier = -1;

    /// <summary>偏晚截止档位；-1 = 关闭（直到最后一个判定区间结束）。</summary>
    public int LateCutoffTier = -1;

    /// <summary>偏晚截止时的落判档位；-1 = Miss。有效时不得好于 LateCutoffTier。</summary>
    public int LateFallbackTier = -1;

    public bool EarlyEnabled => EarlyCutoffTier >= 0;
    public bool LateEnabled => LateCutoffTier >= 0;

    public JudgeRange Clone() => new()
    {
        EarlyCutoffTier = EarlyCutoffTier,
        EarlyFallbackTier = EarlyFallbackTier,
        LateCutoffTier = LateCutoffTier,
        LateFallbackTier = LateFallbackTier,
    };

    /// <summary>按当前档位数量规整索引，避免增删档位后指向越界。</summary>
    public void Normalize(int windowCount)
    {
        if (windowCount <= 0)
        {
            EarlyCutoffTier = LateCutoffTier = -1;
            EarlyFallbackTier = LateFallbackTier = -1;
            return;
        }

        int worst = windowCount - 1;

        if (EarlyCutoffTier >= windowCount) EarlyCutoffTier = -1;
        if (LateCutoffTier >= windowCount) LateCutoffTier = -1;

        if (EarlyEnabled)
            EarlyFallbackTier = NormalizeFallback(EarlyFallbackTier, EarlyCutoffTier, worst);
        else
            EarlyFallbackTier = -1;

        if (LateEnabled)
            LateFallbackTier = NormalizeFallback(LateFallbackTier, LateCutoffTier, worst);
        else
            LateFallbackTier = -1;
    }

    private static int NormalizeFallback(int fallback, int cutoff, int worst)
    {
        // 落判不能好于截止档位；-1 表示 Miss（最差档）。
        if (fallback < 0) return worst;
        return Math.Clamp(fallback, Math.Max(0, cutoff), worst);
    }

    public int EarlyFallbackIndex(int worst) => EarlyEnabled ? NormalizeFallback(EarlyFallbackTier, EarlyCutoffTier, worst) : worst;
    public int LateFallbackIndex(int worst) => LateEnabled ? NormalizeFallback(LateFallbackTier, LateCutoffTier, worst) : worst;

    /// <summary>
    /// 对一个已经算出的判定套用范围限制：
    /// 偏早按键 / 偏晚松手超出所选区间时，直接改用所选落判。
    /// windowScale 用于面尾：面尾窗口是普通窗口 × 面尾乘数。
    /// </summary>
    public int ApplyToOffset(JudgeSet set, double offsetMs, int judge, double windowScale = 1.0)
    {
        if (set.Windows.Count == 0) return judge;
        int worst = set.WorstIndex;
        double scale = Math.Max(0.01, windowScale);
        var maxWindow = set.Windows[worst];
        double maxEarly = maxWindow.Early * scale;
        double maxLate = maxWindow.Late * scale;

        // 只有落在完整判定窗口内的「按下」才会触发偏早落判。
        // 窗口外的偏移保持原判定（通常是 Miss），不能被落判抬高。
        if (EarlyEnabled && EarlyCutoffTier < set.Windows.Count && EarlyCutoffTier < set.WorstIndex)
        {
            var w = set.Windows[EarlyCutoffTier];
            if (offsetMs >= maxEarly && offsetMs < w.Early * scale)
                return EarlyFallbackIndex(worst);
        }

        if (LateEnabled && LateCutoffTier < set.Windows.Count && LateCutoffTier < set.WorstIndex)
        {
            var w = set.Windows[LateCutoffTier];
            if (offsetMs <= maxLate && offsetMs > w.Late * scale)
                return LateFallbackIndex(worst);
        }

        return judge;
    }

    /// <summary>偏晚截止的毫秒数：关闭 / 选到最差档时返回 +∞（不截断）。</summary>
    public double LateEdge(JudgeSet set, double windowScale = 1.0)
    {
        if (!LateEnabled || LateCutoffTier >= set.Windows.Count) return double.PositiveInfinity;
        if (LateCutoffTier == set.WorstIndex) return double.PositiveInfinity;
        return Math.Max(0, set.Windows[LateCutoffTier].Late * Math.Max(0.01, windowScale));
    }

    /// <summary>偏晚时，没有按键的 note 最晚在「音符时间 + 这个毫秒」结算；关闭时返回完整最大窗口。</summary>
    public double LateMissAt(JudgeSet set)
    {
        double edge = LateEdge(set);
        return double.IsPositiveInfinity(edge) ? set.MaxWindow : edge;
    }

    /// <summary>该偏移是否落在偏早 / 偏晚的截止区域（用于长条事件和提示）。</summary>
    public bool IsForced(JudgeSet set, double offsetMs)
    {
        if (set.Windows.Count == 0) return false;
        var maxWindow = set.Windows[set.WorstIndex];
        if (EarlyEnabled && EarlyCutoffTier < set.Windows.Count && EarlyCutoffTier < set.WorstIndex
            && offsetMs >= maxWindow.Early
            && offsetMs < set.Windows[EarlyCutoffTier].Early) return true;
        if (LateEnabled && LateCutoffTier < set.Windows.Count && LateCutoffTier < set.WorstIndex
            && offsetMs <= maxWindow.Late
            && offsetMs > set.Windows[LateCutoffTier].Late) return true;
        return false;
    }
}
