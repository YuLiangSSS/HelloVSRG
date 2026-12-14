using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.UI;

/// <summary>
/// 屏幕正中的临时提示。文字变化时淡入显示，1 秒后淡出。
/// 每次调用 Show 都会重置计时，连续按键时只保留最新一条。
/// </summary>
public sealed partial class Toast : Control
{
    private const double HoldSeconds = 0.75;
    private const double FadeSeconds = 0.25;

    private PanelContainer _panel = null!;
    private Label _label = null!;
    private double _elapsed;
    private bool _visible;

    /// <summary>显示时长（秒），从出现到最后消失。</summary>
    public double Duration { get; set; } = 1.0;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0) };
        _panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color("0d0b08"), Ui.Accent, 1, 0, 28, 16));
        center.AddChild(_panel);

        _label = Ui.MakeLabel("", 30, Colors.White);
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(_label);

        Visible = false;
    }

    /// <summary>主文案 + 可选的第二行（例如当前值）。</summary>
    public void Show(string text, string? sub = null)
    {
        _label.Text = sub is { Length: > 0 } ? $"{text}\n{sub}" : text;
        _label.AddThemeFontSizeOverride("font_size", sub is { Length: > 0 } ? 28 : 30);
        _elapsed = 0;
        _visible = true;
        Visible = true;
        _panel.Modulate = Colors.White;
        if (!Settings.UiControlAnimationsEnabled)
        {
            _panel.PivotOffset = _panel.Size / 2;
            _panel.Scale = Vector2.One;
        }
    }

    public override void _Process(double delta)
    {
        if (!_visible) return;

        // 用真实时钟累计，避免 _Process 的 delta 波动导致时长不准
        _elapsed += delta;
        double fadeStart = Math.Max(0, Duration - FadeSeconds);

        if (_elapsed >= Duration)
        {
            _visible = false;
            Visible = false;
            _panel.Modulate = new Color(1, 1, 1, 0);
            return;
        }

        float alpha = !Settings.UiControlAnimationsEnabled || _elapsed <= fadeStart
            ? 1f
            : Mathf.Clamp((float)((Duration - _elapsed) / FadeSeconds), 0, 1);

        // 出现时轻微放大，消失时缩回，观感更利落
        float scale = !Settings.UiControlAnimationsEnabled
            ? 1f
            : _elapsed < 0.08 ? Mathf.Lerp(0.92f, 1f, (float)(_elapsed / 0.08)) : 1f;
        _panel.Modulate = new Color(1, 1, 1, alpha);
        _panel.PivotOffset = _panel.Size / 2;
        _panel.Scale = Vector2.One * scale;
    }
}
