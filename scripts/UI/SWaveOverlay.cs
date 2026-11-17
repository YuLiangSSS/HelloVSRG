using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// S 形扭曲：把画面按高度做正弦横向偏移（x += amp * sin(2π·waves·y + phase)），
/// 让笔直的轨道变成波浪 / S 形。
///
/// - 只扭曲轨道时用一个横向矩形遮罩限定在游玩区域，HUD 保持笔直
/// - 全屏模式则整块画面（含 HUD）一起扭曲
/// </summary>
public sealed partial class SWaveEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;

uniform float u_amp = 0.02;     // 横向偏移幅度（UV）
uniform float u_waves = 3.0;    // 纵向完整波的数量
uniform float u_time = 0.0;     // 相位（随时间流动）
uniform float u_all = 0.0;      // 1 = 全屏扭曲，0 = 只轨道
uniform float u_diag = 0.0;     // 1 = 斜向波形
uniform float u_crest = 0.0;    // 波峰左右偏移（-1..1）
uniform vec4 u_rect = vec4(0.0, 0.0, 1.0, 1.0); // 轨道范围 x0,_,x1,_

void fragment() {
    vec2 uv = SCREEN_UV;

    // 横向：相位只随 y 变化；斜向：相位再叠加 x，使波峰整体倾斜
    float phaseY = uv.y + (u_diag > 0.5 ? uv.x * 0.35 : 0.0);
    float phase = u_time + phaseY * 6.2831853 * u_waves;
    float wave = sin(phase) + u_crest;
    float off = wave * u_amp;
    vec2 offset = vec2(off, u_diag > 0.5 ? off * 0.30 : 0.0);

    float mask = 1.0;
    if (u_all < 0.5) {
        mask = smoothstep(u_rect.x - 0.06, u_rect.x + 0.02, uv.x)
             * (1.0 - smoothstep(u_rect.z - 0.02, u_rect.z + 0.06, uv.x));
    }

    vec3 orig = texture(screen_texture, uv).rgb;
    vec3 bent = texture(screen_texture, clamp(uv + offset, vec2(0.0), vec2(1.0))).rgb;
    COLOR = vec4(mix(orig, bent, mask), 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private float _time;
    private float _speed;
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

    public void Configure(float amplitude01, float waves, float speed01, bool allScreen,
        bool diagonal = false, float crestOffset = 0f)
    {
        if (!_ready) return;
        _speed = Mathf.Clamp(speed01, 0f, 5f);
        _mat.SetShaderParameter("u_amp", Mathf.Clamp(amplitude01, 0f, 1f) * 0.055f);
        _mat.SetShaderParameter("u_waves", Mathf.Clamp(waves, 0.5f, 12f));
        _mat.SetShaderParameter("u_all", allScreen ? 1f : 0f);
        _mat.SetShaderParameter("u_diag", diagonal ? 1f : 0f);
        _mat.SetShaderParameter("u_crest", Mathf.Clamp(crestOffset, -1f, 1f));
        Visible = amplitude01 > 0.0005f;
    }

    public void SetRect(float x0, float x1)
    {
        if (!_ready) return;
        _mat.SetShaderParameter("u_rect", new Vector4(x0, 0f, x1, 1f));
    }

    public void Tick(double delta)
    {
        if (!_ready) return;
        _time += (float)delta * _speed * Mathf.Tau;
        if (_time > Mathf.Tau * 1000f) _time = Mathf.PosMod(_time, Mathf.Tau);
        _mat.SetShaderParameter("u_time", _time);
    }
}
