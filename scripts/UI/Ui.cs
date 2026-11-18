using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>纯代码 UI 的公共外观：配色、字体、控件工厂。</summary>

        public static class Ui
{
    public static readonly Color Bg = new("0b0d12");
    public static readonly Color Panel = new("151a23");
    public static readonly Color PanelLight = new("1d2430");

    /// <summary>主题主色（可在设置 → 界面里切换，改变按钮/高亮/标题的颜色）。</summary>
    public static Color Accent { get; private set; } = new("4fd6ff");

    /// <summary>主色的暗调版本（由主色派生）。</summary>
    public static Color AccentDim { get; private set; } = new("2a7f99");

    /// <summary>设置主题主色（同时派生暗调色）。</summary>
    public static void SetAccent(Color accent)
    {
        Accent = accent;
        AccentDim = accent.Darkened(0.38f);
    }

    public static readonly Color Pink = new("ff5fa2");
    public static readonly Color Text = new("e6ecf5");
    public static readonly Color TextDim = new("8b95a8");
    public static readonly Color Danger = new("ff6b6b");

    /// <summary>派生配色：卡片/渐层等固定值集中在这里，方便整体调色。</summary>
    
        public static class Presets
    {
        public static readonly Color CardBg = new("171d27");
        public static readonly Color CardBgHi = new("1e2632");
        public static readonly Color AccentCardBg = new("132a33");
        public static readonly Color Glass = new(1f, 1f, 1f, 0.04f);
    }

    // 统一的内边距，避免文字贴边
    
        public const int PadPanel = 26;
    public const int PadButtonX = 26;
    public const int PadButtonY = 13;
    public const int PadList = 18;
    public const int ScreenMarginX = 64;
    public const int ScreenMarginY = 40;

    /// <summary>
    /// 界面缩放（0.85 / 1.0 / 1.15 …）。设置页可调，让不同分辨率 / 屏幕距离下都舒服。
    /// 这是一个全局常量通道：Loc 等静态类无法访问 Settings，故把生效值放在这里，
    /// 由 Game 在设置变化时写入。所有字号 / 内边距都过这个系数。
    /// </summary>
    public static float Scale { get; private set; } = 1f;

    /// <summary>设置界面缩放（由 Game 调用）。</summary>
    public static void SetScale(float scale)
        => Scale = Mathf.Clamp(scale, 0.75f, 1.5f);

    /// <summary>按缩放系数换算字号（最小 10，避免太小看不清）。</summary>
    public static int Fs(int baseSize) => Mathf.Max(10, Mathf.RoundToInt(baseSize * Scale));

    /// <summary>按缩放系数换算像素值。</summary>
    public static int Px(int basePx) => Mathf.RoundToInt(basePx * Scale);

    public static Theme BuildTheme()
    {
        var sysFont = new SystemFont
        {
            FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "PingFang SC", "sans-serif" },
            AllowSystemFallback = true,
        };

        // 若选择 Inter，则用 Inter 作默认字体，并把系统字体设为 fallback（保证中文仍能显示）
        Font defaultFont = sysFont;
        if (Settings.UiFont == Settings.UiFontKind.Inter && AppFonts.Inter != null)
        {
            var inter = AppFonts.Inter;
            inter.Fallbacks = new Godot.Collections.Array<Font> { sysFont };
            defaultFont = inter;
        }

        var theme = new Theme
        {
            DefaultFont = defaultFont,
            DefaultFontSize = 18,
        };

        // ---- Button ----
        // OptionButton 右侧有下拉箭头，右侧内边距要留够，否则文字顶到箭头上
        
        var normal = Style(0, new Color("1f2836"), new Color("39465a"), 1, 10, PadButtonX, PadButtonY);
        var hover = Style(0, new Color("2b3849"), Accent, 1, 10, PadButtonX, PadButtonY);
        var pressed = Style(0, new Color("0f1620"), Accent, 2, 10, PadButtonX, PadButtonY);
        var disabled = Style(0, new Color("141922"), new Color("2a2f38"), 1, 10, PadButtonX, PadButtonY);
        var focus = Style(0, new Color(0, 0, 0, 0), Accent, 1, 10, PadButtonX, PadButtonY);

        // 下拉框背景要比面板更亮一档，否则看不出是控件
        
