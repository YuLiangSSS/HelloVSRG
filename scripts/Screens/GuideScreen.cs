using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 游玩说明：左侧固定目录，右侧章节滚动。内容仍是原本文案，只把“长列表”改成可跳转的手册结构。
/// </summary>
public sealed partial class GuideScreen : Screen
{
    private ScrollContainer _scroll = null!;
    private readonly List<(Button Button, Control Anchor)> _entries = new();
    private readonly Color _hair = new(1f, 0.95f, 0.86f, 0.08f);

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("guide.title"), () => Game.Instance?.GoBack(),
            out var actions, "HELLOVSRG / HANDBOOK", 30);
        column.AddChild(header);
        actions.AddChild(Ui.MakeChip(Ui.T("guide.hotkeyHintShort"), Ui.Accent, 10));

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(body);

        body.AddChild(BuildIndexCard());
        body.AddChild(BuildContentCard());
    }

    private Control BuildIndexCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 16, 0);
        card.CustomMinimumSize = new Vector2(Ui.Px(244), 0);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(4));
        card.AddChild(box);

        box.AddChild(Ui.MakeKicker("INDEX / HANDBOOK"));
        var title = Ui.MakeDisplayLabel(Ui.T("guide.title"), Ui.Fs(22), Colors.White);
        box.AddChild(title);
        var desc = Ui.MakeLabel(Ui.T("guide.indexDesc"), Ui.Fs(11), TextDim, true);
        box.AddChild(desc);
        box.AddChild(Ui.MakeDivider());

        AddIndex(box, "guide.section.basic", "01");
        AddIndex(box, "guide.section.keys", "02");
        AddIndex(box, "guide.section.feel", "03");
        AddIndex(box, "guide.section.libraryOnly", "04");
        AddIndex(box, "guide.section.mods", "05");
        AddIndex(box, "guide.section.covers", "06");
        AddIndex(box, "guide.section.progress", "07");
        AddIndex(box, "guide.section.calibration", "08");
        AddIndex(box, "guide.section.skin", "09");
        AddIndex(box, "guide.section.settings", "10");
        AddIndex(box, "guide.section.hotkeys", "11");

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var hint = Ui.MakeMonoLabel(Ui.T("guide.jumpHint"), Ui.Fs(9), TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);
        return card;
    }

    private void AddIndex(VBoxContainer parent, string key, string index)
    {
        var button = Ui.MakeGhostButton($"{index}   {Ui.T(key)}", () => { }, Ui.Fs(12));
        button.Alignment = HorizontalAlignment.Left;
        button.CustomMinimumSize = new Vector2(0, Ui.Px(33));
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.AddThemeColorOverride("font_color", Ui.TextDim);
        parent.AddChild(button);
        _entries.Add((button, new Control()));
    }

    private Control BuildContentCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;

        var wrapper = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        wrapper.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(wrapper);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", Ui.Px(8));
        top.AddChild(Ui.MakeKicker("READ / PLAY", Ui.Accent));
        top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        top.AddChild(Ui.MakeMonoLabel(Ui.T("guide.pageHint"), Ui.Fs(9), TextDim));
        wrapper.AddChild(top);

        _scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        wrapper.AddChild(_scroll);

        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(8));
        _scroll.AddChild(body);

        int i = 0;
        AddSection(body, "guide.section.basic", ref i,
            Ui.T("guide.basic",
                KeyBindings.KeyName(KeyBindings.Get(BindAction.Pause)),
                KeyBindings.KeyName(KeyBindings.GetDefault(BindAction.Pause)),
                KeyBindings.KeyName(KeyBindings.Get(BindAction.Retry)),
                KeyBindings.KeyName(KeyBindings.GetDefault(BindAction.Retry))));

        AddSection(body, "guide.section.keys", ref i,
            Ui.T("guide.keys",
                KeyBindings.KeyName(KeyBindings.GetLane(4, 0)),
                KeyBindings.KeyName(KeyBindings.GetLane(4, 1)),
                KeyBindings.KeyName(KeyBindings.GetLane(4, 2)),
                KeyBindings.KeyName(KeyBindings.GetLane(4, 3))),
            Ui.T("guide.keysCustom", string.Join(" / ", KeyBindings.KeyModes)));

        AddSection(body, "guide.section.feel", ref i,
            Ui.T("guide.scroll",
                KeyBindings.KeyName(KeyBindings.Get(BindAction.ScrollSlower)),
                KeyBindings.KeyName(KeyBindings.Get(BindAction.ScrollFaster)),
                $"{Settings.MinScrollMs:0}", $"{Settings.MaxScrollMs:0}"),
            Ui.T("guide.offset",
                KeyBindings.KeyName(KeyBindings.Get(BindAction.OffsetDecrease)),
                KeyBindings.KeyName(KeyBindings.Get(BindAction.OffsetIncrease))));

        AddSection(body, "guide.section.libraryOnly", ref i, Ui.T("guide.library"));
        AddSection(body, "guide.section.mods", ref i, Ui.T("guide.mods"), Ui.T("guide.practice"));
        AddSection(body, "guide.section.covers", ref i, Ui.T("guide.covers"));
        AddSection(body, "guide.section.progress", ref i, Ui.T("guide.progress"));
        AddSection(body, "guide.section.calibration", ref i, Ui.T("guide.calibration"));
        AddSection(body, "guide.section.skin", ref i, Ui.T("guide.skin"));
        AddSection(body, "guide.section.settings", ref i, Ui.T("guide.settings"));
        AddSection(body, "guide.section.hotkeys", ref i, null, hotkeys: true);

        return card;
    }

    private void AddSection(VBoxContainer body, string titleKey, ref int index, string? paragraph, bool hotkeys = false)
        => AddSection(body, titleKey, ref index, paragraph, null, hotkeys);

    private void AddSection(VBoxContainer body, string titleKey, ref int index, string? first, string? second, bool hotkeys = false)
    {
        index++;
        var anchor = new Control { CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore };
        body.AddChild(anchor);

        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(30)) };
        head.AddThemeConstantOverride("separation", Ui.Px(10));
        var number = Ui.MakeMonoLabel(index.ToString("00"), Ui.Fs(10), Ui.Accent);
        number.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(number);
        var title = Ui.MakeDisplayLabel(Ui.T(titleKey), Ui.Fs(20), Colors.White);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(title);
        var rule = new ColorRect
        {
            Color = _hair,
            CustomMinimumSize = new Vector2(0, 1),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        head.AddChild(rule);
        body.AddChild(head);

        if (first != null) AddParagraph(body, first);
        if (second != null) AddParagraph(body, second);
        if (hotkeys) body.AddChild(BuildHotkeyTable());

        if (index - 1 < _entries.Count)
        {
            var button = _entries[index - 1].Button;
            button.Pressed += () => ScrollToSection(anchor);
            _entries[index - 1] = (button, anchor);
        }
        body.AddChild(Ui.Spacer(Ui.Px(3)));
    }

    private static void AddParagraph(VBoxContainer parent, string text)
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color("332c23"), 16, 0);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var label = Ui.MakeLabel(text, Ui.Fs(13), Ui.Text, true);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.AddChild(label);
        parent.AddChild(panel);
    }

    private static Control BuildHotkeyTable()
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color("332c23"), 18, 0);
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(3));
        panel.AddChild(box);

        foreach (var action in KeyBindings.Order)
        {
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(28)) };
            row.AddThemeConstantOverride("separation", Ui.Px(12));

            var name = Ui.MakeLabel(Ui.T(KeyBindings.LabelKey(action)), Ui.Fs(12), Ui.TextDim);
            name.CustomMinimumSize = new Vector2(Ui.Px(220), 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(name);

            row.AddChild(Ui.MakeChip(KeyBindings.KeyName(KeyBindings.Get(action)), Ui.Accent, 10));
            box.AddChild(row);
        }

        var hint = Ui.MakeLabel(Ui.T("guide.hotkeyHint"), Ui.Fs(11), Ui.TextDim, true);
        box.AddChild(hint);
        return panel;
    }

    private void ScrollToSection(Control anchor)
    {
        CallDeferred(nameof(ApplyScrollToSection), anchor);
        HighlightSection(anchor);
    }

    private void ApplyScrollToSection(Control anchor)
    {
        int y = Mathf.Max(0, Mathf.RoundToInt(anchor.GlobalPosition.Y - _scroll.GlobalPosition.Y));
        _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, y);
    }

    private void HighlightSection(Control anchor)
    {
        foreach (var (button, target) in _entries)
            button.AddThemeColorOverride("font_color", target == anchor ? Ui.Accent : Ui.TextDim);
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
