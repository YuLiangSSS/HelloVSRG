using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 快/慢显示 HUD（复刻 Ez2Lazer 的 YuHUDFastSlowDisplay 核心行为）：
/// 击打偏早时在一侧淡出显示「Fast」，偏晚时在另一侧淡出显示「Slow」。
/// 支持间隙、淡出时长、字号、自定义文本与颜色、水平/垂直布局、仅显示一个、列范围/左右半/中间列、字体（默认/Inter）。
/// </summary>
public sealed partial class FastSlowOverlay : Control
{
    private bool _show = true;
    private float _gap = 50f;
    private float _fadeMs = 430f;
    private float _fontSize = 25f;
    private bool _vertical;
    private string _fastText = "Fast";
    private string _slowText = "Slow";
    private Color _fastColor = new("97A5FF");
    private Color _slowColor = new("D1FF74");
    private bool _onlyOne;
    private bool _showMiss;
    private int _columnMode;
    private int _lower = 1;
    private int _upper = 18;
    private int _fontChoice;
    private int _keys = 4;

    private float _fastAlpha;
    private float _slowAlpha;

    public FastSlowOverlay()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;
    }

    public void Configure(HudConfig cfg, int keys)
    {
        _show = cfg.ShowFastSlow;
        _gap = cfg.FastSlowGap;
        _fadeMs = Math.Max(1f, cfg.FastSlowFade);
        _fontSize = Math.Max(1f, cfg.FastSlowFontSize);
        _vertical = cfg.FastSlowVertical;
        _fastText = string.IsNullOrEmpty(cfg.FastSlowFastText) ? "Fast" : cfg.FastSlowFastText;
        _slowText = string.IsNullOrEmpty(cfg.FastSlowSlowText) ? "Slow" : cfg.FastSlowSlowText;
        _fastColor = ParseColor(cfg.FastSlowFastColor, new Color("97A5FF"));
        _slowColor = ParseColor(cfg.FastSlowSlowColor, new Color("D1FF74"));
        _onlyOne = cfg.FastSlowOnlyOne;
        _showMiss = cfg.FastSlowShowMiss;
        _columnMode = Mathf.Clamp(cfg.FastSlowColumnMode, 0, 3);
        _lower = cfg.FastSlowLower;
        _upper = cfg.FastSlowUpper;
        _fontChoice = cfg.FastSlowFont;
        _keys = Math.Max(1, keys);
        Visible = _show;
        QueueRedraw();
    }

    private static Color ParseColor(string hex, Color fallback)
        => string.IsNullOrWhiteSpace(hex) ? fallback : new Color(hex);

    private bool ColumnAllowed(int column1, int keys)
    {
        switch (_columnMode)
        {
            case 1: return column1 <= keys / 2.0;
            case 2: return column1 > keys / 2.0 && (keys % 2 == 0 || column1 > keys / 2 + 1);
            case 3: return keys % 2 != 0 && column1 == keys / 2 + 1;
            default: return column1 >= _lower && column1 <= _upper;
        }
    }

    /// <summary>报告一次判定：early=偏早；column0 为 0 基列号（-1 未知）；hit=false 表示未击打。</summary>
    public void Report(bool early, double offset, int column0, int keys, bool hit)
    {
        if (!_show) return;
        if (!hit && !_showMiss) return;
        if (column0 >= 0 && !ColumnAllowed(column0 + 1, Math.Max(1, keys))) return;
        if (!hit) early = false; // 未击打统一按偏晚

        if (early)
        {
            _fastAlpha = 1f;
            if (_onlyOne) _slowAlpha = 0f;
        }
        else
        {
            _slowAlpha = 1f;
            if (_onlyOne) _fastAlpha = 0f;
        }
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_fastAlpha <= 0 && _slowAlpha <= 0) return;
        float dec = (float)(delta * 1000.0 / _fadeMs);
        _fastAlpha = Mathf.Max(0f, _fastAlpha - dec);
        _slowAlpha = Mathf.Max(0f, _slowAlpha - dec);
        QueueRedraw();
    }

    private Font ResolveFont()
    {
        if (_fontChoice == 1 && AppFonts.Inter != null) return AppFonts.Inter;
        return GetThemeDefaultFont() ?? ThemeDB.FallbackFont;
    }

    public override void _Draw()
    {
        if (!_show) return;
        var font = ResolveFont();
        if (font == null) return;

        var center = Size * 0.5f;
        int fs = Mathf.Max(8, Mathf.RoundToInt(_fontSize));

        // 水平：Fast 在右(+gapX)，Slow 在左(-gapX)；垂直：Fast 在下(+gapY)，Slow 在上(-gapY)
        Vector2 fastPos = _vertical ? center + new Vector2(0, _gap) : center + new Vector2(_gap, 0);
        Vector2 slowPos = _vertical ? center - new Vector2(0, _gap) : center - new Vector2(_gap, 0);

        if (_fastAlpha > 0.001f)
            DrawCentered(font, _fastText, fastPos, fs, _fastColor with { A = _fastAlpha });
        if (_slowAlpha > 0.001f)
            DrawCentered(font, _slowText, slowPos, fs, _slowColor with { A = _slowAlpha });
    }

    private void DrawCentered(Font font, string text, Vector2 c, int fs, Color color)
    {
        var sz = font.GetStringSize(text, HorizontalAlignment.Left, -1, fs);
        float baseline = c.Y + font.GetAscent(fs) * 0.5f - font.GetDescent(fs) * 0.5f;
        DrawString(font, new Vector2(c.X - sz.X * 0.5f, baseline), text, HorizontalAlignment.Left, -1, fs, color);
    }
}
