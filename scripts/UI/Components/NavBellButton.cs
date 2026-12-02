using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 导航栏通知入口：代码绘制的铃铛 + 未读橙点，替代旧的右上角常驻通知按钮。
/// 悬停 / 按下有幽灵底；点击由外部接到 NotificationCenter.Toggle()。
/// </summary>
public sealed partial class NavBellButton : Button
{
    public int Unread
    {
        get => _unread;
        set
        {
            if (_unread == value) return;
            _unread = value;
            QueueRedraw();
        }
    }

    private int _unread;
    private bool _hover;
    private bool _pressed;

    public NavBellButton()
    {
        Flat = true;
        CustomMinimumSize = new Vector2(Ui.Px(38), Ui.Px(38));
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        FocusMode = FocusModeEnum.All;
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, new StyleBoxEmpty());

        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; _pressed = false; QueueRedraw(); };
        ButtonDown += () => { _pressed = true; QueueRedraw(); };
        ButtonUp += () => { _pressed = false; QueueRedraw(); };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        var rect = new Rect2(1, 1, Size.X - 2, Size.Y - 2);
        if (_hover || _pressed || HasFocus())
        {
            DrawRect(rect, Ui.Accent with { A = _pressed ? 0.12f : 0.06f });
            DrawRect(rect, Ui.Accent with { A = 0.4f }, false, 1f);
        }

        var c = Size * 0.5f;
        var color = _hover ? Colors.White : Ui.TextDim;
        float w = Size.X * 0.3f;

        // 钟罩：上半圆 + 两道斜摆边 + 底线 + 顶钮 + 钟舌
        DrawArc(new Vector2(c.X, c.Y - w * 0.18f), w, Mathf.Pi, Mathf.Tau, 24, color, 1.6f, true);
        DrawLine(new Vector2(c.X - w, c.Y - w * 0.18f), new Vector2(c.X - w * 1.12f, c.Y + w * 0.62f), color, 1.6f, true);
        DrawLine(new Vector2(c.X + w, c.Y - w * 0.18f), new Vector2(c.X + w * 1.12f, c.Y + w * 0.62f), color, 1.6f, true);
        DrawLine(new Vector2(c.X - w * 1.12f, c.Y + w * 0.62f), new Vector2(c.X + w * 1.12f, c.Y + w * 0.62f), color, 1.6f, true);
        DrawLine(new Vector2(c.X, c.Y - w * 1.18f), new Vector2(c.X, c.Y - w * 0.82f), color, 1.6f, true);
        DrawCircle(new Vector2(c.X, c.Y + w * 0.95f), Mathf.Max(1.5f, w * 0.16f), color);

        // 未读角标：主色实心点
        if (_unread > 0)
            DrawCircle(new Vector2(Size.X - Ui.Px(9), Ui.Px(9)), Ui.Px(4), Ui.Accent);
    }
}
