using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>一次换算的结果：准确率 / 最大连击 / 各档计数。</summary>
public readonly struct RecalcResult
{
    public readonly double Accuracy;
    public readonly int MaxCombo;
    public readonly int[] Counts;
    public readonly int NoteCount;
    public readonly bool Valid;

    public RecalcResult(double accuracy, int maxCombo, int[] counts, int noteCount, bool valid)
    {
        Accuracy = accuracy;
        MaxCombo = maxCombo;
        Counts = counts;
        NoteCount = noteCount;
        Valid = valid;
    }

    public static RecalcResult Invalid => new(0, 0, Array.Empty<int>(), 0, false);
}

/// <summary>
/// 判定换算引擎：把「逐音符判定原料」重新按某个判定集解释成档位，再聚合成成绩。
///
/// 设计要点（参考 YAVSRG 的判定切换）：
/// - 判定窗口只是对「时间误差」这一事实的再解释，误差本身不变，所以换判定集只是换尺子。
/// - 同一个判定集换算回来必须和原始成绩逐位一致：因此提供 <c>sameSet</c> 快捷路径，
///   直接复用当时记录的档位索引（避免长条机制等细节导致回算偏差）。
/// - 准确率/连击的聚合规则与游玩时（PlayScreen.AddJudgement）完全一致：
///   准确率 = 平均权重，断连档重置连击。
/// </summary>
public static class ScoreRecalc
{
    /// <summary>按指定判定集判断成绩是否曾经断连。</summary>
    public static bool BrokeCombo(IReadOnlyList<NoteVerdict> verdicts, JudgeSet set, bool sameSet)
    {
        if (verdicts == null || set == null || set.Windows.Count == 0) return false;

        foreach (var verdict in verdicts)
        {
            if (verdict.ComboReset)
            {
                var kind = set.HoldMechanics?.Kind ?? HoldMechanicKind.DoubleCombined;
                if (kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
                        or HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                    && set.HoldMechanics?.BodyBreakBreaksCombo == true)
                    return true;
                continue;
            }

            int judge = sameSet && verdict.Judge >= 0 && verdict.Judge < set.Windows.Count
                ? verdict.Judge
                : Math.Clamp(Rejudge(set, verdict), 0, set.Windows.Count - 1);
            if (ComboDelta(set, verdict, judge) < 0) return true;
        }

        return false;
    }

    /// <summary>
    /// 判断一条成绩在指定判定集下是否算全连。
    /// 优先用逐音符原料按该判定集的断连规则重算；旧成绩没有原料时，
    /// 回退到「没有命中任何断连档」的近似判断，避免只数 Miss 造成误判。
    /// </summary>
    public static bool IsFullCombo(ScoreRecord record, JudgeSet set)
    {
        if (record == null) return false;

        if (record.NoteVerdicts is { Count: > 0 } && set != null && set.Windows.Count > 0)
        {
            bool sameSet = string.Equals(set.Id, record.JudgeSetId, StringComparison.Ordinal);
            return !BrokeCombo(record.NoteVerdicts, set, sameSet);
        }

        if (record.BrokeCombo) return false;

        // 旧成绩：计数与判定集一一对应，任何断连档有命中都算断连。
        if (record.JudgeCounts is { Length: > 0 } counts && set != null)
        {
            int count = Math.Min(counts.Length, set.Windows.Count);
            for (int i = 0; i < count; i++)
                if (counts[i] > 0 && set.BreaksCombo(i)) return false;
        }
        else if (record.JudgeCounts is { Length: > 0 } legacyCounts && legacyCounts[^1] > 0)
        {
            return false;
        }

        return record.MaxCombo > 0 || record.NoteCount == 0;
    }

