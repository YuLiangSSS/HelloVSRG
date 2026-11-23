using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>一次换算的结果：分数 / 准确率 / 最大连击 / 各档计数。</summary>
public readonly struct RecalcResult
{
    public readonly int Score;
    public readonly double Accuracy;
    public readonly int MaxCombo;
    public readonly int[] Counts;
    public readonly int NoteCount;
    public readonly bool Valid;

    public RecalcResult(int score, double accuracy, int maxCombo, int[] counts, int noteCount, bool valid)
    {
        Score = score;
        Accuracy = accuracy;
        MaxCombo = maxCombo;
        Counts = counts;
        NoteCount = noteCount;
        Valid = valid;
    }

    public static RecalcResult Invalid => new(0, 0, 0, Array.Empty<int>(), 0, false);
}

/// <summary>
/// 判定换算引擎：把「逐音符判定原料」重新按某个判定集解释成档位，再聚合成成绩。
///
/// 设计要点（参考 YAVSRG 的判定切换）：
/// - 判定窗口只是对「时间误差」这一事实的再解释，误差本身不变，所以换判定集只是换尺子。
/// - 同一个判定集换算回来必须和原始成绩逐位一致：因此提供 <c>sameSet</c> 快捷路径，
///   直接复用当时记录的档位索引（避免长条机制等细节导致回算偏差）。
/// - 分数/准确率/连击的聚合规则与游玩时（PlayScreen.AddJudgement）完全一致：
///   每档分数 = round(权重 × 单音满分)，准确率 = 平均权重，断连档重置连击。
/// </summary>
public static class ScoreRecalc
{
    /// <summary>按某个判定集重新判定一个音符，返回档位索引。（BPM 关联集会按该音符 BPM 解析窗口）</summary>
    public static int Rejudge(JudgeSet set, NoteVerdict v)
    {
        if (set == null || set.Windows.Count == 0) return 0;

        // BPM 关联判定：用该音符所在红线的 BPM 解析出实际 ms 窗口
        var js = set.BpmLinked ? set.ResolveForBpm(v.Bpm) : set;

        int worst = js.WorstIndex;

        // 没打到 -> 最差档
        if (!v.Hit) return worst;

        // 头尾分开：面头单独记录，按普通音符窗口判定
        if (v.SeparateHead) return js.Judge(v.Head);

        if (!v.Hold)
            return js.Judge(v.Head); // 单点：直接按窗口扫描（超出最大窗口自然落到最差档）

        // 长条：
        var mech = set.HoldMechanics;
        var kind = mech?.Kind ?? HoldMechanicKind.Combined;

        // 只判面头的机制：准确率只看面头（面尾/面身不参与准确率）
        if (kind is HoldMechanicKind.NoTailCombo or HoldMechanicKind.BodyNoCombo or HoldMechanicKind.HeadOnly)
            return js.Judge(v.Head);

        // 头尾分开 / 断面身：按乘数扩窗 +（断手续接过时）按续接上限降级
        if (kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody && v.SeparateTail)
        {
            int judge = JudgeTailV2(js, mech, v.Tail);
            // 「断面身影响尾判上限」开启（默认）时，续接后的尾判按上限降级
            if (v.Rebounded && (mech == null || mech.ReboundCapsTail))
                judge = Math.Max(judge, Math.Clamp(mech!.ReboundMaxTier, 0, js.WorstIndex));

            // 按住不松的结算按目标判定集的「按住不松判定上限」重算（-1 = 最差档，即 Miss）
            if (v.Overheld)
                judge = Math.Max(judge,
                    mech.OverholdCap < 0 ? js.WorstIndex : Math.Clamp(mech.OverholdCap, 0, js.WorstIndex));

            return judge;
        }

        // 头尾结合：按住不松按目标判定集的「按住不松判定上限」重算
        if (v.Overheld && kind == HoldMechanicKind.Combined && mech != null)
        {
            int judge = JudgeHold(js, v.Head, v.Tail, v.Dropped, v.Overheld);
            return Math.Max(judge,
                mech.OverholdCap < 0 ? js.WorstIndex : Math.Clamp(mech.OverholdCap, 0, js.WorstIndex));
        }

        return JudgeHold(js, v.Head, v.Tail, v.Dropped, v.Overheld);
    }

