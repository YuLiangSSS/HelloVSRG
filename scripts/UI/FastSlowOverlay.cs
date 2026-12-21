using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 快/慢显示 HUD（完整复刻 Ez2Lazer 的 YuHUDFastSlowDisplay 行为）：
/// 击打偏早显示 Fast、偏晚显示 Slow，淡出消失；支持间隙、淡出时长、字号、
/// 自定义文本、颜色（单色 / 水平渐变 / 垂直渐变，含渐变第二色）、水平/垂直布局、
/// 仅显示一个、显示 Miss、列范围/左右半/中间、长条尾部单独文本、测试预览、字体（默认/Inter）、
/// 判定档阈值筛选（只显示所选档位及更差的判定）。
/// </summary>
public sealed partial class FastSlowOverlay : Control
{
    private const string GradientShaderCode = @"
shader_type canvas_item;
uniform vec4 col_a : source_color = vec4(1.0);
uniform vec4 col_b : source_color = vec4(1.0);
uniform float vertical = 0.0;
uniform float origin = 0.0;
uniform float extent = 100.0;
varying float vpos;
void vertex() { vpos = vertical > 0.5 ? VERTEX.y : VERTEX.x; }
void fragment() {
    float t = clamp((vpos - origin) / max(extent, 1.0), 0.0, 1.0);
    COLOR.rgb = mix(col_a.rgb, col_b.rgb, t);
}";

    private static Shader? _shader;

    private Label _fast = null!;
    private Label _slow = null!;
    private Label _test = null!;
    private ShaderMaterial? _fastMat;
    private ShaderMaterial? _slowMat;

    // config
    private bool _show = true;
    private float _gap = 50f;
    private float _fadeMs = 430f;
    private float _fontSize = 25f;
    private bool _vertical;
    private string _fastText = "Fast";
    private string _slowText = "Slow";
    private string _fastTextLn = "Fast";
    private string _slowTextLn = "Slow";
    private Color _fastColor = new("97A5FF");
    private Color _fastColorGrad = new("FFC0CB");
    private Color _slowColor = new("D1FF74");
    private Color _slowColorGrad = new("E0FFFF");
    private int _fastStyle;
    private int _slowStyle;
    private bool _onlyOne;
    private bool _showMiss;
    private bool _lnSwitch;
    private bool _testEnabled;
    private string _testText = "Test";
    private int _columnMode;
    private int _lower = 1;
    private int _upper = 18;
    private int _judgeThreshold;
    private int _fontChoice;
    private int _keys = 4;

    private float _fastAlpha;
    private float _slowAlpha;

    public FastSlowOverlay()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;

