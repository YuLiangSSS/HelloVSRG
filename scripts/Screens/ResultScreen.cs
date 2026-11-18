using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的结算页面。
///
/// 参考 osu! / Interlude 的结算信息密度，这里一次性给出：
/// - 评级大徽章（SS/S/A/B/C/D）与分数滚动动画
/// - 准确率 / 最大连击 / 与最佳成绩对比
/// - 打击误差直方图（偏早/偏晚一眼可见）
/// - 准确率与连击随时间曲线
/// - 判定分布条形图、谱面评级、Mod 标签
/// - 回放 / 重试 / 返回选歌 + 快捷键提示
/// </summary>
public sealed partial class ResultScreen : Screen
{
    private ChartInfo _chart = null!;
    private ScoreRecord _record = null!;
    private ScoreRecord? _previousBest;
    private bool _isNewBest;

    /// <summary>「返回」时要回哪个界面（为空则回选歌）。从统计页/历史成绩打开时可指定。</summary>
    public Action? OnBack;

    /// <summary>本局实际使用的判定集（存档里的原始判定）。</summary>
    private JudgeSet _playedSet = JudgeDefaults.OsuMania(8);

    /// <summary>结算页当前预览的判定集（默认等于原始判定，可临时切换换算）。</summary>
    private JudgeSet _viewSet = JudgeDefaults.OsuMania(8);

    /// <summary>下拉框当前选中的判定集 id（空串 = 跟随谱面 OD）。</summary>
    private string _viewSelectionId = "";

    /// <summary>是否具备逐音符数据可换算（旧成绩 / 自动回放没有）。</summary>
    private bool _canConvert;

    // 当前用于显示的换算后聚合值
    private int _dScore;
    private double _dAcc;
    private int _dMaxCombo;
    private double _dRating;
    private int[] _dCounts = Array.Empty<int>();

    /// <summary>谱面双星（用于计算 Rating 的难度）。</summary>
    private ChartStar _chartStar = new();

    // 需要在切换判定集后刷新的控件引用
    private OptionButton? _judgePicker;
    private Label? _judgeNameLabel;
    private Label? _accValueLabel;
    private Label? _comboValueLabel;
    private Label? _ratingValueLabel;
    private Label? _scoreCapLabel;
    private CenterContainer? _gradeHolder;
    private VBoxContainer? _judgeBarsHost;
    private HBoxContainer? _ppHost;
    private VBoxContainer? _cmpHost;
    private Label? _convertHint;

    private double _scoreAnimTimer;
    private const double ScoreAnimDuration = 0.75;
    private Label _scoreLabel = null!;
    private bool _scoreAnimating;

    public void Setup(ChartInfo chart, ScoreRecord record, ScoreRecord? previousBest, bool isNewBest)
    {
        _chart = chart;
        _record = record;
        _previousBest = previousBest;
        _isNewBest = isNewBest;

        _playedSet = JudgeSets.ResolveById(record.JudgeSetId, chart.OverallDifficulty);
        _viewSet = _playedSet;
        _viewSelectionId = record.JudgeSetId;
        _canConvert = record.CanConvert;

        try
        {
            var mods = string.IsNullOrEmpty(record.ModsStorage) ? new GameMods() : GameMods.FromStorage(record.ModsStorage);
            _chartStar = ChartDifficulty.For(chart, mods);
        }
        catch { _chartStar = new ChartStar(); }

        ComputeDisplay();
    }

    /// <summary>按当前预览判定集，从逐音符原料重算显示用聚合值；无数据时回退原记录。</summary>
    private void ComputeDisplay()
    {
        if (_canConvert && _record.NoteVerdicts is { Count: > 0 })
        {
            bool same = string.Equals(_viewSet.Id, _record.JudgeSetId, StringComparison.Ordinal);
            var rr = ScoreRecalc.Aggregate(_record.NoteVerdicts, _viewSet, same);
            if (rr.Valid)
            {
                _dScore = rr.Score;
                _dAcc = rr.Accuracy;
                _dMaxCombo = rr.MaxCombo;
                _dCounts = rr.Counts;
                _dRating = ResultRating.Compute(_record.NoteVerdicts, rr.MaxCombo, ResultRating.ResolveDifficulty(_chartStar));
                return;
            }
        }

        _dScore = _record.Score;
        _dAcc = _record.Accuracy;
        _dMaxCombo = _record.MaxCombo;
        _dCounts = _record.JudgeCounts;
        _dRating = _record.Rating;
    }

