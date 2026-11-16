using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;
/// <summary>选歌界面：左边曲目列表，右边歌曲信息 + 难度列表。</summary>
public sealed partial class SongSelectScreen : Screen
{
    /// <summary>完整曲库（扫描结果，不受筛选影响）。</summary>
    private readonly List<SongSet> _songs = new();

    /// <summary>当前筛选/排序结果里可见的歌（列表按这个显示）。</summary>
    private readonly List<SongSet> _visible = new();

    /// <summary>筛选引擎（后台计算，避免大数据量卡 UI）。</summary>
    private SongFilterEngine? _filter;

    /// <summary>搜索/筛选参数。</summary>
    /// <summary>搜索/筛选参数。用 static 记住上次选择，跨界面返回时不丢。</summary>
    private string _query = "";
    private static int _keyFilter;
    private static SongSort _sort = SongSort.Title;
    private static SongGroup _group;

    /// <summary>搜索延迟计时（0 = 立即）。</summary>
    private double _searchDelayTimer;
    private bool _searchPending;

    private LineEdit _searchBox = null!;
    private Label _loadingLabel = null!;
    private Label _countLabel = null!;

    private ItemList _songList = null!;
    private ItemList _chartList = null!;
    private TextureRect _jacket = null!;
    private Control _jacketHolder = null!;
    private Control _chartSection = null!;
    private PanelContainer _chartPanel = null!;
    private PanelContainer _judgePanel = null!;
    private OptionButton _judgePicker = null!;
    private VBoxContainer _judgePreview = null!;
    private ValueSlider _chartOffsetBar = null!;
    private ValueSlider _previewBar = null!;
    private Label _previewTime = null!;
    private double _previewDuration;
    private Label _chartOffsetValue = null!;
    private Label _title = null!;
    private Label _artist = null!;
    private Label _meta = null!;
    private Label _bestLabel = null!;
    private HBoxContainer _statsRow = null!;
    private Label _empty = null!;
    private Button _playButton = null!;

    private SongSet? _song;

    private double _previewTimer;

    /// <summary>上次在选歌界面选中的歌曲文件夹（跨实例记忆，回到选歌界面时恢复选中）。</summary>
    private static string _lastSelectedFolder = "";

    private static readonly Vector2 JacketSize = new(168, 168);

    protected override void Build()
    {
        LoadLibrary();
        BuildLayout();

        // 筛选引擎：后台计算，结果回主线程刷新列表
        _filter = new SongFilterEngine();
        _filter.Completed += OnFilterCompleted;

        if (_songs.Count > 0) RequestFilter();
        else ShowEmptyState();

        // 判定集下拉与预览与歌曲无关，末了统一刷一次
        RefreshJudgePicker();

        // 成绩变化（游玩归来）时刷新最佳成绩显示
        ScoreStore.Changed += OnScoresChanged;
    }

    private void OnScoresChanged()
    {
        if (!IsInstanceValid(this) || _song == null) return;
        RefreshBestScore();
        RefreshChartListScores();
    }

    /// <summary>把难度列表里的「★ 分数」后缀刷成最新成绩。</summary>
    private void RefreshChartListScores()
    {
        if (_song == null) return;
        int selected = SelectedChartIndex();
        for (int i = 0; i < _song.Charts.Count && i < _chartList.ItemCount; i++)
        {
            var chart = _song.Charts[i];
            var rec = ScoreStore.Best(chart.ChartPath);
            string suffix = rec != null ? $"   ★ {rec.Score:0000000}  {rec.Accuracy * 100:0.00}%" : "";
            _chartList.SetItemText(i, ChartLine(chart) + suffix);
        }
        if (_chartList.ItemCount > 0) _chartList.Select(Math.Clamp(selected, 0, _chartList.ItemCount - 1));
    }

    private void LoadLibrary()
    {
        _songs.Clear();
        _songs.AddRange(ChartLibrary.Scan());
    }

