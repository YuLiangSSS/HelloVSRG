using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// LN 类 Mod 的公共算法（忠实移植 Ez2Lazer 的 ManiaModYuModHelper）。
/// 只把 ManiaHitObject 换成 ChartNote、把 beatLength 查询换成委托，算法与调用顺序保持一致。
/// </summary>
public static class LnModHelpers
{
    public static double RandDistribution(Random rng, double u, double d)
    {
        if (d <= 0) return u;
        double u1 = rng.NextDouble();
        double u2 = rng.NextDouble();
        double z = Math.Sqrt(-2 * Math.Log(u1)) * Math.Sin(2 * Math.PI * u2);
        return u + d * z;
    }

    public static double TimeRound(double timeDivide, double num)
    {
        double remainder = num % timeDivide;
        if (remainder < timeDivide / 2) return num - remainder;
        return num + timeDivide - remainder;
    }

    public static double GetDurationByDistribution(Random rng, Func<double, double> beatLengthAt, double startTime,
        double limitDuration, double mu, double sigmaDivisor, int divide, double error,
        int divide2 = -1, double mu2 = -2, double mu1Dmu2 = -1)
    {
        double beatLength = beatLengthAt(startTime);
        double timeDivide = beatLength / divide;
        bool flag = true;
        double sigma = timeDivide / sigmaDivisor;
        int timenum = (int)Math.Round(limitDuration / timeDivide, 0);
        double duration = TimeRound(timeDivide, RandDistribution(rng, limitDuration * mu / 100, sigma));

        if (mu1Dmu2 != -1)
        {
            if (rng.Next(100) >= mu1Dmu2)
            {
                timeDivide = beatLength / divide2;
                sigma = timeDivide / sigmaDivisor;
                timenum = (int)Math.Round(limitDuration / timeDivide, 0);
                duration = TimeRound(timeDivide, RandDistribution(rng, limitDuration * mu2 / 100, sigma));
            }
        }

        if (mu == -1)
        {
            if (timenum < 1)
                duration = timeDivide;
            else
            {
                int rdtime = rng.Next(1, timenum);
                duration = rdtime * timeDivide;
                duration = TimeRound(timeDivide, duration);
            }
        }

        if (duration > limitDuration - timeDivide)
        {
            duration = limitDuration - timeDivide;
            duration = TimeRound(timeDivide, duration);
        }

        if (duration <= timeDivide) duration = timeDivide;
        if (duration >= limitDuration - error) flag = false;

        return flag ? duration : double.NaN;
    }

    /// <summary>把一列音符按分布转成 tap/LN，返回保留的原始 LN 列表。</summary>
    public static List<ChartNote> Transform(Random rng, double mu, double sigmaDivisor, int divide, int percentage,
        double error, bool originalLN, List<ChartNote> newObjects, List<ChartNote> column,
        Func<double, double> beatLengthAt, int divide2 = -1, double mu2 = -2, double mu1Dmu2 = -1)
    {
        var originalLNObjects = new List<ChartNote>();
        var locs = column.OrderBy(n => n.Time).ToList();

        for (int i = 0; i < locs.Count - 1; i++)
        {
            double fullDuration = locs[i + 1].Time - locs[i].Time;
            double duration = GetDurationByDistribution(rng, beatLengthAt, locs[i].Time, fullDuration, mu, sigmaDivisor, divide, error, divide2, mu2, mu1Dmu2);

            if (originalLN && ModNoteUtil.IsHold(locs[i]))
            {
                newObjects.Add(locs[i]);
                originalLNObjects.Add(locs[i]);
            }
            else if (rng.Next(100) < percentage && !double.IsNaN(duration))
                newObjects.Add(ModNoteUtil.Hold(locs[i].Time, locs[i].Time + duration, locs[i].Column));
            else
                newObjects.Add(ModNoteUtil.Tap(locs[i].Time, locs[i].Column));
        }

        var last = locs[^1];
        if (Math.Abs(last.Time - ModNoteUtil.EndTime(last)) <= error || rng.Next(100) >= percentage)
            newObjects.Add(ModNoteUtil.Tap(last.Time, last.Column));
        else
            newObjects.Add(ModNoteUtil.Hold(last.Time, ModNoteUtil.EndTime(last), last.Column));

        return originalLNObjects;
    }

