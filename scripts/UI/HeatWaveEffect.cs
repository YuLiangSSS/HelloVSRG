using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 热浪（Heat Wave）全屏后处理。
///
/// 实现方式：一个铺满屏幕的 ColorRect + canvas_item shader，用
/// <c>hint_screen_texture</c> 读取已经画好的画面，再按正弦波做横向/纵向折射，
/// 可选叠加模糊与暖色微光。连击越高，覆盖高度从屏幕底部往上长，满连击时覆盖整屏。
///
/// 只在覆盖量 &gt; 0 时显示，平时完全不参与渲染，零开销。
/// 所有视觉参数都由 Mod 参数驱动（<see cref="Configure"/> 接收百分比）。
/// </summary>
public sealed partial class HeatWaveEffect : Control
{
    /// <summary>热浪 shader（内嵌，避免额外资源管线）。</summary>
    private const string ShaderCode = @"
shader_type canvas_item;

// 读取屏幕上已经绘制好的内容（自动触发 back-buffer 拷贝）
uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

// 覆盖高度：0 = 不生效，1 = 覆盖整屏（从底部往上）
uniform float u_coverage = 0.0;
// 强度 0..1：整体缩放折射幅度与暖光
uniform float u_strength = 0.65;
// 折射幅度倍率（1 = 基准）
uniform float u_amplitude = 1.0;
// 波纹密度倍率（1 = 基准）
uniform float u_frequency = 1.0;
// 动画速度倍率
uniform float u_speed = 1.0;
// 暖光/提亮强度 0..1
uniform float u_glow = 0.35;
// 染色颜色（用户自选）
uniform vec4 u_tint : source_color = vec4(1.0, 0.85, 0.66, 1.0);
// 染色强度 0..1
uniform float u_tint_mix = 1.0;
// 色温：0 = 冷（偏蓝），0.5 = 中性，1 = 暖（偏橙）
uniform float u_temperature = 0.5;
// 覆盖边缘过渡带宽度 0..1（越大越柔）
uniform float u_softness = 0.22;
// 纵向折射占横向的比例 0..1
uniform float u_vertical = 0.4;
// 模糊强度 0..1
uniform float u_blur = 0.15;
// 由 C# 每帧推进的时间（暂停时冻结）
uniform float u_time = 0.0;

void fragment() {
    vec2 uv = SCREEN_UV;
    // 底部为 0，顶部为 1
    float from_bottom = 1.0 - uv.y;

    // 覆盖区域：u_coverage 以下实心覆盖，再往上用一段软过渡淡出。
    // 当 u_coverage = 1 时整屏覆盖。
    float soft = max(0.001, u_softness);
    float mask = 1.0 - smoothstep(u_coverage, u_coverage + soft, from_bottom);
    // u_coverage 极小时彻底关闭，防止出现半屏残影
    mask *= step(0.0005, u_coverage);

    // 多层正弦叠加：横向为主、纵向按 u_vertical 混合，越靠底部越强
    float t = u_time;
    float f = u_frequency;
    float w1 = sin(from_bottom * 34.0 * f - t * 3.2 + sin(uv.x * 13.0 * f + t * 1.4) * 1.6);
    float w2 = sin(from_bottom * 15.0 * f + t * 2.3 + uv.x * 5.0 * f);
    float wave = w1 * 0.72 + w2 * 0.28;

    float amp = 0.010 * u_amplitude * u_strength;
    vec2 offset;
    offset.x = wave * amp * mask;
    offset.y = cos(from_bottom * 24.0 * f - t * 2.6 + uv.x * 8.0 * f) * amp * u_vertical * mask;

    vec2 suv = clamp(uv + offset, vec2(0.0), vec2(1.0));
    vec3 col = texture(screen_texture, suv).rgb;

    // 模糊：十字 4 向采样平均
    float b = u_blur * 0.006;
    if (b > 0.0001) {
        vec3 blur_col = col;
        blur_col += texture(screen_texture, clamp(suv + vec2(b, 0.0), vec2(0.0), vec2(1.0))).rgb;
        blur_col += texture(screen_texture, clamp(suv - vec2(b, 0.0), vec2(0.0), vec2(1.0))).rgb;
        blur_col += texture(screen_texture, clamp(suv + vec2(0.0, b), vec2(0.0), vec2(1.0))).rgb;
        blur_col += texture(screen_texture, clamp(suv - vec2(0.0, b), vec2(0.0), vec2(1.0))).rgb;
        col = blur_col / 5.0;
    }

    // 色温与染色：把用户选的颜色按色温（冷↔暖）做一次偏色，再按强度混进画面
    vec3 cool = vec3(0.80, 0.92, 1.15);
    vec3 warmc = vec3(1.15, 0.88, 0.66);
    float temp = clamp(u_temperature, 0.0, 1.0);
    vec3 temp_tint = temp < 0.5
        ? mix(cool, vec3(1.0), temp * 2.0)
        : mix(vec3(1.0), warmc, (temp - 0.5) * 2.0);
    vec3 eff_tint = u_tint.rgb * temp_tint;

    float glow = mask * u_strength * u_glow * u_tint_mix;
    vec3 tinted = col * eff_tint + eff_tint * 0.05;
    col = mix(col, tinted, clamp(glow, 0.0, 1.0));

    COLOR = vec4(col, 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;

    /// <summary>当前平滑后的覆盖量（0..1）。</summary>
    private float _coverage;

    /// <summary>目标覆盖量（0..1），由连击驱动。</summary>
    private float _target;

    /// <summary>自累计的动画时间（暂停时不推进）。</summary>
    private float _time;

    private float _strength = 0.65f;
    private float _amplitude = 1f;
    private float _frequency = 1f;
    private float _speed = 1f;
    private float _glow = 0.35f;
    private Color _tint = new(1f, 0.85f, 0.66f);
    private float _tintMix = 1f;
    private float _temperature = 0.5f;
    private float _ease = 1f;
    private float _softness = 0.22f;
    private float _vertical = 0.4f;
    private float _blur = 0.15f;
    private bool _ready;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var shader = new Shader { Code = ShaderCode };
        _mat = new ShaderMaterial { Shader = shader };

        _rect = new ColorRect
        {
            Color = Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _mat,
        };
        _rect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_rect);

        PushParams();
        Visible = false;
        _ready = true;
    }

