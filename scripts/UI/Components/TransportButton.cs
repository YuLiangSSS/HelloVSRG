using Godot;

namespace HelloVSRG.UI;

public enum TransportKind
{
    Previous,
    PlayPause,
    Next,
}

/// <summary>SIGNAL 风格的播放控制键：方形细框 + 纯几何图标，不使用字体 emoji。</summary>
public sealed partial class TransportButton : Button
{
    public TransportKind Kind { get; set; } = TransportKind.PlayPause;
    public bool Playing { get; set; }
    public Color Tint { get; set; } = Ui.Text;

    private bool _hover;
    private bool _pressed;

    public TransportButton()
    {
        Flat = true;
        CustomMinimumSize = new Vector2(Ui.Px(42), Ui.Px(38));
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
        DrawRect(rect, Tint with { A = _pressed ? 0.16f : _hover ? 0.12f : 0.045f });
        DrawRect(rect, Tint with { A = _hover || _pressed || HasFocus() ? 0.75f : 0.35f }, false, 1f);

        var c = Size * 0.5f;
        float u = Mathf.Min(Size.X, Size.Y) * 0.18f;
        var color = _hover || _pressed ? Colors.White : Tint;

        if (Kind == TransportKind.PlayPause)
        {
            if (Playing)
            {
                DrawRect(new Rect2(c.X - u * 0.8f, c.Y - u, u * 0.55f, u * 2), color);
                DrawRect(new Rect2(c.X + u * 0.25f, c.Y - u, u * 0.55f, u * 2), color);
            }
            else
            {
                DrawLine(c + new Vector2(-u * 0.55f, -u), c + new Vector2(u, 0), color, 2.2f, true);
                DrawLine(c + new Vector2(u, 0), c + new Vector2(-u * 0.55f, u), color, 2.2f, true);
                DrawLine(c + new Vector2(-u * 0.55f, u), c + new Vector2(-u * 0.55f, -u), color, 2.2f, true);
            }
            return;
        }

        float dir = Kind == TransportKind.Previous ? -1f : 1f;
        DrawLine(c + new Vector2(-dir * u * 0.9f, -u), c + new Vector2(dir * u * 0.6f, 0), color, 2.1f, true);
        DrawLine(c + new Vector2(dir * u * 0.6f, 0), c + new Vector2(-dir * u * 0.9f, u), color, 2.1f, true);
        DrawLine(c + new Vector2(dir * u * 0.95f, -u), c + new Vector2(dir * u * 0.95f, u), color, 2.1f, true);
    }
}