    /// <summary>当前预览集是否就是原始判定集（用于提示「临时换算」与否）。</summary>
    private bool ViewIsOriginal
        => string.Equals(_viewSet.Id, _record.JudgeSetId, StringComparison.Ordinal);

    // ---------- 评级 ----------

    private string Grade()
    {
        double acc = _dAcc * 100;
        if (_record.Autoplay) return "AUTO";
        if (_record.Practice) return "PRAC";
        int misses = LastJudgeCount();
        bool fullCombo = misses == 0;
        if (acc >= 99.5 && fullCombo) return "SS";
        if (acc >= 95.0) return "S";
        if (acc >= 90.0) return "A";
        if (acc >= 80.0) return "B";
        if (acc >= 70.0) return "C";
        return "D";
    }

    private Color GradeColor() => Grade() switch
    {
        "SS" => new Color("ffe066"),
        "S" => Ui.Accent,
        "A" => new Color("9dff9d"),
        "B" => new Color("ffd166"),
        "C" => new Color("ff9f6b"),
        "D" => Ui.Danger,
        "PRAC" => new Color("b58bff"),
        _ => Ui.Pink,
    };

    private int LastJudgeCount()
        => _dCounts.Length == 0 ? 0 : _dCounts[^1];

    protected override void Build()
    {
        var bg = new ColorRect { Color = Ui.Bg, MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(bg);
        AddChild(bg);

        bool accentResult = _isNewBest && _record.Ranked;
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
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        // ---- 顶栏 ----
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
        header.AddThemeConstantOverride("separation", 12);
        column.AddChild(header);

        string headKey = _record.Autoplay ? "result.replayHeader"
            : _record.Practice ? "result.practice"
            : _isNewBest ? "result.newBest" : "result.header";
        var head = Ui.MakeLabel(Ui.T(headKey), 19, accentResult ? Ui.Accent : Ui.TextDim);
        head.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(head);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        if (_record.HasReplay && !_record.Autoplay)
        {
            var replayBtn = Ui.MakeButton(Ui.T("result.watchReplay"), () => OnWatchReplay(), 15);
            replayBtn.CustomMinimumSize = new Vector2(150, 36);
            header.AddChild(replayBtn);
        }

        // ---- 主体卡片（放在滚动容器里，小分辨率下也能完整查看） ----
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        column.AddChild(scroll);

        var body = new CenterContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(body);

        var card = Ui.MakeCard(Ui.Panel, accentResult ? Ui.Accent : new Color(1, 1, 1, 0.09f),
            accentResult ? 28 : 24, 18);
        if (accentResult)
            card.AddThemeStyleboxOverride("panel", Ui.Style(28, Ui.Panel, Ui.Accent, 2, 18));
        card.CustomMinimumSize = new Vector2(1060, 0);
        body.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        card.AddChild(root);

        // 曲目信息
        var title = Ui.MakeLabel(_chart.Title, 32, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(title);

        var sub = Ui.MakeLabel($"{_chart.Artist}   {_chart.DiffTag}", 16, Ui.Accent);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(sub);

        // 判定集 + 谱面评级
        var infoRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        infoRow.AddThemeConstantOverride("separation", 12);
        root.AddChild(infoRow);

        _judgeNameLabel = Ui.MakeLabel(_viewSet.Name, 14, Ui.TextDim);
        _judgeNameLabel.VerticalAlignment = VerticalAlignment.Center;
        infoRow.AddChild(_judgeNameLabel);

        var resultMods = string.IsNullOrEmpty(_record.ModsStorage) ? new GameMods() : GameMods.FromStorage(_record.ModsStorage);
        var resultStar = ChartDifficulty.For(_chart, resultMods);
        HelloVSRG.UI.StarChips.AddTo(infoRow, resultStar, 13);

        // PP 图标放在可刷新的小容器里（换算后准确率/命中数变化，PP 也要跟着变）
        _ppHost = new HBoxContainer();
        _ppHost.AddThemeConstantOverride("separation", 8);
        infoRow.AddChild(_ppHost);
        RebuildPpChip(resultStar);

        if (_record.ModsLabel.Length > 0)
            infoRow.AddChild(Ui.MakeChip(_record.ModsLabel, Ui.Pink, 13));

        // 本局 Mod 与参数详情（新版本成绩会记录完整 Mod 状态）
        if (!string.IsNullOrEmpty(_record.ModsStorage))
        {
            var used = GameMods.FromStorage(_record.ModsStorage);
            var lines = ModRegistry.DescribeActive(used);
            if (lines.Count > 0)
            {
                var modBox = new VBoxContainer();
                modBox.AddThemeConstantOverride("separation", 2);
                root.AddChild(modBox);

                var cap = Ui.MakeLabel(Ui.T("result.modsDetail"), 14, Ui.AccentDim);
                cap.HorizontalAlignment = HorizontalAlignment.Center;
                modBox.AddChild(cap);

                foreach (var line in lines)
                {
                    var l = Ui.MakeLabel(line, 12, Ui.TextDim);
                    l.HorizontalAlignment = HorizontalAlignment.Center;
                    l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    modBox.AddChild(l);
                }
            }
        }

        // ---- 判定集换算条（临时预览本局在其它判定集下会是什么成绩）----
        root.AddChild(BuildJudgeConvertBar());

        // ---- 核心区 ----
        var heroRow = new HBoxContainer();
        heroRow.AddThemeConstantOverride("separation", 36);
        heroRow.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(heroRow);

        heroRow.AddChild(BuildGradeBadge());

        var statsCol = new VBoxContainer { CustomMinimumSize = new Vector2(620, 0) };
        statsCol.AddThemeConstantOverride("separation", 2);
        heroRow.AddChild(statsCol);

        _scoreLabel = Ui.MakeLabel("0", 50, Colors.White);
        _scoreLabel.HorizontalAlignment = HorizontalAlignment.Center;
        statsCol.AddChild(_scoreLabel);
        _scoreAnimating = true;
        _scoreAnimTimer = 0;

        var scoreCap = Ui.MakeLabel(Ui.T("result.score"), 14, Ui.TextDim);
        scoreCap.HorizontalAlignment = HorizontalAlignment.Center;
        statsCol.AddChild(scoreCap);
        _scoreCapLabel = scoreCap;

        // 硬核玩家可在设置里隐藏分数：此时整块分数区隐藏，用 Rating 作为主要比较值
        bool showScore = Settings.ShowScore;
        _scoreLabel.Visible = showScore;
        scoreCap.Visible = showScore;

        var pair = new HBoxContainer();
        pair.AddThemeConstantOverride("separation", 20);
        pair.Alignment = BoxContainer.AlignmentMode.Center;
        statsCol.AddChild(pair);

        var accStat = Stat(Ui.T("result.accuracy"), $"{_dAcc * 100:0.00}%", 30, Ui.Accent, 220);
        _accValueLabel = (Label)accStat.GetChild(0);
        pair.AddChild(accStat);

        var comboStat = Stat(Ui.T("result.maxCombo"), _dMaxCombo.ToString(), 30,
            _dMaxCombo > 0 ? Ui.Pink : Ui.TextDim, 220);
        _comboValueLabel = (Label)comboStat.GetChild(0);
        pair.AddChild(comboStat);

        var ratingStat = Stat(Ui.T("result.rating2"), $"{_dRating:0.0}", 30, new Color("ffe066"), 220);
        _ratingValueLabel = (Label)ratingStat.GetChild(0);
        pair.AddChild(ratingStat);

        // 与最佳对比（换算后分数/准确率会变，放进可重建容器里随判定集刷新）
        _cmpHost = new VBoxContainer();
        _cmpHost.AddThemeConstantOverride("separation", 2);
        root.AddChild(_cmpHost);
        RebuildCompare();

        // ---- 图表区：打击误差 + 准确率/连击曲线 ----
        root.AddChild(BuildGraphRow());

        // ---- 判定分布 ----
        _judgeBarsHost = new VBoxContainer { CustomMinimumSize = new Vector2(820, 0) };
        _judgeBarsHost.AddThemeConstantOverride("separation", 3);
        _judgeBarsHost.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        root.AddChild(_judgeBarsHost);
        RebuildJudgeBars();

        // ---- 技巧分析雷达 ----
        root.AddChild(BuildSkillsetRow());

        // ---- 按钮 ----
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 12);
        root.AddChild(buttons);

        var retry = Ui.MakeButton(Ui.T("result.retry"), () => Game.Instance?.StartPlay(_chart));
        retry.CustomMinimumSize = new Vector2(0, 50);
        retry.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(retry);

        var back = Ui.MakeButton(Ui.T("result.back"), GoBackToOrigin);
        back.CustomMinimumSize = new Vector2(0, 50);
        back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(back);

        var hint = Ui.MakeLabel(Ui.T("result.kbHint"), 13, Ui.TextDim);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(hint);
    }

    /// <summary>结算页的技巧分析：RC / LN 两个小雷达 + Rating。</summary>
    private Control BuildSkillsetRow()
    {
        var mods = string.IsNullOrEmpty(_record.ModsStorage) ? new GameMods() : GameMods.FromStorage(_record.ModsStorage);
        var skills = ChartSkillset.Compute(_chart, mods);

        var wrap = new VBoxContainer();
        wrap.AddThemeConstantOverride("separation", 4);

        var head = Ui.MakeLabel($"{Ui.T("analysis.title")}   ·   {Ui.T("analysis.rating")} {(skills.Valid ? skills.Rating : 0):0.00}", 16, Ui.Accent);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        wrap.AddChild(head);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        wrap.AddChild(row);

        row.AddChild(MakeMiniRadar(Ui.T("analysis.rc"), skills.Rc, ChartSkillset.RcAxisKeys, new Color("ff9f6b")));
        row.AddChild(MakeMiniRadar(Ui.T("analysis.ln"), skills.Ln, ChartSkillset.LnAxisKeys, new Color("6fb2ff")));
        return wrap;
    }

    private Control MakeMiniRadar(string title, double[] values, string[] axisKeys, Color color)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 10, 10);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 0);
        card.AddChild(vb);

        var t = Ui.MakeLabel(title, 14, color);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        vb.AddChild(t);

        var radar = new RadarChart
        {
            Accent = color,
            CustomMinimumSize = new Vector2(300, 220),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        var labels = new string[axisKeys.Length];
        for (int i = 0; i < axisKeys.Length; i++) labels[i] = Ui.T(axisKeys[i]);
        radar.SetData(labels, values, Math.Max(10.0, Settings.AnalysisRadarMax));
        vb.AddChild(radar);
        return card;
    }

    /// <summary>两种图表并排。</summary>
    private Control BuildGraphRow()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);

        bool hasTiming = _record.HitHistogram is { Length: > 0 } h && h.Sum() > 0;
        bool hasCurve = _record.AccCurve is { Length: > 1 };

        // 左：打击误差直方图
        var left = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 12, 10);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var leftBox = new VBoxContainer();
        leftBox.AddThemeConstantOverride("separation", 4);
        left.AddChild(leftBox);

        var leftTitle = Ui.MakeLabel(Ui.T("result.timing"), 14, Ui.Accent);
        leftTitle.HorizontalAlignment = HorizontalAlignment.Center;
        leftBox.AddChild(leftTitle);

        if (hasTiming)
        {
            leftBox.AddChild(new TimingHistogram
            {
                Buckets = _record.HitHistogram,
                CustomMinimumSize = new Vector2(0, 110),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            });
            leftBox.AddChild(Ui.MakeLabel(AvgOffsetText(), 12, Ui.TextDim)
                .AlsoL(l => l.HorizontalAlignment = HorizontalAlignment.Center));
        }
        else
        {
            var empty = Ui.MakeLabel(Ui.T("result.noGraph"), 12, Ui.TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            empty.CustomMinimumSize = new Vector2(0, 110);
            empty.VerticalAlignment = VerticalAlignment.Center;
            leftBox.AddChild(empty);
        }

        row.AddChild(left);

        // 右：准确率 / 连击曲线
        var right = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 12, 10);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var rightBox = new VBoxContainer();
        rightBox.AddThemeConstantOverride("separation", 4);
        right.AddChild(rightBox);

        var rightTitle = Ui.MakeLabel(Ui.T("result.curve"), 14, Ui.Accent);
        rightTitle.HorizontalAlignment = HorizontalAlignment.Center;
        rightBox.AddChild(rightTitle);

        if (hasCurve)
        {
            rightBox.AddChild(new CurveGraph
            {
                Acc = _record.AccCurve,
                Combo = _record.ComboCurve,
                CustomMinimumSize = new Vector2(0, 110),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            });
            var legend = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            legend.AddThemeConstantOverride("separation", 16);
            legend.AddChild(LegendDot(Ui.Accent, "ACC"));
            legend.AddChild(LegendDot(Ui.Pink, "COMBO"));
            rightBox.AddChild(legend);
        }
        else
        {
            var empty = Ui.MakeLabel(Ui.T("result.noGraph"), 12, Ui.TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            empty.CustomMinimumSize = new Vector2(0, 110);
            empty.VerticalAlignment = VerticalAlignment.Center;
            rightBox.AddChild(empty);
        }

        row.AddChild(right);
        return row;
    }

    private static Control LegendDot(Color color, string text)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var dot = new ColorRect { Color = color, CustomMinimumSize = new Vector2(10, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddChild(dot);
        row.AddChild(Ui.MakeLabel(text, 11, Ui.TextDim));
        return row;
    }

    private string AvgOffsetText()
    {
        var h = _record.HitHistogram;
        if (h == null || h.Length == 0) return "";
        double total = 0, sum = 0;
        for (int i = 0; i < h.Length; i++)
        {
            total += h[i];
            sum += h[i] * (i * 10 - 200);
        }
        if (total <= 0) return "";
        return Ui.T("result.avgOffset", sum / total);
    }

    private Control BuildGradeBadge()
    {
        _gradeHolder = new CenterContainer { CustomMinimumSize = new Vector2(170, 170) };
        FillGradeBadge();
        return _gradeHolder;
    }

    private void RefreshGrade()
    {
        if (_gradeHolder == null) return;
        foreach (var child in _gradeHolder.GetChildren()) { _gradeHolder.RemoveChild(child); child.QueueFree(); }
        FillGradeBadge();
    }

    private void FillGradeBadge()
    {
        if (_gradeHolder == null) return;
        var color = GradeColor();
        var disc = new GradeDisc { Color = color, CustomMinimumSize = new Vector2(160, 160) };
        _gradeHolder.AddChild(disc);

        string text = Grade();
        var grade = Ui.MakeLabel(text, text.Length > 2 ? 30 : 64, color);
        grade.HorizontalAlignment = HorizontalAlignment.Center;
        grade.VerticalAlignment = VerticalAlignment.Center;
        grade.SetAnchorsPreset(LayoutPreset.FullRect);
        grade.MouseFilter = MouseFilterEnum.Ignore;
        _gradeHolder.AddChild(grade);
    }

    /// <summary>重画判定分布条（使用当前预览判定集的档位与换算后计数）。</summary>
    private void RebuildJudgeBars()
    {
        if (_judgeBarsHost == null) return;
        foreach (var child in _judgeBarsHost.GetChildren()) { _judgeBarsHost.RemoveChild(child); child.QueueFree(); }

        int total = 0;
        foreach (int c in _dCounts) total += Math.Max(0, c);
        if (total == 0) total = 1;

        int count = _viewSet.Windows.Count;
        for (int i = 0; i < count; i++)
        {
            int hits = i < _dCounts.Length ? Math.Max(0, _dCounts[i]) : 0;
            double ratio = hits / (double)total;

            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 20) };
            row.AddThemeConstantOverride("separation", 10);

            var name = Ui.MakeLabel(_viewSet.NameOf(i), 13, _viewSet.ColorOf(i));
            name.CustomMinimumSize = new Vector2(84, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(name);

            row.AddChild(new JudgeBar
            {
                Ratio = ratio,
                FillColor = _viewSet.ColorOf(i),
                CustomMinimumSize = new Vector2(600, 11),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            });

            var num = Ui.MakeLabel(hits.ToString(), 13, TextDim);
            num.CustomMinimumSize = new Vector2(64, 0);
            num.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(num);

            _judgeBarsHost.AddChild(row);
        }
    }

    /// <summary>结算页顶部的判定集换算条：选判定集即临时换算本局成绩。</summary>
    private Control BuildJudgeConvertBar()
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 12, 10);
        panel.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        panel.CustomMinimumSize = new Vector2(820, 0);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        panel.AddChild(row);

        var cap = Ui.MakeLabel(Ui.T("result.judgeConvert"), 15, Ui.Accent);
        cap.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(cap);

        _judgePicker = Ui.MakeOption(15);
        _judgePicker.CustomMinimumSize = new Vector2(320, 40);
        _judgePicker.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        row.AddChild(_judgePicker);
        PopulateJudgePicker();
        _judgePicker.Disabled = !_canConvert;
        _judgePicker.ItemSelected += OnJudgePickerSelected;

        _convertHint = Ui.MakeLabel("", 13, TextDim);
        _convertHint.VerticalAlignment = VerticalAlignment.Center;
        _convertHint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _convertHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(_convertHint);

        var apply = Ui.MakeButton(Ui.T("result.applyJudgeGlobal"), ApplyViewJudgeToGlobal, 14);
        apply.CustomMinimumSize = new Vector2(0, 36);
        apply.Disabled = !_canConvert;
        row.AddChild(apply);

        UpdateConvertHint();
        return panel;
    }

    /// <summary>填充判定集下拉（第一项是「跟随谱面 OD」）。</summary>
    private void PopulateJudgePicker()
    {
        if (_judgePicker == null) return;
        var sets = JudgeSets.All();
        _judgePicker.Clear();
        double od = _chart.OverallDifficulty;
        foreach (var set in sets)
        {
            string label = set.Id.Length == 0
                ? Ui.T("result.judgeFollow", od > 0 ? $"{od:0.0}" : "8.0")
                : set.Name;
            _judgePicker.AddItem(label);
        }

        int index = sets.FindIndex(s => s.Id == _viewSelectionId);
        if (index < 0) index = 0; // 找不到就落到「跟随谱面」
        _judgePicker.Selected = index;
    }

    private void OnJudgePickerSelected(long index)
    {
        if (!_canConvert) return;
        var sets = JudgeSets.All();
        if (index < 0 || index >= sets.Count) return;

        var sel = sets[(int)index];
        _viewSelectionId = sel.Id;
        _viewSet = sel.Id.Length == 0
            ? JudgeDefaults.OsuMania(_chart.OverallDifficulty > 0 ? _chart.OverallDifficulty : 8.0)
            : sel;

        // 设置里开启「同步到全局」时，结算页切换即写入全局判定集
        if (Settings.ResultJudgeSyncGlobal)
            Settings.SetJudgeSetId(_viewSelectionId);

        ComputeDisplay();
        RefreshConverted();
    }

    /// <summary>把当前预览的判定集写为全局判定（方便玩完直接换判定继续玩）。</summary>
    private void ApplyViewJudgeToGlobal()
    {
        Settings.SetJudgeSetId(_viewSelectionId);
        Game.Instance?.Notify(Ui.T("result.judgeApplied", _viewSet.Name), "success");
        UpdateConvertHint();
    }

    private void UpdateConvertHint()
    {
        if (_convertHint == null) return;
        if (!_canConvert)
        {
            _convertHint.Text = Ui.T("result.judgeNoData");
            _convertHint.AddThemeColorOverride("font_color", Ui.TextDim);
            return;
        }
        if (Settings.ResultJudgeSyncGlobal)
        {
            _convertHint.Text = Ui.T("result.judgeConvertHintSync");
            _convertHint.AddThemeColorOverride("font_color", Ui.Accent);
        }
        else if (ViewIsOriginal)
        {
            _convertHint.Text = "";
        }
        else
        {
            _convertHint.Text = Ui.T("result.judgeConvertHint");
            _convertHint.AddThemeColorOverride("font_color", Ui.Pink);
        }
    }

    /// <summary>切换判定集后刷新所有随成绩变化的界面元素。</summary>
    private void RefreshConverted()
    {
        if (_judgeNameLabel != null) _judgeNameLabel.Text = _viewSet.Name;
        if (_accValueLabel != null) _accValueLabel.Text = $"{_dAcc * 100:0.00}%";
        if (_comboValueLabel != null)
        {
            _comboValueLabel.Text = _dMaxCombo.ToString();
            _comboValueLabel.AddThemeColorOverride("font_color", _dMaxCombo > 0 ? Ui.Pink : Ui.TextDim);
        }

        // 分数重播一次滚动动画
        _scoreAnimating = true;
        _scoreAnimTimer = 0;
        if (_scoreLabel != null) _scoreLabel.Text = "0";

        if (_ratingValueLabel != null) _ratingValueLabel.Text = $"{_dRating:0.0}";

        var mods = string.IsNullOrEmpty(_record.ModsStorage) ? new GameMods() : GameMods.FromStorage(_record.ModsStorage);
        RebuildPpChip(ChartDifficulty.For(_chart, mods));

        RefreshGrade();
        RebuildJudgeBars();
        RebuildCompare();
        UpdateConvertHint();
    }

    private void RebuildPpChip(ChartStar resultStar)
    {
        if (_ppHost == null) return;
        foreach (var child in _ppHost.GetChildren()) { _ppHost.RemoveChild(child); child.QueueFree(); }
        if (!Settings.ShowPp) return;

        int judgeHits = _dCounts.Length > 0 ? _dCounts.Sum() : 0;
        int hits = judgeHits > 0 ? judgeHits : (resultStar.NoteCount > 0 ? resultStar.NoteCount : _chart.Notes.Length);
        double pp = ManiaPerformance.Pp(resultStar.Osu, hits, _dAcc);
        _ppHost.AddChild(Ui.MakeChip(ManiaPerformance.Format(pp), new Color("ffe066"), 13));
    }

    /// <summary>与最佳成绩的对比行（换算后分数一起刷新）。</summary>
    private void RebuildCompare()
    {
        if (_cmpHost == null) return;
        foreach (var child in _cmpHost.GetChildren()) { _cmpHost.RemoveChild(child); child.QueueFree(); }

        if (!_record.Ranked || _previousBest == null) return;

        var cmp = new HBoxContainer();
        cmp.Alignment = BoxContainer.AlignmentMode.Center;
        cmp.AddThemeConstantOverride("separation", 18);
        _cmpHost.AddChild(cmp);

        // 隐藏分数时，用 Rating 做对比
        if (!Settings.ShowScore)
        {
            cmp.AddChild(DiffChip(Ui.T("result.prevBest"), $"{_previousBest.Rating:0.0}", Ui.TextDim));
            double rd = _dRating - _previousBest.Rating;
            if (rd > 0.05) cmp.AddChild(DiffChip(Ui.T("result.rating2"), $"+{rd:0.0}", Ui.Accent));
            else if (rd < -0.05) cmp.AddChild(DiffChip(Ui.T("result.rating2"), $"{rd:0.0}", Ui.Danger));
            else cmp.AddChild(DiffChip(Ui.T("result.rating2"), "±0", Ui.TextDim));

            double accDeltaR = (_dAcc - _previousBest.Accuracy) * 100;
            cmp.AddChild(DiffChip(Ui.T("result.plusAcc"),
                $"{accDeltaR:+0.00;-0.00;0.00}%", accDeltaR >= 0 ? Ui.Accent : Ui.Danger));
            return;
        }

        // 把此前最佳也换算到当前预览判定集（有逐音符数据时），保证对比口径一致
        var prev = ScoreRecalc.Convert(_previousBest, _viewSet);
        int prevScore = prev?.Score ?? _previousBest.Score;
        double prevAcc = prev?.Accuracy ?? _previousBest.Accuracy;
        bool converted = !ReferenceEquals(prev, _previousBest);

        string prevLabel = converted
            ? $"{Ui.T("result.prevBest")} · {Ui.T("result.convertedTag")}"
            : Ui.T("result.prevBest");
        cmp.AddChild(DiffChip(prevLabel, $"{prevScore:0000000}", Ui.TextDim));

        int delta = _dScore - prevScore;
        if (delta > 0) cmp.AddChild(DiffChip(Ui.T("result.plusScore"), $"+{delta}", Ui.Accent));
        else if (delta < 0) cmp.AddChild(DiffChip(Ui.T("result.minusScore"), $"{delta}", Ui.Danger));
        else cmp.AddChild(DiffChip(Ui.T("result.tie"), "±0", Ui.TextDim));

        double accDelta = (_dAcc - prevAcc) * 100;
        cmp.AddChild(DiffChip(Ui.T("result.plusAcc"),
            $"{accDelta:+0.00;-0.00;0.00}%", accDelta >= 0 ? Ui.Accent : Ui.Danger));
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
        double eased = 1 - Math.Pow(1 - t, 3);
        _scoreLabel.Text = $"{(int)Math.Round(_dScore * eased):0000000}";
        if (t >= 1)
        {
            _scoreAnimating = false;
            _scoreLabel.Text = $"{_dScore:0000000}";
        }
    }

    private static Control Stat(string label, string value, int size, Color color, float minWidth = 240)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(minWidth, 0) };
        var valueLabel = Ui.MakeLabel(value, size, color);
        valueLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(valueLabel);

        var nameLabel = Ui.MakeLabel(label, 14, Ui.TextDim);
        nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(nameLabel);
        return box;
    }

    private static Control DiffChip(string label, string value, Color color)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(120, 0) };
        var v = Ui.MakeLabel(value, 19, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, 12, Ui.TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(l);
        return box;
    }

    /// <summary>返回到打开结算页之前的界面：优先用 OnBack，否则回到选歌。</summary>
    public void GoBackToOrigin()
    {
        if (OnBack != null) OnBack();
        else Game.Instance?.ShowSongSelect();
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
            GoBackToOrigin();
            AcceptEvent();
        }
    }
}

