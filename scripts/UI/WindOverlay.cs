using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩区域的「被风吹弯」后处理：铺满屏幕的 ColorRect + shader，
/// 读取屏幕纹理后按高度做横向偏移（底部不动、越往上偏移越大，像树被风吹弯），
/// 并用一个横向矩形遮罩限制只作用于轨道区域。
/// </summary>
public sealed partial class WindEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_strength = 0.0;   // 0..1 风力
uniform float u_dir = 1.0;        // +1 右 / -1 左（可为 -1..1 的连续值，用于来回变）
uniform float u_gust = 0.3;       // 阵风抖动 0..1
uniform float u_base_y = 0.85;    // 根部（判定线）归一化 Y
uniform float u_time = 0.0;
uniform int u_curve_mode = 2;     // 0=直线倾斜 1=S形 2=树干弧线
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0); // 轨道区域 x0,0,x1,1（UV）

void fragment() {
    vec2 uv = SCREEN_UV;

    // 只作用在轨道横向范围内。注意：这里对「采样坐标」做渐变，而不是混合两张画面——
    // 若用 mix(orig, bent, mx) 会在边缘把原图和弯曲图叠加，留下半透明的原轨道残影。
    // 用 uv + off*mx 只采样一次，边缘平滑弯曲且完全没有残影。
    float mx = smoothstep(u_rect.x - 0.05, u_rect.x + 0.04, uv.x)
             * (1.0 - smoothstep(u_rect.z - 0.04, u_rect.z + 0.05, uv.x));

    // 由根部往上逐渐增大；根部（判定线）几乎不动
    float h = clamp((u_base_y - uv.y) / max(0.05, u_base_y), 0.0, 1.0);
    float curve;
    if (u_curve_mode == 0) {
        curve = h;                         // 直线倾斜（整体均匀斜）
    } else if (u_curve_mode == 1) {
        curve = h * h * (3.0 - 2.0 * h);   // S 形：两端缓、中段快
    } else {
        curve = pow(h, 1.7);               // 树干弧线：越往上弯得越明显
    }

    float sway = 1.0 + u_gust * (0.35 * sin(u_time * 2.1) + 0.15 * sin(u_time * 5.3 + 1.7));
    float off = u_dir * u_strength * 0.07 * curve * sway;

    // 一次采样：坐标按遮罩渐变，弯曲边缘不残留原画面
    vec3 col = texture(screen_texture, clamp(uv + vec2(off * mx, 0.0), vec2(0.0), vec2(1.0))).rgb;
    COLOR = vec4(col, 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private float _time;
    private float _strength;
    private float _dir = 1f;
    private float _gust = 0.3f;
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

    public void Configure(float strength01, float dir, float gust01, float baseY01, int curveMode)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _dir = dir >= 0f ? 1f : -1f;
        _gust = Mathf.Clamp(gust01, 0f, 1f);
        if (!_ready) return;
        _mat.SetShaderParameter("u_strength", _strength);
        _mat.SetShaderParameter("u_dir", _dir);
        _mat.SetShaderParameter("u_gust", _gust);
        _mat.SetShaderParameter("u_base_y", Mathf.Clamp(baseY01, 0.05f, 0.99f));
        _mat.SetShaderParameter("u_curve_mode", Mathf.Clamp(curveMode, 0, 2));
        Visible = _strength > 0.001f;
    }

    /// <summary>每帧更新风向（-1..1；来回变模式下是连续值）。</summary>
    public void SetDirection(float dir)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_dir", Mathf.Clamp(dir, -1f, 1f));
    }

    /// <summary>更新轨道区域遮罩（归一化 x0/x1）与根部（判定线）归一化 Y。</summary>
    public void SetRect(float x0, float x1, float baseY01)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
        _mat.SetShaderParameter("u_base_y", Mathf.Clamp(baseY01, 0.05f, 0.99f));
    }

    public void Tick(double delta, float speed, float gust01)
    {
        if (!_ready) return;
        _time += (float)delta * Mathf.Clamp(speed, 0.05f, 5f);
        _mat.SetShaderParameter("u_time", _time);
        _mat.SetShaderParameter("u_gust", Mathf.Clamp(gust01, 0f, 1f));
    }
}

/// <summary>
/// 风痕覆盖层：几道淡淡的气流线随风向飘过，让「有风」更直观。
/// 由 PlayScreen 每帧调用 <see cref="Tick"/> 推进。
/// </summary>
public sealed partial class WindLinesOverlay : Control
{
    private float _time;
    private float _dir = 1f;
    private float _strength;
    private float _speed = 1f;
    private float _amount;
    private float _gust;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Tick(double delta, float dir, float strength01, float speed01, float amount01, float gust01)
    {
        _dir = dir >= 0f ? 1f : -1f;
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _speed = Mathf.Clamp(speed01, 0.1f, 5f);
        _amount = Mathf.Clamp(amount01, 0f, 1f);
        _gust = Mathf.Clamp(gust01, 0f, 1f);
        _time += (float)delta * _speed;

        bool active = _amount > 0.001f && _strength > 0.001f;
        Visible = active;
        if (active) QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w <= 1f || h <= 1f) return;

        int count = Mathf.RoundToInt(70f * _amount);
        float alphaBase = 0.16f * _strength;
        if (alphaBase <= 0.002f) return;

        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2246822519u);
            float ry = Hash01(seed);
            float speedVar = 0.5f + 0.9f * Hash01(unchecked(seed * 5u + 1u));
            float len = 120f + 260f * Hash01(unchecked(seed * 9u + 7u));

            float y = ry * h;
            float drift = _time * (0.25f + 0.35f * speedVar) * w * _dir;
            float x = Mathf.PosMod(Hash01(unchecked(seed * 13u + 3u)) * (w + len) + drift, w + len) - len;

            float wave = Mathf.Sin(_time * 1.3f + ry * 12f) * (2f + 6f * _gust);
            float a = alphaBase * (0.4f + 0.6f * Hash01(unchecked(seed * 17u + 9u)));
            var col = new Color(1f, 1f, 1f, a);
            DrawLine(new Vector2(x, y + wave), new Vector2(x + len * _dir, y - wave * 0.5f), col, 1.6f, true);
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