    /// <summary>按某个判定集重新判定一个音符，返回档位索引。（BPM 关联集会按该音符 BPM 解析窗口）</summary>
    public static int Rejudge(JudgeSet set, NoteVerdict v)
    {
        if (set == null || set.Windows.Count == 0) return 0;

        // BPM 关联判定：用该音符所在红线的 BPM 解析出实际 ms 窗口
        var js = set.BpmLinked ? set.ResolveForBpm(v.Bpm) : set;

        int worst = js.WorstIndex;

        // 没打到：目标判定集开了偏晚可判定范围时，按它的偏晚落判结算。
        if (!v.Hit)
            return js.Range.LateEnabled ? js.Range.LateFallbackIndex(worst) : worst;

        // 头尾分开：面头单独记录，按普通音符窗口判定
        if (v.SeparateHead) return js.JudgeWithRange(v.Head);

        if (!v.Hold)
            return js.JudgeWithRange(v.Head); // 单点：直接按窗口扫描（超出最大窗口自然落到最差档）

        // 长条：
        var mech = set.HoldMechanics;
        var kind = mech?.Kind ?? HoldMechanicKind.DoubleCombined;

        // 只判面头的机制：准确率只看面头（面尾/面身不参与准确率）
        if (kind is HoldMechanicKind.NoTailCombo or HoldMechanicKind.BodyNoCombo or HoldMechanicKind.HeadOnly)
            return js.JudgeWithRange(v.Head);

        // 断面身后没有续接：到面尾时刻已经按 Miss 结算，换算到会判面尾的机制仍是 Miss。
        if (v.BodyBroken && !v.Rebounded) return worst;

        // 头尾分开 / 断面身：按乘数扩窗 +（断手续接过时）按续接上限降级
        if (kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody && v.SeparateTail)
        {
            int judge = JudgeTailV2(js, mech!, v.Tail);
            judge = js.TailRange.ApplyToOffset(js, v.Tail, judge, mech?.TailWindowMultiplier ?? 1.0);
            // 断面身续接后的上限仍然适用。
            if (v.Rebounded && mech != null)
                judge = mech.CapRejoinedJudge(judge, js.WorstIndex);

            // 按住不松按目标判定集的「按住不松判定」直接重算（-1 = 最差档，即 Miss）。
            if (v.Overheld && mech != null)
                judge = mech.OverholdJudge < 0 ? js.WorstIndex : Math.Clamp(mech.OverholdJudge, 0, js.WorstIndex);

            return judge;
        }

        // 头尾结合 / 头尾双重结合：按住不松直接按目标判定集的「按住不松判定」重算。
        if (kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined)
        {
            if (v.Overheld && mech != null)
            {
                return mech.OverholdJudge < 0
                    ? js.WorstIndex
                    : Math.Clamp(mech.OverholdJudge, 0, js.WorstIndex);
            }

            // 新版头尾结合一律按合成均值判定；旧存档记录没有 CombinedMean 标记，
            // 继续走旧版的 dropped 规则，保证历史成绩换算不被抬高。
            int judge = v.CombinedMean && mech != null
                ? (kind == HoldMechanicKind.DoubleCombined
                    ? mech.JudgeDoubleCombined(js, v.Head, v.Tail)
                    : mech.JudgeCombined(js, v.Head, v.Tail))
                : JudgeHoldLegacy(js, v.Head, v.Tail, v.Dropped);
            judge = ApplyRangeToHoldJudge(js, v.Head, v.Tail, judge);
            judge = js.TailRange.ApplyToOffset(js, v.Tail, judge, mech?.TailWindowMultiplier ?? 1.0);
            // 断手续接过：受「断面身影响尾判上限」控制，最高只能拿到「面尾续接上限」档位。
            if (v.Rebounded && mech != null)
                judge = mech.CapRejoinedJudge(judge, js.WorstIndex);
            return judge;
        }

        return JudgeHold(js, v.Head, v.Tail, v.Dropped, v.Overheld, mech);
    }

    /// <summary>把头部的可判定范围限制套到长条判定上；面尾有自己的窗口和乘数，不套普通 note 的偏晚截止。</summary>
    public static int ApplyRangeToHoldJudge(JudgeSet set, double headDelta, double tailDelta, int judge)
    {
        judge = set.Range.ApplyToOffset(set, headDelta, judge);
        return judge;
    }

