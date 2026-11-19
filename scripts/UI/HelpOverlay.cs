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
    private bool _open;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
        Build();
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

        _panel = Ui.MakeCard(new Color("171d27"), Ui.Accent with { A = 0.6f }, 32, 18);
        _panel.CustomMinimumSize = new Vector2(720, 0);
        center.AddChild(_panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(box);

        var title = Ui.MakeLabel(Ui.T("help.title"), 28, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        box.AddChild(Ui.Spacer(4));

        AppendSection(box, Ui.T("help.secGlobal"), new (string, string)[]
        {
            ("F1", Ui.T("help.f1")),
            (KeyBindings.GetCombo(BindAction.ToggleNotifications).DisplayName(), Ui.T("bind.notifications")),
            ("F11", Ui.T("help.f11")),
            (Ui.T("help.altWheelKey"), Ui.T("help.altWheel")),
        });

        AppendSection(box, Ui.T("help.secSelect"), new (string, string)[]
        {
            ("↑ / ↓", Ui.T("help.updown")),
            ("← / →", Ui.T("help.leftright")),
            ("Enter", Ui.T("help.enter")),
            ("F", Ui.T("help.fav")),
            ("P", Ui.T("help.practice")),
            ("A", Ui.T("help.autoplay")),
            ("[ / ]", Ui.T("help.rate")),
            ("Esc", Ui.T("help.escBack")),
        });

        AppendSection(box, Ui.T("help.secResult"), new (string, string)[]
        {
            ("Enter / R", Ui.T("help.retry")),
            ("Esc", Ui.T("help.escSelect")),
        });

        box.AddChild(Ui.Spacer(6));
        var foot = Ui.MakeLabel(Ui.T("help.footer"), 14, Ui.TextDim);
        foot.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(foot);

        var close = Ui.MakeButton(Ui.T("help.close"), Hide, 16);
        close.CustomMinimumSize = new Vector2(0, 46);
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
        _open = true;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        var t = CreateTween();
        t.TweenProperty(this, "modulate:a", 1.0f, 0.12f);
    }

    public void Close()
    {
        _open = false;
        Visible = false;
    }

    public bool IsOpen => _open;

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_open) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo
            && key.Keycode is Key.Escape or Key.F1)
        {
            Close();
            AcceptEvent();
        }
    }
}