        _fast = MakeLabel();
        _slow = MakeLabel();
        _test = MakeLabel();
        AddChild(_fast);
        AddChild(_slow);
        AddChild(_test);
    }

    private static Label MakeLabel()
    {
        var l = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        l.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        return l;
    }

    private static Shader GradientShader => _shader ??= new Shader { Code = GradientShaderCode };

    public void Configure(HudConfig cfg, int keys, int judgeTierCount = 0)
    {
        _show = cfg.ShowFastSlow;
        _gap = cfg.FastSlowGap;
        _fadeMs = Math.Max(1f, cfg.FastSlowFade);
        _fontSize = Math.Max(1f, cfg.FastSlowFontSize);
        _vertical = cfg.FastSlowVertical;
        _fastText = Or(cfg.FastSlowFastText, "Fast");
        _slowText = Or(cfg.FastSlowSlowText, "Slow");
        _fastTextLn = Or(cfg.FastSlowFastTextLn, "Fast");
        _slowTextLn = Or(cfg.FastSlowSlowTextLn, "Slow");
        _fastColor = Parse(cfg.FastSlowFastColor, new Color("97A5FF"));
        _slowColor = Parse(cfg.FastSlowSlowColor, new Color("D1FF74"));
        _fastColorGrad = Parse(cfg.FastSlowFastColorGrad, new Color("FFC0CB"));
        _slowColorGrad = Parse(cfg.FastSlowSlowColorGrad, new Color("E0FFFF"));
        _fastStyle = Mathf.Clamp(cfg.FastSlowFastStyle, 0, 2);
        _slowStyle = Mathf.Clamp(cfg.FastSlowSlowStyle, 0, 2);
        _onlyOne = cfg.FastSlowOnlyOne;
        _showMiss = cfg.FastSlowShowMiss;
        _lnSwitch = cfg.FastSlowLnSwitch;
        _testEnabled = cfg.FastSlowTest;
        _testText = Or(cfg.FastSlowTestText, "Test");
        _columnMode = Mathf.Clamp(cfg.FastSlowColumnMode, 0, 3);
        _lower = cfg.FastSlowLower;
        _upper = cfg.FastSlowUpper;
        _judgeThreshold = judgeTierCount > 0
            ? Math.Clamp(cfg.FastSlowJudgeThreshold, 0, judgeTierCount - 1)
            : Math.Max(0, cfg.FastSlowJudgeThreshold);
        _fontChoice = cfg.FastSlowFont;
        _keys = Math.Max(1, keys);
        Visible = _show;

        ApplyAll();
    }

    private static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;
    private static Color Parse(string hex, Color fallback) => string.IsNullOrWhiteSpace(hex) ? fallback : new Color(hex);

    private void ApplyAll()
    {
        var font = ResolveFont();

        foreach (var l in new[] { _fast, _slow, _test })
        {
            l.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(_fontSize));
            if (_fontChoice == 1 && font != null) l.AddThemeFontOverride("font", font);
            else l.RemoveThemeFontOverride("font");
        }

        _fast.Text = _fastText;
        _slow.Text = _slowText;
        _test.Text = _testText;

        ApplyColor(_fast, ref _fastMat, _fastColor, _fastColorGrad, _fastStyle);
        ApplyColor(_slow, ref _slowMat, _slowColor, _slowColorGrad, _slowStyle);

        _test.AddThemeColorOverride("font_color", Colors.White);
        _test.Material = null;

        UpdateExtents();
        UpdatePositions();

        _test.Visible = _show && _testEnabled;
        _test.Modulate = new Color(1, 1, 1, 0.9f);

        _fast.Visible = _show;
        _slow.Visible = _show;
        ApplyAlpha();
    }

    private Font? ResolveFont() => _fontChoice == 1 ? AppFonts.Inter : null;

    private void ApplyColor(Label label, ref ShaderMaterial? mat, Color baseColor, Color gradColor, int style)
    {
        if (style == 0)
        {
            label.Material = null;
            mat = null;
            label.AddThemeColorOverride("font_color", baseColor);
            return;
        }

        label.AddThemeColorOverride("font_color", Colors.White);
        mat ??= new ShaderMaterial { Shader = GradientShader };
        mat.SetShaderParameter("col_a", baseColor);
        mat.SetShaderParameter("col_b", gradColor);
        mat.SetShaderParameter("vertical", style == 2 ? 1.0f : 0.0f);
        label.Material = mat;
    }

    private void UpdateExtents()
    {
        var font = ResolveFont() ?? GetThemeDefaultFont() ?? ThemeDB.FallbackFont;
        int fs = Mathf.Max(1, Mathf.RoundToInt(_fontSize));

        UpdateExtentFor(_fastMat, _fastStyle, font, fs, _fast.Text);
        UpdateExtentFor(_slowMat, _slowStyle, font, fs, _slow.Text);
    }

    private void UpdateExtentFor(ShaderMaterial? mat, int style, Font font, int fs, string text)
    {
        if (mat == null || font == null) return;
        mat.SetShaderParameter("vertical", style == 2 ? 1.0f : 0.0f);

        if (style == 2)
        {
            float th = Math.Max(1f, font.GetHeight(fs));
            mat.SetShaderParameter("origin", (Size.Y - th) * 0.5f);
            mat.SetShaderParameter("extent", th);
        }
        else
        {
            float tw = Math.Max(1f, font.GetStringSize(text, HorizontalAlignment.Left, -1, fs).X);
            mat.SetShaderParameter("origin", (Size.X - tw) * 0.5f);
            mat.SetShaderParameter("extent", tw);
        }
    }

    private void UpdatePositions()
    {
        foreach (var l in new[] { _fast, _slow, _test }) l.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        if (_vertical)
        {
            _fast.OffsetTop += _gap; _fast.OffsetBottom += _gap;
            _slow.OffsetTop -= _gap; _slow.OffsetBottom -= _gap;
        }
        else
        {
            _fast.OffsetLeft += _gap; _fast.OffsetRight += _gap;
            _slow.OffsetLeft -= _gap; _slow.OffsetRight -= _gap;
        }
    }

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

    /// <summary>报告一次判定。early=偏早；column0 为 0 基列号（-1 未知）；hit=false 表示未击打；judge=判定档索引(0最好)；isLn=长条尾部。</summary>
    public void Report(bool early, double offset, int column0, int keys, bool hit, int judge, bool isLn = false)
    {
        if (!_show) return;
        if (!hit && !_showMiss) return;
        if (judge < _judgeThreshold) return; // 只显示所选判定档及更差的判定（0=最好档，即全部）
        if (column0 >= 0 && !ColumnAllowed(column0 + 1, Math.Max(1, keys))) return;
        if (!hit) early = false; // 未击打统一按偏晚

        _fast.Text = _lnSwitch && isLn ? _fastTextLn : _fastText;
        _slow.Text = _lnSwitch && isLn ? _slowTextLn : _slowText;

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
        ApplyAlpha();
    }

    private void ApplyAlpha()
    {
        _fast.Modulate = new Color(1, 1, 1, _fastAlpha);
        _slow.Modulate = new Color(1, 1, 1, _slowAlpha);
    }

    public override void _Process(double delta)
    {
        if (_fastAlpha <= 0 && _slowAlpha <= 0) return;
        float dec = (float)(delta * 1000.0 / _fadeMs);
        _fastAlpha = Mathf.Max(0f, _fastAlpha - dec);
        _slowAlpha = Mathf.Max(0f, _slowAlpha - dec);
        ApplyAlpha();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
        {
            UpdateExtents();
            UpdatePositions();
        }
    }
}