    /// <summary>
    /// 头尾结合的长条判定，与 PlayScreen 中的合成逻辑一致：
    /// 正常按到底取 |头| 与均值双重约束（面尾误差按乘数折算）。
    /// dropped / overheld 参数保留给旧记录与兼容路径；新结算的「头尾结合」
    /// 统一走 <see cref="HoldMechanics.JudgeCombined"/>，提前松手也按合成均值判定。
    /// </summary>
    public static int JudgeHold(JudgeSet set, double headDelta, double releaseDelta, bool dropped,
        bool overheld, HoldMechanics? mech = null)
    {
        var windows = set.Windows;
        int worst = set.WorstIndex;

        if (windows.Count == 0) return worst;

        double headAbs = Math.Abs(headDelta);
        double releaseAbs = Math.Abs(mech?.ScaleTailErrorForCombined(releaseDelta) ?? releaseDelta);

        if (overheld)
        {
            for (int i = 1; i < worst; i++)
                if (headAbs <= windows[i].Late) return i;
            return worst;
        }

        if (dropped)
        {
            if (windows.Count < 2) return worst;
            int fifty = Math.Max(0, worst - 1);
            double tailMult = mech?.TailWindowMultiplier ?? 1.0;
            double fiftyWindow = windows[fifty].Late * tailMult;
            if (releaseDelta < 0 && releaseAbs > fiftyWindow) return worst;
            return fifty;
        }

        if (mech != null)
            return mech.Kind == HoldMechanicKind.DoubleCombined
                ? mech.JudgeDoubleCombined(set, headDelta, releaseDelta)
                : mech.JudgeCombined(set, headDelta, releaseDelta);

        double mean = (releaseAbs + headAbs) * 0.5;
        for (int i = 0; i < windows.Count - 1; i++)
        {
            var w = windows[i];
            if (headAbs <= w.Late && mean <= w.Late) return i;
        }

        return worst;
    }

    /// <summary>
    /// 旧版头尾结合判定（没有 CombinedMean 标记的历史记录专用）：
    /// 不含面尾乘数，提前松手按「50 档 / Miss」规则处理。
    /// </summary>
    private static int JudgeHoldLegacy(JudgeSet set, double headDelta, double releaseDelta, bool dropped)
    {
        var windows = set.Windows;
        int worst = set.WorstIndex;

        if (windows.Count == 0) return worst;
        if (windows.Count < 3) return dropped ? worst : 0;

        double headAbs = Math.Abs(headDelta);
        double releaseAbs = Math.Abs(releaseDelta);

        if (dropped)
        {
            int fifty = Math.Max(0, worst - 1);
            if (releaseDelta < 0 && releaseAbs > windows[fifty].Late) return worst;
            return fifty;
        }

        double mean = (releaseAbs + headAbs) * 0.5;
        for (int i = 0; i < windows.Count - 1; i++)
        {
            var w = windows[i];
            if (headAbs <= w.Late && mean <= w.Late) return i;
        }

        return worst;
    }

    /// <summary>头尾分开机制的面尾判定（窗口 × 乘数），与 PlayScreen 一致。</summary>
    public static int JudgeTailV2(JudgeSet set, HoldMechanics mech, double releaseDelta)
    {
        double abs = Math.Abs(releaseDelta);
        double mult = mech?.TailWindowMultiplier ?? 1.0;
        for (int i = 0; i < set.Windows.Count - 1; i++)
        {
            var w = set.Windows[i];
            double scaled = (releaseDelta < 0 ? Math.Abs(w.Early) : w.Late) * mult;
            if (abs <= scaled) return i;
        }
        return set.WorstIndex;
    }

    public const int ComboBreak = -1;
    public const int ComboNone = 0;
    public const int ComboIncrement = 1;

    /// <summary>
    /// 一个音符对「连击」的贡献。与准确率解耦：
    /// - 普通单击 / 大多数长条机制：命中档断连则清零，否则 +1（连击按判定条数计：
    ///   头尾结合一根长条 = 1 条判定 = 1 连击；头尾分开 = 头尾两条 = 2 连击）；
    /// - <see cref="HoldMechanicKind.HeadOnly"/>：面身面尾无判定，只按面头；
    /// - <see cref="HoldMechanicKind.NoTailCombo"/>：完整按住 +1，中途松手断连；
    /// - <see cref="HoldMechanicKind.BodyNoCombo"/>：面身不加连击（成功按住连击不变），中途松手断连；
    /// - 「面身松开断连」开启时，断面身的长条按断连结算（即使断手后续接成功）。
    /// </summary>
    public static int ComboDelta(JudgeSet set, NoteVerdict v, int judge)
    {
        if (set == null) return ComboIncrement;

        bool headBreak = set.BreaksCombo(judge);

        if (!v.Hold)
            return headBreak ? ComboBreak : ComboIncrement;

        var mech = set.HoldMechanics;

        // 面身松开断连（与尾判上限分开设置）：断面身的长条按断连结算。
        // 如果断手瞬间已经记过 ComboReset 事件，这里就不再重复清零。
        if (v.BodyBroken && mech?.BodyBreakBreaksCombo == true && !v.BodyBreakComboHandled)
            return ComboBreak;

        var kind = mech?.Kind ?? HoldMechanicKind.DoubleCombined;
        switch (kind)
        {
            case HoldMechanicKind.HeadOnly:
                return headBreak ? ComboBreak : ComboIncrement;

            case HoldMechanicKind.NoTailCombo:
                return (headBreak || v.Dropped) ? ComboBreak : ComboIncrement;

            case HoldMechanicKind.BodyNoCombo:
                if (headBreak || v.Dropped) return ComboBreak;
                return ComboNone;

            default:
                return headBreak ? ComboBreak : ComboIncrement;
        }
    }

