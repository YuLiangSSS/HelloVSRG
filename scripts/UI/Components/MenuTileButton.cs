using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 主菜单的“目录行”：编号 + 标题 + 说明 + 箭头，默认无卡片底，悬停才出现主色边。
/// 它把 Godot Button 从“圆角块”变成杂志目录式的索引条目。
/// </summary>
public sealed partial class MenuTileButton : Button
{
    public string Index { get; set; } = "00";
    public string Kicker { get; set; } = "";
    public string Title { get; set; } = "";
    public string Caption { get; set; } = "";
    public Color Tint { get; set; } = Ui.Accent;
    public bool Featured { get; set; }

    private bool _hover;
    private bool _pressed;

    public MenuTileButton()
    {
        Flat = true;
        CustomMinimumSize = new Vector2(0, Ui.Px(62));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        FocusMode = FocusModeEnum.All;
        ClipText = true;

        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
            AddThemeColorOverride(state, Colors.Transparent);

        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; _pressed = false; QueueRedraw(); };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        ButtonDown += () => { _pressed = true; QueueRedraw(); };
        ButtonUp += () => { _pressed = false; QueueRedraw(); };
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        if (Size.X < 20 || Size.Y < 20) return;

        var font = Ui.BodyFont ?? GetThemeDefaultFont();
        var strong = Ui.DisplayFont ?? font;
        var mono = Ui.MonoFont ?? font;
        if (font == null || strong == null || mono == null) return;

        float h = Size.Y;
        var hair = new Color(1f, 0.95f, 0.86f, 0.14f);
        if (_hover)
        {
            DrawRect(new Rect2(0, 0, Size.X, h), Tint with { A = _pressed ? 0.14f : 0.065f });
            DrawRect(new Rect2(0, 0, 2, h), Tint);
        }
        else
        {
            DrawRect(new Rect2(0, 0, Size.X, h), Featured
                ? Tint with { A = 0.055f }
                : new Color(1f, 0.95f, 0.86f, 0.018f));
        }
        DrawRect(new Rect2(0, h - 1, Size.X, 1), hair);

        int indexSize = Ui.Fs(12);
        DrawString(mono, new Vector2(Ui.Px(10), h * 0.5f + indexSize * 0.34f), Index,
            HorizontalAlignment.Left, -1, indexSize, Tint with { A = _hover ? 1f : 0.8f });

        // 编号与内容之间的竖向分隔
        float dividerX = Ui.Px(54);
        DrawLine(new Vector2(dividerX, h * 0.24f), new Vector2(dividerX, h * 0.76f), hair, 1f);

        float textX = dividerX + Ui.Px(15) + (_hover ? Ui.Px(3) : 0);
        int titleSize = Ui.Fs(Featured ? 20 : 18);
        int captionSize = Ui.Fs(12);
        bool hasCaption = !string.IsNullOrEmpty(Caption);
        float titleBaseline = hasCaption ? h * 0.47f : h * 0.5f + titleSize * 0.35f;
        if (!string.IsNullOrEmpty(Kicker))
        {
            DrawString(mono, new Vector2(textX, h * 0.27f), Kicker,
                HorizontalAlignment.Left, -1, Ui.Fs(9), Tint with { A = 0.8f });
            titleBaseline = h * 0.58f;
        }

        DrawString(strong, new Vector2(textX, titleBaseline), Title, HorizontalAlignment.Left,
            Mathf.Max(10, Size.X - textX - Ui.Px(54)), titleSize, Ui.Text);

        if (hasCaption)
        {
            DrawString(font, new Vector2(textX, h - Ui.Px(14)), Caption, HorizontalAlignment.Left,
                Mathf.Max(10, Size.X - textX - Ui.Px(54)), captionSize, Ui.TextDim);
        }

        float ax = Size.X - Ui.Px(24);
        float ay = h * 0.5f;
        var arrow = _hover ? Tint : Ui.TextDim with { A = 0.88f };
        DrawLine(new Vector2(ax - 4, ay - 5), new Vector2(ax + 3, ay), arrow, 1.4f, true);
        DrawLine(new Vector2(ax + 3, ay), new Vector2(ax - 4, ay + 5), arrow, 1.4f, true);

        if (HasFocus())
            DrawRect(new Rect2(0, 0, Size.X, h), Tint with { A = 0.1f });
    }
}
