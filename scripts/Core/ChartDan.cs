using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面段位（dan）计算：把 Sunny SR 通过 mania-hub 区间表映射到各键型 / RC·LN 的段位标签。
/// 表数据移植自 Ez2Lazer 的 EzSunnyDanIntervalTables；4/6/7K 各有表，其它键型借用 4K 同侧。
/// 段位图片从 EzResources.Dans 提取，按 键型 + 侧 + 裸标签(bare) 取图。
/// </summary>
public static class ChartDan
{
    public sealed class Result
    {
        public string Label = "";
        public double RawDan;
        public string Bare = "";
    }

    private static readonly Dictionary<string, string?> TierVariants = new(StringComparer.Ordinal)
    {
        ["low"] = "--",
        ["mid/low"] = "-",
        ["mid"] = null,
        ["mid/high"] = "+",
        ["high"] = "++",
    };

    private static readonly Dictionary<string, double> TierOffsets = new(StringComparer.Ordinal)
    {
        ["low"] = -0.4,
        ["mid/low"] = -0.2,
        ["mid"] = 0,
        ["mid/high"] = 0.2,
        ["high"] = 0.4,
    };

    private static readonly string[] TierSuffixes =
        { "mid/low", "mid/high", "low", "mid", "high" };

    private static readonly string[] GreekTails =
    {
        "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota", "kappa",
        "azimuth", "zenith", "stellium", "terra", "celestial", "mystery", "nihility", "finish",
    };

    private static readonly Dictionary<(int, bool), Dictionary<string, int>> LevelMaps = new();

    public static bool SupportsKeyCount(int k) => k is 4 or 6 or 7;

    /// <summary>把任意表键规整到 4 / 6 / 7（就近借用：奇数借 7，偶数借 6）。</summary>
    public static int NormalizeTable(int k)
    {
        if (k is 4 or 6 or 7) return k;
        return k % 2 == 1 ? 7 : 6;
    }

    private static (double, double, string)[]? Table(int keyCount, bool ln) => keyCount switch
    {
        4 => ln ? DanIntervalTables.Ln4K : DanIntervalTables.Rc4K,
        6 => ln ? DanIntervalTables.Ln6K : DanIntervalTables.Rc6K,
        7 => ln ? DanIntervalTables.Ln7K : DanIntervalTables.Rc7K,
        _ => null,
    };

    /// <summary>计算段位；<paramref name="tableKey"/> 决定用哪套区间表（4/6/7K）。sunnySR 用该谱的 Sunny Star 值。</summary>
    public static bool TryLookup(int tableKey, bool ln, double sunnySR, out Result result)
    {
        result = new Result();
        if (!double.IsFinite(sunnySR) || sunnySR <= 0) return false;

        int kc = NormalizeTable(tableKey);
        var table = Table(kc, ln);
        if (table == null || table.Length == 0) return false;

        string interval = LookupInterval(sunnySR, table);
        if (!TryParse(interval, kc, ln, table, out string label, out double rawDan, out string bare))
            return false;

        result.Label = label;
        result.RawDan = rawDan;
        result.Bare = bare;
        return !string.IsNullOrEmpty(bare);
    }

    private static string LookupInterval(double sr, (double L, double U, string N)[] t)
    {
        foreach (var row in t)
            if (row.L <= sr && sr <= row.U) return row.N;
        if (sr < t[0].L) return $"< {t[0].N}";
        if (sr > t[^1].U) return $"> {t[^1].N}";
        return t[0].N;
    }

    private static bool TryParse(string text, int kc, bool ln, (double L, double U, string N)[] t,
        out string label, out double rawDan, out string bare)
    {
        label = ""; rawDan = 0; bare = "";
        string body = text.Trim();
        bool below = false, above = false;
        if (body.StartsWith("< ", StringComparison.Ordinal)) { below = true; body = body[2..].Trim(); }
        else if (body.StartsWith("> ", StringComparison.Ordinal)) { above = true; body = body[2..].Trim(); }

        if (!SplitBase(body, out string baseName, out string tier)) return false;
        if (!LevelMap(kc, ln, t).TryGetValue(baseName, out int level)) return false;

        bare = Bare(baseName);
        string? variant = below ? "--" : above ? "++" : TierVariants.GetValueOrDefault(tier);
        label = $"{bare}{variant ?? ""}";
        rawDan = below ? level - 0.5 : above ? level + 0.5 : level + TierOffsets.GetValueOrDefault(tier);
        return !string.IsNullOrEmpty(bare);
    }

    private static bool SplitBase(string body, out string baseName, out string tier)
    {
        baseName = ""; tier = "";
        foreach (var suffix in TierSuffixes)
        {
            string needle = " " + suffix;
            if (!body.EndsWith(needle, StringComparison.Ordinal)) continue;
            baseName = body[..^needle.Length];
            if (string.IsNullOrWhiteSpace(baseName)) return false;
            tier = suffix;
            return true;
        }
        return false;
    }

