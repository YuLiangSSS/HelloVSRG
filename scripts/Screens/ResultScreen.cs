using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的结算页面（不再是游玩画面上的覆盖层）。
///
/// 设计成整页是为了以后能在这里堆更多东西（判定分布图、成绩曲线、排行等），
/// 目前先放：标题、分数/准确率/最大连击、判定明细、与最佳对比、回放/重试/返回。
/// </summary>
public sealed partial class ResultScreen : Screen
{
    /// <summary>结算的谱面。</summary>
    private ChartInfo _chart = null!;

    /// <summary>本局成绩记录（含回放 id）。</summary>
    private ScoreRecord _record = null!;

    /// <summary>此前最佳（可为 null）。</summary>
    private ScoreRecord? _previousBest;

    /// <summary>本局是否刷新最佳。</summary>
    private bool _isNewBest;

    /// <summary>本局使用的判定集（结算明细用）。</summary>
    private JudgeSet _judgeSet = JudgeDefaults.OsuMania(8);

    public void Setup(ChartInfo chart, ScoreRecord record, ScoreRecord? previousBest, bool isNewBest)
    {
        _chart = chart;
        _record = record;
        _previousBest = previousBest;
        _isNewBest = isNewBest;
        _judgeSet = JudgeSets.ResolveById(record.JudgeSetId, chart.OverallDifficulty);
    }

    protected override void Build()
    {
        var bg = new ColorRect { Color = Ui.Bg, MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(bg);
        AddChild(bg);

        // 新最佳时的顶部主色光带
        if (_isNewBest && !_record.Autoplay)
        {
            var glow = new ColorRect
            {
                Color = Ui.Accent with { A = 0.10f },
                MouseFilter = MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(0, 180),
            };
            glow.SetAnchorsPreset(LayoutPreset.TopWide);
            AddChild(glow);
        }

        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 16);
        margin.AddChild(column);

        // ---- 顶栏 ----
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        header.AddThemeConstantOverride("separation", 12);
        column.AddChild(header);

        string headKey = _record.Autoplay ? "result.replayHeader"
            : _isNewBest ? "result.newBest" : "result.header";
        var head = Ui.MakeLabel(Ui.T(headKey), 20,
            _isNewBest && !_record.Autoplay ? Ui.Accent : Ui.TextDim);
        head.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(head);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        if (_record.HasReplay && !_record.Autoplay)
        {
            var replayBtn = Ui.MakeButton(Ui.T("result.watchReplay"), () => OnWatchReplay(), 16);
            replayBtn.CustomMinimumSize = new Vector2(160, 40);
            header.AddChild(replayBtn);
        }

        // ---- 主体：左信息卡 + 右判定明细 ----
        var body = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(body);

        var card = Ui.MakeCard(Ui.Panel, _isNewBest && !_record.Autoplay ? Ui.Accent : new Color(1, 1, 1, 0.09f),
            _isNewBest && !_record.Autoplay ? 40 : 36, 18);
        if (_isNewBest && !_record.Autoplay)
            card.AddThemeStyleboxOverride("panel",
                Ui.Style(40, Ui.Panel, Ui.Accent, 2, 18));
        card.CustomMinimumSize = new Vector2(960, 0);
        body.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        card.AddChild(root);

        // 曲目信息
        var title = Ui.MakeLabel(_chart.Title, 38, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(title);

        var sub = Ui.MakeLabel($"{_chart.Artist}   {_chart.DiffTag}", 17, Ui.Accent);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(sub);

        var judgeName = Ui.MakeLabel(_judgeSet.Name, 15, Ui.TextDim);
        judgeName.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(judgeName);

        root.AddChild(Ui.Spacer(14));

        // 主数据：分数 / 准确率 / 最大连击
        var scoreRow = new HBoxContainer();
        scoreRow.AddThemeConstantOverride("separation", 36);
        scoreRow.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(scoreRow);

        scoreRow.AddChild(Stat(Ui.T("result.score"), $"{_record.Score:0000000}", 50, Colors.White, 280));
        scoreRow.AddChild(Stat(Ui.T("result.accuracy"), $"{_record.Accuracy * 100:0.00}%", 50, Ui.Accent, 280));
        scoreRow.AddChild(Stat(Ui.T("result.maxCombo"), _record.MaxCombo.ToString(), 50,
            _record.MaxCombo > 0 ? Ui.Pink : Ui.TextDim, 280));

        root.AddChild(Ui.Spacer(6));

        // 与最佳对比
        if (!_record.Autoplay && _previousBest != null)
        {
            var cmp = new HBoxContainer();
            cmp.Alignment = BoxContainer.AlignmentMode.Center;
            cmp.AddThemeConstantOverride("separation", 18);
            root.AddChild(cmp);

            cmp.AddChild(DiffChip(Ui.T("result.prevBest"), $"{_previousBest.Score:0000000}", Ui.TextDim));

            int delta = _record.Score - _previousBest.Score;
            if (delta > 0)
                cmp.AddChild(DiffChip(Ui.T("result.plusScore"), $"+{delta}", Ui.Accent));
            else if (delta < 0)
                cmp.AddChild(DiffChip(Ui.T("result.minusScore"), $"{delta}", Ui.Danger));
            else
                cmp.AddChild(DiffChip(Ui.T("result.tie"), "±0", Ui.TextDim));

            double accDelta = (_record.Accuracy - _previousBest.Accuracy) * 100;
            cmp.AddChild(DiffChip(Ui.T("result.plusAcc"),
                $"{accDelta:+0.00;-0.00;0.00}%", accDelta >= 0 ? Ui.Accent : Ui.Danger));
        }
        else if (!_record.Autoplay && _isNewBest)
        {
            var first = Ui.MakeLabel(Ui.T("result.firstClear"), 16, Ui.Accent);
            first.HorizontalAlignment = HorizontalAlignment.Center;
            root.AddChild(first);
        }

        root.AddChild(Ui.Spacer(6));

        // 判定明细
        root.AddChild(BuildJudgeDetail());

        root.AddChild(Ui.Spacer(16));

        // 按钮：重试 / 返回选歌
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 14);
        root.AddChild(buttons);

        var retry = Ui.MakeButton(Ui.T("result.retry"), () => Game.Instance?.StartPlay(_chart));
        retry.CustomMinimumSize = new Vector2(0, 56);
        retry.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(retry);

        var back = Ui.MakeButton(Ui.T("result.back"), () => Game.Instance?.ShowSongSelect());
        back.CustomMinimumSize = new Vector2(0, 56);
        back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(back);
    }

