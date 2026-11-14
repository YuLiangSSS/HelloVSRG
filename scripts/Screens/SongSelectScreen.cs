using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;
/// <summary>选歌界面：左边曲目列表，右边歌曲信息 + 难度列表。</summary>
public sealed partial class SongSelectScreen : Screen
{
    private readonly List<SongSet> _songs = new();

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
    private Label _empty = null!;
    private Button _playButton = null!;

    private SongSet? _song;

    private AudioStreamPlayer? _preview;
    private string _previewKey = "";
    private double _previewTimer;

    private static readonly Vector2 JacketSize = new(168, 168);

    protected override void Build()
    {
        LoadLibrary();
        BuildLayout();

        if (_songs.Count > 0) SelectSong(0);
        else ShowEmptyState();

        // 判定集下拉与预览与歌曲无关，末了统一刷一次
        RefreshJudgePicker();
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

        actions.AddChild(Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.ShowMainMenu(), 17));
        actions.AddChild(Ui.MakeButton(Ui.T("menu.library"), () => Game.Instance?.ShowLibrary(), 17));

        // 皮肤选择（紧跟在曲库按钮右侧）
        actions.AddChild(MakeSkinPicker());

        // 皮肤编辑（在皮肤下拉框右边）
        actions.AddChild(Ui.MakeButton(Ui.T("skin.editSkin"), OnEditSkinPressed, 17));

        // 自动回放：从当前预览进度开始
        actions.AddChild(Ui.MakeButton(Ui.T("select.autoplay"), OnAutoplayPressed, 17));

        actions.AddChild(Ui.MakeButton(Ui.T("common.openFolder"), OnOpenFolderPressed, 17));

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var hint = Ui.MakeLabel(Ui.T("select.hint"), 15, TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(hint);

        // 主体
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 28);
        column.AddChild(body);

        // 左：曲目列表
        _songList = new ItemList
        {
            CustomMinimumSize = new Vector2(440, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.8f,
            AllowReselect = true,
            AutoHeight = false,
        };
        foreach (var song in _songs) _songList.AddItem(SongLine(song));
        _songList.ItemSelected += OnSongSelected;
        _songList.ItemActivated += _ => StartSelected();
        body.AddChild(ListFactory.Wrap(_songList));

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

        _jacketHolder = new CenterContainer
        {
            CustomMinimumSize = JacketSize,
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            Visible = false,
        };
        jacketRow.AddChild(_jacketHolder);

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

        _title = Ui.MakeLabel("", 26, Colors.White);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        info.AddChild(_title);

        _artist = Ui.MakeLabel("", 17, Accent);
        info.AddChild(_artist);

        _meta = Ui.MakeLabel("", 14, TextDim);
        info.AddChild(_meta);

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
        _chartList.ItemSelected += _ => { RefreshStartButton(); RefreshChartPanel(); };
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

        var back = Ui.MakeButton(Ui.T("select.backToMenu"), () => Game.Instance?.ShowMainMenu(), 17);
        back.SizeFlagsVertical = SizeFlags.ExpandFill;
        back.SizeFlagsStretchRatio = 1f;
        rowActions.AddChild(back);
    }

    private void OnEditSkinPressed()
    {
        StopPreview();
        Game.Instance?.ShowSkinEditor(() => Game.Instance?.ShowSongSelect());
    }

    /// <summary>
    /// 进入自动回放：从选歌界面当前预览到的进度开始，
    /// 让玩家直接从想看的段落看谱面。
    /// </summary>
    private void OnAutoplayPressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        StopPreview();
        Game.Instance?.StartAutoplay(_song.Charts[index], PreviewTimeMs);
    }

    /// <summary>当前预览播放到的位置（毫秒），供自动回放接续。</summary>
    private double PreviewTimeMs => _preview?.GetPlaybackPosition() * 1000.0 ?? 0;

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
        Game.Instance?.ShowJudgeEditor(() => Game.Instance?.ShowSongSelect());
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
        _chartSection.Visible = false;
        _chartPanel.Visible = false;
        _playButton.Disabled = true;
    }

    private void OnSongSelected(long index)
    {
        if (index < 0 || index >= _songs.Count) return;
        SelectSong((int)index);
    }

    private void SelectSong(int index)
    {
        if (index < 0 || index >= _songs.Count) return;

        _song = _songs[index];
        _songList.Select(index);
        _songList.EnsureCurrentIsVisible();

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
        foreach (var chart in _song.Charts) _chartList.AddItem(chart.DiffTag);
        if (_song.Charts.Count > 0) _chartList.Select(0);

        RefreshStartButton();
        RefreshChartPanel();
        StartPreview();
    }

    private void RefreshStartButton()
    {
        _playButton.Disabled = _song == null || _song.Charts.Count == 0 || _chartList.ItemCount == 0;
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
        Game.Instance?.ShowSettings(() => Game.Instance?.ShowSongSelect());
    }

    // ---------- 预览播放 ----------

    private void StartPreview()
    {
        StopPreview();
        if (_song == null || _song.Charts.Count == 0) return;

        var chart = _song.Charts[0];
        if (chart.AudioPath.Length == 0) return;

        if (_preview == null)
        {
            _preview = new AudioStreamPlayer { VolumeDb = -10f };
            AddChild(_preview);
        }

        if (_previewKey != chart.AudioPath)
        {
            _previewKey = chart.AudioPath;
            _preview.Stream = ChartLibrary.LoadAudio(chart.AudioPath);
        }

        if (_preview.Stream == null) return;

        _previewDuration = _preview.Stream.GetLength();

        double start = chart.PreviewTime > 0 ? chart.PreviewTime / 1000.0 : 0.0;
        _preview.Play((float)start);
        _previewTimer = 0;

        _previewBar.DragEnded += OnPreviewBarDrag;
    }

    private void StopPreview() => _preview?.Stop();

    public override void _Process(double delta)
    {
        if (_preview == null || !_preview.Playing) return;

        _previewTimer += delta;

        // 进度条与时间显示
        double pos = _preview.GetPlaybackPosition();
        if (_previewDragging)
        {
            // 拖动中：把进度条位置 seek 到预览
            double target = _previewBar.Value;
            _preview.Seek((float)(target / 100.0 * _previewDuration));
            UpdatePreviewTimeLabel();
            return;
        }

        if (_previewDuration > 1)
        {
            _previewBar.SetValueSilent(pos / _previewDuration * 100.0);
            UpdatePreviewTimeLabel();
        }

        // 预览限制 60 秒（拖进度条可以跳到任意位置看）
        if (_previewTimer > 60.0) _preview.Stop();
    }

    private void UpdatePreviewTimeLabel()
    {
        double pos = _preview?.GetPlaybackPosition() ?? 0;
        _previewTime.Text = $"{(int)(pos / 60)}:{pos % 60:00.0}";
    }

    private void OnPreviewBarDrag(bool dragging)
    {
        _previewDragging = dragging;
    }

    private bool _previewDragging;

    public override void _ExitTree()
    {
        StopPreview();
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
                Game.Instance?.ShowMainMenu();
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
        if (_songs.Count == 0) return;
        int index = _song == null ? 0 : _songs.IndexOf(_song);
        SelectSong(Math.Clamp(index + delta, 0, _songs.Count - 1));
    }

    private void MoveChart(int delta)
    {
        if (_chartList.ItemCount == 0) return;
        int index = Mathf.Clamp(SelectedChartIndex() + delta, 0, _chartList.ItemCount - 1);
        _chartList.Select(index);
        _chartList.EnsureCurrentIsVisible();
        RefreshStartButton();
        RefreshChartPanel();
    }
}
