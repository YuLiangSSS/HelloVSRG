using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 热浪（Heat Wave）全屏后处理。
///
/// 实现方式：一个铺满屏幕的 ColorRect + canvas_item shader，用
/// <c>hint_screen_texture</c> 读取已经画好的画面，再按正弦波做横向/纵向折射，
/// 并叠一层暖色微光。连击越高，<see cref="u_coverage"/> 越大，热浪的覆盖高度
/// 从屏幕底部往上长，满连击时覆盖整屏。
///
/// 只在覆盖量 &gt; 0 时显示，平时完全不参与渲染，零开销。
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
// 强度 0..1：控制折射幅度与暖光
uniform float u_strength = 0.6;
// 动画速度
uniform float u_speed = 1.0;
// 由 C# 每帧推进的时间（暂停时冻结）
uniform float u_time = 0.0;

void fragment() {
    vec2 uv = SCREEN_UV;
    // 底部为 0，顶部为 1
    float from_bottom = 1.0 - uv.y;

    // 覆盖区域：u_coverage 以下实心覆盖，再往上用一段软过渡淡出。
    // 当 u_coverage = 1 时整屏覆盖、没有过渡带（真正铺满）。
    float soft = 0.22;
    float mask = 1.0 - smoothstep(u_coverage, u_coverage + soft, from_bottom);
    // u_coverage 极小时彻底关闭，防止出现半屏残影
    mask *= step(0.0005, u_coverage);

    // 多层正弦叠加：横向为主、纵向轻微，越靠底部越强
    float t = u_time;
    float w1 = sin(from_bottom * 34.0 - t * 3.2 + sin(uv.x * 13.0 + t * 1.4) * 1.6);
    float w2 = sin(from_bottom * 15.0 + t * 2.3 + uv.x * 5.0);
    float wave = w1 * 0.72 + w2 * 0.28;

    float amp = 0.010 * u_strength;
    vec2 offset;
    offset.x = wave * amp * mask;
    offset.y = cos(from_bottom * 24.0 - t * 2.6 + uv.x * 8.0) * amp * 0.4 * mask;

    vec3 col = texture(screen_texture, clamp(uv + offset, vec2(0.0), vec2(1.0))).rgb;

    // 暖色微光 + 轻微提亮，热度越高越明显
    float glow = mask * u_strength;
    vec3 warm = vec3(1.10, 0.90, 0.72);
    col = mix(col, col * warm + vec3(0.04, 0.015, 0.0), glow * 0.35);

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

    private float _strength = 0.6f;
    private float _speed = 1.0f;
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

    /// <summary>设置强度（0..1）与速度倍率。</summary>
    public void Configure(float strength01, float speed)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _speed = Mathf.Clamp(speed, 0.05f, 8f);
        if (_ready) PushParams();
    }

    /// <summary>
    /// 每帧推进。<paramref name="comboLevel"/> = 连击 / 满覆盖连击数（0..1）。
    /// 上升平滑、断连快速回落，避免视觉跳变。
    /// </summary>
    public void Tick(double delta, float comboLevel)
    {
        if (!_ready) return;

        _target = Mathf.Clamp(comboLevel, 0f, 1f);

        float rate = _target > _coverage ? 2.5f : 6.0f;
        _coverage = Mathf.MoveToward(_coverage, _target, rate * (float)delta);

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
        _mat.SetShaderParameter("u_speed", _speed);
        _mat.SetShaderParameter("u_coverage", _coverage);
        _mat.SetShaderParameter("u_time", _time);
    }
}
