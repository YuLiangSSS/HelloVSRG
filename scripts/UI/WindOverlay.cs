using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩区域的「被风吹弯」显示层。
///
/// 实现方式：PlayScreen 把整个轨道层（轨道背景、mania-stage 装饰条、音符、判定线）
/// 渲染进一个透明背景的 <see cref="SubViewport"/>，这里用铺满屏幕的 TextureRect +
/// shader 对这张「只有轨道层」的纹理按高度做横向偏移（底部不动、越往上偏移越大）。
///
/// 这样做的关键好处：
/// 1) 纹理里只有轨道层，轨道外是透明 —— 弯曲后腾出的区域直接露出背景图，
///    不会像整屏后处理那样把背景一起拷贝、在两侧留下原位置残影；
/// 2) 轨道层按原样（含皮肤自带的 alpha）渲染，再原样贴回，不会改变透明度；
/// 3) mania-stage 装饰条与轨道画在同一层，会一起被吹弯，不会出现「只有轨道背景动」。
/// </summary>
public sealed partial class WindEffect : TextureRect
{
    private const string ShaderCode = @"
shader_type canvas_item;
// SubViewport 的透明纹理是预乘 alpha 的，用预乘混合直接贴回，颜色/透明度才不会变形
render_mode blend_premul_alpha;

uniform float u_strength = 0.0;   // 0..1 风力
uniform float u_dir = 1.0;        // +1 右 / -1 左（可为 -1..1 的连续值，用于来回变）
uniform float u_gust = 0.3;       // 阵风抖动 0..1
uniform float u_base_y = 0.85;    // 根部（判定线）归一化 Y
uniform float u_time = 0.0;
uniform int u_curve_mode = 2;     // 0=直线倾斜 1=S形 2=树干弧线
uniform float u_amount = 0.07;    // 最大横向位移（屏宽比例）

void fragment() {
    vec2 uv = UV;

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
    float off = u_dir * u_strength * u_amount * curve * sway;

    // 内容向右移动 = 采样点向左取；夹在 0..1 防止采到纹理外。
    vec2 suv = vec2(clamp(uv.x - off, 0.0, 1.0), uv.y);
    COLOR = texture(TEXTURE, suv);
}
";

    private ShaderMaterial _mat = null!;
    private float _time;
    private float _strength;
    private float _dir = 1f;
    private float _gust = 0.3f;
    private float _baseY = 0.85f;
    private int _curveMode = 2;
    private bool _ready;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.Scale;

        _mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        Material = _mat;
        // 把 Configure 在进入场景树之前存下的参数补推一次
        _mat.SetShaderParameter("u_strength", _strength);
        _mat.SetShaderParameter("u_dir", _dir);
        _mat.SetShaderParameter("u_gust", _gust);
        _mat.SetShaderParameter("u_base_y", _baseY);
        _mat.SetShaderParameter("u_curve_mode", _curveMode);
        Visible = true;
        _ready = true;
    }

    public void Configure(float strength01, float dir, float gust01, float baseY01, int curveMode)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _dir = dir >= 0f ? 1f : -1f;
        _gust = Mathf.Clamp(gust01, 0f, 1f);
        _baseY = Mathf.Clamp(baseY01, 0.05f, 0.99f);
        _curveMode = Mathf.Clamp(curveMode, 0, 2);
        if (!_ready) return;
        _mat.SetShaderParameter("u_strength", _strength);
        _mat.SetShaderParameter("u_dir", _dir);
        _mat.SetShaderParameter("u_gust", _gust);
        _mat.SetShaderParameter("u_base_y", _baseY);
        _mat.SetShaderParameter("u_curve_mode", _curveMode);
        // 这个节点是轨道层唯一的显示出口：风力为 0 时也必须显示（恒等变换），
        // 否则把风力调到 0 会让整个游玩区域消失。
        Visible = true;
    }

    /// <summary>每帧更新风向（-1..1；来回变模式下是连续值）。</summary>
    public void SetDirection(float dir)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_dir", Mathf.Clamp(dir, -1f, 1f));
    }

    /// <summary>更新根部（判定线）归一化 Y。</summary>
    public void SetBaseY(float baseY01)
    {
        _baseY = Mathf.Clamp(baseY01, 0.05f, 0.99f);
        if (!_ready) return;
        _mat.SetShaderParameter("u_base_y", _baseY);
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
