using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的结算页面（不再是游玩画面上的覆盖层）。
///
/// 设计成整页是为了以后能在这里堆更多东西（判定分布图、成绩曲线、排行等）。
/// 目前包含：评级大徽章、准确率环、分数滚动动画、判定分布条形图、与最佳对比、
/// 回放/重试/返回，以及底部常驻快捷键提示，方便键鼠玩家一眼知道怎么继续。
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

    // ---- 分数滚动动画 ----
    private double _scoreAnimTimer;
    private const double ScoreAnimDuration = 0.7;
    private Label _scoreLabel = null!;
    private bool _scoreAnimating;

    public void Setup(ChartInfo chart, ScoreRecord record, ScoreRecord? previousBest, bool isNewBest)
    {
        _chart = chart;
        _record = record;
        _previousBest = previousBest;
        _isNewBest = isNewBest;
        _judgeSet = JudgeSets.ResolveById(record.JudgeSetId, chart.OverallDifficulty);
    }

    /// <summary>准确率对应的评级（S/A/B/C/D），音乐游戏通用直观反馈。</summary>
    private string Grade()
    {
        double acc = _record.Accuracy * 100;
        if (_record.Autoplay) return "AUTO";
        // 全连（无 MISS）才可能拿 SS/S，避免漏了音符却显示满级
        int misses = LastJudgeCount();
        bool fullCombo = misses == 0;
        if (acc >= 99.5 && fullCombo) return "SS";
        if (acc >= 95.0) return "S";
        if (acc >= 90.0) return "A";
        if (acc >= 80.0) return "B";
        if (acc >= 70.0) return "C";
        return "D";
    }

    private Color GradeColor()
    {
        return Grade() switch
        {
            "SS" => new Color("ffe066"),
            "S" => Ui.Accent,
            "A" => new Color("9dff9d"),
            "B" => new Color("ffd166"),
            "C" => new Color("ff9f6b"),
            "D" => Ui.Danger,
            _ => Ui.Pink, // AUTO
        };
    }

    /// <summary>最差档（Miss）的计数。</summary>
    private int LastJudgeCount()
    {
        if (_record.JudgeCounts.Length == 0) return 0;
        return _record.JudgeCounts[^1];
    }

    protected override void Build()
    {
        var bg = new ColorRect { Color = Ui.Bg, MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(bg);
        AddChild(bg);

        // 新最佳时的顶部主色光带
        bool accentResult = _isNewBest && !_record.Autoplay;
        if (accentResult)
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
        var head = Ui.MakeLabel(Ui.T(headKey), 20, accentResult ? Ui.Accent : Ui.TextDim);
        head.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(head);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        if (_record.HasReplay && !_record.Autoplay)
        {
            var replayBtn = Ui.MakeButton(Ui.T("result.watchReplay"), () => OnWatchReplay(), 16);
            replayBtn.CustomMinimumSize = new Vector2(160, 40);
            header.AddChild(replayBtn);
        }

        // ---- 主体卡片 ----
        var body = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(body);

        var card = Ui.MakeCard(Ui.Panel, accentResult ? Ui.Accent : new Color(1, 1, 1, 0.09f),
            accentResult ? 40 : 36, 18);
        if (accentResult)
            card.AddThemeStyleboxOverride("panel",
                Ui.Style(40, Ui.Panel, Ui.Accent, 2, 18));
        card.CustomMinimumSize = new Vector2(980, 0);
        body.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        card.AddChild(root);

        // 曲目信息
        var title = Ui.MakeLabel(_chart.Title, 36, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(title);

        var sub = Ui.MakeLabel($"{_chart.Artist}   {_chart.DiffTag}", 17, Ui.Accent);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(sub);

        var judgeName = Ui.MakeLabel(_judgeSet.Name, 15, Ui.TextDim);
        judgeName.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(judgeName);

        root.AddChild(Ui.Spacer(6));

        // ---- 核心区：左评级徽章 + 右分数/准确率/连击 ----
        var heroRow = new HBoxContainer();
        heroRow.AddThemeConstantOverride("separation", 40);
        heroRow.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(heroRow);

        // 评级徽章
        heroRow.AddChild(BuildGradeBadge());

        // 右侧三条主数据
        var statsCol = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        statsCol.AddThemeConstantOverride("separation", 6);
        heroRow.AddChild(statsCol);

        // 分数（带滚动动画）
        _scoreLabel = Ui.MakeLabel("0", 54, Colors.White);
        _scoreLabel.HorizontalAlignment = HorizontalAlignment.Center;
        statsCol.AddChild(_scoreLabel);
        _scoreAnimating = true;
        _scoreAnimTimer = 0;
        var scoreCap = Ui.MakeLabel(Ui.T("result.score"), 15, Ui.TextDim);
        scoreCap.HorizontalAlignment = HorizontalAlignment.Center;
        statsCol.AddChild(scoreCap);

        // 准确率 / 最大连击两列
        var pair = new HBoxContainer();
        pair.AddThemeConstantOverride("separation", 24);
        pair.Alignment = BoxContainer.AlignmentMode.Center;
        statsCol.AddChild(pair);
        pair.AddChild(Stat(Ui.T("result.accuracy"), $"{_record.Accuracy * 100:0.00}%", 32, Ui.Accent, 240));
        pair.AddChild(Stat(Ui.T("result.maxCombo"), _record.MaxCombo.ToString(), 32,
            _record.MaxCombo > 0 ? Ui.Pink : Ui.TextDim, 240));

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

        root.AddChild(Ui.Spacer(8));

        // 判定分布条形图
        root.AddChild(BuildJudgeBars());

        root.AddChild(Ui.Spacer(14));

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

        // ---- 底部快捷键提示条 ----
        var hint = Ui.MakeLabel(Ui.T("result.kbHint"), 14, Ui.TextDim);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(hint);
    }

    /// <summary>评级大徽章：圆形底 + 大字母 + 色彩按等级变化。</summary>
    private Control BuildGradeBadge()
    {
        var color = GradeColor();
        var holder = new CenterContainer { CustomMinimumSize = new Vector2(180, 180) };

        // 用自绘圆做底：简单几层同心圆模拟发光
        var disc = new GradeDisc { Color = color };
        disc.CustomMinimumSize = new Vector2(170, 170);
        holder.AddChild(disc);

        var grade = Ui.MakeLabel(Grade(), Grade() == "AUTO" ? 34 : 68, color);
        grade.HorizontalAlignment = HorizontalAlignment.Center;
        grade.VerticalAlignment = VerticalAlignment.Center;
        grade.SetAnchorsPreset(LayoutPreset.FullRect);
        grade.MouseFilter = MouseFilterEnum.Ignore;
        holder.AddChild(grade);

        return holder;
    }

    /// <summary>判定分布：每档一行「名称 + 横条 + 计数」，横条长度按计数占比。</summary>
    private Control BuildJudgeBars()
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(760, 0) };
        box.AddThemeConstantOverride("separation", 5);
        box.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;

        int total = 0;
        foreach (int c in _record.JudgeCounts) total += Math.Max(0, c);
        if (total == 0) total = 1;

        int count = _judgeSet.Windows.Count;
        for (int i = 0; i < count; i++)
        {
            int hits = i < _record.JudgeCounts.Length ? Math.Max(0, _record.JudgeCounts[i]) : 0;
            double ratio = hits / (double)total;

            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 24) };
            row.AddThemeConstantOverride("separation", 10);

            var name = Ui.MakeLabel(_judgeSet.NameOf(i), 14, _judgeSet.ColorOf(i));
            name.CustomMinimumSize = new Vector2(90, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(name);

            // 条槽 + 填充条（用两个 Control 自绘避免大量 StyleBox）
            var track = new JudgeBar
            {
                Ratio = ratio,
                FillColor = _judgeSet.ColorOf(i),
                CustomMinimumSize = new Vector2(560, 14),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            row.AddChild(track);

            var num = Ui.MakeLabel(hits.ToString(), 14, TextDim);
            num.CustomMinimumSize = new Vector2(70, 0);
            num.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(num);

            box.AddChild(row);
        }
        return box;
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

    public override void _Process(double delta)
    {
        if (!_scoreAnimating || _scoreLabel == null) return;

        _scoreAnimTimer += delta;
        double t = Math.Clamp(_scoreAnimTimer / ScoreAnimDuration, 0, 1);
        // ease-out cubic
        double eased = 1 - Math.Pow(1 - t, 3);
        int value = (int)Math.Round(_record.Score * eased);
        _scoreLabel.Text = $"{value:0000000}";
        if (t >= 1)
        {
            _scoreAnimating = false;
            _scoreLabel.Text = $"{_record.Score:0000000}";
        }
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
        if (key.Keycode is Key.Enter or Key.KpEnter or Key.R)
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

/// <summary>评级徽章圆底：一圈柔和的同心圆 + 实心圆，自绘避免 StyleBoxFlat 开销。</summary>
internal sealed partial class GradeDisc : Control
{
    public Color Color = Ui.Accent;

    public override void _Draw()
    {
        var center = Size / 2;
        float radius = Math.Min(Size.X, Size.Y) / 2 - 2;

        // 外发光
        for (int i = 5; i >= 1; i--)
        {
            float r = radius * (1f + i * 0.06f);
            DrawCircle(center, r, Color with { A = 0.06f * (6 - i) / 5f });
        }

        // 底色圆
        DrawCircle(center, radius, Color with { A = 0.16f });
        // 描边
        DrawArc(center, radius - 1.5f, 0, Mathf.Tau, 64, Color with { A = 0.85f }, 3f, true);
    }
}

/// <summary>判定分布条：底板 + 按比例填充的色条，自绘。</summary>
internal sealed partial class JudgeBar : Control
{
    public double Ratio;
    public Color FillColor = Ui.Accent;

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 2 || size.Y < 2) return;

        var track = new Color(1, 1, 1, 0.06f);
        DrawRect(new Rect2(Vector2.Zero, size), track);

        float w = (float)Math.Clamp(Ratio, 0, 1) * size.X;
        if (w > 0)
        {
            DrawRect(new Rect2(0, 0, w, size.Y), FillColor with { A = 0.85f });
            // 亮头
            if (w > 2) DrawRect(new Rect2(w - 2, 0, 2, size.Y), FillColor);
        }
    }
}