    private void BuildLayout()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 20);
        margin.AddChild(column);

        // 标题栏
        var header = Ui.MakeHeader(Ui.T("select.title"), out var actions);
        column.AddChild(header);

        actions.AddChild(Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.GoBack(), 17));
        actions.AddChild(Ui.MakeButton(Ui.T("menu.library"), () => Game.Instance?.ShowLibrary(), 17));

        // 皮肤选择（紧跟在曲库按钮右侧）
        actions.AddChild(MakeSkinPicker());

        // 皮肤编辑（在皮肤下拉框右边）
        actions.AddChild(Ui.MakeButton(Ui.T("skin.editSkin"), OnEditSkinPressed, 17));

        actions.AddChild(Ui.MakeButton(Ui.T("common.openFolder"), OnOpenFolderPressed, 17));

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var hint = Ui.MakeLabel(Ui.T("select.hint"), 15, TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(hint);

        // 主体
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 28);
        column.AddChild(body);

        // 左：搜索/筛选/排序工具条 + 曲目列表
        var leftColumn = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(470, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
        };
        leftColumn.AddThemeConstantOverride("separation", 8);
        body.AddChild(leftColumn);

        BuildToolbar(leftColumn);

        // 列表区（含「加载中」提示，覆盖在列表上）
        var listHolder = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftColumn.AddChild(listHolder);

        _songList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AllowReselect = true,
            AutoHeight = false,
        };
        _songList.ItemSelected += OnSongSelected;
        _songList.ItemActivated += _ => StartSelected();
        var wrapped = ListFactory.Wrap(_songList);
        Ui.Fill(wrapped);
        listHolder.AddChild(wrapped);
        ApplyListRowHeight();

        // 加载中提示（筛选计算中显示，避免用户以为卡死）
        _loadingLabel = Ui.MakeLabel(Ui.T("select.loading"), 18, Ui.Accent);
        _loadingLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _loadingLabel.VerticalAlignment = VerticalAlignment.Center;
        Ui.Fill(_loadingLabel);
        _loadingLabel.Visible = false;
        _loadingLabel.MouseFilter = MouseFilterEnum.Ignore;
        listHolder.AddChild(_loadingLabel);

        // 右：信息面板（上：曲绘 + 元数据；中：难度列表；下：操作）
        var info = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1f,
        };
        info.AddThemeConstantOverride("separation", 12);
        body.AddChild(info);

        _empty = Ui.MakeLabel(Ui.T("select.empty"), 22, TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _empty.SizeFlagsVertical = SizeFlags.ExpandFill;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        info.AddChild(_empty);

        // 曲绘 + 判定面板并排：曲绘在左，右侧空白处放判定选择（对应界面上的红框位置）
        var jacketRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        jacketRow.AddThemeConstantOverride("separation", 18);
        info.AddChild(jacketRow);

        // 曲绘卡片（带描边）
        var jacketCard = Ui.MakeCard(new Color(0, 0, 0, 0), new Color(1, 1, 1, 0.10f), 0, 14);
        jacketCard.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        jacketCard.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        jacketRow.AddChild(jacketCard);

        _jacketHolder = new CenterContainer
        {
            CustomMinimumSize = JacketSize,
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            Visible = false,
        };
        jacketCard.AddChild(_jacketHolder);

        _jacket = new TextureRect
        {
            CustomMinimumSize = JacketSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ClipContents = true,
        };
        _jacketHolder.AddChild(_jacket);

        // 判定面板：选择判定集 + 显示各档窗口概要
        _judgePanel = MakeJudgePanel();
        _judgePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _judgePanel.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _judgePanel.CustomMinimumSize = new Vector2(480, 0);
        jacketRow.AddChild(_judgePanel);

        // 标题卡片：标题 / 作者 / 难度数 / 最佳成绩，集中一栏
        var titleCard = new VBoxContainer();
        titleCard.AddThemeConstantOverride("separation", 4);
        info.AddChild(titleCard);

        _title = Ui.MakeLabel("", 28, Colors.White);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        titleCard.AddChild(_title);

        _artist = Ui.MakeLabel("", 18, Accent);
        titleCard.AddChild(_artist);

        var metaRow = new HBoxContainer();
        metaRow.AddThemeConstantOverride("separation", 10);
        titleCard.AddChild(metaRow);

        _meta = Ui.MakeLabel("", 14, TextDim);
        _meta.VerticalAlignment = VerticalAlignment.Center;
        metaRow.AddChild(_meta);

        // 最佳成绩胶囊
        _bestLabel = Ui.MakeLabel("", 14, Accent);
        _bestLabel.VerticalAlignment = VerticalAlignment.Center;
        metaRow.AddChild(_bestLabel);

        // 谱面统计行：普通音符数 / 长条数 / (osu) OD / HP
        _statsRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 26) };
        _statsRow.AddThemeConstantOverride("separation", 8);
        titleCard.AddChild(_statsRow);

        // 难度区（空状态时整块隐藏，避免留白）
        _chartSection = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _chartSection.AddThemeConstantOverride("separation", 8);
        info.AddChild(_chartSection);

        _chartSection.AddChild(Ui.MakeLabel(Ui.T("select.difficulties"), 16, TextDim));

        _chartList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 96),
            AutoHeight = false,
        };
        _chartList.ItemSelected += _ => { RefreshStartButton(); RefreshChartPanel(); RefreshBestScore(); RefreshChartStats(); };
        _chartList.ItemActivated += _ => StartSelected();
        _chartSection.AddChild(ListFactory.Wrap(_chartList, 14));

        // 预览进度条：显示并控制歌曲预览的播放进度
        var previewRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
        previewRow.AddThemeConstantOverride("separation", 10);
        info.AddChild(previewRow);

        var previewLabel = Ui.MakeLabel(Ui.T("select.preview"), 14, TextDim);
        previewLabel.CustomMinimumSize = new Vector2(60, 0);
        previewLabel.VerticalAlignment = VerticalAlignment.Center;
        previewRow.AddChild(previewLabel);

        _previewBar = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 100,
            Step = 0.1,
            CustomMinimumSize = new Vector2(200, 26),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        previewRow.AddChild(_previewBar);

        _previewTime = Ui.MakeLabel("0:00", 14, TextDim);
        _previewTime.CustomMinimumSize = new Vector2(64, 0);
        _previewTime.VerticalAlignment = VerticalAlignment.Center;
        previewRow.AddChild(_previewTime);

        // 预览：打开当前难度的全谱预览（红框位置，在秒数右侧）
        var previewBtn = Ui.MakeButton(Ui.T("preview.open"), OnOpenPreviewPressed, 15);
        previewBtn.CustomMinimumSize = new Vector2(0, 36);
        previewRow.AddChild(previewBtn);

        // 自动回放：从当前预览进度开始看谱面（秒数右侧、预览按钮之后）
        var autoplayBtn = Ui.MakeButton(Ui.T("select.autoplay"), OnAutoplayPressed, 15);
        autoplayBtn.CustomMinimumSize = new Vector2(0, 36);
        previewRow.AddChild(autoplayBtn);

        previewRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        // 谱面设置区（以后加 mod / 倍速都往这里放）
        _chartPanel = Ui.MakePanel();
        _chartPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(_chartPanel);

        var panelBox = new VBoxContainer();
        panelBox.AddThemeConstantOverride("separation", 6);
        _chartPanel.AddChild(panelBox);

        panelBox.AddChild(Ui.MakeLabel(Ui.T("select.chartSettings"), 17, Accent));

        // 谱面偏移：拖条改，随时保存
        var offsetRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        offsetRow.AddThemeConstantOverride("separation", 14);
        panelBox.AddChild(offsetRow);

        var offsetLabel = Ui.MakeLabel(Ui.T("select.chartOffset"), 16, Ui.Text);
        offsetLabel.CustomMinimumSize = new Vector2(150, 0);
        offsetLabel.VerticalAlignment = VerticalAlignment.Center;
        offsetRow.AddChild(offsetLabel);

        _chartOffsetBar = new ValueSlider
        {
            MinValue = Settings.MinOffsetMs,
            MaxValue = Settings.MaxOffsetMs,
            Step = Settings.OffsetStep,
            CustomMinimumSize = new Vector2(180, 28),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _chartOffsetBar.ValueChanged += OnChartOffsetChanged;
        offsetRow.AddChild(_chartOffsetBar);

        _chartOffsetValue = Ui.MakeLabel("+0 ms", 16, Accent);
        _chartOffsetValue.CustomMinimumSize = new Vector2(90, 0);
        _chartOffsetValue.VerticalAlignment = VerticalAlignment.Center;
        offsetRow.AddChild(_chartOffsetValue);

        var resetOffset = Ui.MakeButton(Ui.T("select.reset"), () =>
        {
            Settings.ClearChartOffset(CurrentChartPath());
            RefreshChartPanel();
        }, 15);
        resetOffset.CustomMinimumSize = new Vector2(0, 40);
        offsetRow.AddChild(resetOffset);

        // 底部：开始 / 设置 / 返回
        var rowActions = new HBoxContainer { CustomMinimumSize = new Vector2(0, 58) };
        rowActions.AddThemeConstantOverride("separation", 12);
        info.AddChild(rowActions);

        _playButton = Ui.MakeButton(Ui.T("select.play"), StartSelected, 20);
        _playButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _playButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        _playButton.SizeFlagsStretchRatio = 2f;
        rowActions.AddChild(_playButton);

        var settings = Ui.MakeButton(Ui.T("common.settings"), OnSettingsPressed, 17);
        settings.SizeFlagsVertical = SizeFlags.ExpandFill;
        settings.SizeFlagsStretchRatio = 1f;
        rowActions.AddChild(settings);

        var back = Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.GoBack(), 17);
        back.SizeFlagsVertical = SizeFlags.ExpandFill;
        back.SizeFlagsStretchRatio = 1f;
        rowActions.AddChild(back);
    }

    private void OnEditSkinPressed()
    {
        StopPreview();
        Game.Instance?.ShowSkinEditor();
    }

    /// <summary>打开当前难度的全谱预览覆盖页。</summary>
    private void OnOpenPreviewPressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        Game.Instance?.ShowChartPreview(_song.Charts[index]);
    }

    /// <summary>
    /// 进入自动回放：从选歌界面当前预览到的进度开始，
    /// 让玩家直接从想看的段落看谱面。
    /// </summary>
    private void OnAutoplayPressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);

        // 先记下当前预览进度，再停预览——Stop 之后播放位置会归零，必须提前取
        double previewMs = PreviewTimeMs;
        StopPreview();

        // 依设置决定回放起点：接着选歌界面的预览进度，或从头开始
        double startMs = Settings.AutoplayFromPreview ? previewMs : 0;
        Game.Instance?.StartAutoplay(_song.Charts[index], startMs);
    }

    /// <summary>当前预览播放到的位置（毫秒），供自动回放接续。</summary>
    private double PreviewTimeMs => Game.Instance?.Music?.PositionMs ?? 0;

    /// <summary>打开游戏所在文件夹，方便玩家查看 Mapset 与 Skin。</summary>
    private void OnOpenFolderPressed()
    {
        // 先确保目录存在，否则文件管理器可能定位不到
        AppPaths.EnsureDataDirectories();

        // 用数据根目录（导出后是 exe 同级），玩家在这里能直接看到 Mapset 与 Skin
        string dataRoot = AppPaths.DataRoot;
        var err = OS.ShellShowInFileManager(dataRoot);
        if (err != Error.Ok)
        {
            err = OS.ShellOpen(dataRoot);
            if (err != Error.Ok)
                Game.Instance?.Notify(Ui.T("notify.openFolderFailed", dataRoot), "error");
        }
    }

    /// <summary>
    /// 判定面板：下拉选判定集、一键复制成自定义、进入编辑器，
    /// 下方用色条形式预览各档窗口宽度。
    /// </summary>
    private PanelContainer MakeJudgePanel()
    {
        var panel = Ui.MakePanel();
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 10);
        box.AddChild(head);

        head.AddChild(Ui.MakeLabel(Ui.T("judge.title"), 16, Accent));

        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var edit = Ui.MakeButton(Ui.T("judge.edit"), OnEditJudgePressed, 14);
        edit.CustomMinimumSize = new Vector2(0, 34);
        head.AddChild(edit);

        var duplicate = Ui.MakeButton(Ui.T("judge.duplicate"), OnDuplicateJudgePressed, 14);
        duplicate.CustomMinimumSize = new Vector2(0, 34);
        head.AddChild(duplicate);

        _judgePicker = Ui.MakeOption(16);
        _judgePicker.CustomMinimumSize = new Vector2(0, 40);
        _judgePicker.ItemSelected += OnJudgeSelected;
        box.AddChild(_judgePicker);

        _judgePreview = new VBoxContainer();
        _judgePreview.AddThemeConstantOverride("separation", 3);
        box.AddChild(_judgePreview);

        return panel;
    }

    /// <summary>重建判定集下拉列表并选中当前项。</summary>
    private void RefreshJudgePicker()
    {
        if (_judgePicker == null) return;

        var sets = JudgeSets.All();
        _judgePicker.Clear();
        foreach (var set in sets)
            _judgePicker.AddItem(set.Id.Length == 0
                ? $"{set.Name}{(CurrentChartOd() > 0 ? $" (OD {CurrentChartOd():0.0})" : "")}"
                : set.Name);

        int index = sets.FindIndex(s => s.Id == Settings.JudgeSetId);
        if (sets.Count > 0) _judgePicker.Selected = index >= 0 ? index : 0;

        GD.Print($"[judge] 下拉项 {sets.Count}，选中 {(index >= 0 ? index : 0)}，当前 id='{Settings.JudgeSetId}'");
        RefreshJudgePreview();
    }

    private double CurrentChartOd()
    {
        if (_song == null || _song.Charts.Count == 0) return 0;
        int i = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        return _song.Charts[i].OverallDifficulty;
    }

    /// <summary>预览：每档一行，显示名字与窗口范围，颜色条宽度反映窗口大小。</summary>
    private void RefreshJudgePreview()
    {
        if (_judgePreview == null) return;

        foreach (var child in _judgePreview.GetChildren())
        {
            _judgePreview.RemoveChild(child);
            child.QueueFree();
        }

        var set = JudgeSets.Resolve(CurrentChartOd());

        var summary = Ui.MakeLabel(
            Ui.T("judge.summary", set.Windows.Count, $"{set.MaxWindow:0.#}"), 13, TextDim);
        _judgePreview.AddChild(summary);

        // 档位多时只画前若干档，避免面板过高
        int shown = Math.Min(set.Windows.Count, 8);
        float maxSpan = (float)Math.Max(1, set.MaxWindow);

        for (int i = 0; i < shown; i++)
        {
            var w = set.Windows[i];
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 18) };
            row.AddThemeConstantOverride("separation", 8);

            var name = Ui.MakeLabel(set.NameOf(i), 13, set.ColorOf(i));
            name.CustomMinimumSize = new Vector2(76, 0);
            row.AddChild(name);

            var bar = new ColorRect
            {
                Color = set.ColorOf(i) with { A = 0.75f },
                CustomMinimumSize = new Vector2(Math.Max(6, 120 * (float)(w.Span / maxSpan)), 12),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            row.AddChild(bar);

            var range = Ui.MakeLabel(
                $"{w.Early:0.#} / {w.Late:0.+#}", 12, TextDim);
            row.AddChild(range);

            _judgePreview.AddChild(row);
        }

        if (set.Windows.Count > shown)
            _judgePreview.AddChild(Ui.MakeLabel(
                Ui.T("judge.more", set.Windows.Count - shown), 12, TextDim));
    }

    private void OnJudgeSelected(long index)
    {
        var sets = JudgeSets.All();
        if (index < 0 || index >= sets.Count) return;

        Settings.SetJudgeSetId(sets[(int)index].Id);
        RefreshJudgePreview();
    }

    private void OnDuplicateJudgePressed()
    {
        var current = JudgeSets.Resolve(CurrentChartOd());
        var copy = JudgeSets.Duplicate(current);
        Settings.SetJudgeSetId(copy.Id);
        RefreshJudgePicker();
        Game.Instance?.Notify(Ui.T("judge.duplicated", copy.Name), "success");
    }

    private void OnEditJudgePressed()
    {
        Game.Instance?.ShowJudgeEditor();
    }

    /// <summary>当前选中的谱面路径；没有选中时返回空串。</summary>
    private string CurrentChartPath()
    {
        if (_song == null || _song.Charts.Count == 0) return "";
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        return _song.Charts[index].ChartPath;
    }

    private void OnChartOffsetChanged(double value)
    {
        string path = CurrentChartPath();
        if (path.Length == 0) return;

        Settings.SetChartOffset(path, value);
        _chartOffsetValue.Text = $"{value:+0;-0;0} ms";
    }

    /// <summary>把谱面设置区同步到当前选中的谱面。</summary>
    private void RefreshChartPanel()
    {
        string path = CurrentChartPath();
        bool has = path.Length > 0;

        _chartPanel.Visible = has;
        if (!has) return;

        double offset = Settings.GetChartOffset(path);
        _chartOffsetBar.SetValueSilent(offset);
        _chartOffsetValue.Text = $"{offset:+0;-0;0} ms";
    }

    private static string SongLine(SongSet song)
        => string.IsNullOrEmpty(song.Artist) ? song.Title : $"{song.Artist} - {song.Title}";

    /// <summary>按设置拼出一条列表项文字：键数 / 曲名 / 艺术家 / 时长（后两者可关）。</summary>
    private static string BuildSongLine(SongSet song)
    {
        var parts = new List<string>(4);

        if (Settings.ListShowKeys)
        {
            string keys = KeyTagText(song);
            if (keys.Length > 0) parts.Add(keys);
        }

        // 曲名始终显示
        parts.Add(song.Title);

        if (Settings.ListShowArtist && !string.IsNullOrEmpty(song.Artist))
            parts.Add(song.Artist);

        if (Settings.ListShowDuration)
        {
            double len = SongDurationSec(song);
            if (len > 0) parts.Add(TimeText(len));
        }

        return string.Join("  ·  ", parts);
    }

    /// <summary>键数标签：单个 "[4K]"，多个 "[5K, 8K]"；无难度返回空串。</summary>
    private static string KeyTagText(SongSet song)
    {
        if (song.Charts.Count == 0) return "";
        var modes = new SortedSet<int>();
        foreach (var c in song.Charts) modes.Add(c.KeyCount);
        if (modes.Count == 0) return "";
        var list = new List<string>(modes.Count);
        foreach (var k in modes) list.Add($"{k}K");
        return list.Count == 1 ? $"[{list[0]}]" : $"[{string.Join(", ", list)}]";
    }

    /// <summary>取歌曲时长（秒），未知返回 0。</summary>
    private static double SongDurationSec(SongSet song)
    {
        foreach (var c in song.Charts) if (c.AudioLength > 0) return c.AudioLength;
        return 0;
    }

    private static string TimeText(double seconds)
    {
        int s = (int)Math.Round(seconds);
        return $"{s / 60}:{s % 60:00}";
    }

    /// <summary>难度行文字：键数 + 难度名 + OD +（有时长时）时长。</summary>
    private static string ChartLine(ChartInfo chart)
    {
        string text = $"{chart.DiffTag}   OD {chart.OverallDifficulty:0.#}";
        if (chart.AudioLength > 0) text += $"   {TimeText(chart.AudioLength)}";
        return text;
    }

    /// <summary>把 ItemList 的行高按设置档位应用。</summary>
    private void ApplyListRowHeight()
    {
        if (_songList == null) return;
        int rowPx = Settings.ListRowHeight switch
        {
            Settings.SongRowHeight.Narrow => 30,
            Settings.SongRowHeight.Wide => 58,
            _ => 42,
        };
        int iconPx = Math.Min(18, rowPx - 4);
        _songList.FixedIconSize = new Vector2I(iconPx, iconPx);
        _songList.AddThemeConstantOverride("v_separation", Math.Max(2, rowPx - 30));
        _songList.AddThemeConstantOverride("line_separation", 0);
        // 用主题字号随行高变化，让「宽」行看起来更充实（以后宽行可塞更多信息）
        int fontSize = Settings.ListRowHeight switch
        {
            Settings.SongRowHeight.Narrow => 15,
            Settings.SongRowHeight.Wide => 21,
            _ => 18,
        };
        _songList.AddThemeFontSizeOverride("font_size", fontSize);
    }

    /// <summary>标题栏里的皮肤下拉框：列出默认皮肤与 Skin 下所有 osk 皮肤。</summary>
    private Control MakeSkinPicker()
    {
        var option = Ui.MakeOption(17);
        option.CustomMinimumSize = new Vector2(300, 48);

        var skins = SkinLibrary.Scan();
        option.Clear();
        foreach (var skin in skins) option.AddItem(skin.DisplayName);

        int selected = skins.FindIndex(s => s.Id == Settings.SkinId);
        option.Selected = selected >= 0 ? selected : 0;

        option.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, skins.Count - 1);
            Settings.SetSkinId(skins[i].Id);
        };

        // 皮肤名可能很长，给个下限宽度避免被内容压扁
        option.FitToLongestItem = true;
        return option;
    }

    private void ShowEmptyState()
    {
        _empty.Visible = true;
        _jacketHolder.Visible = false;
        _title.Text = "";
        _artist.Text = "";
        _meta.Text = "";
        if (_statsRow != null) _statsRow.Visible = false;
        _chartSection.Visible = false;
        _chartPanel.Visible = false;
        _playButton.Disabled = true;
    }

    private void OnSongSelected(long index)
    {
        int visibleIndex = ItemToVisibleIndex((int)index);
        if (visibleIndex < 0) return;   // 点到分组标题
        if (visibleIndex >= _visible.Count) return;
        SelectSong(visibleIndex);
    }

    // ---------- 搜索 / 筛选 / 排序 / 分组 ----------

    private void BuildToolbar(VBoxContainer parent)
    {
        // 第一行：搜索框 + 计数
        var row1 = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row1.AddThemeConstantOverride("separation", 10);
        parent.AddChild(row1);

        _searchBox = new LineEdit
        {
            PlaceholderText = Ui.T("select.searchPlaceholder"),
            CustomMinimumSize = new Vector2(0, 38),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
            Text = _query,
        };
        _searchBox.TextChanged += OnSearchTextChanged;
        row1.AddChild(_searchBox);

        _countLabel = Ui.MakeLabel("", 13, TextDim);
        _countLabel.CustomMinimumSize = new Vector2(100, 0);
        _countLabel.VerticalAlignment = VerticalAlignment.Center;
        _countLabel.HorizontalAlignment = HorizontalAlignment.Right;
        row1.AddChild(_countLabel);

        // 第二行：键数筛选 + 排序 + 分组
        var row2 = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
        row2.AddThemeConstantOverride("separation", 8);
        parent.AddChild(row2);

        var keyOption = Ui.MakeOption(14);
        keyOption.CustomMinimumSize = new Vector2(96, 34);
        var keyLabels = new List<string> { Ui.T("select.allKeyModes") };
        foreach (int k in KeyBindings.KeyModes) keyLabels.Add($"{k}K");
        Ui.FillOption(keyOption, keyLabels.ToArray());
        // 恢复上次的键数筛选
        keyOption.Selected = _keyFilter <= 0
            ? 0
            : Mathf.Max(0, Array.IndexOf(KeyBindings.KeyModes, _keyFilter) + 1);
        keyOption.ItemSelected += index =>
        {
            _keyFilter = index <= 0
                ? 0
                : KeyBindings.KeyModes[Mathf.Clamp((int)index - 1, 0, KeyBindings.KeyModes.Length - 1)];
            RequestFilter();
        };
        row2.AddChild(keyOption);

        var sortOption = Ui.MakeOption(14);
        sortOption.CustomMinimumSize = new Vector2(140, 34);
        Ui.FillOption(sortOption,
            Ui.T("sort.title"), Ui.T("sort.artist"), Ui.T("sort.recentPlayed"),
            Ui.T("sort.recentAdded"), Ui.T("sort.keyMode"), Ui.T("sort.duration"));
        sortOption.Selected = (int)_sort;
        sortOption.ItemSelected += index =>
        {
            _sort = (SongSort)Mathf.Clamp((int)index, 0, 5);
            RequestFilter();
        };
        row2.AddChild(sortOption);

        var groupOption = Ui.MakeOption(14);
        groupOption.CustomMinimumSize = new Vector2(120, 34);
        Ui.FillOption(groupOption,
            Ui.T("group.none"), Ui.T("group.folder"), Ui.T("group.initial"), Ui.T("group.keyMode"));
        groupOption.Selected = (int)_group;
        groupOption.ItemSelected += index =>
        {
            _group = (SongGroup)Mathf.Clamp((int)index, 0, 3);
            RequestFilter();
        };
        row2.AddChild(groupOption);

        // 随机选歌：在当前筛选结果里随机挑一首并选中
        var randomBtn = Ui.MakeButton(Ui.T("select.random"), OnRandomPressed, 14);
        randomBtn.CustomMinimumSize = new Vector2(0, 34);
        row2.AddChild(randomBtn);
    }

    /// <summary>在当前筛选结果里随机选一首歌。</summary>
    private void OnRandomPressed()
    {
        if (_visible.Count == 0) return;
        int current = _song == null ? -1 : _visible.IndexOf(_song);
        if (_visible.Count == 1) { SelectSong(0); return; }

        int pick;
        int guard = 0;
        do
        {
            pick = (int)(GD.Randi() % (uint)_visible.Count);
        } while (pick == current && ++guard < 12);

        SelectSong(pick);
    }

    /// <summary>搜索框输入：按设置延迟触发刷新，避免大数据量下每字符都重算。</summary>
    private void OnSearchTextChanged(string text)
    {
        _query = text;

        if (!Settings.SearchDelayEnabled || Settings.SearchDelaySeconds <= 0.001)
        {
            RequestFilter();
            return;
        }

        _searchDelayTimer = Settings.SearchDelaySeconds;
        _searchPending = true;
    }

    /// <summary>发起后台筛选。</summary>
    private void RequestFilter()
    {
        _searchPending = false;
        _searchDelayTimer = 0;

        if (_filter == null) return;

        _filter.Request(_songs, _query, _keyFilter, _sort, _group);
        if (_filter.IsBusy) _loadingLabel.Visible = true;
    }

    /// <summary>筛选结果回到主线程后刷新列表。</summary>
    private void OnFilterCompleted(LibraryView view)
    {
        _loadingLabel.Visible = false;

        var previous = _song;

        _visible.Clear();
        _songList.Clear();

        foreach (var (header, list) in view.Groups)
        {
            if (header.Length > 0) _songList.AddItem($"— {header} ({list.Count}) —");
            foreach (var song in list)
            {
                _songList.AddItem(BuildSongLine(song));
                _visible.Add(song);
            }
        }

        _countLabel.Text = Ui.T("select.countShort", view.TotalSongs, view.TotalCharts);

        if (_visible.Count == 0)
        {
            ShowEmptyState();
            return;
        }

        // 恢复选中：优先保持当前 _song，其次找上次选中的歌曲文件夹，最后回到第一首
        int index = previous != null ? _visible.IndexOf(previous) : -1;
        if (index < 0 && _lastSelectedFolder.Length > 0)
            index = _visible.FindIndex(s => string.Equals(s.FolderPath, _lastSelectedFolder, StringComparison.OrdinalIgnoreCase));
        if (index < 0) index = 0;
        SelectSong(index);
    }

    /// <summary>把 _visible 下标映射到 ItemList 行号（跳过分组标题行）。</summary>
    private int VisibleToItemIndex(int visibleIndex)
    {
        int seen = 0;
        for (int i = 0; i < _songList.ItemCount; i++)
        {
            if (IsHeaderRow(i)) continue;
            if (seen == visibleIndex) return i;
            seen++;
        }
        return -1;
    }

    /// <summary>把 ItemList 行号映射回 _visible 下标（分组标题返回 -1）。</summary>
    private int ItemToVisibleIndex(int itemIndex)
    {
        if (IsHeaderRow(itemIndex)) return -1;

        int seen = 0;
        for (int i = 0; i < itemIndex && i < _songList.ItemCount; i++)
        {
            if (IsHeaderRow(i)) continue;
            seen++;
        }
        return seen;
    }

    private bool IsHeaderRow(int itemIndex)
        => itemIndex >= 0 && itemIndex < _songList.ItemCount
           && _songList.GetItemText(itemIndex).StartsWith("— ", StringComparison.Ordinal);

    private void SelectSong(int index)
    {
        if (index < 0 || index >= _visible.Count) return;

        _song = _visible[index];
        _lastSelectedFolder = _song.FolderPath;

        int itemIndex = VisibleToItemIndex(index);
        if (itemIndex >= 0)
        {
            _songList.Select(itemIndex);
            _songList.EnsureCurrentIsVisible();
        }

        UiSounds.Switch();
        _empty.Visible = false;
        _chartSection.Visible = true;

        _title.Text = _song.Title;
        _artist.Text = _song.Artist;
        _meta.Text = _song.Charts.Count == 1
            ? Ui.T("select.chartCountOne", _song.Charts.Count)
            : Ui.T("select.chartCount", _song.Charts.Count);

        var texture = ChartLibrary.LoadTexture(_song.BackgroundPath);
        _jacketHolder.Visible = texture != null;
        _jacket.Texture = texture;

        _chartList.Clear();
        foreach (var chart in _song.Charts)
        {
            var rec = ScoreStore.Best(chart.ChartPath);
            string suffix = rec != null ? $"   ★ {rec.Score:0000000}  {rec.Accuracy * 100:0.00}%" : "";
            _chartList.AddItem(ChartLine(chart) + suffix);
        }
        if (_song.Charts.Count > 0) _chartList.Select(0);

        RefreshBestScore();
        RefreshChartStats();
        RefreshStartButton();
        RefreshChartPanel();
        StartPreview();
    }

    /// <summary>在信息面板里显示当前难度的最佳成绩。</summary>
    private void RefreshBestScore()
    {
        if (_bestLabel == null) return;

        string path = CurrentChartPath();
        if (path.Length == 0)
        {
            _bestLabel.Text = "";
            _bestLabel.Visible = false;
            return;
        }

        var rec = ScoreStore.Best(path);
        _bestLabel.Visible = true;
        if (rec == null)
        {
            _bestLabel.Text = "  ·  " + Ui.T("score.none");
            _bestLabel.AddThemeColorOverride("font_color", TextDim);
        }
        else
        {
            _bestLabel.Text = "  ·  ★ " + $"{rec.Score:0000000}" + $"  {rec.Accuracy * 100:0.00}%";
            _bestLabel.AddThemeColorOverride("font_color", Ui.Accent);
        }
    }

    private void RefreshStartButton()
    {
        _playButton.Disabled = _song == null || _song.Charts.Count == 0 || _chartList.ItemCount == 0;
    }

    /// <summary>刷新谱面统计行：普通音符数 / 长条数 /（osu）OD / HP。</summary>
    private void RefreshChartStats()
    {
        if (_statsRow == null) return;

        foreach (var child in _statsRow.GetChildren())
        {
            _statsRow.RemoveChild(child);
            child.QueueFree();
        }

        if (_song == null || _song.Charts.Count == 0)
        {
            _statsRow.Visible = false;
            return;
        }

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        var chart = _song.Charts[index];
        _statsRow.Visible = true;

        // 普通音符（米）/ 长条（面）
        _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statNote", chart.NoteCount), Ui.Accent, 13));
        _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statLong", chart.LongNoteCount), Ui.Pink, 13));

        // osu 谱面额外显示 OD / HP
        if (chart.IsOsu)
        {
            _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statOd", $"{chart.OverallDifficulty:0.#}"), TextDim, 13));
            if (chart.HpDrain >= 0)
                _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statHp", $"{chart.HpDrain:0.#}"), TextDim, 13));
        }
    }

    private int SelectedChartIndex()
    {
        var selected = _chartList.GetSelectedItems();
        return selected.Length > 0 ? selected[0] : 0;
    }

    private void StartSelected()
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        StopPreview();
        Game.Instance?.StartPlay(_song.Charts[index]);
    }

    private void OnSettingsPressed()
    {
        StopPreview();
        Game.Instance?.ShowSettings();
    }

    // ---------- 预览播放（交给全局 MusicManager，跨界面不断） ----------

    private void StartPreview()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        var music = Game.Instance?.Music;
        if (music == null) return;

        // 曲库灌给音乐管理器，供随机/顺序播放使用
        music.SetLibrary(_songs);

        var chart = _song.Charts[0];
        if (chart.AudioPath.Length == 0) return;

        // 如果正是上次暂停的同一首歌，从暂停处继续；否则按谱面预览时间从头放
        bool samePaused = music.CurrentSong != null
            && string.Equals(music.CurrentSong.FolderPath, _song.FolderPath, StringComparison.OrdinalIgnoreCase)
            && !music.IsPlaying;

        if (samePaused)
        {
            music.ResumeIfPaused();
        }
        else
        {
            music.Play(_song, -1);
        }

        _previewDuration = music.Duration;
        _previewTimer = 0;
        _previewBar.DragEnded -= OnPreviewBarDrag;
        _previewBar.DragEnded += OnPreviewBarDrag;
    }

    /// <summary>只把拖动状态复位；真正的停/暂停由界面切换或全局设置决定。</summary>
    private void StopPreview()
    {
        _previewDragging = false;
    }

    public override void _Process(double delta)
    {
        // 搜索延迟计时
        if (_searchPending)
        {
            _searchDelayTimer -= delta;
            if (_searchDelayTimer <= 0) RequestFilter();
        }

        // 后台筛选结果回收（主线程）
        _filter?.Poll();

        var music = Game.Instance?.Music;
        if (music == null || !music.IsPlaying) return;

        // 只处理「正在显示的那首歌」的进度同步；全局在别的界面放歌时不干扰
        if (_song == null || music.CurrentSong == null
            || !string.Equals(music.CurrentSong.FolderPath, _song.FolderPath, StringComparison.OrdinalIgnoreCase))
            return;

        _previewTimer += delta;

        double pos = music.PositionMs;
        if (_previewDragging)
        {
            double target = _previewBar.Value;
            music.Seek(target / 100.0 * _previewDuration * 1000.0);
            UpdatePreviewTimeLabel();
            return;
        }

        if (_previewDuration > 1)
        {
            _previewBar.SetValueSilent(pos / (_previewDuration * 1000.0) * 100.0);
            UpdatePreviewTimeLabel();
        }
    }

    private void UpdatePreviewTimeLabel()
    {
        double pos = (Game.Instance?.Music?.PositionMs ?? 0) / 1000.0;
        _previewTime.Text = $"{(int)(pos / 60)}:{pos % 60:00.0}";
    }

    private void OnPreviewBarDrag(bool dragging)
    {
        _previewDragging = dragging;
    }

    private bool _previewDragging;

    public override void _ExitTree()
    {
        ScoreStore.Changed -= OnScoresChanged;
        _filter?.Dispose();
        base._ExitTree();
    }

    // ---------- 键盘 ----------

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        switch (key.Keycode)
        {
            case Key.Escape:
                StopPreview();
                Game.Instance?.GoBack();
                AcceptEvent();
                break;

            case Key.Enter:
            case Key.KpEnter:
                StartSelected();
                AcceptEvent();
                break;

            case Key.Up:
                MoveSong(-1);
                AcceptEvent();
                break;

            case Key.Down:
                MoveSong(1);
                AcceptEvent();
                break;

            case Key.Left:
                MoveChart(-1);
                AcceptEvent();
                break;

            case Key.Right:
                MoveChart(1);
                AcceptEvent();
                break;
        }
    }

    private void MoveSong(int delta)
    {
        if (_visible.Count == 0) return;
        int index = _song == null ? 0 : _visible.IndexOf(_song);
        if (index < 0) index = 0;
        SelectSong(Math.Clamp(index + delta, 0, _visible.Count - 1));
    }

    private void MoveChart(int delta)
    {
        if (_chartList.ItemCount == 0) return;
        int index = Mathf.Clamp(SelectedChartIndex() + delta, 0, _chartList.ItemCount - 1);
        _chartList.Select(index);
        _chartList.EnsureCurrentIsVisible();
        RefreshStartButton();
        RefreshChartPanel();
        RefreshBestScore();
        RefreshChartStats();
    }
}
