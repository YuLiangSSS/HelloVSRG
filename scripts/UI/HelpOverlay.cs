using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// F1 全局快捷键速查浮层：半透明遮罩 + 居中面板，列出常用按键。
/// 任何界面（除游玩中）按 F1 都能弹出，再按 F1 / Esc / 点击遮罩关闭。
/// 面向新手：不用先去翻「游玩说明」就能想起来怎么操作。
/// </summary>
public sealed partial class HelpOverlay : Control
{
    private PanelContainer _panel = null!;
    private SignalOverlayEffect _effect = null!;
    private bool _open;
    private bool _closing;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
        Build();
        _effect = new SignalOverlayEffect();
        Ui.Fill(_effect);
        AddChild(_effect);
    }

    private void Build()
    {
        // 半透明遮罩，点击关闭
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.7f) };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
        };
        AddChild(dim);

        var center = new CenterContainer();
        Ui.Fill(center);
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        _panel = Ui.MakeCard(Ui.Presets.CardBgHi, Ui.Accent with { A = 0.6f }, 28, 0);
        _panel.CustomMinimumSize = new Vector2(720, 0);
        center.AddChild(_panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(box);

        var title = Ui.MakeLabel(Ui.T("help.title"), 28, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        box.AddChild(Ui.Spacer(4));

        string K(BindAction action) => KeyBindings.GetCombo(action).DisplayName();

        AppendSection(box, Ui.T("help.secGlobal"), new (string, string)[]
        {
            (K(BindAction.ToggleHelp), Ui.T("help.f1")),
            (K(BindAction.ToggleNotifications), Ui.T("bind.notifications")),
            (K(BindAction.ToggleFullscreen), Ui.T("help.f11")),
            (Ui.T("help.altWheelKey"), Ui.T("help.altWheel")),
        });

        AppendSection(box, Ui.T("help.secSelect"), new (string, string)[]
        {
            ($"{K(BindAction.SelectPrevSong)} / {K(BindAction.SelectNextSong)}", Ui.T("help.updown")),
            ($"{K(BindAction.SelectPrevChart)} / {K(BindAction.SelectNextChart)}", Ui.T("help.leftright")),
            (K(BindAction.SelectPlay), Ui.T("help.enter")),
            (K(BindAction.SelectFavorite), Ui.T("help.fav")),
            (K(BindAction.SelectPractice), Ui.T("help.practice")),
            (K(BindAction.SelectAutoplay), Ui.T("help.autoplay")),
            ($"{K(BindAction.SelectRateDown)} / {K(BindAction.SelectRateUp)}", Ui.T("help.rate")),
            (K(BindAction.SelectBack), Ui.T("help.escBack")),
        });

        AppendSection(box, Ui.T("help.secResult"), new (string, string)[]
        {
            ($"{K(BindAction.ResultRetry)} / {K(BindAction.Retry)}", Ui.T("help.retry")),
            (K(BindAction.ResultBack), Ui.T("help.escSelect")),
        });

        box.AddChild(Ui.Spacer(6));
        var foot = Ui.MakeLabel(Ui.T("help.footer",
            KeyBindings.DisplayName(BindAction.Pause),
            KeyBindings.DisplayName(BindAction.Retry)), 14, Ui.TextDim);
        foot.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(foot);

        var close = Ui.MakeOverlayCloseButton(Ui.T("help.close"), Close, Ui.Fs(13));
        close.CustomMinimumSize = new Vector2(0, Ui.Px(42));
        box.AddChild(close);
    }

    private static void AppendSection(VBoxContainer box, string title, (string key, string desc)[] rows)
    {
        box.AddChild(Ui.MakeLabel(title, 17, Ui.Accent));
        // 两列网格：左键位、右说明
        var g = new GridContainer { Columns = 2 };
        g.AddThemeConstantOverride("h_separation", 24);
        g.AddThemeConstantOverride("v_separation", 6);
        foreach (var (key, desc) in rows)
        {
            var k = Ui.MakeLabel(key, 15, Ui.Accent);
            k.CustomMinimumSize = new Vector2(160, 0);
            g.AddChild(k);
            var d = Ui.MakeLabel(desc, 15, Ui.Text);
            d.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            g.AddChild(d);
        }
        box.AddChild(g);
        box.AddChild(Ui.Spacer(4));
    }

    public void Open()
    {
        if (_closing || _open) return;
        _open = true;
        _effect.Open(this, _panel);
    }

    public void Close()
    {
        if (!_open || _closing) return;
        _open = false;
        _closing = true;
        if (!_effect.Close(this, _panel, () => _closing = false))
            _closing = false;
    }

    public bool IsOpen => _open;

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_open || _closing) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo
            && (key.Keycode == Key.Escape || KeyBindings.Matches(key, BindAction.ToggleHelp)))
        {
            Close();
            AcceptEvent();
        }
    }
}
