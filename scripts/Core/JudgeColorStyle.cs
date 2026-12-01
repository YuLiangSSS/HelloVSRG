using Godot;

using System;
using System.Text.Json.Serialization;

namespace HelloVSRG.Core;

/// <summary>
/// 判定档位的颜色样式。现在只编辑纯色，但数据结构预留了渐变所需的第二个颜色与角度，
/// 以后加渐变时不用再改 <see cref="JudgeWindow"/> 的存储格式。
/// </summary>
public sealed class JudgeColorStyle
{
    /// <summary>主颜色（纯色时就是唯一颜色）。</summary>
    public string PrimaryHex { get; set; } = "#7fe7ff";

    /// <summary>渐变末端颜色；空串表示纯色。暂时未在编辑器中暴露。</summary>
    public string SecondaryHex { get; set; } = "";

    /// <summary>是否启用渐变（SecondaryHex 为空时仍按纯色绘制）。</summary>
    public bool Gradient { get; set; }

    /// <summary>渐变角度（度），预留给后续渲染。</summary>
    public float Angle { get; set; }

    [JsonIgnore]
    public bool IsGradient => Gradient && SecondaryHex.Length > 0;

    [JsonIgnore]
    public Color Primary => ParseHex(PrimaryHex, new Color("#7fe7ff"));

    [JsonIgnore]
    public Color Secondary => ParseHex(SecondaryHex, Primary);

    /// <summary>按 0..1 采样颜色；纯色时始终返回主颜色。</summary>
    public Color SampleAt(float t)
    {
        if (!IsGradient) return Primary;
        return Primary.Lerp(Secondary, Mathf.Clamp(t, 0f, 1f));
    }

    public JudgeColorStyle Clone() => new()
    {
        PrimaryHex = PrimaryHex,
        SecondaryHex = SecondaryHex,
        Gradient = Gradient,
        Angle = Angle,
    };

    public static JudgeColorStyle Solid(string hex) => new() { PrimaryHex = NormalizeHex(hex) };

    /// <summary>统一成 #RRGGBB / #RRGGBBAA 形式；非法值回退到白色。</summary>
    public static string NormalizeHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return "#ffffff";
        string value = hex.Trim();
        if (!value.StartsWith('#')) value = "#" + value;
        try
        {
            var color = Color.FromHtml(value);
            return "#" + color.ToHtml(value.Length > 7);
        }
        catch
        {
            return "#ffffff";
        }
    }

    private static Color ParseHex(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return Color.FromHtml(hex.StartsWith('#') ? hex : "#" + hex); }
        catch { return fallback; }
    }
}
