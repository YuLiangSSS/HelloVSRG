using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;

namespace HelloVSRG.Core;

/// <summary>
/// osu! skin.ini 的解析结果，只保留 mania 相关的部分。
///
/// 语义按 osu!lazer 的 LegacyManiaSkinDecoder 对齐：
/// - 一个 skin.ini 里可以有多个 [Mania] 段，每段用 Keys: 声明键数；缺 Keys 的段整段丢弃，
///   同一键数重复出现时取第一个（lazer 行为）。
/// - 段内行序无关（Keys 可以写在其它字段后面）。
/// - 键名大小写敏感，与 lazer 一致（BarlineHeight 的 l 就是小写）。
/// - 数组型字段（ColumnWidth / ColumnSpacing / ColumnLineWidth）多退少补，非法项按 0。
/// </summary>
public sealed class SkinIni
{
    public string Name = "";
    public string Author = "";

    /// <summary>皮肤版本（Version:），影响部分默认行为。</summary>
    public float Version;

    /// <summary>小写文件名（不含扩展名）→ 压缩包/文件夹里的实际相对路径。</summary>
    public readonly Dictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>各键数的 mania 配置。</summary>
    public readonly Dictionary<int, ManiaSkinConfig> Mania = new();

    public ManiaSkinConfig ForKeys(int keyCount)
    {
        if (Mania.TryGetValue(keyCount, out var exact)) return exact;

        // 没有该键数的段时退回最接近的配置，至少能拿到通用颜色与图片名
        ManiaSkinConfig? best = null;
        int bestDistance = int.MaxValue;
        foreach (var pair in Mania)
        {
            int distance = Math.Abs(pair.Key - keyCount);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = pair.Value;
        }

        return best ?? new ManiaSkinConfig { Keys = keyCount };
    }

    public static SkinIni Parse(string iniText, IEnumerable<string> fileNames)
    {
        var skin = new SkinIni();

        foreach (var name in fileNames)
        {
            string lower = name.Replace('\\', '/').ToLowerInvariant();
            if (lower.EndsWith(".png") || lower.EndsWith(".jpg") || lower.EndsWith(".jpeg")
                || lower.EndsWith(".webp") || lower.EndsWith(".bmp"))
                lower = lower[..lower.LastIndexOf('.')];
            if (lower.Length == 0) continue;
            skin.Files[lower] = name;
        }

        ManiaSkinConfig? pending = null;
        var pendingLines = new List<(string Key, string Value)>();
        bool inMania = false;

        void Flush()
        {
            // 没读到 Keys 的段整段丢弃（lazer: OnBeginNewSection 清空 pendingLines）
            if (pending == null || pending.Keys <= 0) return;
            if (skin.Mania.ContainsKey(pending.Keys))
            {
                // 重复键数：静默丢弃后出现的段（lazer: 先出现的赢）
                return;
            }

            foreach (var (k, v) in pendingLines) pending.Apply(k, v);
            skin.Mania[pending.Keys] = pending;
        }

        foreach (var raw in iniText.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith("//")) continue;

            if (line[0] == '[')
            {
                Flush();
                pending = null;
                pendingLines.Clear();

                string section = line.Trim('[', ']').Trim();
                inMania = section.Equals("Mania", StringComparison.OrdinalIgnoreCase);
                if (inMania) pending = new ManiaSkinConfig();
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();

            if (inMania)
            {
                // 先记下来，等 Keys 出现再统一 Apply（段内行序无关）
                pendingLines.Add((key, value));
                if (key.Equals("Keys", StringComparison.OrdinalIgnoreCase) && pending != null
                    && int.TryParse(value, out int keys))
                {
                    pending.Keys = keys;
                }
                continue;
            }

            // 非 mania 段：只取少数通用字段
            if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) skin.Name = value;
            else if (key.Equals("Author", StringComparison.OrdinalIgnoreCase)) skin.Author = value;
            else if (key.Equals("Version", StringComparison.OrdinalIgnoreCase)) skin.Version = ParseVersion(value);
        }

        Flush();
        return skin;
    }

    private static float Num(string s)
        => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;

    /// <summary>
    /// 解析 Version。osu 皮肤常用 "latest" / "2.5" 这类写法，
    /// "latest" 视为最新版（&gt;= 2.5），以便启用平铺等新行为。
    /// </summary>
    private static float ParseVersion(string s)
    {
        s = s.Trim();
        if (s.Equals("latest", StringComparison.OrdinalIgnoreCase)) return 3.0f;
        return Num(s);
    }
}

/// <summary>skin.ini 里单个 [Mania]（某个键数）段的配置。</summary>
public sealed class ManiaSkinConfig
{
    public int Keys;

