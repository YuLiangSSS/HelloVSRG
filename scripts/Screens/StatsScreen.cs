using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 游玩统计页：汇总曲库成绩（总游玩次数、曲目/难度完成度、判定总和）
/// 与「最近游玩」列表，给玩家一个整体进度感。
/// </summary>
public sealed partial class StatsScreen : Screen
{
    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 16);
        margin.AddChild(column);

        var header = Ui.MakeHeader(Ui.T("stats.title"), out var actions);
        column.AddChild(header);
        actions.AddChild(Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.GoBack(), 17));
        actions.AddChild(Ui.MakeButton(Ui.T("score.clearAll"), OnClearAll, 16));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        // 汇总卡片行
        var songs = ChartLibrary.Scan();
        int totalCharts = 0;
        foreach (var s in songs) totalCharts += s.Charts.Count;

        int playedCharts = 0;
        int totalPlays = 0;
        int totalScore = 0;
        double bestAcc = 0;
        var judgeTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var recent = new List<(DateTime at, ChartInfo chart, SongSet song, ScoreRecord rec)>();

        foreach (var song in songs)
        {
            foreach (var chart in song.Charts)
            {
                var history = ScoreStore.History(chart.ChartPath);
                if (history.Count == 0) continue;

                playedCharts++;
                totalPlays += history.Count;

                var best = ScoreStore.Best(chart.ChartPath);
                if (best != null)
                {
                    totalScore += best.Score;
                    bestAcc = Math.Max(bestAcc, best.Accuracy);
                }

                foreach (var rec in history)
                {
                    if (rec.Autoplay) continue;
                    recent.Add((rec.AtUtc, chart, song, rec));
                }
            }
        }

        var cards = new HBoxContainer();
        cards.AddThemeConstantOverride("separation", 16);
        column.AddChild(cards);

        cards.AddChild(StatCard(Ui.T("stats.charts"), $"{playedCharts} / {totalCharts}", Ui.Accent));
        cards.AddChild(StatCard(Ui.T("stats.plays"), totalPlays.ToString(), Ui.Pink));
        cards.AddChild(StatCard(Ui.T("stats.bestAcc"), $"{bestAcc * 100:0.00}%", Ui.Text));
        cards.AddChild(StatCard(Ui.T("stats.totalScore"), $"{totalScore:0000000}", Ui.Accent));

        // 最近游玩列表
        var listCard = Ui.MakeCard(Ui.Presets.CardBg, null, 20, 12);
        listCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(listCard);

        var listBox = new VBoxContainer();
        listBox.AddThemeConstantOverride("separation", 8);
        listCard.AddChild(listBox);

        listBox.AddChild(Ui.MakeSectionTitle(Ui.T("stats.recent"), 19));

        if (recent.Count == 0)
        {
            var empty = Ui.MakeLabel(Ui.T("stats.empty"), 17, TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            listBox.AddChild(empty);
        }
        else
        {
            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            listBox.AddChild(scroll);

            var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 4);
            scroll.AddChild(rows);

            foreach (var (at, chart, song, rec) in recent
                         .OrderByDescending(t => t.at).Take(60))
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
                row.AddThemeConstantOverride("separation", 16);

                var when = Ui.MakeLabel(at.ToString("MM-dd HH:mm"), 14, TextDim);
                when.CustomMinimumSize = new Vector2(110, 0);
                when.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(when);

                var name = Ui.MakeLabel($"{song.DisplayName}", 16, Ui.Text);
                name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                name.CustomMinimumSize = new Vector2(0, 0);
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(name);

                row.AddChild(Ui.MakeChip(chart.DiffTag, Ui.AccentDim, 13));

                var score = Ui.MakeLabel($"{rec.Score:0000000}", 16, Ui.Accent);
                score.CustomMinimumSize = new Vector2(110, 0);
                score.HorizontalAlignment = HorizontalAlignment.Right;
                score.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(score);

                var acc = Ui.MakeLabel($"{rec.Accuracy * 100:0.00}%", 14, TextDim);
                acc.CustomMinimumSize = new Vector2(80, 0);
                acc.HorizontalAlignment = HorizontalAlignment.Right;
                acc.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(acc);

                // 有回放时给一个观看按钮
                if (rec.HasReplay)
                {
                    var chartRef = chart;
                    var recRef = rec;
                    var watch = Ui.MakeButton(Ui.T("result.watchReplay"), () =>
                    {
                        var replay = ReplayStore.Load(recRef.ReplayId);
                        if (replay == null)
                        {
                            Game.Instance?.Notify(Ui.T("result.replayMissing"), "error");
                            return;
                        }
                        Game.Instance?.ShowReplay(chartRef, replay);
                    }, 13);
                    watch.CustomMinimumSize = new Vector2(130, 36);
                    row.AddChild(watch);
                }

                rows.AddChild(row);
            }
        }
    }

    private static Control StatCard(string label, string value, Color color)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color(1, 1, 1, 0.06f), 20, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        card.AddChild(box);

        var v = Ui.MakeLabel(value, 30, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, 14, TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(l);

        return card;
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
            // 重建本页刷新统计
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
