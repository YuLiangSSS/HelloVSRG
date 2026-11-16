using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>游玩说明页：把对玩家有用的东西汇总成一页。</summary>
public sealed partial class GuideScreen : Screen
{
    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("guide.title"), () => Game.Instance?.GoBack(),
            out _, Ui.T("menu.title"));
        column.AddChild(header);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        column.AddChild(scroll);

        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(body);

        // ---- 基本玩法 ----
        Section(body, "guide.section.basic");
        Paragraph(body, Ui.T("guide.basic",
            KeyBindings.KeyName(KeyBindings.Get(BindAction.Pause)),
            KeyBindings.KeyName(KeyBindings.GetDefault(BindAction.Pause)),
            KeyBindings.KeyName(KeyBindings.Get(BindAction.Retry)),
            KeyBindings.KeyName(KeyBindings.GetDefault(BindAction.Retry))));

        // ---- 键位 ----
        Section(body, "guide.section.keys");
        Paragraph(body, Ui.T("guide.keys",
            KeyBindings.KeyName(KeyBindings.GetLane(4, 0)),
            KeyBindings.KeyName(KeyBindings.GetLane(4, 1)),
            KeyBindings.KeyName(KeyBindings.GetLane(4, 2)),
            KeyBindings.KeyName(KeyBindings.GetLane(4, 3))));
        Paragraph(body, Ui.T("guide.keysCustom", string.Join(" / ", KeyBindings.KeyModes)));

        // ---- 落速与偏移 ----
        Section(body, "guide.section.feel");
        Paragraph(body, Ui.T("guide.scroll",
            KeyBindings.KeyName(KeyBindings.Get(BindAction.ScrollSlower)),
            KeyBindings.KeyName(KeyBindings.Get(BindAction.ScrollFaster)),
            $"{Settings.MinScrollMs:0}", $"{Settings.MaxScrollMs:0}"));

        Paragraph(body, Ui.T("guide.offset",
            KeyBindings.KeyName(KeyBindings.Get(BindAction.OffsetDecrease)),
            KeyBindings.KeyName(KeyBindings.Get(BindAction.OffsetIncrease))));

        // ---- 曲库 ----
        Section(body, "guide.section.libraryOnly");
        Paragraph(body, Ui.T("guide.library"));

        // ---- Mod 与练习 ----
        Section(body, "guide.section.mods");
        Paragraph(body, Ui.T("guide.mods"));
        Paragraph(body, Ui.T("guide.practice"));

        // ---- SV / 上隐下隐 ----
        Section(body, "guide.section.covers");
        Paragraph(body, Ui.T("guide.covers"));

        // ---- 收藏、歌单与成就 ----
        Section(body, "guide.section.progress");
        Paragraph(body, Ui.T("guide.progress"));

        // ---- 延迟校准 ----
        Section(body, "guide.section.calibration");
        Paragraph(body, Ui.T("guide.calibration"));

        // ---- 皮肤 ----
        Section(body, "guide.section.skin");
        Paragraph(body, Ui.T("guide.skin"));

        // ---- 设置 ----
        Section(body, "guide.section.settings");
        Paragraph(body, Ui.T("guide.settings"));

        // ---- 快捷键表 ----
        Section(body, "guide.section.hotkeys");
        body.AddChild(BuildHotkeyTable());
    }

    private static void Section(VBoxContainer parent, string titleKey)
    {
        parent.AddChild(Ui.Spacer(6));
        parent.AddChild(Ui.MakeSectionTitle(Ui.T(titleKey), 22));
    }

    private static void Paragraph(VBoxContainer parent, string text)
    {
        // 每条说明包在一张淡卡片里，行距与视觉层次更清晰
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 16, 10);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var label = Ui.MakeLabel(text, 17, Ui.Text);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.AddChild(label);

        parent.AddChild(card);
    }

    /// <summary>快捷键一览：动作名 + 当前实际绑定的键。</summary>
    private static Control BuildHotkeyTable()
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.06f), 20, 12);
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        foreach (var action in KeyBindings.Order)
        {
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 30) };
            row.AddThemeConstantOverride("separation", 20);

            var name = Ui.MakeLabel(Ui.T(KeyBindings.LabelKey(action)), 17, Ui.TextDim);
            name.CustomMinimumSize = new Vector2(260, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(name);

            row.AddChild(Ui.MakeChip(KeyBindings.KeyName(KeyBindings.Get(action)), Ui.Accent, 15));

            box.AddChild(row);
        }

        var hint = Ui.MakeLabel(Ui.T("guide.hotkeyHint"), 15, Ui.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);

        return panel;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode == Key.Escape)
        {
            Game.Instance?.ShowMainMenu();
            AcceptEvent();
        }
    }
}