        var optionNormal = Style(0, new Color("232c3a"), AccentDim, 1, 8, PadButtonX, PadButtonY);
        optionNormal.ContentMarginRight = PadButtonX + 24;
        var optionHover = Style(0, new Color("2c3849"), Accent, 1, 8, PadButtonX, PadButtonY);
        optionHover.ContentMarginRight = PadButtonX + 24;
        var optionPressed = Style(0, new Color("18202b"), Accent, 2, 8, PadButtonX, PadButtonY);
        optionPressed.ContentMarginRight = PadButtonX + 24;
        var optionFocus = Style(0, new Color(0, 0, 0, 0), Accent, 1, 8, PadButtonX, PadButtonY);
        optionFocus.ContentMarginRight = PadButtonX + 24;
        var optionDisabled = Style(0, new Color("171c24"), new Color("2a2f38"), 1, 8, PadButtonX, PadButtonY);
        optionDisabled.ContentMarginRight = PadButtonX + 24;

        foreach (var type in new[] { "Button", "CheckButton" })
        {
            theme.SetStylebox("normal", type, normal);
            theme.SetStylebox("hover", type, hover);
            theme.SetStylebox("pressed", type, pressed);
            theme.SetStylebox("disabled", type, disabled);
            theme.SetStylebox("focus", type, focus);
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Colors.White);
            theme.SetColor("font_pressed_color", type, Accent);
            theme.SetColor("font_disabled_color", type, TextDim);
            theme.SetColor("font_focus_color", type, Colors.White);
            theme.SetFontSize("font_size", type, 20);
            theme.SetConstant("outline_size", type, 0);
            theme.SetConstant("h_separation", type, 10);
        }

        // ---- CheckBox ----
        // 单独处理：勾选框不该像按钮那样随 hover 换边框，否则文字会被内容边距推挤到勾选框上?        // 这里所有状态的 StyleBox 保持完全一致（无边框、同样内边距），只换字体颜色?        
        
