using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// osu!mania 难度算法（从 ppy/osu 的 ManiaDifficultyCalculator 移植，纯 C#）。
///
/// 结构与官方一致：
/// - 把每个音符包成 ManiaDifficultyHitObject（记录本列上一个音符的时间差、各列上一个音符）；
/// - Strain 技能分别维护「单列 Strain」和「整体 Strain」，按 400ms 分段取峰值；
/// - 最终 DifficultyValue 是各段峰值的加权和（权重 0.9 递减），再乘 0.018 得到星数。
///
/// 只用于本地显示，不追求与官方逐位完全一致（浮点误差极小）。
/// 输入音符时间是毫秒，rate 为谱面播放倍率（DT=1.5 / HT=0.75 等）。
/// </summary>
public static class ManiaStarRating
{
    private const double DifficultyMultiplier = 0.018;

    private const double IndividualDecayBase = 0.125;
    private const double OverallDecayBase = 0.30;

    private const double ReleaseThreshold = 30;
    private const double DefBiggerEpsilon = 1.0;

    /// <summary>计算 osu!mania 星数。notes 为空返回 0。</summary>
    public static double Compute(IReadOnlyList<ChartNote> notes, int keyCount, double rate)
    {
        if (notes == null || notes.Count == 0 || keyCount <= 0) return 0;
        if (rate <= 0) rate = 1.0;

        // ---- 排序（按四舍五入后的开始时间，稳定）----
        int n = notes.Count;
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int cmp = Math.Round(notes[a].Time).CompareTo(Math.Round(notes[b].Time));
            return cmp != 0 ? cmp : a.CompareTo(b);
        });

        // ---- 构建难度对象（官方从 i=1 开始，第一个音符只作为 previous）----
        var objects = new List<ManiaDiffObject>(n);
        var perColumn = new List<ManiaDiffObject>[keyCount];
        for (int c = 0; c < keyCount; c++) perColumn[c] = new List<ManiaDiffObject>();

        for (int i = 1; i < n; i++)
        {
            var cur = notes[order[i]];
            var last = notes[order[i - 1]];

            int column = Math.Clamp(cur.Column, 0, keyCount - 1);
            double start = cur.Time / rate;
            double endRaw = cur.IsHold && cur.EndTime > cur.Time ? cur.EndTime : cur.Time;
            double end = endRaw / rate;
            double delta = (cur.Time - last.Time) / rate;

            ManiaDiffObject? prevInColumn = perColumn[column].Count > 0
                ? perColumn[column][^1]
                : null;
            double columnStrainTime = prevInColumn != null ? start - prevInColumn.StartTime : start;

            var obj = new ManiaDiffObject
            {
                Index = objects.Count,
                Column = column,
                StartTime = start,
                EndTime = end,
                DeltaTime = delta,
                ColumnStrainTime = columnStrainTime,
                PreviousHitObjects = new ManiaDiffObject?[keyCount],
            };

            if (objects.Count > 0)
            {
                var prevNote = objects[^1];
                Array.Copy(prevNote.PreviousHitObjects, obj.PreviousHitObjects, keyCount);
                obj.PreviousHitObjects[prevNote.Column] = prevNote;
            }

            objects.Add(obj);
            perColumn[column].Add(obj);
        }

        if (objects.Count == 0) return 0;

        // ---- Strain 技能（StrainDecayBase = 1 ⇒ CurrentStrain 不额外衰减）----
        var individualStrains = new double[keyCount];
        double highestIndividualStrain = 0;
        double overallStrain = 1;

        const int sectionLength = 400;
        const double decayWeight = 0.9;
        double currentSectionPeak = 0;
        double currentSectionEnd = 0;
        var strainPeaks = new List<double>();

        foreach (var cur in objects)
        {
            if (cur.Index == 0)
                currentSectionEnd = Math.Ceiling(cur.StartTime / sectionLength) * sectionLength;

            while (cur.StartTime > currentSectionEnd)
            {
                strainPeaks.Add(currentSectionPeak);
                // StrainSkill.startNewSectionFrom → ManiaStrain.CalculateInitialStrain
                double offset = currentSectionEnd;
                double prevStart = objects[Math.Max(0, cur.Index - 1)].StartTime;
                double dt = offset - prevStart;
                currentSectionPeak =
                    ApplyDecay(highestIndividualStrain, dt, IndividualDecayBase) +
                    ApplyDecay(overallStrain, dt, OverallDecayBase);
                currentSectionEnd += sectionLength;
            }

            // Strain.StrainValueOf：更新单列 / 整体 strain，CurrentStrain 变为二者之和
            int col = cur.Column;
            individualStrains[col] = ApplyDecay(individualStrains[col], cur.ColumnStrainTime, IndividualDecayBase);
            individualStrains[col] += IndividualStrainEvaluator(cur);

            highestIndividualStrain = cur.DeltaTime <= 1
                ? Math.Max(highestIndividualStrain, individualStrains[col])
                : individualStrains[col];

            overallStrain = ApplyDecay(overallStrain, cur.DeltaTime, OverallDecayBase);
            overallStrain += OverallStrainEvaluator(cur);

            double currentStrain = highestIndividualStrain + overallStrain;
            currentSectionPeak = Math.Max(currentStrain, currentSectionPeak);
        }

        // ---- DifficultyValue：各段峰值降序加权求和 ----
        strainPeaks.Add(currentSectionPeak);
        var positive = new List<double>();
        foreach (var p in strainPeaks) if (p > 0) positive.Add(p);
        positive.Sort((a, b) => b.CompareTo(a));

        double difficulty = 0;
        double weight = 1;
        foreach (var strain in positive)
        {
            difficulty += strain * weight;
            weight *= decayWeight;
        }

        return difficulty * DifficultyMultiplier;
    }

    private static double ApplyDecay(double value, double deltaTime, double decayBase)
        => value * Math.Pow(decayBase, deltaTime / 1000.0);

    private static double Logistic(double x, double midpointOffset, double multiplier, double maxValue = 1)
        => maxValue / (1 + Math.Exp(multiplier * (midpointOffset - x)));

    private static bool DefinitelyBigger(double a, double b, double eps)
        => a - b > eps;

    /// <summary>IndividualStrainEvaluator：基础 2.0，若被别的长条包裹则为 1.25 倍。</summary>
    private static double IndividualStrainEvaluator(ManiaDiffObject cur)
    {
        double holdFactor = 1.0;
        foreach (var prev in cur.PreviousHitObjects)
        {
            if (prev == null) continue;
            if (DefinitelyBigger(prev.EndTime, cur.EndTime, DefBiggerEpsilon) &&
                DefinitelyBigger(cur.StartTime, prev.StartTime, DefBiggerEpsilon))
            {
                holdFactor = 1.25;
                break;
            }
        }
        return 2.0 * holdFactor;
    }

    /// <summary>OverallStrainEvaluator：重叠长条给 release 加成。</summary>
    private static double OverallStrainEvaluator(ManiaDiffObject cur)
    {
        double startTime = cur.StartTime;
        double endTime = cur.EndTime;
        bool isOverlapping = false;

        double closestEndTime = Math.Abs(endTime - startTime);
        double holdFactor = 1.0;
        double holdAddition = 0;

        foreach (var prev in cur.PreviousHitObjects)
        {
            if (prev == null) continue;

            isOverlapping |= DefinitelyBigger(prev.EndTime, startTime, DefBiggerEpsilon) &&
                             DefinitelyBigger(endTime, prev.EndTime, DefBiggerEpsilon) &&
                             DefinitelyBigger(startTime, prev.StartTime, DefBiggerEpsilon);

            if (DefinitelyBigger(prev.EndTime, endTime, DefBiggerEpsilon) &&
                DefinitelyBigger(startTime, prev.StartTime, DefBiggerEpsilon))
                holdFactor = 1.25;

            closestEndTime = Math.Min(closestEndTime, Math.Abs(endTime - prev.EndTime));
        }

        if (isOverlapping)
            holdAddition = Logistic(closestEndTime, ReleaseThreshold, 0.27);

        return (1 + holdAddition) * holdFactor;
    }

    private sealed class ManiaDiffObject
    {
        public int Index;
        public int Column;
        public double StartTime;
        public double EndTime;
        public double DeltaTime;
        public double ColumnStrainTime;
        public ManiaDiffObject?[] PreviousHitObjects = Array.Empty<ManiaDiffObject?>();
    }
}
