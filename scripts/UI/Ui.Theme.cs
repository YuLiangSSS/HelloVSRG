using Godot;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

public static partial class Ui
{
    /// <summary>
    /// 构建全局主题。SIGNAL 视觉语言由 UI 层统一提供：
    /// 直角/切角、细线框、骨白文字与等宽编号，页面只负责布局。
    /// </summary>
    public static Theme BuildTheme()
    {
        var systemFont = new SystemFont
        {
            FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "PingFang SC", "sans-serif" },
            AllowSystemFallback = true,
        };

        Font body = systemFont;
        if (Settings.UiFont == Settings.UiFontKind.Inter && AppFonts.Inter != null)
        {
            var inter = AppFonts.Inter;
            inter.Fallbacks = new Godot.Collections.Array<Font> { systemFont };
            body = inter;
        }

        var mono = new SystemFont
        {
            FontNames = new[] { "Cascadia Mono", "JetBrains Mono", "Consolas", "Microsoft YaHei UI", "monospace" },
            AllowSystemFallback = true,
        };

        BodyFont = body;
        MonoFont = mono;
        DisplayFont = new FontVariation
        {
            BaseFont = body,
            VariationEmbolden = 1.15f,
        };

        var theme = new Theme
        {
            DefaultFont = body,
            DefaultFontSize = Fs(16),
        };

