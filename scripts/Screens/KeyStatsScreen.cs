using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 按键统计面板：本次运行 / 累计 / 分键 / 时间范围（今天、3 天、7 天、两周、本月、最高月）
/// 的按键数与游玩次数。数据来自 <see cref="StatsStore"/>。
/// </summary>
public sealed partial class KeyStatsScreen : Screen
{
    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("keystats.title"), () => Game.Instance?.GoBack(),
            out var actions, Ui.T("menu.title"));
        column.AddChild(header);
        actions.AddChild(Ui.MakeButton(Ui.T("keystats.reset"), OnReset, 16));

        StatsStore.Load();

        // ---- 本次运行 / 累计 ----
        var cards = new HBoxContainer();
        cards.AddThemeConstantOverride("separation", 14);
        column.AddChild(cards);

        var top = StatsStore.PressByKey
            .OrderByDescending(p => p.Value)
            .FirstOrDefault();
        string topKey = top.Key == null ? "—" : $"{top.Key} ({top.Value})";

        cards.AddChild(StatCard(Ui.T("keystats.sessionPresses"),
            StatsStore.SessionPresses.ToString(), Ui.Accent));
        cards.AddChild(StatCard(Ui.T("keystats.sessionPlays"),
            StatsStore.SessionPlays.ToString(), Ui.Pink));
        cards.AddChild(StatCard(Ui.T("keystats.totalPresses"),
            StatsStore.TotalPresses.ToString(), new Color("ffe066")));
        cards.AddChild(StatCard(Ui.T("keystats.totalPlays"),
            StatsStore.TotalPlays.ToString(), Ui.Text));
        cards.AddChild(StatCard(Ui.T("keystats.topKey"), topKey, Ui.AccentDim));

        // ---- 分键统计 ----
        var keyCard = Ui.MakeCard(Ui.Presets.CardBgHi, Ui.Accent with { A = 0.22f }, 18, 12);
        keyCard.CustomMinimumSize = new Vector2(0, 250);
        column.AddChild(keyCard);

        var keyBox = new VBoxContainer();
        keyBox.AddThemeConstantOverride("separation", 6);
        keyCard.AddChild(keyBox);
        keyBox.AddChild(Ui.MakeSectionTitle(Ui.T("keystats.perKey"), 18));

        var pressByKey = StatsStore.PressByKey
            .OrderByDescending(p => p.Value)
            .Take(20)
            .ToList();

        if (pressByKey.Count == 0)
        {
            keyBox.AddChild(Ui.MakeLabel(Ui.T("keystats.empty"), 15, TextDim));
        }
        else
        {
            int max = Math.Max(1, pressByKey[0].Value);
            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            keyBox.AddChild(scroll);

            var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 4);
            scroll.AddChild(rows);

            foreach (var pair in pressByKey)
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 26) };
                row.AddThemeConstantOverride("separation", 10);

                var key = Ui.MakeLabel(pair.Key, 15, Ui.Text);
                key.CustomMinimumSize = new Vector2(90, 0);
                key.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(key);

                var barWrap = new Control { CustomMinimumSize = new Vector2(520, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter };
                var bar = new ColorRect
                {
                    Color = Ui.Accent with { A = 0.75f },
                    Size = new Vector2(520f * pair.Value / max, 12),
                    Position = Vector2.Zero,
                };
                barWrap.AddChild(bar);
                row.AddChild(barWrap);

                var count = Ui.MakeLabel(pair.Value.ToString(), 15, Ui.Accent);
                count.CustomMinimumSize = new Vector2(110, 0);
                count.HorizontalAlignment = HorizontalAlignment.Right;
                count.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(count);

                rows.AddChild(row);
            }
        }

        // ---- 时间范围 ----
        var rangeCard = Ui.MakeCard(Ui.Presets.CardBg, null, 18, 12);
        rangeCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(rangeCard);

        var rangeBox = new VBoxContainer();
        rangeBox.AddThemeConstantOverride("separation", 6);
        rangeCard.AddChild(rangeBox);
        rangeBox.AddChild(Ui.MakeSectionTitle(Ui.T("keystats.range"), 18));

        AddRangeRow(rangeBox, Ui.T("keystats.today"), StatsStore.ForDays(1));
        AddRangeRow(rangeBox, Ui.T("keystats.d3"), StatsStore.ForDays(3));
        AddRangeRow(rangeBox, Ui.T("keystats.d7"), StatsStore.ForDays(7));
        AddRangeRow(rangeBox, Ui.T("keystats.d14"), StatsStore.ForDays(14));
        AddRangeRow(rangeBox, Ui.T("keystats.thisMonth"), StatsStore.ThisMonth());

        var (monthLabel, monthStat) = StatsStore.BestMonth();
        string bestLabel = monthLabel.Length > 0
            ? Ui.T("keystats.bestMonthWith", monthLabel)
            : Ui.T("keystats.bestMonth");
        AddRangeRow(rangeBox, bestLabel, monthStat);
    }

    private static void AddRangeRow(VBoxContainer parent, string label, RangeStat stat)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34) };
        row.AddThemeConstantOverride("separation", 14);

        var name = Ui.MakeLabel(label, 16, Ui.Text);
        name.CustomMinimumSize = new Vector2(260, 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(name);

        var value = Ui.MakeLabel(Ui.T("keystats.playsAndPresses", stat.Plays, stat.Presses), 16, Ui.Accent);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(value);

        parent.AddChild(row);
    }

    private static Control StatCard(string label, string value, Color color)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color(1, 1, 1, 0.06f), 20, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        card.AddChild(box);

        var v = Ui.MakeLabel(value, 28, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, 14, TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(l);

        return card;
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
