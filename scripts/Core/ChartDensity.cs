using System;

namespace HelloVSRG.Core;

/// <summary>谱面密度 / 结构数据的本地计算（KPS 曲线、米/面比例与单轨数量）。</summary>
public static class ChartDensity
{
    /// <summary>
    /// 计算整张谱的 KPS 折线（每秒音符数），按约 120 段自适应分桶。
    /// useSongLength = true 时时间轴对齐整首歌长度（音频长度优先），尾段没音符会显示 0；
    /// false 时只到最后一个音符结束位置，适合看谱面本身写到哪。
    /// 返回 (每段 KPS, 总时长 ms)。
    /// </summary>
    public static (double[] kps, double lengthMs) Kps(ChartInfo chart, GameMods mods,
        bool useSongLength = true)
    {
        var notes0 = chart.Notes;
        if (notes0.Length == 0) return (Array.Empty<double>(), 0);

        ChartNote[] notes = notes0;
        int keys = chart.KeyCount;
        try { notes = mods.Apply(chart, notes0, out keys); } catch { notes = notes0; }
        if (notes.Length == 0) return (Array.Empty<double>(), 0);

        // 谱面最后一颗音符的位置（用原始时间，不对齐倍率——倍率只改播放速度，不改密度在歌曲中的位置）
        double lastNote = 0;
        foreach (var n in notes)
        {
            double e = n.EndTime > n.Time ? n.EndTime : n.Time;
            if (e > lastNote) lastNote = e;
        }

        // 歌曲长度模式对齐音频；谱面长度模式只显示到最后一个音符。
        double totalMs = useSongLength && chart.AudioLength > 0
            ? chart.AudioLength * 1000.0
            : lastNote;
        totalMs = Math.Max(totalMs, lastNote);
        totalMs = Math.Max(totalMs, 1000.0);

        int bins = Math.Clamp((int)Math.Ceiling(totalMs / 1000.0), 1, 240);
        double binMs = totalMs / bins;
        var counts = new int[bins];
        foreach (var n in notes)
        {
            int b = Math.Clamp((int)(n.Time / binMs), 0, bins - 1);
            counts[b]++;
        }

        var kps = new double[bins];
        double binSec = binMs / 1000.0;
        for (int i = 0; i < bins; i++) kps[i] = counts[i] / binSec;
        return (kps, totalMs);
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