    /// <summary>
    /// 把一组逐音符判定原料聚合成准确率 / 最大连击 / 各档计数。
    /// <paramref name="sameSet"/> 为真时直接复用每条原料记录的原档位（保证原集换算无偏差）。
    /// </summary>
    public static RecalcResult Aggregate(IReadOnlyList<NoteVerdict> verdicts, JudgeSet set, bool sameSet)
    {
        if (set == null || set.Windows.Count == 0 || verdicts == null)
            return RecalcResult.Invalid;

        int count = set.Windows.Count;
        var counts = new int[count];
        int n = verdicts.Count;

        double accSum = 0;
        int accCount = 0;
        int combo = 0;
        int maxCombo = 0;

        for (int k = 0; k < n; k++)
        {
            var v = verdicts[k];

            // 只影响连击的事件（面身松开瞬间的断连）：不占用档位/准确率。
            // 是否真的断连取决于目标判定集的「面身松开断连」开关。
            if (v.ComboReset)
            {
                var resetKind = set.HoldMechanics?.Kind ?? HoldMechanicKind.DoubleCombined;
                if (resetKind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
                        or HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                    && set.HoldMechanics?.BodyBreakBreaksCombo == true)
                    combo = 0;
                continue;
            }

            int judge;
            if (sameSet && v.Judge >= 0 && v.Judge < count)
                judge = v.Judge;
            else
                judge = Mathf.Clamp(Rejudge(set, v), 0, count - 1);

            counts[judge]++;
            var w = set.Windows[judge];

            int cd = ComboDelta(set, v, judge);
            if (cd < 0) combo = 0;
            else if (cd > 0) combo++;
            // cd == 0：连击保持不变（面身不计连击的机制）
            if (combo > maxCombo) maxCombo = combo;

            accSum += w.Weight;
            accCount++;
        }

        double acc = accCount == 0 ? 0 : accSum / accCount;
        return new RecalcResult(acc, maxCombo, counts, n, true);
    }

    /// <summary>
    /// 换算一份成绩记录到指定判定集，返回一份「用于显示」的拷贝（不改原记录）。
    /// 若记录没有逐音符数据或判定集非法，原样返回。
    /// </summary>
    public static ScoreRecord Convert(ScoreRecord record, JudgeSet set)
    {
        if (record == null || set == null) return record!;
        if (!record.CanConvert || set.Windows.Count == 0) return record;

        bool sameSet = string.Equals(set.Id, record.JudgeSetId, StringComparison.Ordinal);
        var r = Aggregate(record.NoteVerdicts, set, sameSet);
        if (!r.Valid) return record;

        var copy = record.CloneForDisplay();
        copy.Accuracy = r.Accuracy;
        copy.MaxCombo = r.MaxCombo;
        copy.JudgeCounts = r.Counts;
        return copy;
    }

    /// <summary>
    /// 按当前「全局判定集」换算一份历史记录用于显示（选歌 / 统计的历史成绩）。
    /// 全局为「跟随谱面」时按记录自带的谱面 OD 解析。
    /// </summary>
    public static ScoreRecord ConvertToGlobal(ScoreRecord record)
    {
        if (record == null || !record.CanConvert) return record!;
        double od = record.ChartOd;
        var set = JudgeSets.Resolve(od);
        return Convert(record, set);
    }
}
