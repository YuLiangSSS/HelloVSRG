using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的结算页面：一整页放下所有必要信息，不翻页。
///
/// - 左上角「←」返回按钮 + 评级大徽章（由判定集里的自定义评级规则决定）
/// - 准确率 / 最大连击 / 与最佳成绩对比
/// - 打击误差直方图、准确率与连击曲线
/// - 判定分布（每档右侧标注判定区间与 acc 权重）、判定集换算、Mod 参数
/// - 重试 / 返回选歌 + 快捷键提示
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
    private double _dAcc;
    private int _dMaxCombo;
    private int[] _dCounts = Array.Empty<int>();

    // 需要在切换判定集后刷新的控件引用
    private OptionButton? _judgePicker;
    private Label? _judgeNameLabel;
    private Label? _accValueLabel;
    private Label? _comboValueLabel;
    private CenterContainer? _gradeHolder;
    private VBoxContainer? _judgeBarsHost;
    private HBoxContainer? _ppHost;
    private VBoxContainer? _cmpHost;
    private Label? _convertHint;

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
                _dAcc = rr.Accuracy;
                _dMaxCombo = rr.MaxCombo;
                _dCounts = rr.Counts;
                return;
            }
        }

        _dAcc = _record.Accuracy;
        _dMaxCombo = _record.MaxCombo;
        _dCounts = _record.JudgeCounts;
    }

    /// <summary>当前预览集是否就是原始判定集（用于提示「临时换算」与否）。</summary>
    private bool ViewIsOriginal
        => string.Equals(_viewSet.Id, _record.JudgeSetId, StringComparison.Ordinal);

    // ---------- 评级 ----------

    private GradeRule ResolveGradeRule()
    {
        // 全连必须按判定集的断连规则计算：有的规则集 GOOD 甚至更低档就会断连，
        // 只数 Miss 会把「断过连但没 Miss」的成绩误判成全连。
        bool fullCombo = ScoreRecalc.IsFullCombo(_record, _viewSet);
        return _viewSet.Grades.Resolve(_dAcc * 100, fullCombo);
    }

    private string Grade()
    {
        if (_record.Autoplay) return "AUTO";
        if (_record.Practice) return "PRAC";
        return ResolveGradeRule().Name;
    }

    private Color GradeColor()
    {
        if (_record.Autoplay || _record.Practice)
        {
            return _record.Practice ? new Color("b58bff") : Ui.Pink;
        }
        return ResolveGradeRule().Color;
    }

    protected override void Build()
    {
        bool accentResult = _isNewBest && _record.Ranked;

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        Ui.Fill(scroll);
        AddChild(scroll);

        var margin = Ui.MakeScreenMargin(40, 16);
        margin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        margin.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        scroll.AddChild(margin);

        var column = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
        };
        column.AddThemeConstantOverride("separation", Ui.Px(10));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("result.header"), GoBackToOrigin, out var actions,
            "HELLOVSRG / RESULT", 30);
        column.AddChild(header);

        string headKey = _record.Autoplay ? "result.replayHeader"
            : _record.Practice ? "result.practice"
            : _isNewBest ? "result.newBest" : "result.header";
        actions.AddChild(Ui.MakeChip(Ui.T(headKey), accentResult ? Ui.Accent : Ui.TextDim, 12));

        if (_record.HasReplay && !_record.Autoplay)
            actions.AddChild(Ui.MakeGhostButton(Ui.T("result.watchReplay"), () => OnWatchReplay(), Ui.Fs(14)));

        var viewportSize = GetViewportRect().Size;
        bool compactLayout = viewportSize.X < Ui.Px(1200);
        var scoreHero = BuildScoreHero(accentResult, compactLayout);
        column.AddChild(scoreHero);

        BoxContainer analysis = compactLayout ? new VBoxContainer() : new HBoxContainer();
        analysis.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(analysis);

        var distribution = BuildJudgeDistributionCard();
        distribution.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        distribution.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        distribution.SizeFlagsStretchRatio = 1.05f;
        analysis.AddChild(distribution);

        var graphs = BuildGraphRow();
        graphs.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        graphs.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        graphs.SizeFlagsStretchRatio = 1.0f;
        analysis.AddChild(graphs);

        BoxContainer details = compactLayout ? new VBoxContainer() : new HBoxContainer();
        details.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(details);

        if (compactLayout)
        {
            details.AddChild(BuildTrackCard());
            details.AddChild(BuildSessionCard());
            details.AddChild(BuildJudgeConvertBar());
        }
        else
        {
            var trackAndSession = new VBoxContainer();
            trackAndSession.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            trackAndSession.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            trackAndSession.SizeFlagsStretchRatio = 1.0f;
            trackAndSession.AddThemeConstantOverride("separation", Ui.Px(12));
            details.AddChild(trackAndSession);
            trackAndSession.AddChild(BuildTrackCard());
            trackAndSession.AddChild(BuildSessionCard());

            var judgeConvert = BuildJudgeConvertBar();
            judgeConvert.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            judgeConvert.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            judgeConvert.SizeFlagsStretchRatio = 0.72f;
            judgeConvert.CustomMinimumSize = new Vector2(0, Ui.Px(542));
            details.AddChild(judgeConvert);
        }
    }

    private Control BuildScoreHero(bool accentResult, bool compactLayout)
    {
        var card = Ui.MakeCard(accentResult ? Ui.Presets.AccentCardBg : Ui.Presets.CardBgHi,
            accentResult ? Ui.Accent with { A = 0.7f } : new Color("3a3329"), 26, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(0, Ui.Px(272));

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(12));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker(Ui.T("result.performance"), accentResult ? Ui.Accent : Ui.Pink));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel(Ui.T("result.localScore"), Ui.Fs(15), Ui.TextDim));
        box.AddChild(head);

        BoxContainer scoreRow = compactLayout ? new VBoxContainer() : new HBoxContainer();
        scoreRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scoreRow.SizeFlagsVertical = SizeFlags.ExpandFill;
        scoreRow.AddThemeConstantOverride("separation", Ui.Px(24));
        box.AddChild(scoreRow);

        _gradeHolder = new CenterContainer
        {
            CustomMinimumSize = new Vector2(Ui.Px(210), Ui.Px(178)),
            SizeFlagsHorizontal = compactLayout ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin,
        };
        FillGradeBadge();
        scoreRow.AddChild(_gradeHolder);

        var stats = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        stats.AddThemeConstantOverride("separation", Ui.Px(28));
        if (!compactLayout)
        {
            scoreRow.AddChild(new ColorRect
            {
                Color = new Color(1f, 0.95f, 0.86f, 0.09f),
                CustomMinimumSize = new Vector2(Ui.Px(1), Ui.Px(92)),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }
        scoreRow.AddChild(stats);
        stats.AddChild(BuildScoreMetric(Ui.T("result.accuracy"), $"{_dAcc * 100:0.00}%", Ui.Accent, out _accValueLabel));
        stats.AddChild(BuildScoreMetric(Ui.T("result.maxCombo"), _dMaxCombo.ToString(),
            _dMaxCombo > 0 ? Ui.Pink : Ui.TextDim, out _comboValueLabel));

        _cmpHost = new VBoxContainer();
        _cmpHost.AddThemeConstantOverride("separation", Ui.Px(2));
        box.AddChild(_cmpHost);
        RebuildCompare();

        box.AddChild(Ui.MakeDivider());
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", Ui.Px(12));
        box.AddChild(actions);

        var retry = Ui.MakePrimaryButton(
            Ui.T("result.retry", KeyBindings.DisplayName(BindAction.ResultRetry)),
            RetryRecordedPlay, Ui.Fs(16));
        retry.CustomMinimumSize = new Vector2(Ui.Px(220), Ui.Px(48));
        actions.AddChild(retry);

        var hint = Ui.MakeMonoLabel(
            Ui.T("result.kbHint",
                KeyBindings.DisplayName(BindAction.ResultRetry),
                KeyBindings.DisplayName(BindAction.Retry),
                KeyBindings.DisplayName(BindAction.ResultBack)),
            Ui.Fs(14), Ui.TextDim);
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        actions.AddChild(hint);
        return card;
    }

    private static Control BuildScoreMetric(string label, string value, Color color, out Label valueLabel)
    {
        var metric = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        metric.AddThemeConstantOverride("separation", Ui.Px(4));
        metric.AddChild(Ui.MakeMonoLabel(label, Ui.Fs(16), Ui.TextDim));
        valueLabel = Ui.MakeMonoLabel(value, Ui.Fs(42), color);
        valueLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        metric.AddChild(valueLabel);
        return metric;
    }

    private Control BuildTrackCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("302b23"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(0, Ui.Px(190));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("result.track"), 17));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(head);

        var trackRow = new HBoxContainer();
        trackRow.AddThemeConstantOverride("separation", Ui.Px(12));
        box.AddChild(trackRow);

        var cover = new CoverArt
        {
            Artwork = ChartLibrary.LoadTexture(_chart.BackgroundPath),
            CustomMinimumSize = new Vector2(Ui.Px(120), Ui.Px(120)),
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            Tint = Ui.Accent,
            ShowLabel = false,
        };
        trackRow.AddChild(cover);

        var meta = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        meta.AddThemeConstantOverride("separation", Ui.Px(3));
        trackRow.AddChild(meta);

        var title = Ui.MakeDisplayLabel(_chart.Title, Ui.Fs(24), Colors.White);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        meta.AddChild(title);
        meta.AddChild(Ui.MakeLabel(_chart.Artist, Ui.Fs(16), Ui.Accent));
        meta.AddChild(Ui.MakeMonoLabel(_chart.DiffTag, Ui.Fs(14), Ui.TextDim));

        var chipRow = new HBoxContainer();
        chipRow.AddThemeConstantOverride("separation", Ui.Px(5));
        var resultMods = string.IsNullOrEmpty(_record.ModsStorage) ? new GameMods() : GameMods.FromStorage(_record.ModsStorage);
        var resultStar = ChartDifficulty.For(_chart, resultMods);
        StarChips.AddTo(chipRow, resultStar, 14);
        _ppHost = new HBoxContainer();
        _ppHost.AddThemeConstantOverride("separation", Ui.Px(5));
        chipRow.AddChild(_ppHost);
        RebuildPpChip(resultStar);
        if (_record.ModsLabel.Length > 0)
            chipRow.AddChild(Ui.MakeChip(_record.ModsLabel, Ui.Pink, 13));
        box.AddChild(chipRow);

        _judgeNameLabel = Ui.MakeMonoLabel($"JUDGE SET · {_viewSet.Name}", Ui.Fs(14), Ui.TextDim);
        box.AddChild(_judgeNameLabel);

        if (!string.IsNullOrEmpty(_record.ModsStorage))
        {
            var used = GameMods.FromStorage(_record.ModsStorage);
            var lines = ModRegistry.DescribeActive(used);
            if (lines.Count > 0)
            {
                var modLine = Ui.MakeLabel($"{Ui.T("result.modsDetail")}：{string.Join("  ·  ", lines)}", Ui.Fs(14), Ui.TextDim, true);
                modLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                box.AddChild(modLine);
            }
        }
        return card;
    }

    private void RetryRecordedPlay()
    {
        var mods = GameMods.FromStorage(_record.ModsStorage);
        if (string.IsNullOrWhiteSpace(_record.ModsStorage))
        {
            mods.Rate = Math.Clamp(_record.Rate, GameMods.MinRate, GameMods.MaxRate);
            mods.Mirror = _record.Mirrored;
            mods.Random = _record.Randomized;
            mods.FreezeRandomSeeds();
        }

        // AUTO 结算页的“重试”应重开自动演示；直接 StartPlay 会把 AUTO 当成普通对局，
        // 甚至让没有输入的自动结算变成可排名成绩。
        if (_record.Autoplay)
        {
            Game.Instance?.StartAutoplay(_chart, 0, mods);
            return;
        }

        PracticeSettings? practice = null;
        if (_record.Practice)
        {
            practice = new PracticeSettings
            {
                Enabled = true,
                StartMs = _record.PracticeStartMs,
                EndMs = _record.PracticeEndMs,
                Loop = _record.PracticeLoop,
            };
        }

        // 旧版成绩没有保存落速 / 偏移参数（RetryParametersVersion = 0），
        // 直接用默认值会覆盖玩家当前设置；这类成绩保持当前手感即可。
        if (_record.RetryParametersVersion >= 1)
        {
            Settings.SetScrollMs(_record.ScrollMs);
            Settings.SetGlobalOffsetMs(_record.GlobalOffsetMs);
            Settings.SetChartOffset(_chart.ChartPath, _record.ChartOffsetMs);
        }
        Game.Instance?.StartPlay(_chart, mods, practice);
    }

    private Control BuildSessionCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("302b23"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(0, Ui.Px(340));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(5));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("result.sessionData"), 18));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(head);

        AddSessionRow(box, Ui.T("result.playedAt"), _record.AtUtc == DateTime.MinValue
            ? "—" : _record.AtUtc.ToString("yyyy-MM-dd HH:mm"));
        AddSessionRow(box, Ui.T("result.rate"), $"{_record.Rate:0.##}x");
        AddSessionRow(box, Ui.T("result.noteCount"), _record.NoteCount > 0
            ? _record.NoteCount.ToString() : "—");
        AddSessionRow(box, Ui.T("result.bpm"), FormatBpm(ChartBpm.Analyze(_chart)));
        AddSessionRow(box, Ui.T("result.chartLevel"), _record.ChartLevel > 0
            ? _record.ChartLevel.ToString("0.00") : "—");
        AddSessionRow(box, Ui.T("result.judgeSet"), _viewSet.Name);
        AddSessionRow(box, Ui.T("result.mode"), _record.Autoplay ? Ui.T("result.modeAuto")
            : _record.Practice ? Ui.T("result.modePractice") : Ui.T("result.modeNormal"));

        box.AddChild(Ui.MakeDivider());
        var rawHint = Ui.MakeMonoLabel(Ui.T("result.rawHint"), Ui.Fs(14), Ui.TextDim);
        rawHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(rawHint);
        return card;
    }

    private static void AddSessionRow(VBoxContainer box, string label, string value)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(38)) };
        row.AddThemeConstantOverride("separation", Ui.Px(12));
        var left = Ui.MakeMonoLabel(label, Ui.Fs(14), Ui.TextDim);
        left.VerticalAlignment = VerticalAlignment.Center;
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(left);
        var right = Ui.MakeMonoLabel(value, Ui.Fs(14), Ui.Text);
        right.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(right);
        box.AddChild(row);
        box.AddChild(Ui.MakeDivider(new Color(1f, 0.95f, 0.86f, 0.045f)));
    }

    /// <summary>结算页 BPM 行：最低~最高（占音符时域最长的 BPM）。</summary>
    private static string FormatBpm(ChartBpmInfo info)
    {
        if (!info.HasChart) return "—";
        return $"{info.MinBpm:0.##}~{info.MaxBpm:0.##} ({info.DominantBpm:0.##})";
    }

    private Control BuildJudgeDistributionCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("302b23"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(0, Ui.Px(370));

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(8));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("result.judgeDistribution"), 18));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel(Ui.T("result.judgeWeight"), Ui.Fs(13), Ui.TextDim));
        box.AddChild(head);
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        _judgeBarsHost = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _judgeBarsHost.AddThemeConstantOverride("separation", Ui.Px(4));
        box.AddChild(_judgeBarsHost);
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        RebuildJudgeBars();
        return card;
    }

    /// <summary>两种图表并排。</summary>
    private Control BuildGraphRow()
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.92f,
            CustomMinimumSize = new Vector2(0, Ui.Px(370)),
        };
        row.AddThemeConstantOverride("separation", Ui.Px(12));

        bool hasTiming = _record.HitHistogram is { Length: > 0 } h && h.Sum() > 0;
        bool hasCurve = _record.AccCurve is { Length: > 1 };

        // 左：打击误差直方图
        var left = Ui.MakeCard(Ui.Presets.CardBg, new Color("302b23"), 18, 0);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsVertical = SizeFlags.ExpandFill;
        var leftBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftBox.AddThemeConstantOverride("separation", Ui.Px(7));
        left.AddChild(leftBox);

        leftBox.AddChild(Ui.MakeSectionTitle(Ui.T("result.timing"), 16));

        if (hasTiming)
        {
            leftBox.AddChild(new TimingHistogram
            {
                Buckets = _record.HitHistogram,
                CustomMinimumSize = new Vector2(0, 120),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            });
            leftBox.AddChild(Ui.MakeLabel(AvgOffsetText(), Ui.Fs(15), Ui.TextDim)
                .AlsoL(l => l.HorizontalAlignment = HorizontalAlignment.Center));
        }
        else
        {
            var empty = Ui.MakeLabel(Ui.T("result.noGraph"), Ui.Fs(15), Ui.TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            empty.CustomMinimumSize = new Vector2(0, 88);
            empty.VerticalAlignment = VerticalAlignment.Center;
            leftBox.AddChild(empty);
        }

        row.AddChild(left);

        // 右：准确率 / 连击曲线
        var right = Ui.MakeCard(Ui.Presets.CardBg, new Color("302b23"), 18, 0);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.SizeFlagsVertical = SizeFlags.ExpandFill;
        var rightBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightBox.AddThemeConstantOverride("separation", Ui.Px(7));
        right.AddChild(rightBox);

        rightBox.AddChild(Ui.MakeSectionTitle(Ui.T("result.curve"), 16));

        if (hasCurve)
        {
            rightBox.AddChild(new CurveGraph
            {
                Acc = _record.AccCurve,
                Combo = _record.ComboCurve,
                CustomMinimumSize = new Vector2(0, 120),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            });
            var legend = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            legend.AddThemeConstantOverride("separation", 16);
            legend.AddChild(LegendDot(Ui.Accent, "ACC"));
            legend.AddChild(LegendDot(Ui.Pink, "COMBO"));
            rightBox.AddChild(legend);
        }
        else
        {
            var empty = Ui.MakeLabel(Ui.T("result.noGraph"), Ui.Fs(15), Ui.TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            empty.CustomMinimumSize = new Vector2(0, 88);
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
        row.AddChild(Ui.MakeLabel(text, Ui.Fs(13), Ui.TextDim));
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
        var disc = new GradeDisc { Color = color, CustomMinimumSize = new Vector2(220, 188) };
        _gradeHolder.AddChild(disc);

        string text = Grade();
        var grade = Ui.MakeDisplayLabel(text, text.Length > 2 ? Ui.Fs(30) : Ui.Fs(70), color);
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
            var w = _viewSet.Windows[i];

            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(36)) };
            row.AddThemeConstantOverride("separation", Ui.Px(10));

            var name = Ui.MakeMonoLabel(_viewSet.NameOf(i), Ui.Fs(14), _viewSet.ColorOf(i));
            name.CustomMinimumSize = new Vector2(Ui.Px(72), 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(name);

            row.AddChild(new JudgeBar
            {
                Ratio = ratio,
                FillColor = _viewSet.ColorOf(i),
                CustomMinimumSize = new Vector2(0, Ui.Px(9)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            });

            var num = Ui.MakeMonoLabel(hits.ToString(), Ui.Fs(14), TextDim);
            num.CustomMinimumSize = new Vector2(Ui.Px(42), 0);
            num.VerticalAlignment = VerticalAlignment.Center;
            num.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(num);

            var range = Ui.MakeMonoLabel($"{w.Early:+0;-0;0}~{w.Late:+0;-0;0}ms", Ui.Fs(13), TextDim);
            range.CustomMinimumSize = new Vector2(Ui.Px(100), 0);
            range.VerticalAlignment = VerticalAlignment.Center;
            range.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(range);

            var weight = Ui.MakeMonoLabel($"{w.Weight:0.00}", Ui.Fs(13), TextDim);
            weight.CustomMinimumSize = new Vector2(Ui.Px(42), 0);
            weight.VerticalAlignment = VerticalAlignment.Center;
            weight.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(weight);

            _judgeBarsHost.AddChild(row);
        }
    }

    /// <summary>结算页的判定集换算条：选判定集即临时换算本局成绩。</summary>
    private Control BuildJudgeConvertBar()
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color("302b23"), 20, 0);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.CustomMinimumSize = new Vector2(0, Ui.Px(190));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(6));
        panel.AddChild(box);

        box.AddChild(Ui.MakeSectionTitle(Ui.T("result.judgeConvert"), 18));

        _judgePicker = Ui.MakeOption(15);
        _judgePicker.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        _judgePicker.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(_judgePicker);
        PopulateJudgePicker();
        _judgePicker.Disabled = !_canConvert;
        _judgePicker.ItemSelected += OnJudgePickerSelected;

        _convertHint = Ui.MakeLabel("", Ui.Fs(15), TextDim);
        _convertHint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _convertHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_convertHint);

        AddSessionRow(box, Ui.T("result.judgeTiers"), _viewSet.Windows.Count.ToString());
        AddSessionRow(box, Ui.T("result.maxWindow"), $"{_viewSet.MaxWindow:0.#} ms");

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var apply = Ui.MakeGhostButton(Ui.T("result.applyJudgeGlobal"), ApplyViewJudgeToGlobal, Ui.Fs(14));
        apply.Disabled = !_canConvert;
        apply.CustomMinimumSize = new Vector2(0, Ui.Px(44));
        box.AddChild(apply);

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

    /// <summary>与最佳成绩的对比行（换算后准确率一起刷新）。</summary>
    private void RebuildCompare()
    {
        if (_cmpHost == null) return;
        foreach (var child in _cmpHost.GetChildren()) { _cmpHost.RemoveChild(child); child.QueueFree(); }

        if (!_record.Ranked || _previousBest == null) return;

        var cmp = new HBoxContainer();
        cmp.Alignment = BoxContainer.AlignmentMode.Center;
        cmp.AddThemeConstantOverride("separation", 18);
        _cmpHost.AddChild(cmp);

        // 把此前最佳也换算到当前预览判定集（有逐音符数据时），保证对比口径一致
        var prev = ScoreRecalc.Convert(_previousBest, _viewSet);
        double prevAcc = prev?.Accuracy ?? _previousBest.Accuracy;
        bool converted = !ReferenceEquals(prev, _previousBest);

        string prevLabel = converted
            ? $"{Ui.T("result.prevBest")} · {Ui.T("result.convertedTag")}"
            : Ui.T("result.prevBest");
        cmp.AddChild(DiffChip(prevLabel, $"{prevAcc * 100:0.00}%", Ui.TextDim));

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

    private static Control DiffChip(string label, string value, Color color)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(120, 0) };
        var v = Ui.MakeLabel(value, 19, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, Ui.Fs(13), Ui.TextDim);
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
        bool retry = KeyBindings.Matches(key, BindAction.ResultRetry)
            || KeyBindings.Matches(key, BindAction.Retry)
            || (key.Keycode == Key.KpEnter && KeyBindings.IsEnabled(BindAction.ResultRetry));
        if (retry)
        {
            RetryRecordedPlay();
            AcceptEvent();
        }
        else if (KeyBindings.Matches(key, BindAction.ResultBack))
        {
            GoBackToOrigin();
            AcceptEvent();
        }
    }
}