        BuildButtonTheme(theme);
        BuildInputTheme(theme);
        BuildPanelTheme(theme);
        BuildListTheme(theme);
        BuildScrollTheme(theme);
        BuildMiscTheme(theme);
        return theme;
    }

    private static void BuildButtonTheme(Theme theme)
    {
        int px = Px(PadButtonX);
        int py = Px(PadButtonY);
        var normal = Style(0, new Color("15120e"), new Color("443b30"), 1, Px(3), px, py);
        var hover = Style(0, new Color("211a13"), Accent with { A = 0.72f }, 1, Px(3), px, py);
        var pressed = Style(0, new Color("0f0d0a"), Accent, 1, Px(3), px, py);
        var disabled = Style(0, new Color("100e0b"), new Color("2b261f"), 1, 0, px, py);
        var focus = FocusStyle(Accent with { A = 0.85f }, Px(1));

        foreach (string type in new[] { "Button", "CheckButton" })
        {
            theme.SetStylebox("normal", type, normal);
            theme.SetStylebox("hover", type, hover);
            theme.SetStylebox("pressed", type, pressed);
            theme.SetStylebox("disabled", type, disabled);
            theme.SetStylebox("focus", type, focus);
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Colors.White);
            theme.SetColor("font_pressed_color", type, Accent);
            theme.SetColor("font_focus_color", type, Colors.White);
            theme.SetColor("font_disabled_color", type, TextDim with { A = 0.5f });
            theme.SetFontSize("font_size", type, Fs(15));
            theme.SetConstant("outline_size", type, 0);
            theme.SetConstant("h_separation", type, Px(8));
        }

        var optionNormal = Style(0, new Color("14110d"), new Color("443b30"), 1, Px(3), px, py);
        optionNormal.ContentMarginRight = px + Px(20);
        var optionHover = Style(0, new Color("1d1812"), Accent with { A = 0.72f }, 1, Px(3), px, py);
        optionHover.ContentMarginRight = px + Px(20);
        var optionPressed = Style(0, new Color("0c0a08"), Accent, 1, Px(3), px, py);
        optionPressed.ContentMarginRight = px + Px(20);
        var optionDisabled = Style(0, new Color("100e0b"), new Color("2b261f"), 1, Px(3), px, py);
        optionDisabled.ContentMarginRight = px + Px(20);
        var optionFocus = FocusStyle(Accent with { A = 0.85f }, Px(1));
        optionFocus.ContentMarginRight = px + Px(20);

        theme.SetStylebox("normal", "OptionButton", optionNormal);
        theme.SetStylebox("hover", "OptionButton", optionHover);
        theme.SetStylebox("pressed", "OptionButton", optionPressed);
        theme.SetStylebox("disabled", "OptionButton", optionDisabled);
        theme.SetStylebox("focus", "OptionButton", optionFocus);
        foreach (string color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
            theme.SetColor(color, "OptionButton", color == "font_color" ? Text : Colors.White);
        theme.SetColor("font_disabled_color", "OptionButton", TextDim with { A = 0.5f });
        theme.SetFontSize("font_size", "OptionButton", Fs(15));
        theme.SetConstant("arrow_margin", "OptionButton", Px(14));
        theme.SetConstant("h_separation", "OptionButton", Px(8));
        theme.SetIcon("arrow", "OptionButton", MakeChevronIcon());

        var checkFlat = Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, Px(2), Px(2));
        // 所有状态的内容边距必须完全一致：悬浮样式只换底色，不能改变文字/图标的起始位置，
        // 否则鼠标移上去时 CheckBox 会整体往右推，窄处的最后一个字会被裁掉。
        var checkHover = Style(0, new Color(1, 0.96f, 0.89f, 0.035f), new Color(0, 0, 0, 0), 0, 0, Px(2), Px(2));
        var checkFocus = FocusStyle(Accent with { A = 0.65f }, Px(1));
        checkFocus.ContentMarginLeft = checkFlat.ContentMarginLeft;
        checkFocus.ContentMarginRight = checkFlat.ContentMarginRight;
        checkFocus.ContentMarginTop = checkFlat.ContentMarginTop;
        checkFocus.ContentMarginBottom = checkFlat.ContentMarginBottom;
        var checkOn = MakeCheckIcon(true);
        var checkOff = MakeCheckIcon(false);

        foreach (string type in new[] { "CheckBox", "CheckButton" })
        {
            theme.SetStylebox("normal", type, checkFlat);
            theme.SetStylebox("hover", type, checkHover);
            theme.SetStylebox("pressed", type, checkFlat);
            theme.SetStylebox("hover_pressed", type, checkHover);
            theme.SetStylebox("disabled", type, checkFlat);
            theme.SetStylebox("focus", type, checkFocus);
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Colors.White);
            theme.SetColor("font_pressed_color", type, Text);
            theme.SetColor("font_disabled_color", type, TextDim with { A = 0.5f });
            theme.SetColor("font_focus_color", type, Text);
            theme.SetFontSize("font_size", type, Fs(15));
            theme.SetConstant("h_separation", type, Px(9));
            theme.SetConstant("outline_size", type, 0);
            theme.SetIcon("checked", type, checkOn);
            theme.SetIcon("unchecked", type, checkOff);
            theme.SetIcon("checked_disabled", type, checkOn);
            theme.SetIcon("unchecked_disabled", type, checkOff);
            theme.SetConstant("icon_max_width", type, Px(18));
        }
    }

    private static void BuildInputTheme(Theme theme)
    {
        var normal = Style(0, new Color("0b0907"), new Color("3a3329"), 1, 0, Px(12), Px(9));
        var focus = Style(0, new Color("0b0907"), Accent, 1, 0, Px(12), Px(9));
        var readOnly = Style(0, new Color("110e0b"), new Color("2c261e"), 1, 0, Px(12), Px(9));

        theme.SetStylebox("normal", "LineEdit", normal);
        theme.SetStylebox("focus", "LineEdit", focus);
        theme.SetStylebox("read_only", "LineEdit", readOnly);
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetColor("font_placeholder_color", "LineEdit", TextDim with { A = 0.72f });
        theme.SetColor("caret_color", "LineEdit", Accent);
        theme.SetColor("selection_color", "LineEdit", Accent with { A = 0.22f });
        theme.SetFontSize("font_size", "LineEdit", Fs(15));
        theme.SetConstant("minimum_character_width", "LineEdit", 4);

        theme.SetStylebox("panel", "PopupMenu", Style(Px(6), new Color("110e0b"), new Color("4a4033"), 1, 0).WithShadow(Px(16), 0.45f));
        theme.SetStylebox("hover", "PopupMenu", Style(0, Accent with { A = 0.14f }, new Color(0, 0, 0, 0), 0, 0, Px(12), Px(7)));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", Colors.White);
        theme.SetColor("font_separator_color", "PopupMenu", TextDim);
        theme.SetFontSize("font_size", "PopupMenu", Fs(15));
        theme.SetConstant("v_separation", "PopupMenu", Px(7));
        theme.SetConstant("item_start_padding", "PopupMenu", Px(10));
        theme.SetConstant("item_end_padding", "PopupMenu", Px(10));
    }

    private static void BuildPanelTheme(Theme theme)
    {
        foreach (string type in new[] { "PanelContainer", "Panel" })
            theme.SetStylebox("panel", type, Style(Px(PadPanel), Panel, new Color("3a3329"), 1, 0));

        theme.SetStylebox("panel", "TooltipPanel",
            Style(Px(9), new Color("0b0907"), Accent with { A = 0.55f }, 1, 0));
        theme.SetColor("font_color", "TooltipLabel", Text);
        theme.SetFontSize("font_size", "TooltipLabel", Fs(13));

        theme.SetColor("font_color", "Label", Text);
        theme.SetConstant("outline_size", "Label", 0);
        theme.SetColor("default_color", "RichTextLabel", Text);
        theme.SetFontSize("normal_font_size", "RichTextLabel", Fs(15));
        theme.SetFontSize("bold_font_size", "RichTextLabel", Fs(15));
    }

    private static void BuildListTheme(Theme theme)
    {
        theme.SetStylebox("panel", "ItemList",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetStylebox("selected", "ItemList",
            Style(0, Accent with { A = 0.13f }, Accent, 1, 0, Px(10), Px(7)));
        theme.SetStylebox("selected_focus", "ItemList",
            Style(0, Accent with { A = 0.15f }, Accent, 1, 0, Px(10), Px(7)));
        theme.SetStylebox("hovered", "ItemList",
            Style(0, new Color(1, 0.96f, 0.89f, 0.035f), new Color(1, 0.96f, 0.89f, 0.05f), 1, 0, Px(10), Px(7)));
        theme.SetStylebox("focus", "ItemList",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetStylebox("cursor", "ItemList",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetStylebox("cursor_unfocused", "ItemList",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0, 0, 0));
        theme.SetColor("font_color", "ItemList", Text);
        theme.SetColor("font_selected_color", "ItemList", Colors.White);
        theme.SetColor("guide_color", "ItemList", new Color(1, 1, 1, 0.018f));
        theme.SetConstant("v_separation", "ItemList", Px(6));
        theme.SetConstant("line_separation", "ItemList", Px(4));
        theme.SetConstant("h_separation", "ItemList", Px(9));
        theme.SetConstant("icon_margin", "ItemList", Px(8));
        theme.SetFontSize("font_size", "ItemList", Fs(15));
    }

    private static void BuildScrollTheme(Theme theme)
    {
        theme.SetStylebox("panel", "ScrollContainer",
            Style(0, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 0, 0));

        var track = Style(0, new Color(1, 0.96f, 0.89f, 0.035f), new Color(0, 0, 0, 0), 0, 0);
        var grabber = Style(0, new Color(0.55f, 0.51f, 0.46f, 0.55f), new Color(0, 0, 0, 0), 0, 0);
        var grabberHot = Style(0, Accent, new Color(0, 0, 0, 0), 0, 0);
        foreach (string type in new[] { "VScrollBar", "HScrollBar" })
        {
            theme.SetStylebox("scroll", type, track);
            theme.SetStylebox("grabber", type, grabber);
            theme.SetStylebox("grabber_highlight", type, grabberHot);
            theme.SetStylebox("grabber_pressed", type, grabberHot);
        }
    }

    private static void BuildMiscTheme(Theme theme)
    {
        theme.SetStylebox("background", "ProgressBar",
            Style(0, new Color("0a0806"), new Color(1, 0.96f, 0.89f, 0.06f), 1, 0));
        theme.SetStylebox("fill", "ProgressBar", Style(0, Accent, Accent, 0, 0));
        theme.SetColor("font_color", "ProgressBar", TextDim);
        theme.SetFontSize("font_size", "ProgressBar", Fs(12));

        var track = Style(0, new Color("3b342a"), new Color(0, 0, 0, 0), 0, 0);
        var fill = Style(0, AccentDim, new Color(0, 0, 0, 0), 0, 0);
        var fillHot = Style(0, Accent, new Color(0, 0, 0, 0), 0, 0);
        foreach (string type in new[] { "HSlider", "VSlider" })
        {
            theme.SetStylebox("slider", type, track);
            theme.SetStylebox("grabber_area", type, fill);
            theme.SetStylebox("grabber_area_highlight", type, fillHot);
            theme.SetConstant("slider_width", type, Px(5));
            theme.SetConstant("center_grabber", type, 0);
        }
    }

    /// <summary>高对比复选框图标（19×19）：方框 + 方勾，与 SIGNAL 的硬边几何一致。</summary>
    private static ImageTexture MakeCheckIcon(bool on)
    {
        string accent = "#" + Accent.ToHtml(false);
        string check = on
            ? $"<path d=\"M4 9.5 L7.4 12.8 L14.6 5.2\" fill=\"none\" stroke=\"{accent}\" stroke-width=\"2.2\" stroke-linecap=\"square\"/>"
            : "";
        string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"19\" height=\"19\" viewBox=\"0 0 19 19\">" +
            "<rect x=\"1\" y=\"1\" width=\"17\" height=\"17\" fill=\"#0c0a08\" stroke=\"#776c5d\" stroke-width=\"1.4\"/>" +
            check + "</svg>";
        return SvgTexture(svg, 19);
    }

    private static ImageTexture MakeChevronIcon()
    {
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"12\" height=\"12\" viewBox=\"0 0 12 12\">" +
            "<path d=\"M2 3.5 L6 7.5 L10 3.5\" fill=\"none\" stroke=\"#a79d8d\" stroke-width=\"1.4\" stroke-linecap=\"square\"/></svg>";
        return SvgTexture(svg, 12);
    }

    private static ImageTexture SvgTexture(string svg, int size)
    {
        var image = new Image();
        if (image.LoadSvgFromString(svg, 1.0f) != Error.Ok)
        {
            image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            image.Fill(new Color("0c0a08"));
        }
        return ImageTexture.CreateFromImage(image);
    }
}