    // NoteImageN / NH(head) / NL(body/长度) / NT(tail) / N:L? 只实现前三类
    public readonly Dictionary<int, string> NoteImage = new();
    public readonly Dictionary<int, string> NoteImageH = new();
    public readonly Dictionary<int, string> NoteImageL = new();
    public readonly Dictionary<int, string> NoteImageT = new();

    public readonly Dictionary<int, string> KeyImage = new();
    public readonly Dictionary<int, string> KeyImageD = new();

    /// <summary>ColourN（1 基）= 该列泳道底色，不是音符颜色。</summary>
    public readonly Dictionary<int, Color> Colour = new();

    /// <summary>ColourLightN（1 基）= 按下时那束光的颜色。</summary>
    public readonly Dictionary<int, Color> ColourLight = new();

    /// <summary>mania-hit300 / 300g / 200 / 100 / 50 / 0 的自定义文件名。</summary>
    public readonly Dictionary<string, string> HitImages = new(StringComparer.OrdinalIgnoreCase);

    public float[] ColumnWidth = Array.Empty<float>();
    public float[] ColumnSpacing = Array.Empty<float>();

    /// <summary>
    /// 长条体的绘制方式（osu 的 NoteBodyStyle）。
    /// 0=拉伸铺满；2/3/4=平铺（RepeatTop/RepeatBottom/RepeatTopAndBottom）。
    /// 皮肤版本 ≥2.5 时默认平铺，这是「面尾缩短」类皮肤的工作机制。
    /// </summary>
    public int NoteBodyStyle;

    /// <summary>是否已显式配置 NoteBodyStyle。</summary>
    public bool HasNoteBodyStyle;

    /// <summary>最左列的起始 X（480 高逻辑坐标）。</summary>
    public float ColumnStart = 136;

    /// <summary>最右列的结束边界（480 高逻辑坐标）。</summary>
    public float ColumnRight = 19;

    /// <summary>Keys+1 项：第 i 项是第 i 列左边线宽。</summary>
    public float[] ColumnLineWidth = Array.Empty<float>();

    public float WidthForNoteHeightScale;
    public float HitPosition = 402;
    public float LightPosition = 413;
    public int LightFramePerSecond = 60;
    public float ComboPosition = 111;
    public float ScorePosition = 300;
    public float BarlineHeight = 1.2f;
    public bool JudgementLine = true;
    public int SpecialStyle;
    public int ComboBurstStyle = 1;
    public bool SplitStages;
    public float StageSeparation = 40f;
    public bool SeparateScore = true;
    public bool KeysUnderNotes;
    public bool UpsideDown;
    public bool KeyFlipWhenUpsideDown = true;
    public bool NoteFlipWhenUpsideDown = true;
    public readonly Dictionary<string, bool> FlipSettings = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Color> NamedColour = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>mania-stage-light：按下按键时该列发出的光。</summary>
    public string StageLight = "";
    public string StageHint = "";
    public string StageLeft = "";
    public string StageRight = "";
    public string StageBottom = "";
    public string WarningArrow = "";

    /// <summary>LightingN（普通音符/面尾打击光）与 LightingL（长条按住光）。</summary>
    public string LightingN = "";
    public string LightingL = "";
    public float[] LightingNWidth = Array.Empty<float>();
    public float[] LightingLWidth = Array.Empty<float>();

