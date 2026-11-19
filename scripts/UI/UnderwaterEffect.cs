using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 水下（Underwater）全屏后处理：模拟潜入水底的观感。
///
/// 视觉效果：
/// - 焦散光影：水面透下的光斑随时间一晃一晃（多层正弦网格叠加）
/// - 水波折射：画面轻微扭动
/// - 柔焦模糊：水下视物发虚
/// - 蓝绿色调 + 深度暗角：整体偏冷、四周更暗
/// - 上升气泡：从下往上飘的小气泡
///
/// 通过 <see cref="u_all"/> 选择整屏（含 HUD）或仅轨道区域（HUD 保持清晰）。
/// </summary>
public sealed partial class UnderwaterEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_strength = 0.6;        // 整体强度
uniform float u_caustics = 0.45;       // 焦散光影强度
uniform float u_caustics_scale = 1.0;  // 焦散密度
uniform float u_blur = 0.25;           // 柔焦模糊
uniform vec4 u_tint : source_color = vec4(0.35, 0.72, 0.92, 1.0);
uniform float u_tint_mix = 0.35;       // 染色强度
uniform float u_depth = 0.40;          // 深度暗角
uniform float u_bubbles = 0.35;        // 气泡
uniform float u_wobble = 0.35;         // 水波折射
uniform float u_time = 0.0;
uniform float u_all = 1.0;             // 1 = 整屏, 0 = 仅轨道
uniform float u_aspect = 1.78;         // 画布宽高比（W/H），气泡等比修正用
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0);

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

// 水面焦散：多层扭曲正弦网格，亮线随 t 流动
float caustic(vec2 uv, float t, float scale) {
    vec2 p = uv * (2.4 * scale);
    float v = 0.0;
    for (int n = 1; n <= 4; n++) {
        float fn = float(n);
        p += vec2(sin(t * 0.6 / fn + p.y * 1.7), cos(t * 0.5 / fn + p.x * 1.7)) * 0.35;
        v += abs(sin(p.x * fn * 2.6 + t * 0.8) + sin(p.y * fn * 2.6 - t * 0.7));
    }
    float q = clamp(4.0 - v * 0.5, 0.0, 4.0) / 4.0;
    return pow(q, 4.0);
}

