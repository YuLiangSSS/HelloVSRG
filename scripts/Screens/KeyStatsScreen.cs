using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>按键统计：顶部运行读数，中部按键盘分布，底部时间范围。</summary>
public sealed partial class KeyStatsScreen : Screen
{
    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("keystats.title"), () => Game.Instance?.GoBack(),
            out var actions, "HELLOVSRG / KEY ANALYSIS", 30);
        column.AddChild(header);
        actions.AddChild(Ui.MakeDangerButton(Ui.T("keystats.reset"), OnReset, Ui.Fs(12)));

        StatsStore.Load();

        var topKey = StatsStore.PressByKey.OrderByDescending(p => p.Value).FirstOrDefault();
        string topKeyText = topKey.Key == null ? "—" : $"{topKey.Key}  {topKey.Value:000}";

        var summary = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(90)) };
        summary.AddThemeConstantOverride("separation", Ui.Px(9));
        column.AddChild(summary);
        summary.AddChild(Ui.MakeStatCard(Ui.T("keystats.sessionPresses"), StatsStore.SessionPresses.ToString("000"), Ui.Accent, Ui.T("keystats.session")));
        summary.AddChild(Ui.MakeStatCard(Ui.T("keystats.sessionPlays"), StatsStore.SessionPlays.ToString("000"), Ui.Pink, Ui.T("keystats.session")));
        summary.AddChild(Ui.MakeStatCard(Ui.T("keystats.totalPresses"), StatsStore.TotalPresses.ToString("000"), Ui.Gold, Ui.T("keystats.allTime")));
        summary.AddChild(Ui.MakeStatCard(Ui.T("keystats.totalPlays"), StatsStore.TotalPlays.ToString("000"), Ui.Text, Ui.T("keystats.allTime")));
        summary.AddChild(Ui.MakeStatCard(Ui.T("keystats.topKey"), topKeyText, Ui.Success, Ui.T("keystats.allTime")));

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(body);

        body.AddChild(BuildKeyDistribution());
        body.AddChild(BuildRangeCard());
    }

    private Control BuildKeyDistribution()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 18, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.3f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(6));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("keystats.perKey"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel("TOP 20 / COUNT", Ui.Fs(9), Ui.TextDim));
        box.AddChild(head);

        var pressByKey = StatsStore.PressByKey.OrderByDescending(p => p.Value).Take(20).ToList();
        if (pressByKey.Count == 0)
        {
            box.AddChild(EmptyState());
            return card;
        }

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", Ui.Px(2));
        scroll.AddChild(rows);

        int max = Math.Max(1, pressByKey[0].Value);
        foreach (var pair in pressByKey)
        {
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(28)) };
            row.AddThemeConstantOverride("separation", Ui.Px(9));

            var key = Ui.MakeMonoLabel(pair.Key, Ui.Fs(12), Ui.Text);
            key.CustomMinimumSize = new Vector2(Ui.Px(74), 0);
            key.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(key);

            var bar = new KeyUsageBar
            {
                Ratio = (float)pair.Value / max,
                Tint = Ui.Accent,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            row.AddChild(bar);

            var count = Ui.MakeMonoLabel(pair.Value.ToString("000000"), Ui.Fs(11), Ui.Accent);
            count.CustomMinimumSize = new Vector2(Ui.Px(72), 0);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(count);
            rows.AddChild(row);
        }

        return card;
    }

    private Control BuildRangeCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 18, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.72f;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(4));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("keystats.range"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel("PLAYS / PRESSES", Ui.Fs(9), Ui.TextDim));
        box.AddChild(head);

        AddRangeRow(box, Ui.T("keystats.today"), StatsStore.ForDays(1));
        AddRangeRow(box, Ui.T("keystats.d3"), StatsStore.ForDays(3));
        AddRangeRow(box, Ui.T("keystats.d7"), StatsStore.ForDays(7));
        AddRangeRow(box, Ui.T("keystats.d14"), StatsStore.ForDays(14));
        AddRangeRow(box, Ui.T("keystats.thisMonth"), StatsStore.ThisMonth());

        var (monthLabel, monthStat) = StatsStore.BestMonth();
        string bestLabel = monthLabel.Length > 0
            ? Ui.T("keystats.bestMonthWith", monthLabel)
            : Ui.T("keystats.bestMonth");
        AddRangeRow(box, bestLabel, monthStat, true);

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var note = Ui.MakeMonoLabel(Ui.T("keystats.note"), Ui.Fs(9), Ui.TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(note);
        return card;
    }

    private static void AddRangeRow(VBoxContainer parent, string label, RangeStat stat, bool highlight = false)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        row.AddThemeConstantOverride("separation", Ui.Px(8));

        var name = Ui.MakeLabel(label, Ui.Fs(12), Ui.Text);
        name.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(name);

        var rule = new ColorRect
        {
            Color = new Color(1f, 0.95f, 0.86f, 0.06f),
            CustomMinimumSize = new Vector2(0, 1),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(rule);

        var value = Ui.MakeMonoLabel(Ui.T("keystats.playsAndPresses", stat.Plays, stat.Presses),
            Ui.Fs(10), highlight ? Ui.Gold : Ui.Accent);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(value);
        parent.AddChild(row);
        parent.AddChild(Ui.MakeDivider(new Color(1f, 0.95f, 0.86f, 0.045f)));
    }

    private static Control EmptyState()
    {
        var center = new CenterContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        center.AddChild(box);
        var title = Ui.MakeDisplayLabel(Ui.T("keystats.empty"), Ui.Fs(19), Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        var desc = Ui.MakeLabel(Ui.T("keystats.emptyDesc"), Ui.Fs(12), Ui.TextDim, true);
        desc.HorizontalAlignment = HorizontalAlignment.Center;
        desc.CustomMinimumSize = new Vector2(Ui.Px(280), 0);
        box.AddChild(desc);
        return center;
    }

    private void OnReset()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("keystats.reset"),
            DialogText = Ui.T("keystats.resetConfirm"),
            OkButtonText = Ui.T("keystats.reset"),
            CancelButtonText = Ui.T("folders.cancel"),
            Exclusive = true,
        };
        dialog.Confirmed += () =>
        {
            StatsStore.ResetAll();
            Game.Instance?.Notify(Ui.T("keystats.resetDone"), "success");
            Game.Instance?.ShowKeyStats();
        };
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(560, 200));
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode == Key.Escape)
        {
            Game.Instance?.GoBack();
            AcceptEvent();
        }
    }
}
