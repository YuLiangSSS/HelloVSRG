using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 波光（Light Rays）全屏后处理：从屏幕顶端洒下一道道随水波缓缓晃动的光柱。
///
/// 视觉效果：
/// - 一束束从顶部射下的光柱，横向高斯剖面 + 外圈柔光，顶端最亮、越往下越淡
/// - 光柱随深度微微向两侧张开（扩散），整体可倾斜、可缓慢摇摆
/// - 每束光的亮度带多正弦叠加的呼吸感（明暗波动），横向还叠一层水纹调制
/// - 顶端可选一层朦胧光晕（顶光带），模拟贴近水面的亮区
///
/// 通过 <see cref="u_all"/> 选择整屏（含 HUD）或仅轨道区域（HUD 保持清晰）。
/// </summary>
public sealed partial class RaysOverlay : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_intensity = 0.55;   // 光的强度 0..1
uniform float u_density = 0.55;     // 光的密度 0..1（束数）
uniform float u_depth = 0.65;       // 往下延伸 0..1（照到多深）
uniform float u_spread = 0.35;      // 往下扩散 0..1（张开程度）
uniform float u_width = 1.0;        // 光柱宽度倍率
uniform float u_angle = 0.0;        // 整体倾斜角度（度，+右 -左）
uniform float u_sway = 0.35;        // 摇摆幅度 0..1
uniform float u_flicker = 0.45;     // 明暗波动 0..1
uniform float u_topglow = 0.40;     // 顶部光晕 0..1
uniform vec4 u_color : source_color = vec4(0.659, 0.847, 0.941, 1.0);
uniform float u_time = 0.0;
uniform float u_all = 1.0;          // 1 = 整屏, 0 = 仅轨道
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0);
uniform float u_aspect = 1.78;      // 画布宽高比（W/H），光柱宽度按屏高等比

float hash11(float p) {
    p = fract(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return fract(p);
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec3 orig = texture(screen_texture, uv).rgb;

    float t = u_time;
    float v = uv.y;   // 0 = 顶部, 1 = 底部
    float slant = tan(radians(u_angle));

    int cnt = int(floor(6.0 + u_density * 22.0));
    vec3 acc = vec3(0.0);

    for (int i = 0; i < 28; i++) {
        if (i >= cnt) { break; }
        float fi = float(i);
        float hx = hash11(fi * 1.37 + 0.13);            // 顶部锚点 x
        float hw = 0.55 + 0.90 * hash11(fi * 2.11 + 4.73); // 相对宽度
        float ph = hash11(fi * 3.73 + 9.21) * 6.2831853;   // 波动相位
        float sp = 0.50 + 0.90 * hash11(fi * 5.19 + 2.87); // 速度因子

        // 中心线：顶部锚点 + 整体倾斜 + 往下扩散（越往下越向两侧散开）+ 缓慢摇摆
        float center = hx
            + slant * v
            + u_spread * 0.60 * (hx - 0.5) * v
            + u_sway * 0.05 * sin(t * (0.35 + 0.55 * sp) + ph) * (0.2 + 0.8 * v);

        // 光柱宽度：越往下略宽（光在水中发散）；基础宽度按屏高比例
        float w = hw * u_width * (0.011 + 0.009 * u_spread) * (1.0 + 0.45 * v) * u_aspect;

        float dx = (uv.x - center) / max(0.004, w);
        float beam = exp(-dx * dx) + 0.28 * exp(-dx * dx * 0.35); // 高斯核心 + 外圈柔光

        // 往下衰减：reach 由「往下延伸」控制
        float reach = mix(0.16, 1.05, u_depth);
        float atten = exp(-v / reach * 2.4);

        // 明暗波动：双正弦叠加的呼吸感，带纵向相位差
        float fl = 1.0 - u_flicker * 0.5
            + u_flicker * 0.5 * (0.6 * sin(t * (0.9 + 1.3 * sp) + ph)
                               + 0.4 * sin(t * (1.7 + 1.9 * sp) + ph * 1.7 + v * 3.0));

        // 顶端更亮
        float topBoost = 1.0 + (1.0 - v) * 0.6;

        acc += u_color.rgb * beam * atten * fl * topBoost;
    }

    acc *= u_intensity * 0.155;

    // 顶部光晕：顶端一层朦胧亮雾（贴水面的亮区）
    float glow = u_topglow * u_intensity * exp(-v * 6.5) * (0.78 + 0.22 * sin(t * 0.8 + 1.3));
    acc += u_color.rgb * glow * 0.55;

    // 轻微横向水纹调制，让光带更自然
    acc *= 1.0 + 0.10 * u_flicker * sin(uv.x * 26.0 + t * 1.35);

    // 作用范围遮罩
    float mask = 1.0;
    if (u_all < 0.5) {
        mask = smoothstep(u_rect.x - 0.06, u_rect.x + 0.02, uv.x)
             * (1.0 - smoothstep(u_rect.z - 0.02, u_rect.z + 0.06, uv.x));
    }

    COLOR = vec4(orig + acc * mask, 1.0);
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

    /// <summary>全部参数传百分比数值（angle 传角度，width/speed 传倍率百分比）。</summary>
    public void Configure(float strengthPct, float densityPct, float depthPct, float spreadPct,
        float widthPct, float angleDeg, float swayPct, float flickerPct, float topGlowPct,
        Color color, float speedPct, bool allScreen)
    {
        if (!_ready) return;

        _speed = Mathf.Clamp(speedPct / 100f, 0.1f, 5f);
        _mat.SetShaderParameter("u_intensity", Mathf.Clamp(strengthPct / 100f, 0f, 1f));
        _mat.SetShaderParameter("u_density", Mathf.Clamp(densityPct / 100f, 0.1f, 1f));
        _mat.SetShaderParameter("u_depth", Mathf.Clamp(depthPct / 100f, 0.1f, 1f));
        _mat.SetShaderParameter("u_spread", Mathf.Clamp(spreadPct / 100f, 0f, 1f));
        _mat.SetShaderParameter("u_width", Mathf.Clamp(widthPct / 100f, 0.2f, 3f));
        _mat.SetShaderParameter("u_angle", Mathf.Clamp(angleDeg, -40f, 40f));
        _mat.SetShaderParameter("u_sway", Mathf.Clamp(swayPct / 100f, 0f, 1f));
        _mat.SetShaderParameter("u_flicker", Mathf.Clamp(flickerPct / 100f, 0f, 1f));
        _mat.SetShaderParameter("u_topglow", Mathf.Clamp(topGlowPct / 100f, 0f, 1f));
        _mat.SetShaderParameter("u_color", color);
        _mat.SetShaderParameter("u_all", allScreen ? 1f : 0f);
        Visible = strengthPct > 0.5f;
    }

    /// <summary>仅轨道模式：设置轨道区域的归一化左右边界。</summary>
    public void SetRect(float x0, float x1)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
    }

    /// <summary>连击联动：动态调整强度与密度（0..1）。</summary>
    public void SetIntensity(float strength01, float density01)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_intensity", Mathf.Clamp(strength01, 0f, 1f));
        _mat.SetShaderParameter("u_density", Mathf.Clamp(density01, 0.1f, 1f));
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