    private static Dictionary<string, int> LevelMap(int kc, bool ln, (double L, double U, string N)[] t)
    {
        var key = (kc, ln);
        lock (LevelMaps)
        {
            if (LevelMaps.TryGetValue(key, out var existing)) return existing;

            var built = new Dictionary<string, int>(StringComparer.Ordinal);
            int last = 0;
            foreach (var row in t)
            {
                string b = SplitBase(row.N, out var bn, out _) ? bn : row.N;
                if (built.ContainsKey(b)) continue;
                if (TryTrailingNumber(b, out int n)) last = n; else last += 1;
                built[b] = last;
            }
            LevelMaps[key] = built;
            return built;
        }
    }

    private static bool TryTrailingNumber(string text, out int number)
    {
        number = 0;
        int i = text.Length - 1;
        if (i < 0 || !char.IsDigit(text[i])) return false;
        while (i >= 0 && char.IsDigit(text[i])) i--;
        if (i >= 0 && text[i] != ' ') return false;
        return int.TryParse(text.AsSpan(i + 1), NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static string Bare(string baseName)
    {
        string s = baseName.Trim();
        if (s.StartsWith("Regular ", StringComparison.OrdinalIgnoreCase)) s = s[8..].TrimStart();
        else if (s.StartsWith("LN ", StringComparison.OrdinalIgnoreCase)) s = s[3..].TrimStart();

        if (s.StartsWith("Reform ", StringComparison.OrdinalIgnoreCase))
        {
            string rest = s[7..].TrimStart();
            if (int.TryParse(rest, out _)) return rest;
        }
        if (s.StartsWith("Intro ", StringComparison.OrdinalIgnoreCase))
        {
            string rest = s[6..].TrimStart();
            if (int.TryParse(rest, out _)) return $"intro{rest}";
        }
        if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return s;

        string lower = s.ToLowerInvariant();
        foreach (var tail in GreekTails)
            if (lower == tail || lower.EndsWith(" " + tail, StringComparison.Ordinal)) return tail;
        return lower;
    }

    // ---------- 段位图片 ----------

    private static readonly Dictionary<string, Texture2D?> TexCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D?> TrimmedTexCache = new(StringComparer.Ordinal);

    /// <summary>取段位图片；<paramref name="tableKey"/> 决定用 4/6/7K 哪套图；找不到返回 null。</summary>
    public static Texture2D? Texture(int tableKey, bool ln, string bare)
    {
        if (string.IsNullOrEmpty(bare)) return null;
        int kc = NormalizeTable(tableKey);

        string rel = kc switch
        {
            4 => ln ? $"ln.{bare}.png" : $"reform.{bare}.png",
            6 => ln ? $"ln-{bare}.png" : $"{bare}.png",
            _ => ln ? $"ln-{bare}.png" : $"{bare}.png",
        };
        string path = $"res://DanImages/{kc}k/{rel}";

        if (TexCache.TryGetValue(path, out var cached)) return cached;

        Texture2D? tex = null;
        try
        {
            if (ResourceLoader.Exists(path)) tex = ResourceLoader.Load<Texture2D>(path);
        }
        catch { }
        if (tex == null)
        {
            try
            {
                string abs = ProjectSettings.GlobalizePath(path);
                if (System.IO.File.Exists(abs))
                {
                    var img = new Image();
                    if (img.Load(abs) == Error.Ok) tex = ImageTexture.CreateFromImage(img);
                }
            }
            catch { }
        }

        TexCache[path] = tex;
        return tex;
    }

    /// <summary>
    /// 取裁掉透明边距后的段位图：原始段位图是 1024 方形且四周留白很大，
    /// 直接塞进 TextureRect 会显得偏小且上下不齐，这里按 alpha 包围盒裁一次并缓存。
    /// </summary>
    public static Texture2D? TrimmedTexture(int tableKey, bool ln, string bare)
    {
        if (string.IsNullOrEmpty(bare)) return null;
        int kc = NormalizeTable(tableKey);
        string rel = kc switch
        {
            4 => ln ? $"ln.{bare}.png" : $"reform.{bare}.png",
            6 => ln ? $"ln-{bare}.png" : $"{bare}.png",
            _ => ln ? $"ln-{bare}.png" : $"{bare}.png",
        };
        string path = $"res://DanImages/{kc}k/{rel}";
        if (TrimmedTexCache.TryGetValue(path, out var cached)) return cached;

        var tex = Texture(tableKey, ln, bare);
        Texture2D? result = tex;
        try
        {
            var img = tex?.GetImage();
            if (img != null)
            {
                if (img.IsCompressed()) img.Decompress();
                if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);

                int w = img.GetWidth(), h = img.GetHeight();
                var data = img.GetData();
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * w * 4;
                    for (int x = 0; x < w; x++)
                    {
                        if (data[row + x * 4 + 3] <= 8) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }

                if (maxX >= minX && maxY >= minY)
                {
                    const int pad = 8;
                    int x0 = Math.Max(0, minX - pad);
                    int y0 = Math.Max(0, minY - pad);
                    int x1 = Math.Min(w - 1, maxX + pad);
                    int y1 = Math.Min(h - 1, maxY + pad);
                    result = new AtlasTexture
                    {
                        Atlas = tex,
                        Region = new Rect2(x0, y0, x1 - x0 + 1, y1 - y0 + 1),
                    };
                }
            }
        }
        catch { }

        TrimmedTexCache[path] = result;
        return result;
    }
}
