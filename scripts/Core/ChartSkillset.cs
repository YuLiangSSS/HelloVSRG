using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面技巧雷达分析（本地启发式实现，参考 Ez2Lazer 的 Sunny/Mina 双雷达布局）。
///
/// 说明：Ez2Lazer 的 Mina 是编译成 WASM 的 MinaCalc，无法直接移植其 C# 源码；
/// 这里用一套自洽的节奏/密度/长条启发式，得到两套 6 轴技巧值（RC 与 LN）与一个综合评分，
/// 用于本地展示，数值不追求与其逐位一致。
/// </summary>
public static class ChartSkillset
{
    public sealed class Result
    {
        /// <summary>RC（右脑/技巧）6 轴：Bracket, Jack, Burst, LnHold, LnRelease, Anchor。</summary>
        public double[] Rc = new double[6];

        /// <summary>LN（长条/耐力）6 轴：Stream, Jumpstream, Chordjack, Handstream, Jack, Stamina。</summary>
        public double[] Ln = new double[6];

        /// <summary>综合评分（约 0~12 量级）。</summary>
        public double Rating;

        public int Keys;
        public double Nps;
        public int NoteCount;
        public bool Valid;

        /// <summary>调试用原始指标：nps, peakNps, chordRatio, jackRatio, jackNps, holdRatio, anchor, releaseClusters。</summary>
        public double[] Raw = new double[8];
    }

    /// <summary>RC 轴标签 key（顺序与 Result.Rc 对应）。</summary>
    public static readonly string[] RcAxisKeys =
        { "skill.bracket", "skill.jack", "skill.burst", "skill.lnhold", "skill.lnrelease", "skill.anchor" };

    /// <summary>LN 轴标签 key（顺序与 Result.Ln 对应）。</summary>
    public static readonly string[] LnAxisKeys =
        { "skill.stream", "skill.jumpstream", "skill.chordjack", "skill.handstream", "skill.jack", "skill.stamina" };

