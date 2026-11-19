using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 雨幕覆盖层：在屏幕上层按「雨量」绘制随机雨丝。
///
/// - 雨丝位置由索引哈希确定，随时间下落，支持倾斜角度、长度、透明度、颜色。
/// - 由 PlayScreen 每帧调用 <see cref="Tick"/> 推进（暂停时自然冻结）。
/// - 闪电时把 <paramref name="flash"/> 传进来，雨丝会变淡，避免盖住白闪。
/// </summary>
public sealed partial class RainOverlay : Control
{
    private float _amount = 0.5f;
    private float _speed = 1f;
    private float _opacity = 0.6f;
    private float _length = 1f;
    private float _angle;             // 弧度
    private Color _color = new(0.74f, 0.84f, 1f);
    private float _time;
    private float _flash;

    private const int MaxDrops = 380;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>全部参数传百分比（角度传度数）。</summary>
    public void Configure(float amountPct, float speedPct, float opacityPct, float lengthPct,
        float angleDeg, Color color)
    {
        _amount = Mathf.Clamp(amountPct / 100f, 0f, 1f);
        _speed = Mathf.Clamp(speedPct / 100f, 0.1f, 5f);
        _opacity = Mathf.Clamp(opacityPct / 100f, 0f, 1f);
        _length = Mathf.Clamp(lengthPct / 100f, 0.1f, 3f);
        _angle = Mathf.DegToRad(Mathf.Clamp(angleDeg, 0f, 45f));
        _color = color;
    }

    /// <summary>连击联动：动态调整雨量（0..1）。</summary>
    public void SetAmount(float amount01)
    {
        _amount = Mathf.Clamp(amount01, 0f, 1f);
    }

    public void Tick(double delta, float flash)
    {
        _time += (float)delta * _speed;
        _flash = Mathf.Clamp(flash, 0f, 1f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_amount <= 0.001f || _opacity <= 0.001f) return;

        float w = Size.X;
        float h = Size.Y;
        if (w <= 1f || h <= 1f) return;

        int count = Mathf.RoundToInt(MaxDrops * _amount);
        float slant = Mathf.Tan(_angle);
        float alphaBase = _opacity * (1f - _flash * 0.85f);
        if (alphaBase <= 0.001f) return;

        for (int i = 0; i < count; i++)
        {
            uint seed = unchecked((uint)i * 2654435761u);
            float rx = Hash01(seed);
            float ry = Hash01(seed ^ 0x9e3779b9u);
            float sp = 0.55f + 0.9f * Hash01(unchecked(seed * 7u + 13u));
            float len = (14f + 26f * Hash01(unchecked(seed * 11u + 5u))) * _length;

            float y = Mathf.PosMod(ry + _time * (0.7f + 0.9f * sp), 1f) * h;
            float x = Mathf.PosMod(rx * w + y * slant, w);

            float a = alphaBase * (0.35f + 0.65f * Hash01(unchecked(seed * 17u + 3u)));
            var col = _color with { A = a };
            DrawLine(new Vector2(x, y), new Vector2(x - slant * len, y + len), col, 1.4f, true);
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
