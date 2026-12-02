using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// SIGNAL 面板：切掉左上 / 右下角的硬边卡片。背景、边框和角标全部由代码绘制，
/// 不用 Godot 默认圆角 Panel，因此不会和普通控件撞脸。
/// </summary>
public sealed partial class SignalPanel : PanelContainer
{
    public Color FillColor { get; set; } = Ui.Presets.CardBg;
    public Color LineColor { get; set; } = new("3a3329");
    public Color AccentColor { get; set; } = Ui.Accent;
    public int Cut { get; set; } = Ui.Px(10);
    public bool AccentEdge { get; set; } = true;
    public bool DrawShadow { get; set; } = true;
    public bool DrawTicks { get; set; } = true;

    private readonly StyleBoxFlat _padding;

    public SignalPanel(int padding = 20, int border = 1)
    {
        _padding = Ui.Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, padding, padding);
        AddThemeStyleboxOverride("panel", _padding);

        // 让边框粗细参与 padding，避免文字压到线上。
        if (border > 1)
        {
            _padding.ContentMarginLeft += border;
            _padding.ContentMarginRight += border;
            _padding.ContentMarginTop += border;
            _padding.ContentMarginBottom += border;
        }

        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 8 || h < 8) return;

        int cut = Mathf.Clamp(Cut, 0, Mathf.RoundToInt(Mathf.Min(w, h) * 0.25f));
        var points = Outline(w, h, cut, Vector2.Zero);

        if (DrawShadow)
            DrawColoredPolygon(Outline(w, h, cut, new Vector2(Ui.Px(4), Ui.Px(4))), new Color(0, 0, 0, 0.38f));

        if (FillColor.A > 0)
            DrawColoredPolygon(points, FillColor);

        for (int i = 0; i < points.Length; i++)
            DrawLine(points[i], points[(i + 1) % points.Length], LineColor, 1f, true);

        if (AccentEdge)
        {
            // 左上缺角 + 右下缺角各留一段主色线，形成可识别的“信号切角”。
            DrawLine(new Vector2(cut, 0), new Vector2(Mathf.Min(w, cut + Ui.Px(72)), 0), AccentColor, 2f, true);
            DrawLine(new Vector2(w, h - cut), new Vector2(w, h - cut - Ui.Px(46)), AccentColor, 2f, true);
        }

        if (DrawTicks)
        {
            DrawRect(new Rect2(Ui.Px(9), Ui.Px(9), 3, 3), LineColor.Lightened(0.25f));
            DrawRect(new Rect2(w - Ui.Px(12), Ui.Px(9), 3, 3), LineColor.Lightened(0.25f));
        }
    }

    private static Vector2[] Outline(float w, float h, int cut, Vector2 offset)
        => new[]
        {
            new Vector2(cut, 0) + offset,
            new Vector2(w, 0) + offset,
            new Vector2(w, h - cut) + offset,
            new Vector2(w - cut, h) + offset,
            new Vector2(0, h) + offset,
            new Vector2(0, cut) + offset,
        };
}
