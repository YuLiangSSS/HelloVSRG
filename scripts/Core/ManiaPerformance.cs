using System;

namespace HelloVSRG.Core;

/// <summary>
/// osu!mania 表现分（PP）估算（移植自 ppy/osu 的 ManiaPerformanceCalculator 公式）。
///
/// PP = 8.0 × (max(star − 0.15, 0.05))^2.2 × max(0, 5×acc − 4) × (1 + 0.1 × min(1, hits/1500))
/// 其中 acc 为 320/300/200/100/50 加权准确率。谱面「满 PP」按 100% 准确率计算。
/// </summary>
public static class ManiaPerformance
{
    /// <summary>给定星级 / 命中数 / 准确率（0~1）估算 PP。</summary>
    public static double Pp(double star, int totalHits, double accuracy)
    {
        if (star <= 0 || totalHits <= 0) return 0;
        double acc = Math.Clamp(accuracy, 0, 1);
        double dv = 8.0
                    * Math.Pow(Math.Max(star - 0.15, 0.05), 2.2)
                    * Math.Max(0, 5.0 * acc - 4.0)
                    * (1 + 0.1 * Math.Min(1.0, totalHits / 1500.0));
        return dv;
    }

    /// <summary>谱面「满 PP」（100% 准确率，按 osu 星级与音符数）。</summary>
    public static double ChartPp(ChartInfo chart, GameMods? mods = null, int? totalHits = null)
    {
        var m = mods ?? new GameMods();
        double star = ChartDifficulty.OsuStar(chart, m);
        int hits = totalHits ?? chart.Notes.Length;
        return Pp(star, hits, 1.0);
    }

    /// <summary>取整显示（如 818）。</summary>
    public static int ChartPpInt(ChartInfo chart, GameMods? mods = null, int? totalHits = null)
        => (int)Math.Round(ChartPp(chart, mods, totalHits));

    // ---- 显示 ----

    /// <summary>PP 胶囊文本：⚡818。</summary>
    public static string Format(double pp) => $"⚡{(int)Math.Round(pp)}";
}
