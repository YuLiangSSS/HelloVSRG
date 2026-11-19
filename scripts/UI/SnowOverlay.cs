using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 雪幕覆盖层：在屏幕上层按「雪量」绘制随机雪花。
///
/// - 雪花位置由索引哈希确定，缓慢下落，带正弦横向飘动（左右摇摆）、
///   可调风吹倾斜角度、雪花大小、透明度与颜色。
/// - 与雨丝不同：雪更慢、更大、更飘，大小差异明显。
/// - 由 PlayScreen 每帧调用 <see cref="Tick"/> 推进（暂停时自然冻结）。
/// - <see cref="SetAmount"/> 供连击联动动态调整雪量。
/// </summary>
public sealed partial class SnowOverlay : Control
{
    private float _amount = 0.5f;
    private float _speed = 0.7f;
    private float _size = 1f;
    private float _sway = 0.6f;
    private float _angle;             // 弧度（风吹倾斜）
    private float _opacity = 0.9f;
    private Color _color = new(1f, 1f, 1f);
    private float _time;

    private const int MaxFlakes = 320;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>全部参数传百分比（角度传度数）。</summary>
    public void Configure(float amountPct, float speedPct, float sizePct, float swayPct,
        float angleDeg, float opacityPct, Color color)
    {
        _amount = Mathf.Clamp(amountPct / 100f, 0f, 1f);
        _speed = Mathf.Clamp(speedPct / 100f, 0.1f, 5f);
        _size = Mathf.Clamp(sizePct / 100f, 0.5f, 3f);
        _sway = Mathf.Clamp(swayPct / 100f, 0f, 1f);
        _angle = Mathf.DegToRad(Mathf.Clamp(angleDeg, 0f, 45f));
        _opacity = Mathf.Clamp(opacityPct / 100f, 0f, 1f);
        _color = color;
    }

    /// <summary>连击联动：动态调整雪量（0..1）。</summary>
    public void SetAmount(float amount01)
    {
        _amount = Mathf.Clamp(amount01, 0f, 1f);
    }

    public void Tick(double delta)
    {
        _time += (float)delta * _speed;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_amount <= 0.001f || _opacity <= 0.001f) return;

        float w = Size.X;
        float h = Size.Y;
        if (w <= 1f || h <= 1f) return;

        int count = Mathf.RoundToInt(MaxFlakes * _amount);
        float slant = Mathf.Tan(_angle);

        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2654435761u);
            float rx = Hash01(seed);
            float ry = Hash01(seed ^ 0x9e3779b9u);
            float sp = 0.55f + 0.55f * Hash01(unchecked(seed * 7u + 13u));      // 下落速度因子
            float radius = (1.0f + 2.8f * Hash01(unchecked(seed * 11u + 5u))) * _size;
            float swayAmp = (0.006f + 0.028f * Hash01(unchecked(seed * 13u + 3u))) * _sway * w;
            float swayFreq = 0.25f + 0.9f * Hash01(unchecked(seed * 17u + 9u));
            float phase = Hash01(unchecked(seed * 19u + 21u)) * 6.2831853f;

            // 缓慢下落 + 横向正弦飘动 + 风吹倾斜（越往下偏得越多）
            float y = Mathf.PosMod(ry + _time * (0.045f + 0.055f * sp), 1f) * h;
            float x = Mathf.PosMod(rx * w + y * slant + Mathf.Sin(_time * swayFreq + phase) * swayAmp, w);

            float a = _opacity * (0.45f + 0.55f * Hash01(unchecked(seed * 23u + 7u)));
            DrawCircle(new Vector2(x, y), radius, _color with { A = a });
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
