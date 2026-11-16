using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>HUD 文本组件：按 HudConfig 的位置/字号/颜色绘制一段文本（支持换行）。</summary>
public sealed partial class HudTextOverlay : Control
{
    private HudConfig _cfg = new();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Configure(HudConfig cfg)
    {
        _cfg = cfg;
        Visible = cfg.ShowText;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_cfg.ShowText) return;
        var font = GetThemeDefaultFont();
        if (font == null) return;

        float s = Size.Y / 900f;
        int fontSize = Mathf.Max(8, (int)(_cfg.TextSize * s));
        float x = _cfg.TextX * Size.X / 1600f;
        float y = _cfg.TextY * s;
        float lineH = font.GetHeight(fontSize) * 1.15f;

        var color = ParseColor(_cfg.TextColor);
        string[] lines = (_cfg.TextContent ?? "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
            DrawString(font, new Vector2(x, y + i * lineH), lines[i],
                HorizontalAlignment.Left, -1, fontSize, color);
    }

    private static Color ParseColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Colors.White;
        string s = text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        try { return Color.FromHtml(s); }
        catch { return Colors.White; }
    }
}