    public void Apply(string key, string value)
    {
        switch (key)
        {
            case "Keys":
                if (int.TryParse(value, out int keys)) Keys = keys;
                return;
            case "ColumnWidth": ColumnWidth = ParseArray(value); return;
            case "ColumnSpacing": ColumnSpacing = ParseArray(value); return;
            case "ColumnStart": ColumnStart = Num(value); return;
            case "ColumnRight": ColumnRight = Num(value); return;
            case "ColumnLineWidth": ColumnLineWidth = ParseArray(value); return;
            case "NoteBodyStyle":
                if (int.TryParse(value, out var bodyStyle))
                {
                    NoteBodyStyle = bodyStyle;
                    HasNoteBodyStyle = true;
                }
                return;
            case "WidthForNoteHeightScale": WidthForNoteHeightScale = Num(value); return;
            case "HitPosition": HitPosition = Num(value); return;
            case "LightPosition": LightPosition = Num(value); return;
            case "LightFramePerSecond":
                if (int.TryParse(value, out int lightFps)) LightFramePerSecond = lightFps > 0 ? lightFps : 24;
                return;
            case "LightingNWidth": LightingNWidth = ParseArray(value); return;
            case "LightingLWidth": LightingLWidth = ParseArray(value); return;
            case "LightingN": LightingN = value; return;
            case "LightingL": LightingL = value; return;
            case "StageLight": StageLight = value; return;
            case "StageHint": StageHint = value; return;
            case "StageLeft": StageLeft = value; return;
            case "StageRight": StageRight = value; return;
            case "StageBottom": StageBottom = value; return;
            case "WarningArrow": WarningArrow = value; return;
            case "ComboPosition": ComboPosition = Num(value); return;
            case "ScorePosition": ScorePosition = Num(value); return;
            case "BarlineHeight": BarlineHeight = Num(value); return;
            case "JudgementLine": JudgementLine = value.Trim() == "1"; return;
            case "KeysUnderNotes": KeysUnderNotes = value.Trim() == "1"; return;
            case "UpsideDown": UpsideDown = value.Trim() == "1"; return;
            case "SeparateScore": SeparateScore = value.Trim() == "1"; return;
            case "SplitStages": SplitStages = value.Trim() == "1"; return;
            case "StageSeparation": StageSeparation = Num(value); return;
            case "KeyFlipWhenUpsideDown": KeyFlipWhenUpsideDown = value.Trim() == "1"; return;
            case "NoteFlipWhenUpsideDown": NoteFlipWhenUpsideDown = value.Trim() == "1"; return;
            case "SpecialStyle":
                if (int.TryParse(value, out int specialStyle)) SpecialStyle = Math.Clamp(specialStyle, 0, 2);
                return;
            case "ComboBurstStyle":
                if (int.TryParse(value, out int comboBurstStyle)) ComboBurstStyle = Math.Clamp(comboBurstStyle, 0, 2);
                return;
        }

        if (key.StartsWith("NoteImage", StringComparison.Ordinal))
        {
            string rest = key["NoteImage".Length..];
            char suffix = '\0';
            if (rest.Length > 0 && (rest[^1] == 'H' || rest[^1] == 'T' || rest[^1] == 'L'))
            {
                suffix = rest[^1];
                rest = rest[..^1];
            }

            if (!int.TryParse(rest, out int index)) return;
            switch (suffix)
            {
                case 'H': NoteImageH[index] = value; break;
                case 'L': NoteImageL[index] = value; break;
                case 'T': NoteImageT[index] = value; break;
                default: NoteImage[index] = value; break;
            }
            return;
        }

        if (key.StartsWith("KeyImage", StringComparison.Ordinal))
        {
            string rest = key["KeyImage".Length..];
            bool down = rest.Length > 0 && rest[^1] == 'D';
            if (down) rest = rest[..^1];
            if (!int.TryParse(rest, out int index)) return;
            if (down) KeyImageD[index] = value;
            else KeyImage[index] = value;
            return;
        }

        if (key.StartsWith("ColourLight", StringComparison.Ordinal))
        {
            if (int.TryParse(key["ColourLight".Length..], out int index) && TryColor(value, out var c))
                ColourLight[index] = c;
            return;
        }

        if (key.StartsWith("Colour", StringComparison.Ordinal))
        {
            string rest = key["Colour".Length..];
            if (rest.Length > 0 && char.IsDigit(rest[0])
                && int.TryParse(rest, out int index) && TryColor(value, out var c))
            {
                Colour[index] = c;
            }
            else if (TryColor(value, out var named))
            {
                NamedColour[key] = named;
            }
            return;
        }

        if (key.StartsWith("KeyFlipWhenUpsideDown", StringComparison.Ordinal)
            || key.StartsWith("NoteFlipWhenUpsideDown", StringComparison.Ordinal))
        {
            FlipSettings[key] = value.Trim() == "1";
            return;
        }

        if (key.StartsWith("Hit", StringComparison.Ordinal))
        {
            // Hit0 / Hit50 / Hit100 / Hit200 / Hit300 / Hit300g
            string rest = key["Hit".Length..];
            if (rest.Length > 0 && char.IsDigit(rest[0])) HitImages[rest] = value;
        }
    }

    /// <summary>某列的默认列索引：奇数键数的正中列是 S，其余按到边缘的距离取 1/2。</summary>
    public static string DefaultColumnIndex(int keyCount, int column)
    {
        bool special = keyCount % 2 == 1 && column == keyCount / 2;
        if (special) return "S";

        // 双 stage 时按 stage 内列序计算
        int inStage = keyCount > 10 ? column % (keyCount / 2) : column;
        int stageColumns = keyCount > 10 ? keyCount / 2 : keyCount;
        int distanceToEdge = Math.Min(inStage, stageColumns - 1 - inStage);
        return distanceToEdge % 2 == 0 ? "1" : "2";
    }

    private static float[] ParseArray(string value)
    {
        var parts = value.Split(',');
        var result = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++) result[i] = Num(parts[i]);
        return result;
    }

    /// <summary>osu 的颜色写法：R,G,B 或 R,G,B,A（0~255）。</summary>
    private static bool TryColor(string value, out Color color)
    {
        color = Colors.White;
        var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;

        if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r)) return false;
        if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float g)) return false;
        if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float b)) return false;

        float a = 255f;
        if (parts.Length >= 4)
            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a);

        color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        return true;
    }

    private static float Num(string s)
        => float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;
}
