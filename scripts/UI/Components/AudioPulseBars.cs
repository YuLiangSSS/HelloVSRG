using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>播放状态的小型脉冲条，用于 Now Playing 卡片。</summary>
public sealed partial class AudioPulseBars : Control
{
    public Color Tint { get; set; } = Ui.Accent;
    public bool Active { get; set; } = true;

    private double _t;

    public AudioPulseBars()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(Ui.Px(74), Ui.Px(24));
    }

    public override void _Process(double delta)
    {
        if (!Active || Settings.LowPerformanceMode) return;
        _t += delta;
        QueueRedraw();
    }

    public override void _Draw()
    {
        const int bars = 7;
        float gap = Ui.Px(4);
        float barW = Mathf.Max(2f, (Size.X - gap * (bars - 1)) / bars);
        for (int i = 0; i < bars; i++)
        {
            float phase = (float)(_t * 2.6 + i * 0.72);
            float h = Mathf.Lerp(Size.Y * 0.18f, Size.Y * 0.92f,
                Active ? 0.5f + 0.5f * Mathf.Sin(phase) : 0.25f);
            float x = i * (barW + gap);
            DrawRect(new Rect2(x, Size.Y - h, barW, h), Tint with { A = 0.35f + i * 0.06f });
        }
    }
}