var checkFlat = Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 2, 2);
        var checkHoverFlat = Style(0, new Color(1, 1, 1, 0.05f), new Color(0, 0, 0, 0), 0, 0, 2, 2);

        // 自绘勾选图标：Godot 默认图标在纯暗色主题下几乎看不见（黑方块），
        // 这里用 SVG 生成高对比度的「未选中空心框 / 选中带主色勾」。
        var checkOffIcon = MakeCheckIcon(false);
        var checkOnIcon = MakeCheckIcon(true);

        foreach (var type in new[] { "CheckBox", "CheckButton" })
        {
            theme.SetStylebox("normal", type, checkFlat);
            theme.SetStylebox("hover", type, checkHoverFlat);
            theme.SetStylebox("pressed", type, checkFlat);
            theme.SetStylebox("disabled", type, checkFlat);
            theme.SetStylebox("focus", type, checkFlat);
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Colors.White);
            theme.SetColor("font_pressed_color", type, Text);
            theme.SetColor("font_disabled_color", type, TextDim);
            theme.SetColor("font_focus_color", type, Text);
            theme.SetFontSize("font_size", type, 20);
            theme.SetConstant("outline_size", type, 0);
            theme.SetConstant("h_separation", type, 10);

            theme.SetIcon("checked", type, checkOnIcon);
            theme.SetIcon("unchecked", type, checkOffIcon);
            theme.SetIcon("checked_disabled", type, checkOnIcon);
            theme.SetIcon("unchecked_disabled", type, checkOffIcon);
            theme.SetConstant("icon_max_width", type, 20);
        }

        theme.SetStylebox("normal", "OptionButton", optionNormal);
        theme.SetStylebox("hover", "OptionButton", optionHover);
        theme.SetStylebox("pressed", "OptionButton", optionPressed);
        theme.SetStylebox("disabled", "OptionButton", optionDisabled);
        theme.SetStylebox("focus", "OptionButton", optionFocus);
        foreach (var color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
            theme.SetColor(color, "OptionButton", color == "font_color" ? Text : Colors.White);
        theme.SetColor("font_disabled_color", "OptionButton", TextDim);
        theme.SetFontSize("font_size", "OptionButton", 20);
        theme.SetConstant("arrow_margin", "OptionButton", 16);
        theme.SetConstant("h_separation", "OptionButton", 10);

        // ---- Panel ----
        foreach (var type in new[] { "PanelContainer", "Panel" })
            theme.SetStylebox("panel", type, Style(PadPanel, Panel, new Color(1, 1, 1, 0.07f), 1, 12));

        // ---- Label ----
        theme.SetColor("font_color", "Label", Text);

        // ---- ItemList ----
        // 外框和内外边距都?ListFactory.Wrap 的容器负责，这里只保留选中/悬停配色?        
        
theme.SetStylebox("panel", "ItemList", Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetStylebox("selected", "ItemList",
            Style(0, new Color("1b3442"), Accent, 1, 6, 14, 7));
        theme.SetStylebox("selected_focus", "ItemList",
            Style(0, new Color("1b3442"), Accent, 1, 6, 14, 7));
        theme.SetStylebox("hovered", "ItemList",
            Style(0, new Color("18222d"), new Color(1, 1, 1, 0.05f), 1, 6, 14, 7));
        theme.SetStylebox("focus", "ItemList",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 6, 0, 0));
        theme.SetStylebox("cursor", "ItemList", Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetStylebox("cursor_unfocused", "ItemList", Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetColor("font_color", "ItemList", Text);
        theme.SetColor("font_selected_color", "ItemList", Colors.White);
        theme.SetConstant("v_separation", "ItemList", 6);
        theme.SetConstant("line_separation", "ItemList", 6);
        theme.SetConstant("h_separation", "ItemList", 10);
        theme.SetConstant("icon_margin", "ItemList", 10);
        theme.SetFontSize("font_size", "ItemList", 18);

        // ---- LineEdit ----
        theme.SetStylebox("normal", "LineEdit", Style(0, new Color("10141b"), AccentDim, 1, 6, 14, 10));
        theme.SetStylebox("focus", "LineEdit", Style(0, new Color("10141b"), Accent, 1, 6, 14, 10));
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetFontSize("font_size", "LineEdit", 18);

        // ---- PopupMenu（OptionButton 的下拉） ----
        
        theme.SetStylebox("panel", "PopupMenu", Style(10, Panel, new Color(1, 1, 1, 0.1f), 1, 10));
        theme.SetStylebox("hover", "PopupMenu", Style(0, new Color("1b3442"), new Color(0, 0, 0, 0), 0, 6, 12, 8));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", Colors.White);
        theme.SetFontSize("font_size", "PopupMenu", 18);
        theme.SetConstant("v_separation", "PopupMenu", 8);

        // ---- ScrollContainer ----
        theme.SetStylebox("panel", "ScrollContainer", Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0));

        // ---- ProgressBar ----
        theme.SetStylebox("background", "ProgressBar", Style(0, new Color("10141b"), new Color(1, 1, 1, 0.06f), 1, 6, 0, 0));
        theme.SetStylebox("fill", "ProgressBar", Style(0, Accent, Accent, 0, 6, 0, 0));

        // ---- HSlider / VSlider ----
        // Godot 默认滑条是亮灰色，在暗色主题里非常突兀；槽要比面板亮一档才看得?        
        
var sliderTrack = Style(0, new Color("39465a"), new Color(0, 0, 0, 0), 0, 4, 0, 0);
        var sliderFill = Style(0, AccentDim, new Color(0, 0, 0, 0), 0, 4, 0, 0);
        var sliderFillHover = Style(0, Accent, new Color(0, 0, 0, 0), 0, 4, 0, 0);

        theme.SetStylebox("slider", "HSlider", sliderTrack);
        theme.SetStylebox("grabber_area", "HSlider", sliderFill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", sliderFillHover);
        // slider_width 控制槽的粗细，继承来的值可能是 0，导致槽完全看不?        
        
theme.SetConstant("slider_width", "HSlider", 8);
        theme.SetConstant("center_grabber", "HSlider", 0);

        theme.SetStylebox("slider", "VSlider", sliderTrack);
        theme.SetStylebox("grabber_area", "VSlider", sliderFill);
        theme.SetStylebox("grabber_area_highlight", "VSlider", sliderFillHover);
        theme.SetConstant("slider_width", "VSlider", 8);
        theme.SetConstant("center_grabber", "VSlider", 0);

        return theme;
    }

    /// <summary>
    /// 生成高对比度的复选框图标（20×20 SVG）：未选中为浅描边空心框，选中为主色勾。
    /// 纯代码绘制主题下 Godot 默认图标在暗色背景上几乎不可见。
    /// </summary>
    private static ImageTexture MakeCheckIcon(bool on)
    {
        string accent = "#" + Accent.ToHtml(false);
        string check = on
            ? "<path d=\"M5 10.4 L8.2 13.6 L15 6.6\" fill=\"none\" stroke=\"" + accent +
              "\" stroke-width=\"2.4\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>"
            : "";

        string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\" viewBox=\"0 0 20 20\">" +
            "<rect x=\"1.5\" y=\"1.5\" width=\"17\" height=\"17\" rx=\"4\" fill=\"#1b2430\" stroke=\"#7f8ea6\" stroke-width=\"2\"/>" +
            check +
            "</svg>";

        var image = new Image();
        if (image.LoadSvgFromString(svg, 1.0f) != Error.Ok)
        {
            image = Image.CreateEmpty(20, 20, false, Image.Format.Rgba8);
            image.Fill(new Color("1b2430"));
        }
        return ImageTexture.CreateFromImage(image);
    }


    /// <summary>
    /// 生成一个 StyleBoxFlat。margin 为默认四边等距内边距；
    /// paddingX / paddingY 传入时覆盖水平 / 垂直内边距。
    /// </summary>
    public static StyleBoxFlat Style(int margin, Color bg, Color border, int borderWidth, int radius,
        int paddingX = -1, int paddingY = -1)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
        };

        if (borderWidth > 0)
        {
            sb.BorderWidthLeft = borderWidth;
            sb.BorderWidthTop = borderWidth;
            sb.BorderWidthRight = borderWidth;
            sb.BorderWidthBottom = borderWidth;
        }

        int px = paddingX >= 0 ? paddingX : margin;
        int py = paddingY >= 0 ? paddingY : margin;

        sb.ContentMarginLeft = px;
        sb.ContentMarginRight = px;
        sb.ContentMarginTop = py;
        sb.ContentMarginBottom = py;

        return sb;
    }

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

    public static Button MakeButton(string text, Action onPressed, int fontSize = 20)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, 48) };
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>下拉选择框，宽度按最长选项自适应?/summary>
    
        public static OptionButton MakeOption(int fontSize = 18)
    {
        var option = new OptionButton
        {
            CustomMinimumSize = new Vector2(260, 48),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        option.AddThemeFontSizeOverride("font_size", fontSize);
        return option;
    }

    /// <summary>设置页的每个设置项都是「左边标?+ 右边控件」一行?/summary>
    
        public static HBoxContainer MakeSettingRow(string title, Control control, float labelWidth = 200)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        row.AddThemeConstantOverride("separation", 20);

        var label = MakeLabel(title, 19, Text);
        label.CustomMinimumSize = new Vector2(labelWidth, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        control.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(control);
        return row;
    }

    public static Control Spacer(float height)
        => new() { CustomMinimumSize = new Vector2(0, height) };

    public static Control HSpacer(float width)
        => new() { CustomMinimumSize = new Vector2(width, 0) };

    public static PanelContainer MakePanel(Color? bg = null, int padding = PadPanel)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Style(padding, bg ?? Panel, new Color(1, 1, 1, 0.07f), 1, 12));
        return panel;
    }

    /// <summary>
    /// 卡片面板：比普通面板更厚的内边距、更圆角、更明显的描边，用于突出主要信息块?    
