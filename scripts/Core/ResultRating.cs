using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 成绩 Rating（0~100）：一个「不依赖分数」的综合表现值，供玩家和自己的历史成绩对比。
///
/// 由三部分综合：
/// 1. 判定精度：每个音符命中离 0ms（绝对精确）的偏差（RMS），漏接按固定惩罚计入；
/// 2. 连击：最大连击 / 总音符数；
/// 3. 谱面难度：太阳（Sunny）/ 月亮（osu!mania）星级，可在设置里切换来源。
///
/// 公式：rating = 100 · judgePerf · diffQuality，其中
///   judgePerf   = 0.7·precisionQuality + 0.3·comboQuality
///   precisionQ  = 1 / (1 + (rms / 60)²)
///   diffQuality = 1 − e^(−difficulty / 4)
/// 结果恒在 0~100，谱面再难也不会超过 100。
/// </summary>
public static class ResultRating
{
    /// <summary>漏接的音符在精度统计里按这个偏差（毫秒）计入。</summary>
    private const double MissPenaltyMs = 180.0;

    /// <summary>精度曲线的尺度（毫秒）：偏差越大，precisionQuality 越低。</summary>
    private const double PrecisionScaleMs = 60.0;

    /// <summary>难度饱和尺度：越大越难接近满值。</summary>
    private const double DifficultyScale = 4.0;

    /// <summary>计算 Rating（0~100）。</summary>
    public static double Compute(IReadOnlyList<NoteVerdict> verdicts, int maxCombo, double difficulty)
    {
        if (verdicts == null || verdicts.Count == 0) return 0;

        int n = verdicts.Count;

        double sumSq = 0;
        for (int i = 0; i < n; i++)
        {
            var v = verdicts[i];
            double err = v.Hit ? Math.Abs(v.Head) : MissPenaltyMs;
            sumSq += err * err;
        }

        double rms = Math.Sqrt(sumSq / n);
        double precisionQ = 1.0 / (1.0 + (rms / PrecisionScaleMs) * (rms / PrecisionScaleMs));

        double comboQ = Math.Clamp((double)maxCombo / n, 0, 1);

        double judgePerf = 0.7 * precisionQ + 0.3 * comboQ;

        double diffQ = 1.0 - Math.Exp(-Math.Max(0, difficulty) / DifficultyScale);

        double rating = 100.0 * judgePerf * diffQ;
        if (double.IsNaN(rating) || rating < 0) return 0;
        return Math.Clamp(rating, 0, 100);
    }

    /// <summary>按设置（太阳 / 月亮 / 两者）从谱面双星里取用于 Rating 的难度值。</summary>
    public static double ResolveDifficulty(ChartStar star)
    {
        if (star == null) return 0;

        switch (Settings.RatingDifficulty)
        {
            case Settings.RatingDifficultySource.Moon:
                return star.Osu;
            case Settings.RatingDifficultySource.Both:
                return star.HasSunny ? (star.Sunny + star.Osu) * 0.5 : star.Osu;
            default: // Sun
                return star.HasSunny ? star.Sunny : star.Osu;
        }
    }

    /// <summary>取整显示，如 "R 82.3"。</summary>
    public static string Format(double rating) => $"R {rating:0.0}";
}
