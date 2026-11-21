using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 6 轴雷达图（纯自绘）：网格环、轴线、数值多边形、轴名与数值。参考 Ez2Lazer 的雷达外观。
/// </summary>
public sealed partial class RadarChart : Control
{
    public string[] AxisLabels = Array.Empty<string>();
    public double[] Values = Array.Empty<double>();
    public double MaxValue = 10.0;
    public Color Accent = Ui.Accent;
    public string CenterText = "";

    public RadarChart()
    {
        CustomMinimumSize = new Vector2(300, 300);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetData(string[] labels, double[] values, double maxValue)
    {
        AxisLabels = labels;
        Values = values;
        MaxValue = maxValue <= 0 ? 10 : maxValue;
        QueueRedraw();
    }

    public override void _Draw()
    {
        int n = Math.Min(AxisLabels.Length, Values.Length);
        if (n < 3) return;

        var font = GetThemeDefaultFont();
        if (font == null) return;

        var size = Size;
        float pad = 48f;
        var center = new Vector2(size.X * 0.5f, size.Y * 0.5f + 6f);
        float radius = Math.Max(20f, Math.Min(size.X, size.Y) * 0.5f - pad);

        int fs = Mathf.Max(14, Mathf.RoundToInt(Math.Min(size.X, size.Y) / 21f));

        // 网格环
        for (int ring = 1; ring <= 4; ring++)
        {
            float r = radius * ring / 4f;
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++) pts[i] = center + Dir(i, n) * r;
            var col = new Color(1, 1, 1, ring == 4 ? 0.16f : 0.07f);
            for (int i = 0; i < n; i++) DrawLine(pts[i], pts[(i + 1) % n], col, 1f, true);
        }

        // 轴线
        for (int i = 0; i < n; i++)
            DrawLine(center, center + Dir(i, n) * radius, new Color(1, 1, 1, 0.10f), 1f, true);

        // 数值多边形
        var valPts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            double v = Math.Clamp(Values[i], 0, MaxValue);
            float r = radius * (float)(v / MaxValue);
            // 全 0 或尖谷时多边形会退化/自接触，Godot 三角化会报错，钳一个最小半径
            r = Math.Max(r, 1.5f);
            valPts[i] = center + Dir(i, n) * r;
        }
        var fill = new Color(Accent.R, Accent.G, Accent.B, 0.22f);
        DrawColoredPolygon(valPts, fill);
        for (int i = 0; i < n; i++)
            DrawLine(valPts[i], valPts[(i + 1) % n], Accent, 2f, true);
        foreach (var p in valPts) DrawCircle(p, 2.4f, Accent);

        // 轴名 + 数值（整块居中在顶点外侧，并夹紧到控件内，避免被裁掉）
        float ascent = font.GetAscent(fs);
        for (int i = 0; i < n; i++)
        {
            var dir = Dir(i, n);
            var labelPos = center + dir * (radius + 16f);
            string name = AxisLabels[i];
            string value = Values[i].ToString("0.0");

            var nameSize = font.GetStringSize(name, HorizontalAlignment.Left, -1, fs);
            var valSize = font.GetStringSize(value, HorizontalAlignment.Left, -1, fs);
            float blockH = nameSize.Y + valSize.Y + 1f;
            float blockTop = labelPos.Y - blockH * 0.5f;
            blockTop = Math.Clamp(blockTop, 2f, Math.Max(2f, size.Y - blockH - 2f));

            float nameX = labelPos.X - nameSize.X * 0.5f;
            float valX = labelPos.X - valSize.X * 0.5f;
            nameX = Math.Clamp(nameX, 1f, Math.Max(1f, size.X - nameSize.X - 1f));
            valX = Math.Clamp(valX, 1f, Math.Max(1f, size.X - valSize.X - 1f));

            DrawString(font, new Vector2(nameX, blockTop + ascent), name, HorizontalAlignment.Left, -1, fs,
                new Color(0.82f, 0.86f, 0.92f));
            DrawString(font, new Vector2(valX, blockTop + nameSize.Y + 1f + ascent), value, HorizontalAlignment.Left, -1, fs,
                new Color(0.95f, 0.92f, 0.65f));
        }

        if (!string.IsNullOrEmpty(CenterText))
        {
            var s = font.GetStringSize(CenterText, HorizontalAlignment.Left, -1, fs);
            DrawString(font, new Vector2(center.X - s.X * 0.5f, center.Y + s.Y * 0.3f), CenterText,
                HorizontalAlignment.Left, -1, fs, new Color(1, 1, 1, 0.35f));
        }
    }

    private static Vector2 Dir(int i, int n)
    {
        float ang = -Mathf.Pi / 2f + i * Mathf.Tau / n;
        return new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
    }
}
