using System;

namespace HelloVSRG.Core;

/// <summary>谱面密度 / 结构数据的本地计算（KPS 曲线、米/面比例与单轨数量）。</summary>
public static class ChartDensity
{
    /// <summary>
    /// 计算整张谱的 KPS 折线（每秒音符数），按约 120 段自适应分桶。
    /// 返回 (每段 KPS, 总时长 ms)。
    /// </summary>
    public static (double[] kps, double lengthMs) Kps(ChartInfo chart, GameMods mods)
    {
        var notes0 = chart.Notes;
        if (notes0.Length == 0) return (Array.Empty<double>(), 0);

        ChartNote[] notes = notes0;
        int keys = chart.KeyCount;
        try { notes = mods.Apply(chart, notes0, out keys); } catch { notes = notes0; }
        double rate = mods.Rate > 0 ? mods.Rate : 1.0;
        if (notes.Length == 0) return (Array.Empty<double>(), 0);

        double first = double.MaxValue, last = double.MinValue;
        foreach (var n in notes)
        {
            double t = n.Time / rate;
            double e = (n.EndTime > n.Time ? n.EndTime : n.Time) / rate;
            if (t < first) first = t;
            if (e > last) last = e;
        }
        double lengthMs = Math.Max(500, last - first);

        int bins = Math.Clamp((int)Math.Ceiling(lengthMs / 1000.0), 1, 120);
        double binMs = lengthMs / bins;
        var counts = new int[bins];
        foreach (var n in notes)
        {
            double t = n.Time / rate;
            int b = Math.Clamp((int)((t - first) / binMs), 0, bins - 1);
            counts[b]++;
        }

        var kps = new double[bins];
        double binSec = binMs / 1000.0;
        for (int i = 0; i < bins; i++) kps[i] = counts[i] / binSec;
        return (kps, lengthMs);
    }

    /// <summary>按轨道统计米（普通音符）/ 面（长条）数量。</summary>
    public static (int[] rice, int[] noodle, int keys) RiceNoodle(ChartInfo chart, GameMods mods)
    {
        ChartNote[] notes = chart.Notes;
        int keys = Math.Max(1, chart.KeyCount);
        try { notes = mods.Apply(chart, notes, out int outKeys); keys = Math.Max(1, outKeys); }
        catch { notes = chart.Notes; keys = Math.Max(1, chart.KeyCount); }

        var rice = new int[keys];
        var noodle = new int[keys];
        foreach (var n in notes)
        {
            int c = n.Column;
            if (c < 0 || c >= keys) continue;
            if (n.IsHold && n.EndTime > n.Time) noodle[c]++;
            else rice[c]++;
        }
        return (rice, noodle, keys);
    }
}
