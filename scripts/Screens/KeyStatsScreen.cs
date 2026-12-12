using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>按键统计：顶部运行读数，中部按键分布，底部时间范围。</summary>
public sealed partial class KeyStatsScreen : Screen
{
    private OptionButton? _modeOption;
    private LanePressChart? _laneChart;
    private Label? _modeNameLabel;
    private Label? _modeTotalLabel;
    private Label? _modeLaneLabel;
    private Label? _modeHint;
    private readonly List<(int Mode, int Total)> _modeChoices = new();

    /// <summary>当前选中的键数模式（跨界面保留；不在列表里时自动选按键最多的模式）。</summary>
    private static int _selectedKeyMode;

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
        // KeyCapButton 自己绘制文字，不受主题的最小宽度约束；给足宽度，避免“清空按键统计”被裁成“清空按键统”。
        var resetButton = Ui.MakeDangerButton(Ui.T("keystats.reset"), OnReset, Ui.Fs(12));
        resetButton.CustomMinimumSize = new Vector2(Ui.Px(150), Ui.Px(42));
        actions.AddChild(resetButton);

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
        box.AddThemeConstantOverride("separation", Ui.Px(8));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("keystats.perKey"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var modeCaption = Ui.MakeMonoLabel(Ui.T("keystats.keyMode"), Ui.Fs(9), Ui.TextDim);
        modeCaption.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(modeCaption);

        _modeOption = Ui.MakeOption(12);
        _modeOption.CustomMinimumSize = new Vector2(Ui.Px(166), Ui.Px(30));
        _modeOption.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _modeOption.ItemSelected += index =>
        {
            if (index < 0 || index >= _modeChoices.Count) return;
            _selectedKeyMode = _modeChoices[(int)index].Mode;
            RefreshSelectedMode();
        };
        head.AddChild(_modeOption);
        box.AddChild(head);

        var summaryRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        summaryRow.AddThemeConstantOverride("separation", Ui.Px(9));

        _modeNameLabel = Ui.MakeDisplayLabel("—", Ui.Fs(22), Ui.Accent);
        _modeNameLabel.VerticalAlignment = VerticalAlignment.Center;
        summaryRow.AddChild(_modeNameLabel);

        var rule = new ColorRect
        {
            Color = Ui.Accent with { A = 0.35f },
            CustomMinimumSize = new Vector2(Ui.Px(1), Ui.Px(24)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        summaryRow.AddChild(rule);

        _modeTotalLabel = Ui.MakeDisplayLabel("0", Ui.Fs(28), Ui.Gold);
        _modeTotalLabel.VerticalAlignment = VerticalAlignment.Center;
        summaryRow.AddChild(_modeTotalLabel);

        var unit = Ui.MakeMonoLabel(Ui.T("keystats.pressesUnit"), Ui.Fs(9), Ui.TextDim);
        unit.VerticalAlignment = VerticalAlignment.Center;
        summaryRow.AddChild(unit);
        summaryRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _modeLaneLabel = Ui.MakeMonoLabel("", Ui.Fs(9), Ui.TextDim);
        _modeLaneLabel.VerticalAlignment = VerticalAlignment.Center;
        summaryRow.AddChild(_modeLaneLabel);
        box.AddChild(summaryRow);

        _laneChart = new LanePressChart
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        box.AddChild(_laneChart);

        _modeHint = Ui.MakeMonoLabel("", Ui.Fs(9), Ui.TextDim);
        _modeHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_modeHint);

        RefreshModeChoices();
        return card;
    }

    private void RefreshModeChoices()
    {
        if (_modeOption == null) return;

        _modeChoices.Clear();
        foreach (var pair in StatsStore.PressByMode)
        {
            int total = pair.Value?.Sum() ?? 0;
            if (pair.Key > 0 && total > 0)
                _modeChoices.Add((pair.Key, total));
        }
        _modeChoices.Sort((a, b) => a.Mode.CompareTo(b.Mode));

        _modeOption.Clear();
        foreach (var choice in _modeChoices)
            _modeOption.AddItem(Ui.T("keystats.modeOption", choice.Mode, choice.Total.ToString("N0")));

        if (_modeChoices.Count == 0)
        {
            _modeOption.Disabled = true;
            _modeNameLabel!.Text = "—";
            _modeTotalLabel!.Text = "0";
            _modeLaneLabel!.Text = "";
            _modeHint!.Text = StatsStore.TotalPresses > 0
                ? Ui.T("keystats.modeLegacy")
                : Ui.T("keystats.modeEmpty");
            _laneChart!.SetData(Array.Empty<int>(), Array.Empty<string>(), Ui.T("keystats.modeEmpty"));
            return;
        }

        _modeOption.Disabled = false;
        int selectedIndex = _modeChoices.FindIndex(c => c.Mode == _selectedKeyMode);
        if (selectedIndex < 0)
        {
            // 首次进入/旧选择失效时选按键量最大的模式，通常是玩家最常玩的键数。
            selectedIndex = 0;
            for (int i = 1; i < _modeChoices.Count; i++)
                if (_modeChoices[i].Total > _modeChoices[selectedIndex].Total)
                    selectedIndex = i;
            _selectedKeyMode = _modeChoices[selectedIndex].Mode;
        }

        _modeOption.Selected = selectedIndex;
        RefreshSelectedMode();
    }

    private void RefreshSelectedMode()
    {
        if (_laneChart == null || _modeNameLabel == null || _modeTotalLabel == null || _modeLaneLabel == null)
            return;

        int mode = _selectedKeyMode;
        if (mode <= 0) return;

        var stored = StatsStore.PressByMode.TryGetValue(mode, out var lanes) && lanes != null
            ? lanes
            : Array.Empty<int>();
        var values = new int[mode];
        for (int i = 0; i < mode && i < stored.Length; i++)
            values[i] = Math.Max(0, stored[i]);

        int total = values.Sum();
        _modeNameLabel.Text = $"{mode}K";
        _modeTotalLabel.Text = total.ToString("N0");
        _modeLaneLabel.Text = Ui.T("keystats.laneCount", mode);

        var keys = KeyBindings.GetLanes(mode);
        var keyLabels = new string[mode];
        for (int i = 0; i < mode; i++)
            keyLabels[i] = keys.Length > i && keys[i] != Key.None ? KeyBindings.KeyName(keys[i]) : "";

        _laneChart.SetData(values, keyLabels, Ui.T("keystats.modeEmpty"));
        _modeHint!.Text = Ui.T("keystats.modeNote");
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
