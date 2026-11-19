using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 沙尘暴覆盖层：屏幕上层的沙暴观感。
///
/// - 飞沙：大量细小沙粒贴着横向高速掠过（可换方向），带轻微下坠与上下抖动，
///   拉出短促的运动条纹；
/// - 沙雾：半透明沙尘罩染黄整屏，越靠下越浓（沙尘贴地堆积）；
/// - 尘带：几道横向滚动的沙尘带缓慢飘移，让画面有「一阵一阵」的层次；
/// - 阵风：风速与沙粒密度按双正弦周期性起伏，沙暴一阵大一阵小。
///
/// - 由 PlayScreen 每帧调用 <see cref="Tick"/> 推进（暂停时自然冻结）。
/// - <see cref="SetStrength"/> 供连击联动动态调整沙暴强度。
/// </summary>
public sealed partial class SandstormOverlay : Control
{
    private float _strength = 0.55f;
    private float _particles = 0.6f;
    private float _haze = 0.45f;
    private float _gust = 0.45f;
    private float _speed = 1.2f;
    private float _dir = 1f;          // +1 向右 / -1 向左
    private Color _color = new(0.784f, 0.608f, 0.369f);
    private float _time;

    private const int MaxGrains = 460;
    private const int DustBands = 5;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>全部参数传百分比（dir 传 +1 / -1）。</summary>
    public void Configure(float strengthPct, float particlesPct, float hazePct, float gustPct,
        float speedPct, float dir, Color color)
    {
        _strength = Mathf.Clamp(strengthPct / 100f, 0f, 1f);
        _particles = Mathf.Clamp(particlesPct / 100f, 0f, 1f);
        _haze = Mathf.Clamp(hazePct / 100f, 0f, 1f);
        _gust = Mathf.Clamp(gustPct / 100f, 0f, 1f);
        _speed = Mathf.Clamp(speedPct / 100f, 0.1f, 5f);
        _dir = dir >= 0f ? 1f : -1f;
        _color = color;
    }

    /// <summary>连击联动：动态调整沙暴强度（0..1）。</summary>
    public void SetStrength(float strength01)
    {
        _strength = Mathf.Clamp(strength01, 0f, 1f);
    }

    public void Tick(double delta)
    {
        _time += (float)delta * _speed;
        if (_time > 100000f) _time = Mathf.PosMod(_time, 10000f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_strength <= 0.002f) return;

        float w = Size.X;
        float h = Size.Y;
        if (w <= 1f || h <= 1f) return;

        // 阵风：风速 / 密度周期性起伏
        float gust = 1f + _gust * (0.55f * Mathf.Sin(_time * 1.05f) + 0.25f * Mathf.Sin(_time * 2.63f + 1.2f));
        gust = Mathf.Clamp(gust, 0.35f, 1.9f);

        DrawHaze(w, h);
        DrawDustBands(w, h, gust);
        DrawGrains(w, h, gust);
    }

    /// <summary>沙雾：整屏罩一层沙色，越靠下越浓（贴地渐浓，细条渐变无硬边）。</summary>
    private void DrawHaze(float w, float h)
    {
        float haze = _haze * _strength;
        if (haze <= 0.002f) return;

        float a = haze * 0.22f;
        DrawRect(new Rect2(0, 0, w, h), _color with { A = a });

        // 贴地更浓：多条细条累积，平滑过渡
        const int strips = 10;
        for (int s = 0; s < strips; s++)
        {
            float fs = s / (float)(strips - 1);              // 0 → 1
            float y0 = h * (0.45f + 0.55f * fs);
            float stripH = h * 0.06f;
            float extra = a * (0.10f + 0.90f * fs * fs);     // 越靠下越浓
            DrawRect(new Rect2(0, y0, w, stripH), _color with { A = extra });
        }
    }

    /// <summary>尘带：几道横向滚动的沙尘带，纵向高斯渐变（无硬边），整带缓慢脉动。</summary>
    private void DrawDustBands(float w, float h, float gust)
    {
        float baseA = 0.10f * _haze * _strength * (0.6f + 0.5f * gust);
        if (baseA <= 0.003f) return;

        const int stripsPerBand = 10;
        for (int b = 0; b < DustBands; b++)
        {
            float fb = b / (float)DustBands;
            float bandY = h * (0.12f + 0.76f * fb) + Mathf.Sin(_time * 0.7f + b * 1.9f) * h * 0.035f;
            float bandH = h * (0.07f + 0.06f * Hash01(unchecked((uint)b * 51u + 9u)));
            // 整带脉动：一阵浓一阵淡
            float pulse = 0.55f + 0.45f * Mathf.Sin(_time * (0.4f + 0.25f * fb) + b * 2.3f);
            float bandA = baseA * pulse * (1f - fb * 0.35f);
            if (bandA <= 0.003f) continue;

            float stripH = bandH / stripsPerBand;
            for (int s = 0; s < stripsPerBand; s++)
            {
                // 纵向高斯剖面：中心最浓，上下渐隐
                float t = (s + 0.5f) / stripsPerBand - 0.5f;         // -0.5..0.5
                float a = bandA * Mathf.Exp(-9f * t * t);
                if (a <= 0.002f) continue;
                DrawRect(new Rect2(0, bandY - bandH / 2f + s * stripH, w, stripH + 0.6f),
                    _color with { A = a });
            }
        }
    }

    /// <summary>飞沙：贴地高速掠过的沙粒，拉出短促的运动条纹。</summary>
    private void DrawGrains(float w, float h, float gust)
    {
        if (_particles <= 0.002f) return;

        int count = Mathf.RoundToInt(MaxGrains * _particles * (0.35f + 0.65f * _strength) * Mathf.Clamp(gust * 0.6f, 0.5f, 1.2f));

        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2246822519u);
            float rx = Hash01(seed);
            float ry = Hash01(seed ^ 0x9e3779b9u);
            float sp = 0.6f + 0.9f * Hash01(unchecked(seed * 5u + 1u));
            float size = 0.8f + 1.4f * Hash01(unchecked(seed * 11u + 7u));
            float wobAmp = 2f + 8f * Hash01(unchecked(seed * 13u + 3u));
            float wobFreq = 1.5f + 3.5f * Hash01(unchecked(seed * 17u + 9u));

            // 横向高速移动（阵风加速）+ 轻微下坠 + 上下抖动
            float x = Mathf.PosMod(rx * w + _dir * _time * (160f + 300f * sp) * gust, w);
            float y = Mathf.PosMod(ry * h * 0.92f + _time * (8f + 22f * sp) + Mathf.Sin(_time * wobFreq + i) * wobAmp, h);

            float len = (6f + 18f * sp) * gust * _dir;
            float a = (0.28f + 0.5f * Hash01(unchecked(seed * 19u + 5u))) * _strength
                      * Mathf.Clamp(0.55f + 0.45f * gust, 0.5f, 1.1f);
            DrawLine(new Vector2(x, y), new Vector2(x - len, y - len * 0.10f), _color with { A = a }, size, true);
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