/// <summary>评级徽章圆底。</summary>
internal sealed partial class GradeDisc : Control
{
    public Color Color = Ui.Accent;

    public override void _Draw()
    {
        var center = Size / 2;
        float radius = Math.Min(Size.X, Size.Y) / 2 - 2;

        for (int i = 5; i >= 1; i--)
        {
            float r = radius * (1f + i * 0.06f);
            DrawCircle(center, r, Color with { A = 0.06f * (6 - i) / 5f });
        }

        DrawCircle(center, radius, Color with { A = 0.16f });
        DrawArc(center, radius - 1.5f, 0, Mathf.Tau, 64, Color with { A = 0.85f }, 3f, true);
    }
}

/// <summary>判定分布条。</summary>
internal sealed partial class JudgeBar : Control
{
    public double Ratio;
    public Color FillColor = Ui.Accent;

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 2 || size.Y < 2) return;

        DrawRect(new Rect2(Vector2.Zero, size), new Color(1, 1, 1, 0.06f));

        float w = (float)Math.Clamp(Ratio, 0, 1) * size.X;
        if (w > 0)
        {
            DrawRect(new Rect2(0, 0, w, size.Y), FillColor with { A = 0.85f });
            if (w > 2) DrawRect(new Rect2(w - 2, 0, 2, size.Y), FillColor);
        }
    }
}

