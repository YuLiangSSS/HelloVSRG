using Godot;

using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>
/// 判定档位等地方使用的通用调色板。
/// 预设由 HSV 动态生成，不在业务代码里硬编码固定色号；以后做渐变时可直接复用。
/// </summary>
public static class ColorPalette
{
    private static readonly Color[] JudgePresets = BuildJudgePresets();

    /// <summary>给判定颜色选择器添加的一组预设：基础质量色 + 12 色相 × 两档明度 + 灰阶。</summary>
    public static IReadOnlyList<Color> Presets => JudgePresets;

    private static Color[] BuildJudgePresets()
    {
        var list = new List<Color>(64);

        // 保留原有几档手感色，避免已有判定集的视觉跳变。
        list.Add(new Color("#7fe7ff"));
        list.Add(new Color("#9dff9d"));
        list.Add(new Color("#ffd166"));
        list.Add(new Color("#ff9f6b"));
        list.Add(new Color("#c78bff"));
        list.Add(new Color("#ff6b6b"));
        list.Add(new Color("#8ee8f5"));
        list.Add(new Color("#b6ff9d"));
        list.Add(new Color("#ffc266"));
        list.Add(new Color("#d8a8ff"));

        // 12 个色相的柔和色与高饱和色，覆盖常用的判定配色。
        for (int i = 0; i < 12; i++)
        {
            float hue = i / 12f;
            list.Add(Color.FromHsv(hue, 0.52f, 0.98f));
            list.Add(Color.FromHsv(hue, 0.82f, 0.88f));
        }

        // 灰阶：从白到深灰，适合做中性档位。
        foreach (float v in new[] { 1.0f, 0.82f, 0.64f, 0.46f, 0.28f })
            list.Add(new Color(v, v, v));

        return list.ToArray();
    }
}
