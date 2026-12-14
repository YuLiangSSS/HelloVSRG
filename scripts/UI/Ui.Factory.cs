using Godot;

using System;

namespace HelloVSRG.UI;

public static partial class Ui
{
    // ---------------------------------------------------------------------
    // 文本
    // ---------------------------------------------------------------------

    public static Label MakeLabel(string text, int fontSize = 18, Color? color = null)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        if (color.HasValue) label.AddThemeColorOverride("font_color", color.Value);
        return label;
    }

    /// <summary>带自动换行的标签（长说明用）。</summary>
    public static Label MakeLabel(string text, int fontSize, Color? color, bool autowrap)
    {
        var label = MakeLabel(text, fontSize, color);
        if (autowrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    /// <summary>标题字体：更粗、更挺拔，用于页面大标题和关键数字。</summary>
    public static Label MakeDisplayLabel(string text, int fontSize, Color? color = null)
    {
        var label = MakeLabel(text, fontSize, color ?? Colors.White);
        if (DisplayFont != null) label.AddThemeFontOverride("font", DisplayFont);
        label.AddThemeConstantOverride("outline_size", 0);
        return label;
    }

    /// <summary>等宽字体标签：编号、状态、快捷键、元数据统一使用。</summary>
    public static Label MakeMonoLabel(string text, int fontSize = 12, Color? color = null)
    {
        var label = MakeLabel(text, fontSize, color ?? TextDim);
        if (MonoFont != null) label.AddThemeFontOverride("font", MonoFont);
        return label;
    }

    /// <summary>小号大写字距标签，例如 01 / SONG SELECT / NOW PLAYING。</summary>
    public static Label MakeKicker(string text, Color? color = null)
    {
        var label = MakeMonoLabel(text, Fs(11), color ?? Accent);
        label.AddThemeConstantOverride("outline_size", 0);
        return label;
    }

    // ---------------------------------------------------------------------
    // 按钮
    // ---------------------------------------------------------------------

    public static Button MakeButton(string text, Action onPressed, int fontSize = 20)
    {
        var button = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, Px(44)),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>主操作按钮：低装饰度的实色表面，突出当前页面的首要动作。</summary>
    public static Button MakePrimaryButton(string text, Action onPressed, int fontSize = 19, bool compact = false)
    {
        return new KeyCapButton(KeyCapKind.Primary, text, onPressed, fontSize)
        {
            CustomMinimumSize = new Vector2(0, Px(compact ? 44 : 56)),
        };
    }

    /// <summary>次级按钮：轻表面与细描边，悬停和按下使用主色强调。</summary>
    public static Button MakeGhostButton(string text, Action onPressed, int fontSize = 16)
    {
        var button = MakeButton(text, onPressed, fontSize);
        button.CustomMinimumSize = new Vector2(0, Px(40));
        bool compactGlyph = IsCompactGlyph(text);
        bool compactButton = compactGlyph || text.Length == 0;
        ApplyGhostButtonStyle(button, compactButton);
        button.AddThemeFontSizeOverride("font_size", compactGlyph ? fontSize : Math.Max(Fs(14), fontSize));
        return button;
    }

    /// <summary>给自定义行按钮添加与幽灵操作一致的常态表面和交互反馈。</summary>
    public static void ApplyGhostButtonStyle(Button button, bool compactGlyph = false)
    {
        button.AddThemeStyleboxOverride("normal", GhostStyle(compactGlyph: compactGlyph));
        button.AddThemeStyleboxOverride("hover", GhostStyle(hover: true, compactGlyph: compactGlyph));
        button.AddThemeStyleboxOverride("pressed", GhostStyle(pressed: true, compactGlyph: compactGlyph));
        button.AddThemeStyleboxOverride("disabled", GhostStyle(disabled: true, compactGlyph: compactGlyph));
        var focus = FocusStyle(Accent with { A = 0.55f }, Px(1));
        int horizontalPadding = Px(compactGlyph ? 4 : 12);
        focus.ContentMarginLeft = horizontalPadding;
        focus.ContentMarginRight = horizontalPadding;
        focus.ContentMarginTop = Px(5);
        focus.ContentMarginBottom = Px(5);
        button.AddThemeStyleboxOverride("focus", focus);
        button.AddThemeColorOverride("font_color", Text);
        button.AddThemeColorOverride("font_hover_color", Text);
        button.AddThemeColorOverride("font_pressed_color", Accent);
        button.AddThemeColorOverride("font_disabled_color", TextDim with { A = 0.8f });
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    public static Button MakeDangerButton(string text, Action onPressed, int fontSize = 16)
    {
        return new KeyCapButton(KeyCapKind.Danger, text, onPressed, fontSize);
    }

    /// <summary>覆盖层右上角的关闭按钮：有可见的暗色底和细描边，不靠悬停才显形。</summary>
    public static Button MakeOverlayCloseButton(string text, Action onPressed, int fontSize = 13)
    {
        var button = MakeGhostButton(text, onPressed, fontSize);
        button.CustomMinimumSize = new Vector2(Px(82), Px(36));
        button.AddThemeStyleboxOverride("normal",
            Style(0, new Color("17140f"), new Color("3a3329"), 1, 0, Px(12), Px(7)));
        button.AddThemeStyleboxOverride("hover",
            Style(0, new Color("211c15"), Accent with { A = 0.7f }, 1, 0, Px(12), Px(7)));
        button.AddThemeColorOverride("font_color", Text);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        return button;
    }

    /// <summary>方形图标按钮，带无障碍提示。</summary>
    public static Button MakeIconButton(string glyph, Action onPressed, string tooltip = "", int size = 44, int fontSize = 18)
    {
        var button = MakeButton(glyph, onPressed, fontSize);
        button.CustomMinimumSize = new Vector2(Px(size), Px(size));
        button.TooltipText = tooltip;
        ApplyGhostButtonStyle(button, compactGlyph: true);
        return button;
    }

    // ---------------------------------------------------------------------
    // 输入控件
    // ---------------------------------------------------------------------

    public static OptionButton MakeOption(int fontSize = 18)
    {
        var option = new AnimatedOptionButton
        {
            CustomMinimumSize = new Vector2(Px(220), Px(44)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        option.AddThemeFontSizeOverride("font_size", fontSize);
        return option;
    }

    /// <summary>下拉框里按顺序填入文案，并返回选中项的下标。</summary>
    public static int FillOption(OptionButton option, params string[] items)
    {
        option.Clear();
        foreach (var item in items) option.AddItem(item);
        if (items.Length > 0) option.Selected = 0;
        return 0;
    }

    public static SignalSwitch MakeSwitch(string text = "", bool value = false)
        => new() { Text = text, ButtonPressed = value };

    /// <summary>设置页的每一个设置项都是「左标题 + 右控件」一行。</summary>
    public static HBoxContainer MakeSettingRow(string title, Control control, float labelWidth = 200)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Px(52)) };
        row.AddThemeConstantOverride("separation", Px(18));

        var label = MakeLabel(title, Fs(17), Text);
        label.CustomMinimumSize = new Vector2(Px((int)labelWidth), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        control.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(control);
        return row;
    }

    // ---------------------------------------------------------------------
    // 容器 / 卡片
    // ---------------------------------------------------------------------

    public static Control Spacer(float height)
        => new() { CustomMinimumSize = new Vector2(0, height), MouseFilter = Control.MouseFilterEnum.Ignore };

    public static Control HSpacer(float width)
        => new() { CustomMinimumSize = new Vector2(width, 0), MouseFilter = Control.MouseFilterEnum.Ignore };

    public static PanelContainer MakePanel(Color? bg = null, int padding = PadPanel)
    {
        var panel = new SignalPanel(Px(padding))
        {
            FillColor = bg ?? Panel,
            LineColor = new Color("3a3329"),
            Cut = Px(5),
            AccentEdge = false,
            DrawShadow = false,
            DrawTicks = false,
        };
        return panel;
    }

    /// <summary>通用内容卡片：轻切角、细线边界和安静的平面底色。</summary>
    public static PanelContainer MakeCard(Color? bg = null, Color? border = null, int padding = 24, int radius = 16)
    {
        var panel = new SignalPanel(Px(padding))
        {
            FillColor = bg ?? Presets.CardBg,
            LineColor = border ?? new Color("302b23"),
            AccentColor = Accent,
            Cut = Px(5),
            AccentEdge = false,
            DrawShadow = false,
            DrawTicks = false,
        };
        return panel;
    }

    /// <summary>强调卡片：主色切角边 + 轻微暖色底。</summary>
    public static PanelContainer MakeAccentCard(int padding = 24, int radius = 16)
    {
        var panel = new SignalPanel(Px(padding))
        {
            FillColor = Presets.AccentCardBg,
            LineColor = Accent with { A = 0.7f },
            AccentColor = Accent,
            Cut = Px(14),
            AccentEdge = true,
            DrawShadow = true,
        };
        return panel;
    }

    /// <summary>分区标题：实心方块 + 标题 + 右侧延伸线。</summary>
    public static Control MakeSectionTitle(string title, int fontSize = 18)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Px(26)) };
        row.AddThemeConstantOverride("separation", Px(9));

        var mark = new ColorRect
        {
            Color = Accent,
            CustomMinimumSize = new Vector2(Px(7), Px(7)),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddChild(mark);

        var label = MakeDisplayLabel(title, Fs(fontSize), Colors.White);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var rule = new ColorRect
        {
            Color = new Color(1, 0.96f, 0.89f, 0.09f),
            CustomMinimumSize = new Vector2(Px(22), 1),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddChild(rule);
        return row;
    }

    /// <summary>方形状态标签 / 编号标签，不使用胶囊圆角。</summary>
    public static PanelContainer MakeChip(string text, Color color, int fontSize = 13)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel",
            Style(0, color with { A = 0.10f }, color with { A = 0.44f }, 1, 0, Px(8), Px(3)));
        panel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        var label = MakeMonoLabel(text, Fs(fontSize), color);
        label.VerticalAlignment = VerticalAlignment.Center;
        panel.AddChild(label);
        return panel;
    }

    public static ColorRect MakeDivider(Color? color = null)
        => new()
        {
            Color = color ?? new Color(1, 1, 1, 0.07f),
            CustomMinimumSize = new Vector2(0, 1),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };

    /// <summary>统一数据卡：小标签 + 大数字，统计页与主菜单共用。</summary>
    public static PanelContainer MakeStatCard(string label, string value, Color color, string? caption = null)
    {
        var card = MakeCard(Presets.CardBgHi, new Color(1, 1, 1, 0.065f), 18, 14);
        card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(3));
        card.AddChild(box);

        var l = MakeLabel(label, Fs(12), TextDim);
        box.AddChild(l);

        var v = MakeDisplayLabel(value, Fs(30), color);
        v.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(v);

        if (!string.IsNullOrEmpty(caption))
            box.AddChild(MakeLabel(caption, Fs(12), TextDim));
        return card;
    }

    public static void Fill(Control control)
    {
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    /// <summary>屏幕统一外边距容器。</summary>
    public static MarginContainer MakeScreenMargin(int x = ScreenMarginX, int y = ScreenMarginY)
    {
        var margin = new MarginContainer();
        Fill(margin);
        margin.AddThemeConstantOverride("margin_left", Px(x));
        margin.AddThemeConstantOverride("margin_right", Px(x));
        margin.AddThemeConstantOverride("margin_top", Px(y));
        margin.AddThemeConstantOverride("margin_bottom", Px(y));
        return margin;
    }

    /// <summary>标题栏：左边标题，右边放操作。</summary>
    public static HBoxContainer MakeHeader(string title, out HBoxContainer actions)
    {
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, Px(56)) };
        header.AddThemeConstantOverride("separation", Px(12));

        var titleLabel = MakeDisplayLabel(title, Fs(30), Colors.White);
        titleLabel.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(titleLabel);

        actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", Px(10));
        actions.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        actions.Alignment = BoxContainer.AlignmentMode.End;
        header.AddChild(actions);
        return header;
    }

    /// <summary>
    /// 统一页面顶栏：左侧圆形返回按钮 + 小号面包屑 / 大标题，右侧为页面操作区。
    /// 背景由 AppNavBar 自绘，页面无需再额外套面板。
    /// </summary>
    public static HBoxContainer MakeNavBar(string title, Action onBack,
        out HBoxContainer trailing, string? subtitle = null, int titleSize = 28)
    {
        var bar = new AppNavBar
        {
            CustomMinimumSize = new Vector2(0, Px(80)),
        };
        bar.AddThemeConstantOverride("separation", Px(12));
        bar.AddChild(HSpacer(Px(8)));

        var back = MakeIconButton("←", onBack, T("common.back"), 42, 18);
        back.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        bar.AddChild(back);

        var titleStack = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        titleStack.AddThemeConstantOverride("separation", 0);
        if (!string.IsNullOrEmpty(subtitle))
        {
            var kicker = MakeLabel(subtitle!, Fs(11), TextDim);
            kicker.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            titleStack.AddChild(kicker);
        }
        var titleLabel = MakeDisplayLabel(title, Fs(titleSize), Colors.White);
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titleStack.AddChild(titleLabel);
        // 底部小空垫：让标题块相对「屏顶 → 底线」这段距离略微偏上，别贴着底线。
        titleStack.AddChild(new Control
        {
            CustomMinimumSize = new Vector2(0, Px(6)),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        bar.AddChild(titleStack);

        // 全局通知入口：带未读角标的小铃铛（替代旧的右上角常驻按钮）。
        var notifications = Game.Instance?.Notifications;
        if (notifications != null)
        {
            var bell = new NavBellButton { Unread = notifications.UnreadCount };
            bell.TooltipText = T("notify.button");
            bell.Pressed += () => notifications.Toggle();
            notifications.UnreadChanged += () =>
            {
                if (GodotObject.IsInstanceValid(bell)) bell.Unread = notifications.UnreadCount;
            };
            bar.AddChild(bell);
        }

        trailing = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        trailing.AddThemeConstantOverride("separation", Px(8));
        bar.AddChild(trailing);
        bar.AddChild(HSpacer(Px(6)));
        return bar;
    }

    // ---------------------------------------------------------------------
    // 样式细节
    // ---------------------------------------------------------------------

    private static StyleBoxFlat GhostStyle(bool hover = false, bool pressed = false,
        bool disabled = false, bool compactGlyph = false)
    {
        Color bg = disabled ? new Color("100e0b")
            : pressed ? Accent with { A = 0.16f }
            : hover ? Accent with { A = 0.09f }
            : new Color("15120e");
        Color border = disabled ? new Color("393329")
            : pressed ? Accent with { A = 0.95f }
            : hover ? Accent with { A = 0.68f }
            : new Color("443b30");
        return Style(0, bg, border, 1, Px(3), Px(compactGlyph ? 5 : 13), Px(5));
    }

    private static bool IsCompactGlyph(string text)
    {
        if (text.Length == 0 || text.Length > 2) return false;
        foreach (char character in text)
            if (char.IsLetterOrDigit(character)) return false;
        return true;
    }

    private static StyleBoxFlat FocusStyle(Color color, int width)
    {
        var style = Style(0, new Color(0, 0, 0, 0), color, width, Px(9), Px(4), Px(4));
        style.DrawCenter = false;
        return style;
    }
}