/// </summary>
    
        public static PanelContainer MakeCard(Color? bg = null, Color? border = null, int padding = 28, int radius = 16)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel",
            Style(padding, bg ?? Panel, border ?? new Color(1, 1, 1, 0.08f), 1, radius));
        return panel;
    }

    /// <summary>强调卡片：用主色描边 + 轻微高光，用于「当前选中 / 主操作」?/summary>
    
        public static PanelContainer MakeAccentCard(int padding = 28, int radius = 16)
    {
        var panel = new PanelContainer();
        var sb = Style(padding, Presets.AccentCardBg, Accent with { A = 0.55f }, 2, radius);
        panel.AddThemeStyleboxOverride("panel", sb);
        return panel;
    }

    /// <summary>分区标题：左侧一条主色竖?+ 标题文字，比纯文字更有层次?/summary>
    
        public static Control MakeSectionTitle(string title, int fontSize = 20)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);

        var bar = new ColorRect
        {
            Color = Accent,
            CustomMinimumSize = new Vector2(4, 0),
            SizeFlagsVertical = Control.SizeFlags.Fill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        row.AddChild(bar);

        var label = MakeLabel(title, fontSize, Colors.White);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        return row;
    }

    /// <summary>胶囊标签：小号圆角背?+ 文字，用于难度标签、状态标记等?/summary>
    
        public static PanelContainer MakeChip(string text, Color color, int fontSize = 14)
    {
        var panel = new PanelContainer();
        var sb = Style(0, color with { A = 0.16f }, color with { A = 0.55f }, 1, 8, 12, 5);
        panel.AddThemeStyleboxOverride("panel", sb);
        panel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        var label = MakeLabel(text, fontSize, color);
        label.VerticalAlignment = VerticalAlignment.Center;
        panel.AddChild(label);
        return panel;
    }

    public static void Fill(Control control)
    {
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    /// <summary>屏幕统一的外边距容器?/summary>
    
        public static MarginContainer MakeScreenMargin(int x = ScreenMarginX, int y = ScreenMarginY)
    {
        var margin = new MarginContainer();
        Fill(margin);
        margin.AddThemeConstantOverride("margin_left", x);
        margin.AddThemeConstantOverride("margin_right", x);
        margin.AddThemeConstantOverride("margin_top", y);
        margin.AddThemeConstantOverride("margin_bottom", y);
        return margin;
    }

    /// <summary>标题栏：左边是一组按钮，右边放提示文字?/summary>
    
        public static HBoxContainer MakeHeader(string title, out HBoxContainer actions)
    {
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 56) };
        header.AddThemeConstantOverride("separation", 12);

        var titleLabel = Ui.MakeLabel(title, 32, Colors.White);
        titleLabel.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(titleLabel);

        actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        header.AddChild(actions);
        return header;
    }

    /// <summary>
    /// 统一顶栏（更亲民的导航）：左边一个显眼的「← 返回上页」面包屑按钮，
    /// 后面跟当前页标题；中间留空给页面自有按钮；右侧可放提示。
    /// 相比各页自己塞一个「返回」按钮，这个按钮视觉上更醒目、文案统一为「返回上页」。
    /// <para>backText 为 null 时用默认 Loc 文案；subtitle 为上级页面名，可为空。</para>
    /// </summary>
    public static HBoxContainer MakeNavBar(string title, Action onBack,
        out HBoxContainer trailing, string? subtitle = null, int titleSize = 30)
    {
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, Px(56)) };
        bar.AddThemeConstantOverride("separation", 14);

        var back = MakeButton("←", onBack, Fs(22));
        back.CustomMinimumSize = new Vector2(Px(64), Px(48));
        back.TooltipText = T("common.back");
        bar.AddChild(back);

        // 面包屑：上级页面（可选）+ 当前页标题
        if (!string.IsNullOrEmpty(subtitle))
        {
            var crumb = MakeLabel(subtitle!, Fs(20), TextDim);
            crumb.VerticalAlignment = VerticalAlignment.Center;
            bar.AddChild(crumb);

            var sep = MakeLabel("›", Fs(20), TextDim with { A = 0.6f });
            sep.VerticalAlignment = VerticalAlignment.Center;
            bar.AddChild(sep);
        }

        var titleLabel = MakeLabel(title, Fs(titleSize), Colors.White);
        titleLabel.VerticalAlignment = VerticalAlignment.Center;
        bar.AddChild(titleLabel);

        trailing = new HBoxContainer();
        trailing.AddThemeConstantOverride("separation", 10);
        trailing.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        trailing.Alignment = BoxContainer.AlignmentMode.End;
        bar.AddChild(trailing);
        return bar;
    }

    /// <summary>下拉框里按顺序填入文案，并返回选中项的下标?/summary>
    
        public static int FillOption(OptionButton option, params string[] items)
    {
        option.Clear();
        foreach (var item in items) option.AddItem(item);
        if (items.Length > 0) option.Selected = 0;
        return 0;
    }

    /// <summary>把控件从父节点上摘掉并释放?/summary>
    
        public static void Destroy(Node? node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;
        node.GetParent()?.RemoveChild(node);
        node.QueueFree();
    }

    /// <summary>取当前语言的文案?/summary>
    
        public static string T(string key) => Loc.T(key);

    public static string T(string key, params object[] args) => Loc.T(key, args);
}
