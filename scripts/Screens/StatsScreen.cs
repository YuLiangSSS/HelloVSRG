using Godot;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 游玩统计：左侧玩家评级主卡，右侧四项关键读数；下方是 Top Plays 与最近游玩。
/// 空数据时给出明确的下一步，而不是两个巨大的空面板。
/// </summary>
public sealed partial class StatsScreen : Screen
{
    private readonly Color _hair = new(1f, 0.95f, 0.86f, 0.08f);

    private HBoxContainer _summary = null!;
    private HBoxContainer _body = null!;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("stats.title"), () => Game.Instance?.GoBack(),
            out var actions, "HELLOVSRG / STATISTICS", 30);
        column.AddChild(header);
        actions.AddChild(Ui.MakeGhostButton(Ui.T("keystats.title"), () => Game.Instance?.ShowKeyStats(), Ui.Fs(12)));
        actions.AddChild(Ui.MakeDangerButton(Ui.T("score.clearAll"), OnClearAll, Ui.Fs(12)));

        var loading = Ui.MakeLabel(Ui.T("select.loading"), 18, Ui.Accent);
        loading.HorizontalAlignment = HorizontalAlignment.Center;
        loading.VerticalAlignment = VerticalAlignment.Center;
        loading.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(loading);

        _summary = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(235)) };
        _summary.AddThemeConstantOverride("separation", Ui.Px(12));
        _summary.Visible = false;
        column.AddChild(_summary);

        _body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _body.AddThemeConstantOverride("separation", Ui.Px(12));
        _body.Visible = false;
        column.AddChild(_body);

        _ = LoadStatsAsync(loading);
    }

    private async Task LoadStatsAsync(Label loading)
    {
        try
        {
            // 扫描与成绩汇总都放后台，进入统计页不再同步扫盘。
            var songs = await ChartLibrary.ScanAsync();
            var data = await Task.Run(() => Collect(songs));
            if (!IsInstanceValid(this)) return;

            loading.QueueFree();
            _summary.AddChild(BuildRatingCard(data.PlayerRating));
            _summary.AddChild(BuildMetricGrid(data));
            _body.AddChild(BuildTopPlays(data));
            _body.AddChild(BuildRecent(data));
            _summary.Visible = true;
            _body.Visible = true;
        }
        catch (Exception e)
        {
            if (!IsInstanceValid(this)) return;
            loading.Text = Ui.T("select.libraryLoadFailed", e.Message);
            GD.PushWarning($"统计页加载失败：{e.Message}");
        }
    }

    private readonly record struct StatsData(
        int TotalCharts, int PlayedCharts, int TotalPlays, int FullCombos, double BestAcc, double PlayerRating,
        List<(double value, ChartInfo chart, SongSet song, ScoreRecord rec)> Performances,
        List<(DateTime at, ChartInfo chart, SongSet song, ScoreRecord rec)> Recent);

    private static StatsData Collect(List<SongSet> songs)
    {
        int totalCharts = 0;
        foreach (var s in songs) totalCharts += s.Charts.Count;

        int playedCharts = 0;
        int totalPlays = 0;
        int fullCombos = 0;
        double bestAcc = 0;
        var recent = new List<(DateTime at, ChartInfo chart, SongSet song, ScoreRecord rec)>();
        var performances = new List<(double value, ChartInfo chart, SongSet song, ScoreRecord rec)>();

        foreach (var song in songs)
        {
            foreach (var chart in song.Charts)
            {
                var history = ScoreStore.History(chart.ChartPath);
                if (history.Count == 0) continue;

                playedCharts++;
                totalPlays += history.Count;

                var best = ScoreStore.BestOverall(chart.ChartPath);
                if (best != null)
                {
                    best = ScoreRecalc.ConvertToGlobal(best);
                    bestAcc = Math.Max(bestAcc, best.Accuracy);
                    if (ScoreRecalc.IsFullCombo(best, JudgeSets.Resolve(best.ChartOd))) fullCombos++;

                    double level = ChartDifficulty.GetPersisted(chart)?.Osu ?? 0;
                    double perf = level * (0.5 + 0.5 * Math.Clamp(best.Accuracy, 0, 1));
                    performances.Add((perf, chart, song, best));
                }

                foreach (var rec in history)
                {
                    if (!rec.Ranked) continue;
                    recent.Add((rec.AtUtc, chart, song, ScoreRecalc.ConvertToGlobal(rec)));
                }
            }
        }

        double playerRating = 0;
        if (performances.Count > 0)
            playerRating = performances.OrderByDescending(p => p.value).Take(20).Average(p => p.value);

        return new StatsData(totalCharts, playedCharts, totalPlays, fullCombos, bestAcc, playerRating,
            performances, recent);
    }

    private Control BuildRatingCard(double rating)
    {
        var card = Ui.MakeCard(Ui.Presets.AccentCardBg, Ui.Accent with { A = 0.55f }, 24, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.22f;
        card.TooltipText = Ui.T("stats.ratingTip");

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(2));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker("01 / PLAYER RATING"));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeChip(rating > 0 ? Ui.T("stats.rated") : Ui.T("stats.unrated"),
            rating > 0 ? Ui.Success : Ui.TextDim, 10));
        box.AddChild(head);

        var valueRow = new HBoxContainer();
        valueRow.AddThemeConstantOverride("separation", Ui.Px(12));
        box.AddChild(valueRow);

        var value = Ui.MakeMonoLabel($"{rating:0.00}", Ui.Fs(68), Colors.White);
        valueRow.AddChild(value);
        var unit = Ui.MakeMonoLabel(Ui.T("stats.ratingUnit"), Ui.Fs(12), Ui.TextDim);
        unit.VerticalAlignment = VerticalAlignment.Bottom;
        valueRow.AddChild(unit);

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var ticks = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(18)) };
        ticks.AddThemeConstantOverride("separation", 2);
        for (int i = 0; i < 30; i++)
        {
            float t = i / 29f;
            var bar = new ColorRect
            {
                Color = t <= Math.Clamp((float)(rating / 15.0), 0, 1) ? Ui.Accent : _hair,
                CustomMinimumSize = new Vector2(0, i % 3 == 0 ? Ui.Px(14) : Ui.Px(8)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkEnd,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            ticks.AddChild(bar);
        }
        box.AddChild(ticks);
        return card;
    }

    private Control BuildMetricGrid(StatsData data)
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", Ui.Px(10));
        grid.AddThemeConstantOverride("v_separation", Ui.Px(10));
        grid.SizeFlagsStretchRatio = 0.88f;

        var chartsCard = Ui.MakeStatCard(Ui.T("stats.charts"), $"{data.PlayedCharts} / {data.TotalCharts}", Ui.Accent);
        chartsCard.TooltipText = Ui.T("stats.chartsCaption");
        grid.AddChild(chartsCard);
        var playsCard = Ui.MakeStatCard(Ui.T("stats.plays"), data.TotalPlays.ToString(), Ui.Pink);
        playsCard.TooltipText = Ui.T("stats.playsCaption");
        grid.AddChild(playsCard);
        var accCard = Ui.MakeStatCard(Ui.T("stats.bestAcc"), $"{data.BestAcc * 100:0.00}%", Ui.Gold);
        accCard.TooltipText = Ui.T("stats.bestAccCaption");
        grid.AddChild(accCard);
        var fcCard = Ui.MakeStatCard(Ui.T("stats.fc"), data.FullCombos.ToString(), Ui.Success);
        fcCard.TooltipText = Ui.T("stats.fcCaption");
        grid.AddChild(fcCard);
        return grid;
    }

    private Control BuildTopPlays(StatsData data)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 18, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.15f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(5));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("stats.topPlays"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel("TOP 12 / ALL-TIME", Ui.Fs(9), Ui.TextDim));
        box.AddChild(head);

        if (data.Performances.Count == 0)
        {
            box.AddChild(EmptyState(Ui.T("stats.emptyTopTitle"), Ui.T("menu.start"),
                () => Game.Instance?.ShowSongSelect(), Ui.Accent));
            return card;
        }

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(rows);

        int rank = 0;
        foreach (var (value, chart, song, rec) in data.Performances.OrderByDescending(p => p.value).Take(12))
        {
            rank++;
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(38)) };
            row.AddThemeConstantOverride("separation", Ui.Px(10));

            var idx = Ui.MakeMonoLabel($"#{rank:00}", Ui.Fs(11), rank <= 3 ? Ui.Gold : Ui.TextDim);
            idx.CustomMinimumSize = new Vector2(Ui.Px(36), 0);
            idx.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(idx);

            var name = Ui.MakeLabel(song.DisplayName, Ui.Fs(13), Ui.Text);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(name);

            row.AddChild(Ui.MakeChip(chart.DiffTag, Ui.AccentDim, 10));

            var cachedStar = ChartDifficulty.GetPersisted(chart);
            if (cachedStar != null)
                row.AddChild(StarChips.Build(cachedStar, 10));

            var pp = Ui.MakeMonoLabel($"{value:0.00}", Ui.Fs(12), Ui.Pink);
            pp.CustomMinimumSize = new Vector2(Ui.Px(50), 0);
            pp.HorizontalAlignment = HorizontalAlignment.Right;
            pp.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(pp);

            var acc = Ui.MakeMonoLabel($"{rec.Accuracy * 100:0.00}%", Ui.Fs(11), Ui.TextDim);
            acc.CustomMinimumSize = new Vector2(Ui.Px(68), 0);
            acc.HorizontalAlignment = HorizontalAlignment.Right;
            acc.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(acc);
            rows.AddChild(row);
            rows.AddChild(Ui.MakeDivider(_hair));
        }

        return card;
    }

    private Control BuildRecent(StatsData data)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 18, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.85f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(5));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("stats.recent"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel("LATEST / 60", Ui.Fs(9), Ui.TextDim));
        box.AddChild(head);

        if (data.Recent.Count == 0)
        {
            box.AddChild(EmptyState(Ui.T("stats.emptyRecentTitle"), Ui.T("menu.library"),
                () => Game.Instance?.ShowLibrary(), Ui.Pink));
            return card;
        }

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(rows);

        foreach (var (at, chart, song, rec) in data.Recent.OrderByDescending(t => t.at).Take(60))
        {
            var chartRef = chart;
            var recRef = rec;

            var rowBtn = new Button
            {
                Flat = true,
                CustomMinimumSize = new Vector2(0, Ui.Px(38)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                TooltipText = Ui.T("scores.openResult"),
            };
            Ui.ApplyGhostButtonStyle(rowBtn);
            rowBtn.Pressed += () => Game.Instance?.ShowResult(chartRef, recRef, null, false,
                () => Game.Instance?.ShowStats());

            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            Ui.Fill(row);
            row.AddThemeConstantOverride("separation", Ui.Px(8));
            rowBtn.AddChild(row);

            var when = Ui.MakeMonoLabel(at.ToString("MM-dd HH:mm"), Ui.Fs(9), Ui.TextDim);
            when.CustomMinimumSize = new Vector2(Ui.Px(88), 0);
            when.VerticalAlignment = VerticalAlignment.Center;
            when.MouseFilter = Control.MouseFilterEnum.Ignore;
            row.AddChild(when);

            var name = Ui.MakeLabel(song.DisplayName, Ui.Fs(12), Ui.Text);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.VerticalAlignment = VerticalAlignment.Center;
            name.MouseFilter = Control.MouseFilterEnum.Ignore;
            row.AddChild(name);

            var acc = Ui.MakeMonoLabel($"{rec.Accuracy * 100:0.00}%", Ui.Fs(10), Ui.TextDim);
            acc.CustomMinimumSize = new Vector2(Ui.Px(60), 0);
            acc.HorizontalAlignment = HorizontalAlignment.Right;
            acc.VerticalAlignment = VerticalAlignment.Center;
            acc.MouseFilter = Control.MouseFilterEnum.Ignore;
            row.AddChild(acc);

            rows.AddChild(rowBtn);
        }

        return card;
    }

    private static Control EmptyState(string title, string actionText, Action action, Color color)
    {
        var center = new CenterContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        center.AddChild(box);

        var mark = new ColorRect
        {
            Color = color with { A = 0.7f },
            CustomMinimumSize = new Vector2(Ui.Px(22), 2),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(mark);
        var titleLabel = Ui.MakeDisplayLabel(title, Ui.Fs(19), Colors.White);
        titleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(titleLabel);
        var button = Ui.MakePrimaryButton(actionText, action, Ui.Fs(13), compact: true);
        button.CustomMinimumSize = new Vector2(Ui.Px(160), Ui.Px(38));
        button.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        box.AddChild(button);
        return center;
    }

    private void OnClearAll()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("score.clearAll"),
            DialogText = Ui.T("score.clearConfirm"),
            OkButtonText = Ui.T("score.clearAll"),
            CancelButtonText = Ui.T("folders.cancel"),
            Exclusive = true,
        };
        dialog.Confirmed += () =>
        {
            ScoreStore.Clear();
            Game.Instance?.Notify(Ui.T("score.cleared"), "success");
            Game.Instance?.ShowStats();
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