/// <summary>评级徽章：切角八边形，与全局 SIGNAL 面板共享几何语言。</summary>
internal sealed partial class GradeDisc : Control
{
    public Color Color = Ui.Accent;

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 8 || h < 8) return;

        float cut = Mathf.Min(w, h) * 0.18f;
        var pts = new[]
        {
            new Vector2(cut, 0),
            new Vector2(w - cut, 0),
            new Vector2(w, cut),
            new Vector2(w, h - cut),
            new Vector2(w - cut, h),
            new Vector2(cut, h),
            new Vector2(0, h - cut),
            new Vector2(0, cut),
        };

        // 外围刻度：不画圆，保持硬边。
        for (int i = 0; i < 8; i++)
        {
            var p = pts[i];
            var center = Size / 2;
            var dir = (p - center).Normalized();
            DrawLine(p + dir * 4, p + dir * 13, Color with { A = 0.45f }, 1.5f, true);
        }

        DrawColoredPolygon(pts, Color with { A = 0.14f });
        for (int i = 0; i < pts.Length; i++)
            DrawLine(pts[i], pts[(i + 1) % pts.Length], Color with { A = 0.9f }, 2f, true);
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
                ? Ui.Success with { A = 0.8f }
                : Ui.Accent with { A = 0.8f };
            DrawRect(new Rect2(x + 0.5f, h - bh, Math.Max(1f, barW - 1f), bh), color);
        }

        // 刻度标签
        var font = GetThemeDefaultFont();
        if (font == null) return;
        DrawString(font, new Vector2(2, h - 1), "-200", HorizontalAlignment.Left, 48, Ui.Fs(13), Ui.TextDim);
        DrawString(font, new Vector2(w - 50, h - 1), "+200", HorizontalAlignment.Right, 48, Ui.Fs(13), Ui.TextDim);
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