    public static Result Compute(ChartInfo chart, GameMods mods)
    {
        var res = new Result();
        var notes0 = chart.Notes;
        if (notes0.Length < 2) return res;

        ChartNote[] notes = notes0;
        int keys = chart.KeyCount;
        try { notes = mods.Apply(chart, notes0, out keys); } catch { notes = notes0; keys = chart.KeyCount; }
        keys = Math.Max(1, keys);
        double rate = mods.Rate > 0 ? mods.Rate : 1.0;

        res.Keys = keys;
        res.NoteCount = notes.Length;

        var arr = new ChartNote[notes.Length];
        for (int i = 0; i < notes.Length; i++)
            arr[i] = new ChartNote { Time = notes[i].Time / rate, EndTime = notes[i].EndTime / rate, Column = notes[i].Column, Kind = notes[i].Kind, HitSound = notes[i].HitSound };
        Array.Sort(arr, (a, b) => a.Time.CompareTo(b.Time));

        double first = arr[0].Time;
        double last = 0;
        foreach (var n in arr) last = Math.Max(last, n.EndTime > n.Time ? n.EndTime : n.Time);
        double lengthSec = Math.Max(1.0, (last - first) / 1000.0);

        // 和弦分组
        var groupTimes = new List<double>();
        var groupSizes = new List<int>();
        int gi = 0;
        while (gi < arr.Length)
        {
            double t = arr[gi].Time;
            int cnt = 1, j = gi + 1;
            while (j < arr.Length && Math.Abs(arr[j].Time - t) <= 3.0) { cnt++; j++; }
            groupTimes.Add(t);
            groupSizes.Add(cnt);
            gi = j;
        }

        int multi = 0, two = 0, three = 0, totalNotes = 0;
        foreach (var s in groupSizes)
        {
            totalNotes += s;
            if (s >= 2) multi += s;
            if (s == 2) two += s;
            if (s >= 3) three += s;
        }
        double chordRatio = totalNotes == 0 ? 0 : multi / (double)totalNotes;
        double twoRatio = totalNotes == 0 ? 0 : two / (double)totalNotes;
        double threeRatio = totalNotes == 0 ? 0 : three / (double)totalNotes;

        double nps = arr.Length / lengthSec;
        res.Nps = nps;

        // 峰值 NPS（1 秒滑窗）
        double peakNps = 0;
        int left = 0;
        for (int right = 0; right < groupTimes.Count; right++)
        {
            while (groupTimes[right] - groupTimes[left] > 1000 && left < right) left++;
            int sum = 0;
            for (int k = left; k <= right; k++) sum += groupSizes[k];
            double span = Math.Max(300, groupTimes[right] - groupTimes[left]);
            peakNps = Math.Max(peakNps, sum / (span / 1000.0));
        }

        // Jack：同列快速重复
        var lastInCol = new Dictionary<int, double>();
        int pairs = 0, rapidJacks = 0;
        double jackSpeedSum = 0;
        foreach (var n in arr)
        {
            pairs++;
            if (lastInCol.TryGetValue(n.Column, out double prev))
            {
                double dt = n.Time - prev;
                if (dt < 260 && dt > 0) { rapidJacks++; jackSpeedSum += 1000.0 / dt; }
            }
            lastInCol[n.Column] = n.Time;
        }
        double jackRatio = pairs == 0 ? 0 : rapidJacks / (double)pairs;
        double jackNps = pairs == 0 ? 0 : jackSpeedSum / pairs / 4.0;

        // 锚点：单列在 400ms 内的高频使用
        double anchor = 0;
        foreach (var col in new HashSet<int>(Array.ConvertAll(arr, a => a.Column)))
        {
            int cl = 0;
            for (int r = 0; r < arr.Length; r++)
            {
                if (arr[r].Column != col) continue;
                while (arr[r].Time - arr[cl].Time > 400 && cl < r)
                {
                    cl++;
                    while (cl < r && arr[cl].Column != col) cl++;
                }
                if (arr[cl].Column == col) anchor = Math.Max(anchor, r - cl + 1);
            }
        }

        // 长条
        int holds = 0;
        double holdLenSum = 0;
        var releases = new List<double>();
        foreach (var n in arr)
        {
            if (n.IsHold && n.EndTime > n.Time)
            {
                holds++;
                holdLenSum += (n.EndTime - n.Time) / 1000.0;
                releases.Add(n.EndTime);
            }
        }
        double holdRatio = arr.Length == 0 ? 0 : holds / (double)arr.Length;
        double avgHoldSec = holds == 0 ? 0 : holdLenSum / holds;

        releases.Sort();
        int releaseClusters = 0;
        for (int i = 1; i < releases.Count; i++)
            if (releases[i] - releases[i - 1] < 60) releaseClusters++;

        // ---- 归一化工具：0..10 饱和 ----
        static double Sat(double x, double scale) => x <= 0 ? 0 : 10.0 * (1.0 - Math.Exp(-x / scale));

        res.Raw[0] = nps;
        res.Raw[1] = peakNps;
        res.Raw[2] = chordRatio;
        res.Raw[3] = jackRatio;
        res.Raw[4] = jackNps;
        res.Raw[5] = holdRatio;
        res.Raw[6] = anchor;
        res.Raw[7] = releaseClusters;

        // RC 轴: Bracket, Jack, Burst, LnHold, LnRelease, Anchor（已按实测谱面标定，避免全体饱和）
        double releaseDensity = holds > 0 ? releaseClusters / (double)holds : 0;
        res.Rc[0] = Sat(nps * (0.4 + chordRatio), 9.0);               // Bracket 权
        res.Rc[1] = Sat(jackRatio * 2.0 + jackNps * 0.8, 2.5);        // Jack 叠
        res.Rc[2] = Sat(peakNps * 0.18, 5.0);                         // Burst 爆发
        res.Rc[3] = Sat(holdRatio * 8.0, 3.0);                        // LnHold 长按
        res.Rc[4] = Sat(releaseDensity * 6.0 + holdRatio * 3.0, 2.5); // LnRelease 放手
        res.Rc[5] = Sat(anchor / 6.0, 2.0);                           // Anchor 锚点

        // LN 轴: Stream, Jumpstream, Chordjack, Handstream, Jack, Stamina
        res.Ln[0] = Sat(nps * (1.0 - chordRatio) * 0.6, 5.0);         // Stream 切
        res.Ln[1] = Sat(nps * chordRatio * 0.5, 6.0);                 // Jumpstream 滑切
        res.Ln[2] = Sat(jackRatio * chordRatio * 8.0, 2.0);           // Chordjack 大叠
        res.Ln[3] = Sat(nps * chordRatio * chordRatio * 0.9, 4.0);    // Handstream 多切
        res.Ln[4] = Sat(jackRatio * 2.0 + jackNps * 0.8, 2.5);        // Jack 叠
        res.Ln[5] = Sat(Math.Min(lengthSec / 120.0, 1.8) * (nps / 10.0), 2.0); // Stamina 耐力

        // ---- 综合评分：取两套轴的高次范数混合 ----
        double RcNorm = PNorm(res.Rc, 4);
        double LnNorm = PNorm(res.Ln, 4);
        double overall = 0.5 * RcNorm + 0.5 * LnNorm;
        res.Rating = Math.Round(overall, 2);
        res.Valid = true;
        return res;
    }

    private static double PNorm(double[] v, double p)
    {
        double s = 0;
        foreach (var x in v) s += Math.Pow(Math.Max(0, x), p);
        return Math.Pow(s / Math.Max(1, v.Length), 1.0 / p);
    }

    /// <summary>某套轴里最强的两个轴标签 key（用于 Rating 下方的技巧标签）。</summary>
    public static (string a, string b) TopTwo(double[] values, string[] keys)
    {
        int i0 = -1, i1 = -1;
        for (int i = 0; i < values.Length; i++)
        {
            if (i0 < 0 || values[i] > values[i0]) { i1 = i0; i0 = i; }
            else if (i1 < 0 || values[i] > values[i1]) i1 = i;
        }
        string a = i0 >= 0 ? keys[i0] : keys[0];
        string b = i1 >= 0 ? keys[i1] : keys[0];
        return (a, b);
    }
}
