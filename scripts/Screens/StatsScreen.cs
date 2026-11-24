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

        var header = Ui.MakeNavBar(Ui.T("stats.title"), () => Game.Instance?.GoBack(),
            out var actions, Ui.T("menu.title"));
        column.AddChild(header);
        actions.AddChild(Ui.MakeButton(Ui.T("keystats.title"), () => Game.Instance?.ShowKeyStats(), 16));
        actions.AddChild(Ui.MakeButton(Ui.T("score.clearAll"), OnClearAll, 16));

        // 汇总卡片行
        var songs = ChartLibrary.Scan();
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
                    best = ScoreRecalc.ConvertToGlobal(best); // 按全局判定换算
                    bestAcc = Math.Max(bestAcc, best.Accuracy);

                    // 全连：最佳成绩里没有 Miss（最后一档计数为 0）
                    if (best.JudgeCounts is { Length: > 0 } && best.JudgeCounts[^1] == 0) fullCombos++;

                    // 表现值 = 谱面 osu 星级 ×（0.5 + 0.5 × 准确率），兼顾难度与完成度
                    double level = ChartDifficulty.For(chart, new GameMods()).Osu;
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

        // 玩家评级：取最强的前 20 个表现求平均（避免刷简单谱无限抬高）
        double playerRating = 0;
        if (performances.Count > 0)
        {
            var top = performances.OrderByDescending(p => p.value).Take(20).ToList();
            playerRating = top.Average(p => p.value);
        }

        var cards = new HBoxContainer();
        cards.AddThemeConstantOverride("separation", 14);
        column.AddChild(cards);

        cards.AddChild(StatCard(Ui.T("stats.rating"), $"{playerRating:0.0}", new Color("ffe066")));
        cards.AddChild(StatCard(Ui.T("stats.charts"), $"{playedCharts} / {totalCharts}", Ui.Accent));
        cards.AddChild(StatCard(Ui.T("stats.plays"), totalPlays.ToString(), Ui.Pink));
        cards.AddChild(StatCard(Ui.T("stats.bestAcc"), $"{bestAcc * 100:0.00}%", Ui.Text));
        cards.AddChild(StatCard(Ui.T("stats.fc"), fullCombos.ToString(), Ui.Accent));

        // ---- 最佳表现 ----
        var topCard = Ui.MakeCard(Ui.Presets.CardBgHi, Ui.Accent with { A = 0.25f }, 18, 12);
        topCard.CustomMinimumSize = new Vector2(0, 240);
        column.AddChild(topCard);

        var topBox = new VBoxContainer();
        topBox.AddThemeConstantOverride("separation", 6);
        topCard.AddChild(topBox);
        topBox.AddChild(Ui.MakeSectionTitle(Ui.T("stats.topPlays"), 18));

        if (performances.Count == 0)
        {
            topBox.AddChild(Ui.MakeLabel(Ui.T("stats.empty"), 15, TextDim));
        }
        else
        {
            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            topBox.AddChild(scroll);

            var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 2);
            scroll.AddChild(rows);

            int rank = 0;
            foreach (var (value, chart, song, rec) in performances
                         .OrderByDescending(p => p.value).Take(12))
            {
                rank++;
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 32) };
                row.AddThemeConstantOverride("separation", 14);

                var idx = Ui.MakeLabel($"#{rank}", 14, rank <= 3 ? new Color("ffe066") : TextDim);
                idx.CustomMinimumSize = new Vector2(46, 0);
                idx.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(idx);

                var name = Ui.MakeLabel(song.DisplayName, 15, Ui.Text);
                name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(name);

                row.AddChild(Ui.MakeChip(chart.DiffTag, Ui.AccentDim, 12));

                var starBox = HelloVSRG.UI.StarChips.Build(ChartDifficulty.For(chart, new GameMods()), 12);
                row.AddChild(starBox);

                var acc = Ui.MakeLabel($"{rec.Accuracy * 100:0.00}%", 13, TextDim);
                acc.CustomMinimumSize = new Vector2(76, 0);
                acc.HorizontalAlignment = HorizontalAlignment.Right;
                acc.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(acc);

                rows.AddChild(row);
            }
        }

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
                var chartRef = chart;
                var recRef = rec;

                // 整行可点击：点最近成绩 -> 打开该局结算（结算页里可看回放），返回回到统计页
                var rowBtn = new Button
                {
                    Flat = true,
                    CustomMinimumSize = new Vector2(0, 44),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                    TooltipText = Ui.T("scores.openResult"),
                };
                rowBtn.Pressed += () => Game.Instance?.ShowResult(chartRef, recRef, null, false,
                    () => Game.Instance?.ShowStats());

                var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                Ui.Fill(row);
                row.AddThemeConstantOverride("separation", 16);
                rowBtn.AddChild(row);

                var when = Ui.MakeLabel(at.ToString("MM-dd HH:mm"), 14, TextDim);
                when.CustomMinimumSize = new Vector2(110, 0);
                when.VerticalAlignment = VerticalAlignment.Center;
                when.MouseFilter = Control.MouseFilterEnum.Ignore;
                row.AddChild(when);

                var name = Ui.MakeLabel($"{song.DisplayName}", 16, Ui.Text);
                name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                name.CustomMinimumSize = new Vector2(0, 0);
                name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                name.VerticalAlignment = VerticalAlignment.Center;
                name.MouseFilter = Control.MouseFilterEnum.Ignore;
                row.AddChild(name);

                var diffChip = Ui.MakeChip(chart.DiffTag, Ui.AccentDim, 13);
                IgnoreMouseDeep(diffChip);
                row.AddChild(diffChip);

                var rating = Ui.MakeLabel(rec.Rating > 0 ? $"R {rec.Rating:0.0}" : "—", 16, Ui.Accent);
                rating.CustomMinimumSize = new Vector2(110, 0);
                rating.HorizontalAlignment = HorizontalAlignment.Right;
                rating.VerticalAlignment = VerticalAlignment.Center;
                rating.MouseFilter = Control.MouseFilterEnum.Ignore;
                row.AddChild(rating);

                var acc = Ui.MakeLabel($"{rec.Accuracy * 100:0.00}%", 14, TextDim);
                acc.CustomMinimumSize = new Vector2(80, 0);
                acc.HorizontalAlignment = HorizontalAlignment.Right;
                acc.VerticalAlignment = VerticalAlignment.Center;
                acc.MouseFilter = Control.MouseFilterEnum.Ignore;
                row.AddChild(acc);

                // 有回放时给一个观看按钮
                if (rec.HasReplay)
                {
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

                rows.AddChild(rowBtn);
            }
        }
    }

    /// <summary>把控件（含子节点）设为鼠标穿透，便于整行按钮接收点击。</summary>
    private static void IgnoreMouseDeep(Node node)
    {
        if (node is Control c) c.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var child in node.GetChildren()) IgnoreMouseDeep(child);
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