    /// <summary>
    /// 头尾结合的长条判定，与 PlayScreen 中的合成逻辑一致：
    /// 正常按到底取 |头| 与均值双重约束；提前松手二选一；按过头轻惩罚。
    /// </summary>
    public static int JudgeHold(JudgeSet set, double headDelta, double releaseDelta, bool dropped, bool overheld)
    {
        var windows = set.Windows;
        int worst = set.WorstIndex;

        if (windows.Count == 0) return worst;
        if (windows.Count < 3) return dropped || overheld ? worst : 0;

        double headAbs = Math.Abs(headDelta);
        double releaseAbs = Math.Abs(releaseDelta);

        if (overheld)
        {
            for (int i = 1; i < worst; i++)
                if (headAbs <= windows[i].Late) return i;
            return worst;
        }

        if (dropped)
        {
            int fifty = Math.Max(0, worst - 1);
            double fiftyWindow = windows[fifty].Late;
            if (releaseDelta < 0 && releaseAbs > fiftyWindow) return worst;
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

        // 面身松开断连（与尾判上限分开设置）：断面身的长条按断连结算
        if (v.BodyBroken && mech?.BodyBreakBreaksCombo == true)
            return ComboBreak;

        var kind = mech?.Kind ?? HoldMechanicKind.Combined;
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
    /// 把一组逐音符判定原料聚合成分数 / 准确率 / 最大连击 / 各档计数。
    /// <paramref name="sameSet"/> 为真时直接复用每条原料记录的原档位（保证原集换算无偏差）。
    ///
    /// 分数按判定集自带的 <see cref="JudgeSet.ScoreMode"/> 计算（默认 osu!lazer 风格百万分），
    /// 连击是否参与由 <see cref="Settings.ComboAffectsScore"/> 决定。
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
        double comboPortion = 0;

        double logCap = Math.Log(400.0, 4.0); // lazer: min(..., log(400, 4))

        for (int k = 0; k < n; k++)
        {
            var v = verdicts[k];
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

            // lazer 的 combo 部分：每条按「当前连击」的对数加权累加
            double comboAfter = Math.Max(1, combo);
            double factor = Math.Min(Math.Max(0.5, Math.Log(comboAfter, 4)), logCap);
            comboPortion += 300.0 * Math.Clamp(w.Weight, 0, 1) * factor;

            accSum += w.Weight;
            accCount++;
        }

        double acc = accCount == 0 ? 0 : accSum / accCount;

        // 满连击时的 combo 部分上限（用于归一化）
        double maxComboPortion = 0;
        for (int i = 1; i <= n; i++)
            maxComboPortion += 300.0 * Math.Min(Math.Max(0.5, Math.Log(i, 4)), logCap);

        double comboProgress = maxComboPortion > 0 ? Math.Clamp(comboPortion / maxComboPortion, 0, 1) : 0;

        int score = ComputeScoreValue(set, acc, comboProgress, Settings.ComboAffectsScore);
        return new RecalcResult(score, acc, maxCombo, counts, n, true);
    }

    /// <summary>
    /// 按判定集的分数算法把「准确率 + 连击进度」折算成 0~1,000,000 的分数。
    /// - OsuLazer：忠实复刻 osu!lazer mania 的 <c>150000·comboProgress + 850000·Acc^(2+2·Acc)</c>；
    ///   关闭「连击影响分数」时把 combo 部分并入准确率：<c>1,000,000·Acc^(2+2·Acc)</c>。
    /// - Custom（自研「精确分」）：更看重准确率，<c>1,000,000·Acc^2.5·(0.8 + 0.2·comboProgress)</c>。
    /// </summary>
    public static int ComputeScoreValue(JudgeSet set, double accuracy, double comboProgress, bool comboAffects)
    {
        double acc = Math.Clamp(accuracy, 0, 1);
        comboProgress = Math.Clamp(comboProgress, 0, 1);

        double v;
        if (set != null && set.ScoreMode == ScoreModeKind.Custom)
        {
            double a = Math.Pow(acc, 2.5);
            v = 1_000_000.0 * a * (comboAffects ? (0.8 + 0.2 * comboProgress) : 1.0);
        }
        else
        {
            double powAcc = Math.Pow(acc, 2.0 + 2.0 * acc);
            v = comboAffects
                ? 150000.0 * comboProgress + 850000.0 * powAcc
                : 1_000_000.0 * powAcc;
        }

        if (double.IsNaN(v) || v < 0) v = 0;
        return (int)Math.Round(Math.Clamp(v, 0, 1_000_000));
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
        copy.Score = r.Score;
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