// 上升气泡（14 个随机气泡，y 随时间上升循环；SCREEN_UV.y=0 在屏幕顶部，故取负号让 y 递减 = 向上）
vec3 bubbles(vec2 uv, float t) {
    vec3 acc = vec3(0.0);
    float aspect = u_aspect; // W / H，气泡等比修正
    for (int i = 0; i < 14; i++) {
        float fi = float(i);
        float hx = hash21(vec2(fi, 1.7));
        float hs = hash21(vec2(fi, 8.3));
        float hr = hash21(vec2(fi, 3.1));
        float x = hx;
        float y = fract(hr - t * (0.020 + hs * 0.035));
        float r = 0.005 + hr * 0.010;

        vec2 d = uv - vec2(x, y);
        d.x *= aspect; // 等比修正，保证是正圆
        float dist = length(d);
        if (dist < r) {
            float ring = smoothstep(r, r * 0.86, dist) - smoothstep(r * 0.86, r * 0.55, dist);
            float shine = smoothstep(r * 0.4, r * 0.1, length(d - vec2(-r * 0.25, r * 0.25)));
            acc += vec3(0.75, 0.92, 1.0) * (ring * 0.85 + shine * 0.45 + 0.05);
        }
    }
    return acc;
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec3 orig = texture(screen_texture, uv).rgb;
    float t = u_time;

    // 水波折射
    vec2 wob = vec2(
        sin(uv.y * 18.0 + t * 1.3) * 0.7 + sin(uv.y * 7.0 - t * 0.9) * 0.3,
        cos(uv.x * 16.0 - t * 1.1)
    ) * 0.004 * u_wobble * u_strength;
    vec2 suv = clamp(uv + wob, vec2(0.0), vec2(1.0));

    // 柔焦模糊（十字 5 点采样）
    vec3 col = texture(screen_texture, suv).rgb;
    float b = u_blur * 0.006 * u_strength;
    if (b > 0.0001) {
        col = col * 0.36
            + texture(screen_texture, clamp(suv + vec2(b, 0.0), vec2(0.0), vec2(1.0))).rgb * 0.16
            + texture(screen_texture, clamp(suv - vec2(b, 0.0), vec2(0.0), vec2(1.0))).rgb * 0.16
            + texture(screen_texture, clamp(suv + vec2(0.0, b), vec2(0.0), vec2(1.0))).rgb * 0.16
            + texture(screen_texture, clamp(suv - vec2(0.0, b), vec2(0.0), vec2(1.0))).rgb * 0.16;
    }

    // 焦散光影
    float ca = caustic(uv, t, u_caustics_scale) * u_caustics * u_strength;
    col += vec3(0.72, 0.93, 1.0) * ca * 0.28;

    // 蓝绿色调
    float tm = u_tint_mix * u_strength;
    col = mix(col, col * u_tint.rgb + u_tint.rgb * 0.03, tm * 0.5);

    // 深度暗角：四周压暗，顶部透一点水面光（SCREEN_UV.y=0 在屏幕顶部，用 1.0 - uv.y 取「距顶部深度」）
    float depth = u_depth * u_strength;
    float vig = smoothstep(1.15, 0.2, length((uv - vec2(0.5, 0.52)) * vec2(1.05, 1.0)));
    col *= 1.0 - depth * 0.32 * (1.0 - vig);
    col += vec3(0.12, 0.30, 0.42) * depth * 0.12 * smoothstep(0.72, 1.0, 1.0 - uv.y);

    // 气泡
    col += bubbles(uv, t) * u_bubbles * u_strength;

    // 作用范围遮罩
    float mask = 1.0;
    if (u_all < 0.5) {
        mask = smoothstep(u_rect.x - 0.06, u_rect.x + 0.02, uv.x)
             * (1.0 - smoothstep(u_rect.z - 0.02, u_rect.z + 0.06, uv.x));
    }

    COLOR = vec4(mix(orig, col, mask), 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private float _time;
    private float _speed = 1f;
    private bool _ready;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var shader = new Shader { Code = ShaderCode };
        _mat = new ShaderMaterial { Shader = shader };
        _rect = new ColorRect { Color = Colors.White, MouseFilter = MouseFilterEnum.Ignore, Material = _mat };
        _rect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_rect);

        Visible = false;
        _ready = true;
    }

    /// <summary>全部参数传 0..1 百分比（causticsScale 传倍率，speed 传倍率）。</summary>
    public void Configure(float strength, float caustics, float causticsScale, float blur,
        Color tint, float tintMix, float depth, float bubbles, float wobble, float speed, bool allScreen)
    {
        if (!_ready) return;
        _speed = Mathf.Clamp(speed, 0.1f, 5f);
        _mat.SetShaderParameter("u_strength", Mathf.Clamp(strength, 0f, 1f));
        _mat.SetShaderParameter("u_caustics", Mathf.Clamp(caustics, 0f, 1f));
        _mat.SetShaderParameter("u_caustics_scale", Mathf.Clamp(causticsScale, 0.3f, 3f));
        _mat.SetShaderParameter("u_blur", Mathf.Clamp(blur, 0f, 1f));
        _mat.SetShaderParameter("u_tint", tint);
        _mat.SetShaderParameter("u_tint_mix", Mathf.Clamp(tintMix, 0f, 1f));
        _mat.SetShaderParameter("u_depth", Mathf.Clamp(depth, 0f, 1f));
        _mat.SetShaderParameter("u_bubbles", Mathf.Clamp(bubbles, 0f, 1f));
        _mat.SetShaderParameter("u_wobble", Mathf.Clamp(wobble, 0f, 1f));
        _mat.SetShaderParameter("u_all", allScreen ? 1f : 0f);
        Visible = strength > 0.0005f;
    }

    public void SetRect(float x0, float x1)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
    }

    /// <summary>连击联动：动态调整气泡量（0..1）。</summary>
    public void SetBubbles(float bubbles01)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_bubbles", Mathf.Clamp(bubbles01, 0f, 1f));
    }

    public void Tick(double delta)
    {
        if (!_ready) return;
        _time += (float)delta * _speed;
        if (_time > 100000f) _time = Mathf.PosMod(_time, 10000f);
        _mat.SetShaderParameter("u_time", _time);
        _mat.SetShaderParameter("u_aspect", Size.X / Mathf.Max(1f, Size.Y));
    }
}
