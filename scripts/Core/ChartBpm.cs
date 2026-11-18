using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>歌曲里某个 BPM 占的时长与占比。</summary>
public readonly struct BpmShare
{
    public readonly double Bpm;
    public readonly double Seconds;
    public readonly double Fraction;

    public BpmShare(double bpm, double seconds, double fraction)
    {
        Bpm = bpm;
        Seconds = seconds;
        Fraction = fraction;
    }
}

/// <summary>一首谱面的 BPM 概览。</summary>
public sealed class ChartBpmInfo
{
    /// <summary>是否成功分析到谱面。</summary>
    public bool HasChart;

    /// <summary>主 BPM（在音符时域里占用时间最多的 BPM）。</summary>
    public double DominantBpm = 120;

    public double MinBpm = 120;
    public double MaxBpm = 120;

    /// <summary>各 BPM 按占用时长从多到少排序。</summary>
    public readonly List<BpmShare> Shares = new();

    public int DistinctCount => Shares.Count;
}

/// <summary>
/// 分析谱面的 BPM 红线段，算出「主 BPM」（音符时域里占用时间最多的那个）与各 BPM 占比。
/// 用于判定编辑器里按当前歌曲 BPM 实时预览判定窗口。
/// </summary>
public static class ChartBpm
{
    public static ChartBpmInfo Analyze(ChartInfo? chart)
    {
        var info = new ChartBpmInfo();
        if (chart == null || chart.ChartPath.Length == 0) return info;

        var notes = chart.Notes;

        double noteStart = double.MaxValue, noteEnd = double.MinValue;
        if (notes.Length > 0)
        {
            foreach (var n in notes)
            {
                noteStart = Math.Min(noteStart, n.Time);
                noteEnd = Math.Max(noteEnd, n.IsHold ? n.EndTime : n.Time);
            }
        }
        bool hasRange = notes.Length > 0 && noteEnd > noteStart;
        if (!hasRange)
        {
            noteStart = 0;
            noteEnd = 1;
        }

        var pts = OsuParser.ParseBeatLengths(chart.ChartPath);

        var byBpm = new Dictionary<double, double>();

        void Add(double bpm, double seconds)
        {
            if (seconds <= 0 || bpm <= 0 || double.IsNaN(bpm)) return;
            double key = Math.Round(bpm, 3);
            byBpm.TryGetValue(key, out double cur);
            byBpm[key] = cur + seconds;
        }

        if (pts.Length == 0)
        {
            Add(120, Math.Max(0.001, noteEnd - noteStart));
        }
        else
        {
            for (int i = 0; i < pts.Length; i++)
            {
                double segStart = pts[i].Time;
                double segEnd = i + 1 < pts.Length ? pts[i + 1].Time : Math.Max(noteEnd, segStart + 1);
                double a = Math.Max(segStart, noteStart);
                double b = Math.Min(segEnd, noteEnd);
                if (b <= a) continue;

                double bl = pts[i].BeatLength;
                if (bl <= 0) continue;
                Add(60000.0 / bl, b - a);
            }

            // 若没有任何段与音符区重叠（极端情况），退回第一根红线的 BPM
            if (byBpm.Count == 0 && pts.Length > 0 && pts[0].BeatLength > 0)
                Add(60000.0 / pts[0].BeatLength, Math.Max(0.001, noteEnd - noteStart));
        }

        if (byBpm.Count == 0) return info;

        double total = 0;
        foreach (var v in byBpm.Values) total += v;
        if (total <= 0) return info;

        var list = new List<BpmShare>(byBpm.Count);
        double minBpm = double.MaxValue, maxBpm = double.MinValue, dominant = 120, bestSeconds = -1;
        foreach (var pair in byBpm)
        {
            list.Add(new BpmShare(pair.Key, pair.Value, pair.Value / total));
            minBpm = Math.Min(minBpm, pair.Key);
            maxBpm = Math.Max(maxBpm, pair.Key);
            if (pair.Value > bestSeconds)
            {
                bestSeconds = pair.Value;
                dominant = pair.Key;
            }
        }

        list.Sort((x, y) => y.Seconds.CompareTo(x.Seconds));

        info.HasChart = true;
        info.DominantBpm = dominant;
        info.MinBpm = minBpm;
        info.MaxBpm = maxBpm;
        info.Shares.AddRange(list);
        return info;
    }
}