    public static void AddOriginalNoteByColumn(List<ChartNote> newObjects, List<ChartNote> column)
        => newObjects.AddRange(column.OrderBy(n => n.Time));

    public static double BeatLengthAt(ModContext ctx, double time) => ctx.BeatLengthAt(time);

    /// <summary>移植 AfterTransform：按列随机保留 LN、其余转 tap；再按 lineSpacing 交替。</summary>
    public static List<ChartNote> AfterTransform(List<ChartNote> afterObjects, List<ChartNote> originalObjects,
        Random rng, bool originalLN, int gap, int transformColumnNum, double limitDuration,
        int lineSpacing, bool invertSpacing, int keyCount)
    {
        var originalSet = new HashSet<(double, double, int)>();
        foreach (var n in originalObjects) originalSet.Add((n.Time, ModNoteUtil.EndTime(n), n.Column));

        var result = new List<ChartNote>();
        var randomColumns = new List<int>();
        int cols = transformColumnNum <= 0 ? keyCount : Math.Min(transformColumnNum, keyCount);
        SelectRandomColumns(rng, keyCount, Math.Max(1, cols), randomColumns);

        int maxGap = gap;

        foreach (var group in afterObjects.GroupBy(n => n.Time).OrderBy(g => g.Key))
        {
            foreach (var note in group)
            {
                bool isOriginal = originalSet.Contains((note.Time, ModNoteUtil.EndTime(note), note.Column));
                if (isOriginal && originalLN) result.Add(note);
                else if (randomColumns.Contains(note.Column) && ModNoteUtil.IsHold(note)
                         && ((limitDuration > 0 && ModNoteUtil.EndTime(note) - note.Time <= limitDuration * 1000) || limitDuration == 0))
                    result.Add(note);
                else
                    result.Add(ModNoteUtil.Tap(note.Time, note.Column));
            }

            gap--;
            if (gap == 0)
            {
                SelectRandomColumns(rng, keyCount, Math.Max(1, cols), randomColumns);
                gap = maxGap;
            }
        }

        int maxSpacing = lineSpacing;
        if (maxSpacing > 0)
        {
            var ordered = result.OrderBy(n => n.Time).ToList();
            result = new List<ChartNote>();

            foreach (var group in ordered.GroupBy(n => n.Time).OrderBy(g => g.Key))
            {
                foreach (var note in group)
                {
                    bool isOriginal = originalSet.Contains((note.Time, ModNoteUtil.EndTime(note), note.Column));
                    if (isOriginal && originalLN) { result.Add(note); continue; }

                    if (invertSpacing)
                    {
                        if (lineSpacing > 0) result.Add(note);
                        else result.Add(ModNoteUtil.Tap(note.Time, note.Column));
                    }
                    else
                    {
                        if (lineSpacing > 0) result.Add(ModNoteUtil.Tap(note.Time, note.Column));
                        else result.Add(note);
                    }
                }

                lineSpacing--;
                if (lineSpacing < 0) lineSpacing = maxSpacing;
            }
        }

        return result.OrderBy(n => n.Time).ToList();
    }

    /// <summary>与 ManiaModYuModHelper.SelectRandomColumns 等价的随机取列（调用顺序一致）。</summary>
    public static void SelectRandomColumns(Random rng, int columns, int times, List<int> destination)
    {
        destination.Clear();
        if (times <= 0) return;
        if (times > columns) times = columns;

        var pool = new List<int>(columns);
        for (int i = 0; i < columns; i++) pool.Add(i);

        for (int taken = 0; taken < times; taken++)
        {
            int index = rng.Next(pool.Count);
            destination.Add(pool[index]);
            pool.RemoveAt(index);
        }
    }
}
