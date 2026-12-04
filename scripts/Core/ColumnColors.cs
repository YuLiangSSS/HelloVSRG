using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 轨道配色。每个键数下每一列可以分别设置：
/// - 普通 note 色（点按 / 长条头尾 note 盖帽用）
/// - 长条身体色（可单独调，默认取 note 色）
/// 外加一个全局开关：长条是否绘制「面尾 note」（开启时长条身体延伸到与普通 note 顶部对齐）。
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

    // 存储键：
    //   "k:c"        → note 颜色 hex
    //   "k:c:body"   → 长条身体颜色 hex
    //   "hold_cap"   → "1"/"0" 长条是否绘制面尾 note
    //   "note_h"     → 普通 note 高度比例（预览用，可选）
    private const string BodySuffix = ":body";
    private const string HoldCapKey = "hold_cap";

    private static readonly Dictionary<string, string> Overrides =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>解析结果缓存（(键数, 列) → 颜色），避免每帧为每颗音符拼 "8:3" 这种字符串。</summary>
    private static readonly Dictionary<(int KeyCount, int Column), Color> ResolvedCache = new();

    /// <summary>长条是否绘制面尾 note（开启时长条身体到达与它平齐的普通 note 最上方）。</summary>
    private static bool _holdCap = true;

    private static bool _loaded;

    private static string KeyOf(int keyCount, int column) => $"{keyCount}:{column}";
    private static string BodyKeyOf(int keyCount, int column) => $"{keyCount}:{column}{BodySuffix}";

    /// <summary>长条面尾 note 开关（全局）。</summary>
    public static bool HoldCap
    {
        get { EnsureLoaded(); return _holdCap; }
        set { _holdCap = value; Save(); }
    }

    public static void Load()
    {
        _loaded = true;
        Overrides.Clear();
        ResolvedCache.Clear();
        _holdCap = true;

        try
        {
            var skin = Settings.ResolveSkin();
            if (skin.IsDefault) return;

            string path = Path.Combine(skin.FolderPath, FileName);
            if (!File.Exists(path)) return;

            var model = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (model == null) return;

            foreach (var pair in model)
            {
                if (string.Equals(pair.Key, HoldCapKey, StringComparison.OrdinalIgnoreCase))
                {
                    _holdCap = pair.Value != "0";
                    continue;
                }
                Overrides[pair.Key] = pair.Value;
            }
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

            var model = new Dictionary<string, string>(Overrides, StringComparer.OrdinalIgnoreCase)
            {
                [HoldCapKey] = _holdCap ? "1" : "0",
            };

            string path = Path.Combine(skin.FolderPath, FileName);
            File.WriteAllText(path, JsonSerializer.Serialize(model,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"轨道配色保存失败：{e.Message}");
        }
    }

    /// <summary>取某键数下第 column 列的普通 note 颜色（自定义优先，否则内置）。</summary>
    public static Color Get(int keyCount, int column)
    {
        EnsureLoaded();

        // 绝大多数皮肤没有自定义配色：直接走内置数组，避免每帧构造键字符串。
        if (Overrides.Count == 0) return Builtin[column % Builtin.Length];

        var key = (keyCount, column);
        if (ResolvedCache.TryGetValue(key, out var cached)) return cached;

        Color result;
        if (Overrides.TryGetValue(KeyOf(keyCount, column), out string? hex))
        {
            var c = ParseHex(hex);
            result = c ?? Builtin[column % Builtin.Length];
        }
        else
        {
            result = Builtin[column % Builtin.Length];
        }

        ResolvedCache[key] = result;
        return result;
    }

    /// <summary>取长条身体颜色：优先身体色，否则退回普通 note 颜色（略降透明度以便区分）。</summary>
    public static Color GetBody(int keyCount, int column)
    {
        EnsureLoaded();

        if (Overrides.TryGetValue(BodyKeyOf(keyCount, column), out string? hex))
        {
            var c = ParseHex(hex);
            if (c.HasValue) return c.Value;
        }

        // 没单独配身体色：用 note 色略微压暗，长条仍有辨识度
        var note = Get(keyCount, column);
        return note.Darkened(0.15f);
    }

    /// <summary>是否对某列做过自定义。</summary>
    public static bool IsCustom(int keyCount, int column)
    {
        EnsureLoaded();
        return Overrides.ContainsKey(KeyOf(keyCount, column))
               || Overrides.ContainsKey(BodyKeyOf(keyCount, column));
    }

    public static bool IsBodyCustom(int keyCount, int column)
    {
        EnsureLoaded();
        return Overrides.ContainsKey(BodyKeyOf(keyCount, column));
    }

    /// <summary>设置普通 note 颜色。</summary>
    public static void Set(int keyCount, int column, Color color)
    {
        Overrides[KeyOf(keyCount, column)] = ToHex(color);
        ResolvedCache.Clear();
    }

    /// <summary>设置长条身体颜色。</summary>
    public static void SetBody(int keyCount, int column, Color color)
    {
        Overrides[BodyKeyOf(keyCount, column)] = ToHex(color);
        ResolvedCache.Clear();
    }

    /// <summary>清除某列的全部覆盖（note 与身体），回到内置色。</summary>
    public static void Clear(int keyCount, int column)
    {
        EnsureLoaded();
        Overrides.Remove(KeyOf(keyCount, column));
        Overrides.Remove(BodyKeyOf(keyCount, column));
        ResolvedCache.Clear();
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
        ResolvedCache.Clear();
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

        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) return null;
        }

        try
        {
            switch (s.Length)
            {
                case 3:
                    return new Color(
                        Convert.ToInt32(new string(s[0], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[1], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[2], 2), 16) / 255f,
                        1f);

                case 4:
                    return new Color(
                        Convert.ToInt32(new string(s[0], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[1], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[2], 2), 16) / 255f,
                        Convert.ToInt32(new string(s[3], 2), 16) / 255f);

                case 6:
                    return new Color(
                        Convert.ToInt32(s[..2], 16) / 255f,
                        Convert.ToInt32(s.Substring(2, 2), 16) / 255f,
                        Convert.ToInt32(s.Substring(4, 2), 16) / 255f,
                        1f);

                case 8:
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
