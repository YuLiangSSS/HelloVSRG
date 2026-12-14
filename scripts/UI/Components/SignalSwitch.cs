using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// SIGNAL 风格的硬件拨杆开关：切角底座、刻度轨道、带数字指示的滑块。
/// 关闭显示 0（圆环），打开显示 1（竖条）；颜色与滑块位置一起过渡。
/// </summary>
public sealed partial class SignalSwitch : CheckBox
{
    private const int TrackWidthPx = 76;
    private const int TrackHeightPx = 36;
    private const int ThumbWidthPx = 32;
    private const int ThumbHeightPx = 28;
    private const int TextFontPx = 17;

    private float _knobPosition;
    private bool _hover;
    private Tween? _moveTween;

    public SignalSwitch()
    {
        Flat = true;
        ToggleMode = true;
        FocusMode = FocusModeEnum.All;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        CustomMinimumSize = new Vector2(Ui.Px(TrackWidthPx + 4), Ui.Px(50));

        var empty = new StyleBoxEmpty();
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            AddThemeStyleboxOverride(state, empty);

        var iconImage = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        iconImage.Fill(Colors.Transparent);
        var emptyIcon = ImageTexture.CreateFromImage(iconImage);
        foreach (string state in new[] { "checked", "unchecked", "checked_disabled", "unchecked_disabled" })
            AddThemeIconOverride(state, emptyIcon);

        AddThemeConstantOverride("icon_max_width", 0);
        AddThemeConstantOverride("h_separation", 0);
        AddThemeConstantOverride("outline_size", 0);

        // CheckBox 自己仍会绘制 Text；所有状态（尤其是 checked + hover 的
        // hover_pressed）都必须透明，否则会和 _Draw 里的文字叠成重影。
        foreach (string color in new[]
                 {
                     "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color",
                     "font_focus_color", "font_disabled_color", "font_outline_color",
                 })
            AddThemeColorOverride(color, Colors.Transparent);

        Toggled += AnimateState;
        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; QueueRedraw(); };
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        Resized += QueueRedraw;
    }

    public override void _Ready()
    {
        _knobPosition = ButtonPressed ? 1f : 0f;
        ApplyMinimumSize();
        QueueRedraw();
    }

    public override Vector2 _GetMinimumSize() => MinimumSizeForText();

    /// <summary>
    /// CheckBox 的 C++ 内部最小尺寸不会采用 C# 的 _GetMinimumSize（只会得到原生文本行高），
    /// 所以这里显式写 CustomMinimumSize，保证放大后的轨道不会被容器压扁。
    /// </summary>
    private void ApplyMinimumSize() => CustomMinimumSize = MinimumSizeForText();

    private Vector2 MinimumSizeForText()
    {
        float height = Ui.Px(50);
        float trackWidth = Ui.Px(TrackWidthPx);
        if (string.IsNullOrEmpty(Text))
            return new Vector2(trackWidth + Ui.Px(4), height);

        Font? font = Ui.BodyFont ?? GetThemeDefaultFont();
        float textWidth = font?.GetStringSize(Text, HorizontalAlignment.Left, -1, Ui.Fs(TextFontPx)).X ?? 0f;
        return new Vector2(trackWidth + Ui.Px(24) + textWidth, height);
    }

    public new void SetPressedNoSignal(bool pressed)
    {
        base.SetPressedNoSignal(pressed);
        AnimateState(pressed, playSound: false);
    }

    private void AnimateState(bool pressed)
        => AnimateState(pressed, playSound: true);

    private void AnimateState(bool pressed, bool playSound)
    {
        if (!IsInsideTree())
        {
            _knobPosition = pressed ? 1f : 0f;
            return;
        }
        if (playSound)
        {
            if (pressed) UiSounds.SwitchOn();
            else UiSounds.SwitchOff();
        }
        if (_moveTween != null && GodotObject.IsInstanceValid(_moveTween)) _moveTween.Kill();
        _moveTween = null;
        if (!Settings.UiControlAnimationsEnabled)
        {
            _knobPosition = pressed ? 1f : 0f;
            QueueRedraw();
            return;
        }
        _moveTween = CreateTween();
        _moveTween.TweenMethod(Callable.From<float>(value =>
        {
            _knobPosition = value;
            QueueRedraw();
        }), _knobPosition, pressed ? 1f : 0f, 0.22)
            .SetTrans(Tween.TransitionType.Back)
            .SetEase(Tween.EaseType.Out);
    }

    public override void _Draw()
    {
        float trackWidth = Ui.Px(TrackWidthPx);
        float trackHeight = Ui.Px(TrackHeightPx);
        float thumbWidth = Ui.Px(ThumbWidthPx);
        float thumbHeight = Ui.Px(ThumbHeightPx);
        float left = Ui.Px(2);
        float centerY = Size.Y * 0.5f;
        float top = centerY - trackHeight * 0.5f;
        float cut = Ui.Px(5);
        bool disabled = Disabled;
        bool hovered = _hover && !disabled;
        float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp(_knobPosition, 0f, 1f));

        Color trackTop = new Color("312c25").Lerp(Ui.Accent.Darkened(0.30f), blend);
        Color trackBottom = new Color("1a1713").Lerp(Ui.Accent.Darkened(0.56f), blend);
        if (disabled)
        {
            trackTop = trackTop.Lerp(new Color("2b2823"), 0.55f);
            trackBottom = trackBottom.Lerp(new Color("1b1916"), 0.55f);
        }

        // 底座的柔光只出现在打开/切换过程中，静止时保持干净。
        if (!disabled && blend > 0.02f)
        {
            var glow = new Rect2(left - Ui.Px(1), top - Ui.Px(1),
                trackWidth + Ui.Px(2), trackHeight + Ui.Px(2));
            DrawRect(glow, Ui.Accent with { A = 0.08f * blend }, false, Ui.Px(3));
        }

        // 投影 + 外壳：切角硬件面板。
        DrawColoredPolygon(CutRect(left + Ui.Px(1), top + Ui.Px(3), trackWidth, trackHeight, cut),
            new Color(0f, 0f, 0f, 0.48f));
        DrawColoredPolygon(CutRect(left, top, trackWidth, trackHeight, cut), new Color("080706"));

        DrawColoredPolygon(CutRect(left + Ui.Px(2), top + Ui.Px(2),
            trackWidth - Ui.Px(4), trackHeight - Ui.Px(4), cut - Ui.Px(2)), trackTop);
        var gradientRect = new Rect2(left + cut, top + Ui.Px(2),
            trackWidth - cut * 2f, trackHeight - Ui.Px(4));
        DrawGradient(gradientRect, trackTop, trackBottom);

        // 内圈高光与底部压暗，给纯色轨道一点厚度。
        DrawLine(new Vector2(left + cut, top + Ui.Px(2)),
            new Vector2(left + trackWidth - cut, top + Ui.Px(2)),
            new Color(1f, 1f, 1f, disabled ? 0.045f : 0.10f), Ui.Px(1), true);
        DrawLine(new Vector2(left + cut, top + trackHeight - Ui.Px(2)),
            new Vector2(left + trackWidth - cut, top + trackHeight - Ui.Px(2)),
            new Color(0f, 0f, 0f, 0.36f), Ui.Px(1), true);

        Color border = disabled
            ? new Color("4b443a")
            : hovered
                ? Ui.Accent with { A = 0.82f }
                : new Color("625848").Lerp(Ui.Accent with { A = 0.62f }, blend);
        DrawClosedPolyline(CutRect(left, top, trackWidth, trackHeight, cut), border, Ui.Px(1));

        // 中央刻线：短刻度形成仪器轨道，不会抢滑块上的数字。
        Color tickColor = disabled
            ? new Color("645c50") with { A = 0.35f }
            : new Color(1f, 0.96f, 0.89f, 0.16f).Lerp(Ui.Accent with { A = 0.48f }, blend);
        float tickStart = left + Ui.Px(12);
        float tickEnd = left + trackWidth - Ui.Px(12);
        for (int i = 0; i < 7; i++)
        {
            float x = Mathf.Lerp(tickStart, tickEnd, i / 6f);
            float half = i is 0 or 6 ? Ui.Px(6) : Ui.Px(4);
            DrawLine(new Vector2(x, centerY - half), new Vector2(x, centerY + half),
                tickColor, Ui.Px(1), true);
        }

        Color thumbFace = disabled
            ? new Color("8e887c")
            : new Color("d8d0c2").Lerp(new Color("f5efe4"), blend);
        if (hovered) thumbFace = thumbFace.Lightened(0.08f);
        Color thumbLine = disabled
            ? new Color("625b51")
            : new Color("746a5c").Lerp(Ui.Accent.Lightened(0.12f), blend);

        float innerPad = Ui.Px(4);
        float travel = trackWidth - innerPad * 2f - thumbWidth;
        float thumbX = left + innerPad + travel * blend;
        float thumbY = centerY - thumbHeight * 0.5f;

        DrawColoredPolygon(CutRect(thumbX + Ui.Px(1), thumbY + Ui.Px(3), thumbWidth, thumbHeight, Ui.Px(4)),
            new Color(0f, 0f, 0f, 0.42f));
        DrawColoredPolygon(CutRect(thumbX, thumbY, thumbWidth, thumbHeight, Ui.Px(4)), thumbFace);
        DrawClosedPolyline(CutRect(thumbX, thumbY, thumbWidth, thumbHeight, Ui.Px(4)),
            thumbLine, Ui.Px(1));
        DrawLine(new Vector2(thumbX + Ui.Px(4), thumbY + 1.5f * Ui.Scale),
            new Vector2(thumbX + thumbWidth - Ui.Px(4), thumbY + 1.5f * Ui.Scale),
            new Color(1f, 1f, 1f, 0.36f), Ui.Px(1), true);

        // 滑块数字做交叉淡化：左侧是 0（圆环），右侧是 1（竖条）。
        float oneAlpha = disabled
            ? (ButtonPressed ? 0.72f : 0f)
            : Mathf.Clamp((blend - 0.56f) / 0.44f, 0f, 1f);
        float zeroAlpha = disabled
            ? (ButtonPressed ? 0f : 0.72f)
            : 1f - Mathf.Clamp(blend / 0.44f, 0f, 1f);
        Color glyph = disabled ? new Color("37312a") : new Color("17130e");
        var glyphCenter = new Vector2(thumbX + thumbWidth * 0.5f, centerY);
        if (zeroAlpha > 0.01f) DrawDigitGlyph(0, glyphCenter, glyph with { A = zeroAlpha });
        if (oneAlpha > 0.01f) DrawDigitGlyph(1, glyphCenter, glyph with { A = oneAlpha });

        if (hovered || HasFocus())
        {
            Color ring = Ui.Accent with { A = HasFocus() ? 0.50f : 0.20f };
            DrawClosedPolyline(CutRect(left - Ui.Px(2), top - Ui.Px(2),
                trackWidth + Ui.Px(4), trackHeight + Ui.Px(4), cut + Ui.Px(2)), ring, Ui.Px(1));
        }

        var font = Ui.BodyFont ?? GetThemeDefaultFont();
        if (!string.IsNullOrEmpty(Text) && font != null)
        {
            int fontSize = Ui.Fs(TextFontPx);
            float textX = left + trackWidth + Ui.Px(18);
            float baseline = (Size.Y + font.GetAscent(fontSize) - font.GetDescent(fontSize)) * 0.5f;
            Color textColor = disabled
                ? Ui.TextDim with { A = 0.48f }
                : hovered ? Colors.White : Ui.Text;
            DrawString(font, new Vector2(textX, baseline), Text,
                HorizontalAlignment.Left, Mathf.Max(0f, Size.X - textX), fontSize, textColor);
        }
    }

    private void DrawGradient(Rect2 rect, Color top, Color bottom)
    {
        const int bands = 7;
        float bandHeight = rect.Size.Y / bands;
        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)(bands - 1);
            DrawRect(new Rect2(rect.Position.X, rect.Position.Y + i * bandHeight,
                rect.Size.X, bandHeight + 1), top.Lerp(bottom, t));
        }
    }

    private void DrawDigitGlyph(int digit, Vector2 center, Color color)
    {
        float thickness = Mathf.Max(1.5f, 1.8f * Ui.Scale);
        if (digit == 0)
        {
            // DrawArc 的圆比多边形旋钮更圆，也避免小尺寸下出现八角形边缘。
            DrawArc(center, Ui.Px(6), 0f, Mathf.Tau, 40, color, thickness, true);
            return;
        }

        // 1 只保留一根竖条，轮廓比普通字体更干净。
        float barX = center.X + Ui.Px(1);
        DrawLine(new Vector2(barX, center.Y - Ui.Px(8)), new Vector2(barX, center.Y + Ui.Px(8)),
            color, thickness, true);
    }

    private static Vector2[] CutRect(float x, float y, float width, float height, float cut)
    {
        cut = Mathf.Clamp(cut, 0f, Mathf.Min(width, height) * 0.45f);
        return new[]
        {
            new Vector2(x + cut, y),
            new Vector2(x + width - cut, y),
            new Vector2(x + width, y + cut),
            new Vector2(x + width, y + height - cut),
            new Vector2(x + width - cut, y + height),
            new Vector2(x + cut, y + height),
            new Vector2(x, y + height - cut),
            new Vector2(x, y + cut),
        };
    }

    private void DrawClosedPolyline(Vector2[] points, Color color, float width)
    {
        if (points.Length == 0) return;
        var closed = new Vector2[points.Length + 1];
        Array.Copy(points, closed, points.Length);
        closed[^1] = points[0];
        DrawPolyline(closed, color, width, true);
    }
}
