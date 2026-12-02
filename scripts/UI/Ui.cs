using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 纯代码 UI 的统一入口：颜色、缩放、字体与基础样式。
/// 主题构建见 <c>Ui.Theme.cs</c>，控件工厂见 <c>Ui.Factory.cs</c>。
/// </summary>
public static partial class Ui
{
    // ---------------------------------------------------------------------
    // 颜色
    // ---------------------------------------------------------------------

    // SIGNAL 视觉语言：温暖黑底 + 骨白文字 + 信号橙主色 + 酸性绿状态色。
    // 不使用冷蓝、不使用大圆角；卡片和按钮由 UI 层自绘切角与细线。
    public static readonly Color Bg = new("0b0a08");
    public static readonly Color Panel = new("12100d");
    public static readonly Color PanelLight = new("1a1711");

    /// <summary>主题主色。设置页切换后，所有主色元素跟随刷新。</summary>
    public static Color Accent { get; private set; } = new("ff5838");

    /// <summary>主色的暗调版本（由主色派生）。</summary>
    public static Color AccentDim { get; private set; } = new("8f2f1d");

    public static readonly Color Pink = new("ff9f1c");
    public static readonly Color Text = new("f2ede3");
    public static readonly Color TextDim = new("958d7e");
    public static readonly Color Danger = new("ff4438");
    public static readonly Color Success = new("c9ef5a");
    public static readonly Color Gold = new("f3c969");
    public static readonly Color Paper = new("f2ede3");
    public static readonly Color MutedInk = new("171410");

    public static void SetAccent(Color accent)
    {
        Accent = accent;
        AccentDim = accent.Darkened(0.42f);
    }

    /// <summary>主色上的前景色：自动选择深色或浅色，保证对比度。</summary>
    public static Color OnAccent
    {
        get
        {
            float luminance = 0.2126f * Accent.R + 0.7152f * Accent.G + 0.0722f * Accent.B;
            return luminance > 0.58f ? new Color("071019") : Colors.White;
        }
    }

    /// <summary>按比例混合主色，常用于半透明高亮块。</summary>
    public static Color AccentTint(float amount) => Accent with { A = Mathf.Clamp(amount, 0f, 1f) };

    /// <summary>常用派生色。保留 Presets 名称，避免破坏调用方。</summary>
    public static class Presets
    {
        public static readonly Color CardBg = new("100e0b");
        public static readonly Color CardBgHi = new("17130e");
        public static readonly Color Glass = new(1f, 0.96f, 0.89f, 0.035f);
        public static Color AccentCardBg => Panel.Lerp(Accent, 0.09f).Darkened(0.02f);
    }

    // ---------------------------------------------------------------------
    // 间距 / 缩放
    // ---------------------------------------------------------------------

    public const int PadPanel = 24;
    public const int PadButtonX = 22;
    public const int PadButtonY = 11;
    public const int PadList = 16;
    public const int ScreenMarginX = 52;
    public const int ScreenMarginY = 30;

    /// <summary>界面缩放。所有字号 / 内边距据此换算。</summary>
    public static float Scale { get; private set; } = 1f;

    public static void SetScale(float scale)
        => Scale = Mathf.Clamp(scale, 0.75f, 1.5f);

    /// <summary>按缩放系数换算字号（最小 10，避免太小看不清）。</summary>
    public static int Fs(int baseSize) => Mathf.Max(10, Mathf.RoundToInt(baseSize * Scale));

    /// <summary>按缩放系数换算像素值。</summary>
    public static int Px(int basePx) => Mathf.RoundToInt(basePx * Scale);

    // ---------------------------------------------------------------------
    // 字体
    // ---------------------------------------------------------------------

    /// <summary>正文默认字体（由 BuildTheme 初始化）。</summary>
    public static Font? BodyFont { get; private set; }

    /// <summary>标题粗体（由 BuildTheme 初始化）。</summary>
    public static Font? DisplayFont { get; private set; }

    /// <summary>等宽字体：用于编号、状态、元数据和快捷键，形成“仪器面板”质感。</summary>
    public static Font? MonoFont { get; private set; }

    // ---------------------------------------------------------------------
    // 文案
    // ---------------------------------------------------------------------

    public static string T(string key) => Loc.T(key);

    public static string T(string key, params object[] args) => Loc.T(key, args);

    // ---------------------------------------------------------------------
    // 基础样式
    // ---------------------------------------------------------------------

    /// <summary>
    /// 生成一个 StyleBoxFlat。margin 为四边等距内边距；
    /// paddingX / paddingY 传入时覆盖水平 / 垂直内边距。
    /// </summary>
    public static StyleBoxFlat Style(int margin, Color bg, Color border, int borderWidth, int radius,
        int paddingX = -1, int paddingY = -1)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            AntiAliasing = true,
        };

        if (borderWidth > 0)
        {
            sb.BorderWidthLeft = borderWidth;
            sb.BorderWidthTop = borderWidth;
            sb.BorderWidthRight = borderWidth;
            sb.BorderWidthBottom = borderWidth;
        }

        // SIGNAL 风格只允许近乎直角；调用方即使传 16/18 也会被收束，
        // 从全局层面杜绝“经典蓝底圆角矩形”回潮。
        int squareRadius = Mathf.Min(radius, Px(2));
        sb.CornerRadiusTopLeft = squareRadius;
        sb.CornerRadiusTopRight = squareRadius;
        sb.CornerRadiusBottomLeft = squareRadius;
        sb.CornerRadiusBottomRight = squareRadius;

        int px = paddingX >= 0 ? paddingX : margin;
        int py = paddingY >= 0 ? paddingY : margin;
        sb.ContentMarginLeft = px;
        sb.ContentMarginRight = px;
        sb.ContentMarginTop = py;
        sb.ContentMarginBottom = py;
        return sb;
    }

    /// <summary>给 StyleBox 增加柔和投影，用于前景卡片。</summary>
    public static StyleBoxFlat WithShadow(this StyleBoxFlat style, int size = 14, float alpha = 0.28f)
    {
        style.ShadowColor = new Color(0f, 0f, 0f, alpha);
        style.ShadowSize = size;
        style.ShadowOffset = new Vector2(0, Mathf.Max(2, size / 3f));
        return style;
    }

    /// <summary>把控件从父节点上摘掉并释放。</summary>
    public static void Destroy(Node? node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;
        node.GetParent()?.RemoveChild(node);
        node.QueueFree();
    }
}
