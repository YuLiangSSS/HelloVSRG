using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 轨道配色。每个键数下每一列可以有独立颜色（含透明度）。
/// 存到皮肤目录 colors.json；没配置的列回退到内置调色板。
/// </summary>
public static class ColumnColors
{
    public const string FileName = "colors.json";

    /// <summary>内置调色板（与游玩界面原来的一致）。</summary>
    public static readonly Color[] Builtin =
    {
        new("5ad1ff"), new("ff7bb0"), new("ffd166"), new("8b7bff"),
        new("6ee7a0"), new("ff9f6b"), new("67d7d1"), new("c78bff"),
        new("ff6b6b"), new("b7d36b"), new("7fb2ff"), new("ffc2e2"),
        new("9ef7d0"), new("ffd8a8"), new("b5f0ea"), new("d9c2ff"),
        new("ffa8a8"), new("e3f08f"),
    };

    /// <summary>key = "{键数}:{列号}"，value = RGBA hex（如 #5AD1FFFF）。</summary>
    private static readonly Dictionary<string, string> Overrides =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool _loaded;

    private static string KeyOf(int keyCount, int column) => $"{keyCount}:{column}";

    public static void Load()
    {
        _loaded = true;
        Overrides.Clear();

        try
        {
            var skin = Settings.ResolveSkin();
            if (skin.IsDefault) return;

            string path = Path.Combine(skin.FolderPath, FileName);
            if (!File.Exists(path)) return;

            var model = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (model == null) return;

            foreach (var pair in model) Overrides[pair.Key] = pair.Value;
        }
        catch (Exception e)
        {
            GD.PushWarning($"轨道配色读取失败：{e.Message}");
        }
    }

    private static void EnsureLoaded()
    {
        if (!_loaded) Load();
    }

    public static void Save()
    {
        try
        {
            var skin = Settings.ResolveSkin();
            if (skin.IsDefault) return;

            string path = Path.Combine(skin.FolderPath, FileName);
            File.WriteAllText(path, JsonSerializer.Serialize(Overrides,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"轨道配色保存失败：{e.Message}");
        }
    }

    /// <summary>取某键数下第 column 列的颜色（自定义优先，否则内置）。</summary>
    public static Color Get(int keyCount, int column)
    {
        EnsureLoaded();

        if (Overrides.TryGetValue(KeyOf(keyCount, column), out string? hex))
        {
            var c = ParseHex(hex);
            if (c.HasValue) return c.Value;
        }

        return Builtin[column % Builtin.Length];
    }

    /// <summary>是否已对该列做过自定义。</summary>
    public static bool IsCustom(int keyCount, int column)
    {
        EnsureLoaded();
        return Overrides.ContainsKey(KeyOf(keyCount, column));
    }

    public static void Set(int keyCount, int column, Color color)
        => Overrides[KeyOf(keyCount, column)] = ToHex(color);

    /// <summary>清除某列的覆盖，回到内置色。</summary>
    public static void Clear(int keyCount, int column)
    {
        EnsureLoaded();
        Overrides.Remove(KeyOf(keyCount, column));
    }

    /// <summary>清除某键数的全部覆盖。</summary>
    public static void ClearKeyMode(int keyCount)
    {
        EnsureLoaded();
        var toRemove = new List<string>();
        foreach (var key in Overrides.Keys)
        {
            if (key.StartsWith($"{keyCount}:", StringComparison.Ordinal)) toRemove.Add(key);
        }
        foreach (var key in toRemove) Overrides.Remove(key);
    }

    // ---------- 颜色文本 ----------

    /// <summary>转成 #RRGGBBAA（大写，带 alpha）。</summary>
    public static string ToHex(Color c)
        => $"#{ToByte(c.R):X2}{ToByte(c.G):X2}{ToByte(c.B):X2}{ToByte(c.A):X2}";

    private static int ToByte(float v) => Mathf.Clamp((int)Math.Round(v * 255f), 0, 255);

    /// <summary>
    /// 解析十六进制颜色。支持 #RGB / #RRGGBB / #RRGGBBAA，前面有没有 # 都行
    /// （粘贴进来的文本常带 #，这里自动吞掉）。
    /// </summary>
    public static Color? ParseHex(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        string s = text.Trim().TrimStart('#').Trim();
        if (s.Length == 0) return null;

        // 严格校验：除十六进制字符外的任何字符都算非法
        // （不能"过滤掉非法字符"再解析，否则 "garbage!" 里恰好有 a/b/e 会被误解析）
        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) return null;
        }

        try
        {
            switch (s.Length)
            {
                case 3: // RGB
                    return new Color(
                        Convert.ToInt32(new string(s[0], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[1], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[2], 2), 16) / 255f,
                        1f);

                case 4: // RGBA
                    return new Color(
                        Convert.ToInt32(new string(s[0], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[1], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[2], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[3], 2), 16) / 255f);

                case 6: // RRGGBB
                    return new Color(
                        Convert.ToInt32(s[..2], 16) / 255f,
                        Convert.ToInt32(s.Substring(2, 2), 16) / 255f,
                        Convert.ToInt32(s.Substring(4, 2), 16) / 255f,
                        1f);

                case 8: // RRGGBBAA
                    return new Color(
                        Convert.ToInt32(s[..2], 16) / 255f,
                        Convert.ToInt32(s.Substring(2, 2), 16) / 255f,
                        Convert.ToInt32(s.Substring(4, 2), 16) / 255f,
                        Convert.ToInt32(s.Substring(6, 2), 16) / 255f);
            }
        }
        catch
        {
            return null;
        }

        return null;
    }
}
