using Godot;

using System;

namespace HelloVSRG.UI;

public enum KeyCapKind
{
    Primary,
    Danger,
}

/// <summary>
/// “键帽”按钮：底层一块深色基座，上层色块按下时平滑下沉、盖住基座，
/// 配合顶部高光与面底内阴影产生实体按键的立体感；文字随面色一起下沉。
/// 状态色全部插值过渡（约 60ms），弹起时基座在底部露出一条“厚度”。
/// </summary>
public sealed partial class KeyCapButton : Button
{
    private readonly KeyCapKind _kind;
    private readonly int _fontSize;

    private bool _pressed;
    private float _pressT;   // 0 = 弹起，1 = 按到底
    private float _hoverT;   // 0 = 常态，1 = 悬停
    private bool _hover;

    private string _lastText = "";
    private bool _lastDisabled;

    public KeyCapButton(KeyCapKind kind, string text, Action? onPressed, int fontSize)
    {
        _kind = kind;
        _fontSize = fontSize;
        Flat = true;
        Text = text;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        if (onPressed != null) Pressed += onPressed;

        // 引擎自带的底框与文字全部透明，外观完全自绘。
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
            AddThemeColorOverride(state, Colors.Transparent);

        MouseEntered += () => { _hover = true; };
        MouseExited += () => { _hover = false; _pressed = false; };
        ButtonDown += () => { _pressed = true; };
        ButtonUp += () => { _pressed = false; };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += QueueRedraw;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        bool redraw = false;

        float pressTarget = _pressed ? 1f : 0f;
        if (!Mathf.IsEqualApprox(_pressT, pressTarget))
        {
            _pressT = Mathf.MoveToward(_pressT, pressTarget, (float)(delta * 14.0));
            redraw = true;
        }

        float hoverTarget = _hover ? 1f : 0f;
        if (!Mathf.IsEqualApprox(_hoverT, hoverTarget))
        {
            _hoverT = Mathf.MoveToward(_hoverT, hoverTarget, (float)(delta * 12.0));
            redraw = true;
        }

        if (Text != _lastText)
        {
            _lastText = Text;
            redraw = true;
        }
        if (Disabled != _lastDisabled)
        {
            _lastDisabled = Disabled;
            redraw = true;
        }

        if (redraw) QueueRedraw();
    }

    private (Color Face, Color Base, Color Text) Palette()
    {
        if (Disabled)
            return (Ui.PanelLight, new Color("0b0907"), Ui.TextDim with { A = 0.75f });

        Color normal = _kind == KeyCapKind.Primary ? Ui.Accent : Ui.Danger;
        Color face = normal.Lerp(normal.Darkened(0.14f), _pressT).Lightened(0.07f * _hoverT);
        Color baseCol = normal.Darkened(0.55f);
        Color text = _kind == KeyCapKind.Primary ? Ui.OnAccent : Colors.White;
        return (face, baseCol, text);
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 8 || h < 12) return;

        var (faceColor, baseColor, textColor) = Palette();
        float depth = Ui.Px(5);
        float faceH = h - depth * (1f - _pressT);

        // 基座：整块按钮的轮廓，弹起时在底部露出“厚度”。
        DrawStyleBox(Ui.Style(0, baseColor, baseColor.Darkened(0.4f), 1, Ui.Px(2)),
            new Rect2(0, 0, w, h));

        // 键帽面：按下时向下滑，最终盖住基座。
        var faceRect = new Rect2(0, 0, w, faceH);
        DrawStyleBox(Ui.Style(0, faceColor, faceColor.Lightened(0.18f), 1, Ui.Px(2)), faceRect);

        // 顶部高光 + 面底内阴影：受光面 / 背光面。
        float hl = Mathf.Max(1f, Ui.Px(2) * 0.75f);
        DrawRect(new Rect2(Ui.Px(3), Ui.Px(2), w - Ui.Px(6), hl), Colors.White with { A = 0.30f });
        DrawRect(new Rect2(Ui.Px(3), faceH - Ui.Px(3), w - Ui.Px(6), hl), Colors.Black with { A = 0.22f });

        var font = Ui.BodyFont ?? GetThemeDefaultFont();
        if (font != null)
        {
            int fs = _fontSize;
            float baseline = faceRect.Position.Y + (faceRect.Size.Y + font.GetAscent(fs) - font.GetDescent(fs)) * 0.5f;
            DrawString(font, new Vector2(Ui.Px(14), baseline), Text,
                HorizontalAlignment.Center, w - Ui.Px(28), fs, textColor);
        }

        if (HasFocus())
            DrawRect(new Rect2(0, 0, w, h), Ui.Accent with { A = 0.55f }, false, 1f);
    }
}
