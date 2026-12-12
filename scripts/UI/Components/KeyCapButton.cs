using Godot;

using System;

namespace HelloVSRG.UI;

public enum KeyCapKind
{
    Primary,
    Danger,
}

/// <summary>轻量操作按钮。主操作使用实色面，危险操作使用克制的描边面。</summary>
public sealed partial class KeyCapButton : Button
{
    private readonly KeyCapKind _kind;
    private readonly int _fontSize;
    private readonly float _textMinWidth;
    private bool _hover;
    private bool _pressed;

    public KeyCapButton(KeyCapKind kind, string text, Action? onPressed, int fontSize)
    {
        _kind = kind;
        _fontSize = fontSize;
        Flat = true;
        Text = text;
        // 自绘文字不会自动撑宽按钮；按实际字体宽度给最小尺寸，避免“保存当前为预设”这类长文案被裁字。
        float textWidth = Ui.BodyFont?.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X ?? 0;
        _textMinWidth = Math.Max(Ui.Px(80), Mathf.CeilToInt(textWidth) + Ui.Px(36));
        CustomMinimumSize = new Vector2(_textMinWidth, Ui.Px(42));
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        FocusMode = FocusModeEnum.All;
        if (onPressed != null) Pressed += onPressed;

        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
            AddThemeColorOverride(state, Colors.Transparent);

        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; _pressed = false; QueueRedraw(); };
        ButtonDown += () => { _pressed = true; QueueRedraw(); };
        ButtonUp += () => { _pressed = false; QueueRedraw(); };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += QueueRedraw;
    }

    public override Vector2 _GetMinimumSize()
        => new(_textMinWidth, Ui.Px(42));

    public override void _Draw()
    {
        float width = Size.X;
        float height = Size.Y;
        if (width < 8 || height < 12) return;

        bool disabled = Disabled;
        Color fill;
        Color border;
        Color text;

        if (disabled)
        {
            fill = new Color("181510");
            border = new Color("393329");
            text = Ui.TextDim with { A = 0.58f };
        }
        else if (_kind == KeyCapKind.Primary)
        {
            fill = _pressed ? Ui.Accent.Darkened(0.16f)
                : _hover ? Ui.Accent.Lightened(0.08f)
                : Ui.Accent;
            border = fill.Lightened(0.14f);
            text = Ui.OnAccent;
        }
        else
        {
            fill = _pressed ? Ui.Danger with { A = 0.22f }
                : _hover ? Ui.Danger with { A = 0.12f }
                : new Color("17110f");
            border = _hover || _pressed ? Ui.Danger with { A = 0.92f } : Ui.Danger with { A = 0.58f };
            text = _hover || _pressed ? Colors.White : Ui.Danger.Lightened(0.12f);
        }

        var rect = new Rect2(0.5f, 0.5f, width - 1f, height - 1f);
        DrawRect(rect, fill);
        DrawRect(rect, border, false, Ui.Px(1));

        if (_kind == KeyCapKind.Primary && !disabled && !_pressed)
            DrawRect(new Rect2(Ui.Px(2), Ui.Px(2), width - Ui.Px(4), 1), Colors.White with { A = _hover ? 0.23f : 0.14f });

        var font = Ui.BodyFont ?? GetThemeDefaultFont();
        if (font != null)
        {
            float baseline = (height + font.GetAscent(_fontSize) - font.GetDescent(_fontSize)) * 0.5f;
            DrawString(font, new Vector2(Ui.Px(12), baseline), Text,
                HorizontalAlignment.Center, width - Ui.Px(24), _fontSize, text);
        }

        if (HasFocus())
            DrawRect(new Rect2(Ui.Px(2), Ui.Px(2), width - Ui.Px(4), height - Ui.Px(4)),
                Ui.Accent with { A = 0.72f }, false, Ui.Px(1));
    }
}