    /// <summary>判定明细：按判定集档位动态生成，档数多时自动缩窄。</summary>
    private Control BuildJudgeDetail()
    {
        int count = Math.Max(1, _judgeSet.Windows.Count);
        float width = Math.Max(78, 800f / (count + 0.5f));

        var detail = new HBoxContainer();
        detail.AddThemeConstantOverride("separation", 8);
        detail.Alignment = BoxContainer.AlignmentMode.Center;

        for (int i = 0; i < _judgeSet.Windows.Count; i++)
        {
            int hits = i < _record.JudgeCounts.Length ? _record.JudgeCounts[i] : 0;
            detail.AddChild(Stat(_judgeSet.NameOf(i), hits.ToString(), 22, _judgeSet.ColorOf(i), width));
        }
        return detail;
    }

    private void OnWatchReplay()
    {
        var replay = ReplayStore.Load(_record.ReplayId);
        if (replay == null)
        {
            Game.Instance?.Notify(Ui.T("result.replayMissing"), "error");
            return;
        }
        Game.Instance?.ShowReplay(_chart, replay);
    }

    private static Control Stat(string label, string value, int size, Color color, float minWidth = 240)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(minWidth, 0) };
        var valueLabel = Ui.MakeLabel(value, size, color);
        valueLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(valueLabel);

        var nameLabel = Ui.MakeLabel(label, 15, Ui.TextDim);
        nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(nameLabel);
        return box;
    }

    private static Control DiffChip(string label, string value, Color color)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(120, 0) };
        var v = Ui.MakeLabel(value, 20, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, 13, Ui.TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(l);
        return box;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode is Key.Enter or Key.KpEnter)
        {
            Game.Instance?.StartPlay(_chart);
            AcceptEvent();
        }
        else if (key.Keycode == Key.Escape)
        {
            Game.Instance?.ShowSongSelect();
            AcceptEvent();
        }
    }
}
