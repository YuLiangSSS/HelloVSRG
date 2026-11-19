using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 火焰 / 烤火 效果：
/// - 自身 _Draw 画出底部升腾的火焰、暖光与火星
/// - 内部一个全屏 ColorRect + shader 做热扰动（高温导致光线波动/弯曲），并叠一层暖色
///
/// 绘制顺序：先画火焰（父项 _Draw），再由子 ColorRect 的 shader 采样整块画面并扭曲，
/// 所以火焰本身也会随热气轻微变形。
/// </summary>
public sealed partial class FireEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_amp = 0.010;   // 热扰动幅度
uniform float u_speed = 1.0;
uniform float u_time = 0.0;
uniform vec4 u_color : source_color = vec4(1.0, 0.55, 0.22, 1.0);

void fragment() {
    vec2 uv = SCREEN_UV;

    // 越靠底部（靠近火源）热扰动越强，越往上越弱
    float strength = 0.30 + 0.70 * uv.y;

    float t = u_time;
    float w1 = sin(uv.y * 34.0 - t * 3.4 + sin(uv.x * 12.0 + t * 1.5) * 1.7);
    float w2 = sin(uv.y * 16.0 + t * 2.2 + uv.x * 6.0);
    float wave = w1 * 0.7 + w2 * 0.3;

    float amp = u_amp * strength;
    vec2 off = vec2(wave * amp, cos(uv.y * 27.0 - t * 2.8 + uv.x * 8.0) * amp * 0.35);

    vec3 col = texture(screen_texture, clamp(uv + off, vec2(0.0), vec2(1.0))).rgb;

    // 底部暖色微光，越靠底部越明显
    float warm = uv.y * uv.y * 0.30;
    col = mix(col, col * u_color.rgb + u_color.rgb * 0.06, warm);

    COLOR = vec4(col, 1.0);
}
";

    private ColorRect _distort = null!;
    private ShaderMaterial _mat = null!;

    private float _strength = 0.55f;
    private float _height = 0.35f;
    private float _shimmer = 0.45f;
    private float _speed = 1f;
    private float _embers = 0.4f;
    private Color _color = new(1f, 0.48f, 0.18f);
    private float _time;
    private bool _ready;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var shader = new Shader { Code = ShaderCode };
        _mat = new ShaderMaterial { Shader = shader };
        _distort = new ColorRect
        {
            Color = Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _mat,
        };
        _distort.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_distort);

        _ready = true;
    }

    public void Configure(float strength01, float height01, float shimmer01, float speed01,
        float embers01, Color color)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _height = Mathf.Clamp(height01, 0f, 1f);
        _shimmer = Mathf.Clamp(shimmer01, 0f, 1f);
        _speed = Mathf.Clamp(speed01, 0.1f, 5f);
        _embers = Mathf.Clamp(embers01, 0f, 1f);
        _color = color;

        if (_ready)
        {
            _mat.SetShaderParameter("u_amp", 0.012f * _shimmer);
            _mat.SetShaderParameter("u_color", _color);
        }

        Visible = _strength > 0.002f || _shimmer > 0.002f;
        QueueRedraw();
    }

    public void Tick(double delta)
    {
        if (!_ready) return;
        _time += (float)delta * _speed;
        if (_time > 10000f) _time = Mathf.PosMod(_time, 1000f);
        _mat.SetShaderParameter("u_time", _time);
        QueueRedraw();
    }

    /// <summary>连击联动：动态调整火势（0..1）。</summary>
    public void SetStrength(float strength01)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        Visible = _strength > 0.002f || _shimmer > 0.002f;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_strength <= 0.002f && _shimmer <= 0.002f) return;

        float w = Size.X;
        float h = Size.Y;
        if (w <= 1f || h <= 1f) return;

        // 火焰最大高度（像素）
        float flameMax = h * (0.12f + 0.55f * _height);
        DrawGlow(w, h, flameMax);

        if (_strength > 0.002f)
        {
            DrawFlames(w, h, flameMax);
            DrawEmbers(w, h, flameMax);
        }
    }

    private void DrawGlow(float w, float h, float flameMax)
    {
        const int bands = 18;
        float glowH = flameMax * 1.25f;
        float bandH = glowH / bands;
        var baseColor = _color;

        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)bands;              // 0 底部 -> 1 顶部
            float alpha = (1f - t) * (1f - t) * 0.30f * (0.35f + 0.65f * _strength);
            float y = h - glowH + i * bandH;
            DrawRect(new Rect2(0, y, w, bandH + 0.6f), baseColor with { A = alpha });
        }
    }

    private void DrawFlames(float w, float h, float flameMax)
    {
        int count = Mathf.Max(6, Mathf.RoundToInt(w / 58f));
        var outer = _color with { A = 0.22f * (0.4f + 0.6f * _strength) };
        var mid = _color.Lerp(new Color(1f, 0.75f, 0.25f), 0.45f) with { A = 0.26f * (0.4f + 0.6f * _strength) };
        var inner = _color.Lerp(Colors.White, 0.72f) with { A = 0.30f * (0.4f + 0.6f * _strength) };

        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2654435761u);
            float r1 = Hash01(seed);
            float r2 = Hash01(seed ^ 0x9e3779b9u);
            float r3 = Hash01(unchecked(seed * 7u + 3u));

            float x = (i + 0.5f) / count * w + (r1 - 0.5f) * (w / count) * 0.6f;
            float flick = 0.7f + 0.30f * Mathf.Sin(_time * (2.2f + r2 * 3.5f) + r1 * 6.2831f)
                                + 0.10f * Mathf.Sin(_time * 7.3f + r3 * 5f);
            float fh = flameMax * (0.45f + 0.55f * r2) * flick;
            float baseW = (26f + 34f * r3) * (0.55f + 0.45f * _strength);
            float sway = Mathf.Sin(_time * (1.1f + r1 * 1.4f) + i * 1.7f) * baseW * 0.55f;

            DrawFlameLayer(x, h, fh, baseW, sway, outer, 1.0f);
            DrawFlameLayer(x, h, fh * 0.72f, baseW * 0.60f, sway * 0.7f, mid, 1.0f);
            DrawFlameLayer(x, h, fh * 0.42f, baseW * 0.32f, sway * 0.4f, inner, 1.0f);
        }
    }

    private void DrawFlameLayer(float x, float h, float flameH, float baseW, float sway, Color col, float scale)
    {
        if (flameH <= 2f) return;

        var pts = new Vector2[5];
        pts[0] = new Vector2(x - baseW * 0.5f, h + 6f);
        pts[1] = new Vector2(x - baseW * 0.28f, h - flameH * 0.55f);
        pts[2] = new Vector2(x + sway, h - flameH);
        pts[3] = new Vector2(x + baseW * 0.30f, h - flameH * 0.50f);
        pts[4] = new Vector2(x + baseW * 0.5f, h + 6f);
        DrawColoredPolygon(pts, col);
    }

    private void DrawEmbers(float w, float h, float flameMax)
    {
        if (_embers <= 0.002f) return;

        int count = Mathf.RoundToInt(90f * _embers * (0.3f + 0.7f * _strength));
        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2246822519u);
            float rx = Hash01(seed);
            float ry = Hash01(seed ^ 0x9e3779b9u);
            float speed = 18f + 46f * Hash01(unchecked(seed * 5u + 1u));

            float y = Mathf.PosMod(ry * h - _time * speed, h);
            float x = rx * w + Mathf.Sin(_time * (0.8f + rx) + i) * 16f;
            x = Mathf.PosMod(x, w);

            float life = Mathf.Clamp((h - y) / Mathf.Max(1f, flameMax * 2.0f), 0f, 1f);
            float alpha = (0.35f + 0.65f * Hash01(unchecked(seed * 11u + 7u))) * life * _embers;
            var col = _color.Lerp(new Color(1f, 0.92f, 0.45f), 0.6f) with { A = alpha };
            float radius = 1.2f + 2.0f * Hash01(unchecked(seed * 17u + 5u));
            DrawCircle(new Vector2(x, y), radius, col);
        }
    }

    private static float Hash01(uint x)
    {
        unchecked
        {
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
        }
        return (x & 0x00FFFFFF) / 16777215f;
    }
}
