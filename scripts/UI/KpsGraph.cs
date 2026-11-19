using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// KPS / 密度折线（自绘 sparkline）：体现整张谱从头到尾的大致密度分布。
/// </summary>
public sealed partial class KpsGraph : Control
{
    private double[] _kps = Array.Empty<double>();
    private double _max = 1;
    private double _lengthMs;

    public Color LineColor = Ui.Accent;

    public KpsGraph()
    {
        CustomMinimumSize = new Vector2(0, 60);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetData(double[] kps, double lengthMs)
    {
        var src = kps ?? Array.Empty<double>();
        _kps = new double[src.Length];
        _lengthMs = lengthMs;

        // 脏数据（NaN/Infinity/负数）会把顶点算成非法坐标；先清洗再求峰值。
        _max = 1;
        for (int i = 0; i < src.Length; i++)
        {
            double v = src[i];
            if (!double.IsFinite(v) || v <= 0) continue;
            _kps[i] = v;
            if (v > _max) _max = v;
        }

        TooltipText = _kps.Length > 0 ? Ui.T("viz.kpsTip", _max.ToString("0.0")) : "";
        QueueRedraw();
    }

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 8 || size.Y < 8) return;

        // 背景
        DrawRect(new Rect2(Vector2.Zero, size), new Color(0.06f, 0.08f, 0.11f, 0.6f));

        if (_kps.Length == 0)
        {
            var f0 = GetThemeDefaultFont();
            if (f0 != null)
                DrawString(f0, new Vector2(8, size.Y * 0.6f), Ui.T("viz.noData"), HorizontalAlignment.Left, size.X - 16, 12, Ui.TextDim);
            return;
        }

        int n = _kps.Length;
        float pad = 3f;
        float w = size.X - pad * 2;
        float h = size.Y - pad * 2;

        // 网格基线
        for (int g = 1; g <= 3; g++)
            DrawLine(new Vector2(pad, pad + h * g / 4f), new Vector2(pad + w, pad + h * g / 4f), new Color(1, 1, 1, 0.05f), 1f);

        float baseY = pad + h;
        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float x = n == 1 ? pad + w * 0.5f : pad + w * i / (n - 1);
            double t = Math.Clamp(_kps[i] / _max, 0.0, 1.0);
            pts[i] = new Vector2(x, baseY - (float)(t * h));
        }

        // 面积填充：按相邻两点切成凸四边形。整条轮廓在零值/脏数据处容易
        // 退化成自接触多边形，Godot 三角化会报
        // "Invalid polygon data, triangulation failed" 并丢掉整块填充。
        var fill = new Color(LineColor.R, LineColor.G, LineColor.B, 0.18f);
        var quad = new Vector2[4];
        for (int i = 0; i + 1 < n; i++)
        {
            Vector2 a = pts[i];
            Vector2 b = pts[i + 1];
            if (b.X - a.X < 0.5f || baseY - Mathf.Min(a.Y, b.Y) < 0.5f) continue;

            quad[0] = a;
            quad[1] = b;
            quad[2] = new Vector2(b.X, baseY);
            quad[3] = new Vector2(a.X, baseY);
            DrawColoredPolygon(quad, fill);
        }

        if (n >= 2) DrawPolyline(pts, LineColor, 1.8f, true);

        // 峰值标注
        var font = GetThemeDefaultFont();
        if (font != null)
            DrawString(font, new Vector2(pad + 2, pad + 12), $"max {_max:0.0}", HorizontalAlignment.Left, -1, 11, new Color(1, 1, 1, 0.45f));
    }
}
