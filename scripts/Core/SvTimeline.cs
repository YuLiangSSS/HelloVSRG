using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// osu TimingPoints 计算出的「实际下落速度」变更点。
/// Multiplier 已包含 BPM 与 SV 的综合效果（1.0 = 谱面第一条红线的速度）。
/// </summary>
public struct ScrollPoint
{
    /// <summary>生效时间（毫秒）。</summary>
    public double Time;

    /// <summary>综合滚动速度倍率（BPM × SV，1.0 = 基准速度）。</summary>
    public double Multiplier;

    public ScrollPoint(double time, double multiplier)
    {
        Time = time;
        Multiplier = multiplier;
    }
}

/// <summary>
/// 滚动速度时间轴。把谱面的速度变更点整理成分段常量函数，并提供：
/// - <see cref="MultiplierAt"/>：某时刻的滚动速度倍率（BPM × SV）
/// - <see cref="IntegralAt"/>：0 到 t 的速度积分（即「视觉滚动距离」的基准）
/// - <see cref="Distance"/>：两时刻之间的视觉滚动距离
///
/// 渲染时音符的屏幕位置用 Distance 而不是纯时间差，这样 BPM / SV 变速才会真正体现在下落速度上，
/// 而判定仍然完全按时间，手感不受影响。
/// </summary>
public sealed class SvTimeline
{
    private readonly List<double> _times = new(8);
    private readonly List<double> _mult = new(8);
    private readonly List<double> _cum = new(8);

    /// <summary>无 SV 的平直时间轴（所有时刻倍率 1.0）。</summary>
    public static SvTimeline Flat { get; } = CreateFlat();

    private SvTimeline()
    {
        _times.Add(0);
        _mult.Add(1);
        _cum.Add(0);
    }

    private static SvTimeline CreateFlat() => new();

    /// <summary>是否有任何非 1.0 的 SV 段。</summary>
    public bool HasVariation
    {
        get
        {
            foreach (double m in _mult)
                if (Math.Abs(m - 1.0) > 0.0001) return true;
            return false;
        }
    }

    public static SvTimeline From(IEnumerable<ScrollPoint> points)
    {
        var timeline = new SvTimeline();

        var ordered = points
            .Where(p => !double.IsNaN(p.Time) && !double.IsInfinity(p.Time))
            .OrderBy(p => p.Time)
            .ToList();

        foreach (var p in ordered)
        {
            double mult = Math.Clamp(p.Multiplier, 0.05, 20.0);

            if (p.Time <= 0)
            {
                timeline._mult[0] = mult;
                continue;
            }

            if (Math.Abs(p.Time - timeline._times[^1]) < 0.0005)
            {
                timeline._mult[^1] = mult;
                continue;
            }

            timeline._times.Add(p.Time);
            timeline._mult.Add(mult);
        }

        // 前缀积分：cum[i] = ∫0..times[i] mult
        timeline._cum.Clear();
        timeline._cum.Add(0);
        for (int i = 1; i < timeline._times.Count; i++)
        {
            double dt = timeline._times[i] - timeline._times[i - 1];
            timeline._cum.Add(timeline._cum[i - 1] + timeline._mult[i - 1] * dt);
        }

        return timeline;
    }

    /// <summary>找到最后一个 time &lt;= t 的段下标。</summary>
    private int IndexAt(double time)
    {
        int lo = 0, hi = _times.Count - 1, result = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_times[mid] <= time)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return result;
    }

    public double MultiplierAt(double time) => _mult[IndexAt(time)];

    /// <summary>∫0..time 的 SV 加权时间（单位：毫秒等效）。</summary>
    public double IntegralAt(double time)
    {
        if (time <= _times[0]) return time * _mult[0];

        int i = IndexAt(time);
        return _cum[i] + _mult[i] * (time - _times[i]);
    }

    /// <summary>from → to 的视觉滚动距离（SV 加权毫秒）。</summary>
    public double Distance(double fromMs, double toMs) => IntegralAt(toMs) - IntegralAt(fromMs);

    /// <summary>
    /// 带固定 1x 前摇的滚动距离：第一颗音符之前（包括第一颗音符本身的下落过程）始终按 1.0 倍率，
    /// 不受谱面开头 SV（常见 0.9x 之类）影响；到第一颗音符之后才恢复正常 SV。
    /// </summary>
    public double DistanceWithFlatLeadIn(double fromMs, double toMs, double leadInEndMs)
    {
        if (leadInEndMs < 0) return Distance(fromMs, toMs);

        // 已经越过第一颗音符（且不在负时间）就完全按谱面 SV。
        if (fromMs >= leadInEndMs && fromMs >= 0) return Distance(fromMs, toMs);

        // 整段都在第一颗音符之前：按纯 1x 的时间差走。
        if (toMs <= leadInEndMs) return toMs - fromMs;

        // 第一颗音符之前固定 1x，之后才按谱面 SV 计算。
        return (leadInEndMs - fromMs) + Distance(leadInEndMs, toMs);
    }
}
