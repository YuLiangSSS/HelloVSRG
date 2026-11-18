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
        _kps = kps ?? Array.Empty<double>();
        _lengthMs = lengthMs;
        _max = 1;
        foreach (var v in _kps) if (v > _max) _max = v;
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

        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float x = n == 1 ? pad + w * 0.5f : pad + w * i / (n - 1);
            float y = pad + h - (float)((_kps[i] / _max) * h);
            pts[i] = new Vector2(x, y);
        }

        // 面积填充
        var poly = new Vector2[n + 2];
        poly[0] = new Vector2(pts[0].X, pad + h);
        Array.Copy(pts, 0, poly, 1, n);
        poly[n + 1] = new Vector2(pts[n - 1].X, pad + h);
        DrawColoredPolygon(poly, new Color(LineColor.R, LineColor.G, LineColor.B, 0.18f));

        if (n >= 2) DrawPolyline(pts, LineColor, 1.8f, true);

        // 峰值标注
        var font = GetThemeDefaultFont();
        if (font != null)
            DrawString(font, new Vector2(pad + 2, pad + 12), $"max {_max:0.0}", HorizontalAlignment.Left, -1, 11, new Color(1, 1, 1, 0.45f));
    }
}
