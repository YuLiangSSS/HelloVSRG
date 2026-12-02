using Godot;

namespace HelloVSRG.UI;

/// <summary>按键统计的横向占比条，宽度自适应容器，无每帧 StyleBox。</summary>
public sealed partial class KeyUsageBar : Control
{
    public float Ratio { get; set; }
    public Color Tint { get; set; } = Ui.Accent;

    public KeyUsageBar()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(80, Ui.Px(14));
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 4 || h < 2) return;
        DrawRect(new Rect2(0, h * 0.28f, w, h * 0.44f), new Color(1f, 0.95f, 0.86f, 0.06f));
        DrawRect(new Rect2(0, h * 0.28f, w * Mathf.Clamp(Ratio, 0, 1), h * 0.44f), Tint);
        // 右端短刻度，读数更明确。
        DrawRect(new Rect2(w - 1, h * 0.15f, 1, h * 0.7f), new Color(1f, 0.95f, 0.86f, 0.16f));
    }
}