    /// <summary>
    /// 从 Mod 参数配置（除 tint 外都传百分比数值）：
    /// strength 0~100、amplitude 10~300、frequency 20~300、speed 20~400、
    /// glow 0~100、softness 5~60、vertical 0~100、blur 0~100；
    /// tint 为染色颜色、tintStrengthPct 0~100、temperaturePct 0~100（50 中性）、
    /// easePct 为覆盖过渡速度 20~300（100 = 默认）。
    /// </summary>
    public void Configure(float strengthPct, float amplitudePct, float frequencyPct, float speedPct,
        float glowPct, float softnessPct, float verticalPct, float blurPct,
        Color tint, float tintStrengthPct, float temperaturePct, float easePct = 100f)
    {
        _strength = Mathf.Clamp(strengthPct / 100f, 0f, 1f);
        _amplitude = Mathf.Clamp(amplitudePct / 100f, 0.05f, 3f);
        _frequency = Mathf.Clamp(frequencyPct / 100f, 0.2f, 3f);
        _speed = Mathf.Clamp(speedPct / 100f, 0.05f, 8f);
        _glow = Mathf.Clamp(glowPct / 100f, 0f, 1f);
        _tint = tint;
        _tintMix = Mathf.Clamp(tintStrengthPct / 100f, 0f, 1f);
        _temperature = Mathf.Clamp(temperaturePct / 100f, 0f, 1f);
        _ease = Mathf.Clamp(easePct / 100f, 0.1f, 5f);
        _softness = Mathf.Clamp(softnessPct / 100f, 0.01f, 1f);
        _vertical = Mathf.Clamp(verticalPct / 100f, 0f, 2f);
        _blur = Mathf.Clamp(blurPct / 100f, 0f, 1f);
        if (_ready) PushParams();
    }

    /// <summary>
    /// 每帧推进。<paramref name="comboLevel"/> = 连击 / 满覆盖连击数（0..1）。
    /// 覆盖高度用指数缓出（非线性）过渡：一开始上升快、接近目标时变慢，
    /// 视觉上就是从底部「涌上来」再稳稳停住；断连时回落也平滑。
    /// </summary>
    public void Tick(double delta, float comboLevel)
    {
        if (!_ready) return;

        _target = Mathf.Clamp(comboLevel, 0f, 1f);

        float rate = _target > _coverage ? 4.5f : 7.0f;
        float factor = 1f - Mathf.Exp(-rate * _ease * (float)delta);
        _coverage = Mathf.Lerp(_coverage, _target, factor);
        if (Mathf.Abs(_coverage - _target) < 0.0005f) _coverage = _target;

        bool active = _coverage > 0.002f && _strength > 0.001f;
        Visible = active;
        if (!active) return;

        _time += (float)delta * _speed;
        _mat.SetShaderParameter("u_time", _time);
        _mat.SetShaderParameter("u_coverage", _coverage);
    }

    /// <summary>暂停时冻结动画。</summary>
    public void Freeze() => Visible = false;

    private void PushParams()
    {
        _mat.SetShaderParameter("u_strength", _strength);
        _mat.SetShaderParameter("u_amplitude", _amplitude);
        _mat.SetShaderParameter("u_frequency", _frequency);
        _mat.SetShaderParameter("u_speed", _speed);
        _mat.SetShaderParameter("u_glow", _glow);
        _mat.SetShaderParameter("u_tint", _tint);
        _mat.SetShaderParameter("u_tint_mix", _tintMix);
        _mat.SetShaderParameter("u_temperature", _temperature);
        _mat.SetShaderParameter("u_softness", _softness);
        _mat.SetShaderParameter("u_vertical", _vertical);
        _mat.SetShaderParameter("u_blur", _blur);
        _mat.SetShaderParameter("u_coverage", _coverage);
        _mat.SetShaderParameter("u_time", _time);
    }
}