/// <summary>打击误差直方图：中间是 0ms，向左偏早、向右偏晚。</summary>
internal sealed partial class TimingHistogram : Control
{
    public int[] Buckets = Array.Empty<int>();

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 10 || size.Y < 10 || Buckets.Length < 3) return;

        int max = 1;
        foreach (int b in Buckets) max = Math.Max(max, b);

        float w = size.X;
        float h = size.Y;

        // 中轴线（0ms）
        float centerX = w * 0.5f;
        DrawRect(new Rect2(centerX - 0.5f, 0, 1f, h), new Color(1, 1, 1, 0.18f));

        float barW = w / Buckets.Length;
        for (int i = 0; i < Buckets.Length; i++)
        {
            int v = Buckets[i];
            if (v <= 0) continue;

            float bh = Math.Max(1.5f, (v / (float)max) * (h - 4));
            float x = i * barW;
            // 偏早（左）= 橙红，偏晚（右）= 蓝
            bool early = i < Buckets.Length / 2;
            var color = early
                ? new Color("ff9f6b") with { A = 0.8f }
                : Ui.Accent with { A = 0.8f };
            DrawRect(new Rect2(x + 0.5f, h - bh, Math.Max(1f, barW - 1f), bh), color);
        }

        // 刻度标签
        var font = GetThemeDefaultFont();
        if (font == null) return;
        DrawString(font, new Vector2(2, h - 1), "-200", HorizontalAlignment.Left, 40, 10, Ui.TextDim);
        DrawString(font, new Vector2(w - 42, h - 1), "+200", HorizontalAlignment.Right, 40, 10, Ui.TextDim);
    }
}

