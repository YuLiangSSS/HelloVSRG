using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 画面撕裂：间歇性触发。随机等待一段时间后，进入一次短暂的「撕裂」——
/// 屏幕按横条切分、每条随机左右错位，持续很短时间后复原，再隔一阵重复。
///
/// - u_all = 1：整屏撕裂（含 HUD）
/// - u_all = 0：只撕裂轨道区域（用横向遮罩），HUD 保持稳定
/// </summary>
public sealed partial class TearEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_amount = 0.03;   // 最大错位（UV）
uniform float u_bands = 14.0;    // 横向条带数量
uniform float u_chance = 0.55;   // 每条带发生撕裂的概率
uniform float u_time = 0.0;      // 撕裂期间图案的刷新时间
uniform float u_active = 0.0;    // 1 = 正在撕裂，0 = 正常画面
uniform float u_chroma = 0.0;    // RGB 色差强度 0..1
uniform float u_all = 1.0;
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0);

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec3 orig = texture(screen_texture, uv).rgb;
    vec3 col = orig;

    if (u_active >= 0.5) {
        float band = floor(uv.y * u_bands);
        float t = floor(u_time);
        float h = hash21(vec2(band, t));
        float r2 = hash21(vec2(band + 17.0, t + 3.0));

        // 只有一部分条带会撕裂
        float active = step(1.0 - u_chance, r2);
        float off = (h * 2.0 - 1.0) * u_amount * active;

        float mask = 1.0;
        if (u_all < 0.5) {
            mask = smoothstep(u_rect.x - 0.06, u_rect.x + 0.02, uv.x)
                 * (1.0 - smoothstep(u_rect.z - 0.02, u_rect.z + 0.06, uv.x));
        }

        vec3 torn = texture(screen_texture, clamp(uv + vec2(off, 0.0), vec2(0.0), vec2(1.0))).rgb;

        if (u_chroma > 0.0001) {
            vec2 suv = clamp(uv + vec2(off, 0.0), vec2(0.0), vec2(1.0));
            vec2 c = vec2(u_chroma * 0.005, 0.0);
            torn.r = texture(screen_texture, clamp(suv + c, vec2(0.0), vec2(1.0))).r;
            torn.b = texture(screen_texture, clamp(suv - c, vec2(0.0), vec2(1.0))).b;
        }

        // 撕裂缝里混一点暗色，让断裂感更明显
        float fr = fract(uv.y * u_bands);
        float seam = 1.0 - smoothstep(0.0, 0.035, min(fr, 1.0 - fr));
        torn *= mix(1.0, 0.55, seam * active * 0.5);

        col = mix(orig, torn, mask);
    }

    COLOR = vec4(col, 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private readonly Random _rng = new();

    private float _refresh = 1f;
    private float _intervalSec = 6f;
    private float _durationSec = 0.2f;
    private float _time;

    private bool _active;
    private double _activeRemaining;
    private double _gapRemaining;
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
        _gapRemaining = _intervalSec * 0.5;
    }

    /// <summary>
    /// amount01 幅度 0..1、bands 条带数、chance01 撕裂密度 0..1、
    /// intervalSec 平均间隔秒、durationMs 撕裂时长毫秒、refresh01 撕裂图案刷新速度。
    /// </summary>
    public void Configure(float amount01, int bands, float chance01, float intervalSec,
        int durationMs, float refresh01, bool allScreen, float chroma01 = 0f)
    {
        if (!_ready) return;
        _refresh = Mathf.Clamp(refresh01, 0.2f, 3f);
        _intervalSec = Mathf.Clamp(intervalSec, 1f, 30f);
        _durationSec = Mathf.Clamp(durationMs / 1000f, 0.03f, 1f);

        _mat.SetShaderParameter("u_amount", Mathf.Clamp(amount01, 0f, 1f) * 0.06f);
        _mat.SetShaderParameter("u_bands", Mathf.Clamp(bands, 2, 60));
        _mat.SetShaderParameter("u_chance", Mathf.Clamp(chance01, 0f, 1f));
        _mat.SetShaderParameter("u_chroma", Mathf.Clamp(chroma01, 0f, 1f));
        _mat.SetShaderParameter("u_all", allScreen ? 1f : 0f);
        _mat.SetShaderParameter("u_active", 0f);

        _active = false;
        _activeRemaining = 0;
        _gapRemaining = _intervalSec * (0.4 + _rng.NextDouble() * 0.9);

        Visible = amount01 > 0.0005f && chance01 > 0.0005f;
    }

    public void SetRect(float x0, float x1)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
    }

    public void Tick(double delta)
    {
        if (!_ready || !Visible) return;

        if (_active)
        {
            _activeRemaining -= delta;
            _time += (float)delta * _refresh * 6f;   // 撕裂期间图案几次刷新
            _mat.SetShaderParameter("u_time", _time);
            if (_activeRemaining <= 0)
            {
                _active = false;
                _mat.SetShaderParameter("u_active", 0f);
                // 复原后隔一段随机时间再撕裂
                _gapRemaining = _intervalSec * (0.4 + _rng.NextDouble() * 0.9);
            }
        }
        else
        {
            _gapRemaining -= delta;
            if (_gapRemaining <= 0) StartEpisode();
        }
    }

    private void StartEpisode()
    {
        _active = true;
        _activeRemaining = _durationSec * (0.6 + _rng.NextDouble() * 0.8);
        _time += (float)(_rng.NextDouble() * 37.0); // 每个片段图案不同
        _mat.SetShaderParameter("u_time", _time);
        _mat.SetShaderParameter("u_active", 1f);
    }
}
