using System;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面节拍信息（红线 beatLength），供 LN 转换类 Mod 使用。
/// 与 osu 的 <c>Beatmap.ControlPointInfo.TimingPointAt(t).BeatLength</c> 语义一致：
/// 返回 t 时刻生效的红线 beatLength（毫秒/拍）；没有红线时回退 500ms（120 BPM）。
/// </summary>
public sealed class ChartTiming
{
    private readonly double[] _times;
    private readonly double[] _beats;

    public static ChartTiming Empty { get; } = new(Array.Empty<double>(), Array.Empty<double>());

    private ChartTiming(double[] times, double[] beats)
    {
        _times = times;
        _beats = beats;
    }

    public bool HasTiming => _times.Length > 0;

    public static ChartTiming FromChart(ChartInfo chart)
    {
        if (chart.ChartPath.Length == 0) return Empty;

        var points = OsuParser.ParseBeatLengths(chart.ChartPath);
        if (points.Length == 0) return Empty;

        var times = new double[points.Length];
        var beats = new double[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            times[i] = points[i].Time;
            beats[i] = points[i].BeatLength;
        }
        return new ChartTiming(times, beats);
    }

    public double BeatLengthAt(double timeMs)
    {
        if (_times.Length == 0) return 500.0;

        int lo = 0, hi = _times.Length - 1, result = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_times[mid] <= timeMs)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return _beats[result];
    }
}