/// <summary>准确率 / 连击双曲线图。</summary>
internal sealed partial class CurveGraph : Control
{
    public double[] Acc = Array.Empty<double>();
    public double[] Combo = Array.Empty<double>();

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 10 || size.Y < 10 || Acc.Length < 2) return;

        // 背景网格
        for (int i = 1; i < 4; i++)
        {
            float y = size.Y * i / 4f;
            DrawRect(new Rect2(0, y, size.X, 1), new Color(1, 1, 1, 0.05f));
        }

        DrawPolyline(Acc, Ui.Accent, size, 0, 1);
        DrawPolyline(Combo, Ui.Pink, size, 0, Math.Max(1, Combo.Length > 0 ? Combo.Max() : 1));
    }

    private void DrawPolyline(double[] values, Color color, Vector2 size, double min, double max)
    {
        if (values.Length < 2) return;

        double range = Math.Max(0.0001, max - min);
        int steps = Math.Min(values.Length, 400);
        var points = new Vector2[steps];
        for (int i = 0; i < steps; i++)
        {
            int index = (int)((long)i * (values.Length - 1) / Math.Max(1, steps - 1));
            double v = Math.Clamp((values[index] - min) / range, 0, 1);
            float x = size.X * i / Math.Max(1, steps - 1);
            float y = size.Y - 2 - (float)(v * (size.Y - 6));
            points[i] = new Vector2(x, y);
        }
        DrawPolyline(points, color, 2f, true);
    }
}

/// <summary>本地小工具：让 Label 支持链式设置（避免写多行）。</summary>
internal static class LabelChain
{
    public static Label AlsoL(this Label label, Action<Label> configure)
    {
        configure(label);
        return label;
    }
}
