using Godot;

using System;
using System.Collections.Generic;
using System.Text;

using HelloVSRG.Core;

namespace HelloVSRG.Core;

/// <summary>
/// 游玩 Mod（参考 osu! / Interlude / Etterna 的 mod 概念）。
///
/// 设计原则：
/// - 每个 mod 都能独立开关，互不干扰；
/// - Rate 改变音频播放速度（音高随之变化，和 osu 的 DT/HT 一致）；
/// - Mirror / Random 只改列映射，不改时间，因此回放与判定完全兼容；
/// - 同一个谱面 + 同一组 mod 的列映射是确定的（Random 用谱面路径做种子），
///   这样同一张谱每次打都是同一个布局，成绩可比较。
/// </summary>
public sealed class GameMods
{
    /// <summary>速率（0.5 ~ 2.0）。1.0 = 原速。</summary>
    public double Rate = 1.0;

    /// <summary>镜像：左右翻转轨道。</summary>
    public bool Mirror;

    /// <summary>随机：按谱面种子打乱轨道。</summary>
    public bool Random;

    /// <summary>自动游玩（观谱面，不记录最佳）。</summary>
    public bool Autoplay;

    public const double MinRate = 0.5;
    public const double MaxRate = 2.0;
    public const double RateStep = 0.05;

    public bool IsVanilla =>
        Math.Abs(Rate - 1.0) < 0.0001 && !Mirror && !Random;

    public bool HasAnyVisualMod => Mirror || Random;

    public GameMods Clone() => new()
    {
        Rate = Rate,
        Mirror = Mirror,
        Random = Random,
        Autoplay = Autoplay,
    };

    /// <summary>短标签，如 "1.2x  M  R"；无 mod 时返回空串。</summary>
    public string ShortLabel()
    {
        var parts = new List<string>(4);
        if (Math.Abs(Rate - 1.0) > 0.0001) parts.Add($"{Rate:0.##}x");
        if (Mirror) parts.Add("MIR");
        if (Random) parts.Add("RND");
        if (Autoplay) parts.Add("AUTO");
        return string.Join(" ", parts);
    }

    /// <summary>回放/成绩里保存的精简描述。</summary>
    public string StorageLabel()
    {
        if (IsVanilla && !Autoplay) return "";
        var sb = new StringBuilder();
        if (Math.Abs(Rate - 1.0) > 0.0001) sb.Append($"R{Rate:0.##};");
        if (Mirror) sb.Append("M;");
        if (Random) sb.Append("X;");
        if (Autoplay) sb.Append("A;");
        return sb.ToString();
    }

    /// <summary>从存储标签解析（容错）。</summary>
    public static GameMods FromStorage(string? label)
    {
        var mods = new GameMods();
        if (string.IsNullOrEmpty(label)) return mods;

        foreach (var part in label.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part[0])
            {
                case 'R':
                    if (double.TryParse(part[1..], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double r))
                        mods.Rate = Math.Clamp(r, MinRate, MaxRate);
                    break;
                case 'M': mods.Mirror = true; break;
                case 'X': mods.Random = true; break;
                case 'A': mods.Autoplay = true; break;
            }
        }
        return mods;
    }

    /// <summary>
    /// 把 mod 应用到音符数组上。返回新数组（不修改原始谱面数据，保证多次游玩互不影响）。
    /// </summary>
    public ChartNote[] Apply(ChartNote[] notes, int keyCount, string chartPath)
    {
        if (!HasAnyVisualMod) return notes;

        int[] map = BuildColumnMap(keyCount, chartPath);
        var result = new ChartNote[notes.Length];
        for (int i = 0; i < notes.Length; i++)
        {
            var n = notes[i];
            int col = n.Column;
            if (col >= 0 && col < map.Length) col = map[col];
            result[i] = new ChartNote
            {
                Time = n.Time,
                EndTime = n.EndTime,
                Column = col,
                Kind = n.Kind,
            };
        }
        return result;
    }

    /// <summary>
    /// 生成列映射表。Mirror 与 Random 同时开启时先 Random 再 Mirror（结果仍然确定）。
    /// </summary>
    public int[] BuildColumnMap(int keyCount, string chartPath)
    {
        keyCount = Math.Max(1, keyCount);
        var map = new int[keyCount];
        for (int i = 0; i < keyCount; i++) map[i] = i;

        if (Random)
        {
            var rng = new Random(StableSeed(chartPath, keyCount));
            // Fisher-Yates
            for (int i = keyCount - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (map[i], map[j]) = (map[j], map[i]);
            }
        }

        if (Mirror)
            for (int i = 0; i < keyCount; i++) map[i] = keyCount - 1 - map[i];

        return map;
    }

    /// <summary>跨进程稳定的字符串哈希种子（不能用 string.GetHashCode，它每次进程不同）。</summary>
    private static int StableSeed(string text, int keyCount)
    {
        unchecked
        {
            uint hash = 2166136261u;
            foreach (char c in text ?? "")
            {
                hash ^= c;
                hash *= 16777619u;
            }
            hash ^= (uint)keyCount * 2654435761u;
            return (int)(hash & 0x7FFFFFFF);
        }
    }
}

/// <summary>练习模式参数。</summary>
public sealed class PracticeSettings
{
    /// <summary>是否启用练习模式。</summary>
    public bool Enabled;

    /// <summary>起始时间（毫秒）。</summary>
    public double StartMs;

    /// <summary>结束时间（毫秒）。0 = 直到谱面结束。</summary>
    public double EndMs;

    /// <summary>是否循环练习段落。</summary>
    public bool Loop;

    public PracticeSettings Clone() => new()
    {
        Enabled = Enabled,
        StartMs = StartMs,
        EndMs = EndMs,
        Loop = Loop,
    };

    public string ShortLabel()
    {
        if (!Enabled) return "";
        string start = TimeText(StartMs);
        string end = EndMs > 0 ? TimeText(EndMs) : UiText("toEnd");
        return Loop ? $"PRACTICE {start}–{end} LOOP" : $"PRACTICE {start}–{end}";
    }

    private static string UiText(string key) => Loc.T(key);

    private static string TimeText(double ms)
    {
        int s = (int)Math.Round(Math.Max(0, ms) / 1000.0);
        return $"{s / 60}:{s % 60:00}";
    }
}
