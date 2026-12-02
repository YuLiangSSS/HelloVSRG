using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 故障（Glitch）效果：把画面切成随机方格区块，部分区块整体位移/错位，
/// 有概率叠加 RGB 色差，并可把「上一界面截图」的方形区块随机贴到画面上。
///
/// 屏幕后处理，覆盖整屏（含 HUD），时间离散刷新（每秒若干次）以制造数字故障感。
/// </summary>
public sealed partial class GlitchEffect : Control
{
    private const string ShaderCode = @"
shader_type canvas_item;

uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;
uniform sampler2D u_other : filter_linear;

uniform float u_prob = 0.30;          // 方块发生故障的概率
uniform float u_block = 48.0;         // 方块边长（像素）
uniform float u_shift = 0.60;         // 位移幅度（相对方块）
uniform float u_chroma_chance = 0.55;
uniform float u_chroma = 0.45;
uniform float u_screen_chance = 0.50; // 故障方块改用上一界面截图的比例
uniform float u_has_other = 0.0;
uniform float u_time = 0.0;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec3 col = texture(screen_texture, uv).rgb;

    vec2 blockSize = max(u_block * SCREEN_PIXEL_SIZE, vec2(0.0001));
    vec2 block = floor(uv / blockSize);
    float t = floor(u_time);

    float h = hash21(block + vec2(t * 0.37, t * 1.71));
    if (h < u_prob) {
        float r = hash21(block + vec2(t + 9.0, 3.0));
        bool useOther = u_has_other > 0.5 && r < u_screen_chance;

        vec2 sh = (vec2(hash21(block + vec2(t + 1.3, 7.7)), hash21(block + vec2(t + 4.1, 2.2))) - 0.5)
                  * u_shift * blockSize * 1.8;
        vec2 srcUv = clamp(uv + sh, vec2(0.0), vec2(1.0));

        vec3 c;
        if (useOther) c = texture(u_other, uv).rgb;
        else c = texture(screen_texture, srcUv).rgb;

        float rc = hash21(block + vec2(t + 13.1, 5.5));
        if (rc < u_chroma_chance) {
            vec2 ca = vec2(u_chroma * 0.006, 0.0);
            if (useOther) {
                c.r = texture(u_other, clamp(uv + ca, vec2(0.0), vec2(1.0))).r;
                c.b = texture(u_other, clamp(uv - ca, vec2(0.0), vec2(1.0))).b;
            } else {
                c.r = texture(screen_texture, clamp(srcUv + ca, vec2(0.0), vec2(1.0))).r;
                c.b = texture(screen_texture, clamp(srcUv - ca, vec2(0.0), vec2(1.0))).b;
            }
        }

        col = c;
    }

    COLOR = vec4(col, 1.0);
}
";

    private ColorRect _rect = null!;
    private ShaderMaterial _mat = null!;
    private ImageTexture? _dummy;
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

        // 没有上一界面截图时也绑定一个 1x1 透明贴图，避免 sampler 为空
        var img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        img.SetPixel(0, 0, new Color(0, 0, 0, 1));
        _dummy = ImageTexture.CreateFromImage(img);

        Visible = false;
        _ready = true;
    }

    /// <summary>参数全部传 0..1 / 像素 / 秒。</summary>
    public void Configure(float probability01, int blockPx, float speed01, float shift01,
        float chromaChance01, float chroma01, float screenChance01, Texture2D? other)
    {
        if (!_ready) return;
        _speed = Mathf.Clamp(speed01, 0.2f, 3f);

        _mat.SetShaderParameter("u_prob", Mathf.Clamp(probability01, 0f, 1f));
        _mat.SetShaderParameter("u_block", Mathf.Clamp(blockPx, 4, 200));
        _mat.SetShaderParameter("u_shift", Mathf.Clamp(shift01, 0f, 1f));
        _mat.SetShaderParameter("u_chroma_chance", Mathf.Clamp(chromaChance01, 0f, 1f));
        _mat.SetShaderParameter("u_chroma", Mathf.Clamp(chroma01, 0f, 1f));
        _mat.SetShaderParameter("u_screen_chance", Mathf.Clamp(screenChance01, 0f, 1f));

        if (other != null)
        {
            _mat.SetShaderParameter("u_other", other);
            _mat.SetShaderParameter("u_has_other", 1f);
        }
        else
        {
            if (_dummy != null) _mat.SetShaderParameter("u_other", _dummy);
            _mat.SetShaderParameter("u_has_other", 0f);
        }

        Visible = probability01 > 0.0005f;
    }

    public void Tick(double delta)
    {
        if (!_ready) return;
        _time += (float)delta * _speed * 7f;   // 每秒刷新次数
        if (_time > 100000f) _time = Mathf.PosMod(_time, 10000f);
        _mat.SetShaderParameter("u_time", _time);
    }
}
