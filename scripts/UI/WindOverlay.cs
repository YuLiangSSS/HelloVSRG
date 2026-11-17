using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 「被风吹弯」后处理：铺满屏幕的 ColorRect + shader，读取屏幕画面后按高度做横向偏移
/// （底部不动、越往上偏移越大，像树被风吹弯）。
///
/// 防残影/防渐隐的关键做法：
/// 1) 横向遮罩随弯曲位移一起平移，始终贴合弯过去的轨道轮廓（硬边，不因边缘渐变而渐隐）；
/// 2) 采样 x 夹在真实轨道范围内，弯出去的像素只从轨道自身取，绝不把轨道外的背景
///    （路人、树等）拽进来，因此不会在轨道两侧留下原位置残影。
/// 边缘过渡宽度可由 u_seam 调整（0 = 硬边）。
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
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0); // 遮罩区域 x0,0,x1,1（UV，含斜轨外扩）
uniform vec4 u_clamp_rect = vec4(0.0, 0.0, 1.0, 1.0); // 采样夹取区域（真实轨道 x0,x1，不含外扩）
uniform bool u_use_clamp_rect = false;  // true 时采样 x 夹到 u_clamp_rect，避免拽入背景
uniform float u_seam = 0.0;       // 轨道左右边缘过渡带宽度（UV），0 = 硬边（不渐隐）

void fragment() {
    vec2 uv = SCREEN_UV;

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

    // 遮罩随弯曲一起横向平移：遮罩边界与采样位移同步，遮罩始终贴合弯过去的轨道轮廓，
    // 既不会把轨道外背景纳入（残影），也不会因为遮罩比轨道宽而在两侧露出多余像素。
    float mx0 = u_rect.x + off;
    float mx1 = u_rect.z + off;
    float mx;
    if (u_seam <= 0.0005) {
        mx = step(mx0, uv.x) * step(uv.x, mx1);
    } else {
        mx = smoothstep(mx0 - u_seam, mx0, uv.x)
           * (1.0 - smoothstep(mx1, mx1 + u_seam, uv.x));
    }

    // 采样 x 夹到轨道自身范围内：弯出去的像素只从轨道自身取，绝不把轨道外的背景
    // （路人/树等）拽进来，因此不会在轨道两侧留下「原位置残影」。
    float cx0 = u_use_clamp_rect ? u_clamp_rect.x : u_rect.x;
    float cx1 = u_use_clamp_rect ? u_clamp_rect.z : u_rect.z;
    // 向内缩一点再夹取，避免线性过滤在轨道边缘把紧邻的背景像素（bilinear）带进来。
    float inset = min(0.0025, (cx1 - cx0) * 0.15);
    float sx = clamp(uv.x + off, cx0 + inset, cx1 - inset);
    vec3 bent = texture(screen_texture, vec2(sx, uv.y)).rgb;
    // 轨道内直接输出弯曲采样（不做 orig↔bent 的透明度混合），轨道外输出透明。
    COLOR = vec4(bent, mx);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private float _time;
    private float _strength;
    private float _dir = 1f;
    private float _gust = 0.3f;
    private float _seam;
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

    public void Configure(float strength01, float dir, float gust01, float baseY01, int curveMode, float seam01 = 0f)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
        _dir = dir >= 0f ? 1f : -1f;
        _gust = Mathf.Clamp(gust01, 0f, 1f);
        _seam = Mathf.Clamp(seam01, 0f, 0.5f);
        if (!_ready) return;
        _mat.SetShaderParameter("u_strength", _strength);
        _mat.SetShaderParameter("u_dir", _dir);
        _mat.SetShaderParameter("u_gust", _gust);
        _mat.SetShaderParameter("u_seam", _seam);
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

    /// <summary>每帧更新轨道区域遮罩（归一化 x0/x1，已按斜轨错切外扩）、根部 Y 与边缘过渡宽度。</summary>
    public void SetRect(float x0, float x1, float baseY01, float seam01 = -1f)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
        _mat.SetShaderParameter("u_base_y", Mathf.Clamp(baseY01, 0.05f, 0.99f));
        if (seam01 >= 0f)
        {
            _seam = Mathf.Clamp(seam01, 0f, 0.5f);
            _mat.SetShaderParameter("u_seam", _seam);
        }
    }

    /// <summary>设置采样夹取区域（真实轨道 x0/x1，不含斜轨外扩），防止弯出去的像素拽入背景。</summary>
    public void SetSampleClamp(float x0, float x1, bool use)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_clamp_rect", new Vector4(x0, 0f, x1, 1f));
        _mat.SetShaderParameter("u_use_clamp_rect", use);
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
