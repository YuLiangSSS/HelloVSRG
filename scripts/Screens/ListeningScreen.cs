using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 听歌模式：把游戏当音乐播放器。全屏可视化 + 播放控制（上一首/播放暂停/下一首/随机/音量/进度）。
/// 可视化有 4 种形态：圆环径向柱 / 折线波形 / S 形波浪 / 底部柱状，可随时切换（按钮或 V 键）。
/// </summary>
public sealed partial class ListeningScreen : Screen
{
    private MusicManager? Music => Game.Instance?.Music ?? MusicManager.Instance;

    private MusicVisualizer _visual = null!;
    private TextureRect _bg = null!;
    private Label _title = null!;
    private Label _artist = null!;
    private Label _timeNow = null!;
    private Label _timeTotal = null!;
    private ValueSlider _progress = null!;
    private Button _playBtn = null!;
    private Button _styleBtn = null!;
    private Button _modeBtn = null!;
    private bool _dragging;
    private string _lastFolder = "";

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 10);
        margin.AddChild(col);

        // 顶栏
        var header = Ui.MakeNavBar(Ui.T("listen.title"), () => Game.Instance?.ShowMainMenu(), out var trailing, Ui.T("menu.title"));
        col.AddChild(header);
        var hint = Ui.MakeLabel(Ui.T("listen.hint"), 13, TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(hint);

        // 舞台：背景图 + 可视化
        var stage = new Control
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true,
        };
        col.AddChild(stage);

        _bg = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            Modulate = new Color(1, 1, 1, 0.30f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Ui.Fill(_bg);
        stage.AddChild(_bg);

        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.35f), MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(shade);
        stage.AddChild(shade);

        _visual = new MusicVisualizer();
        Ui.Fill(_visual);
        stage.AddChild(_visual);

        // 曲名 / 作者
        _title = Ui.MakeLabel("", 32, Colors.White);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        col.AddChild(_title);

        _artist = Ui.MakeLabel("", 17, Ui.Accent);
        _artist.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(_artist);

        // 进度
        var progRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34) };
        progRow.AddThemeConstantOverride("separation", 12);
        col.AddChild(progRow);

        _timeNow = Ui.MakeLabel("0:00", 14, TextDim);
        _timeNow.CustomMinimumSize = new Vector2(56, 0);
        _timeNow.VerticalAlignment = VerticalAlignment.Center;
        progRow.AddChild(_timeNow);

        _progress = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.001,
            CustomMinimumSize = new Vector2(0, 28),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _progress.DragEnded += d =>
        {
            _dragging = d;
            if (!d && Music != null) Music.Seek(_progress.Value * Music.Duration * 1000.0);
        };
        progRow.AddChild(_progress);

        _timeTotal = Ui.MakeLabel("0:00", 14, TextDim);
        _timeTotal.CustomMinimumSize = new Vector2(56, 0);
        _timeTotal.VerticalAlignment = VerticalAlignment.Center;
        _timeTotal.HorizontalAlignment = HorizontalAlignment.Right;
        progRow.AddChild(_timeTotal);

        // 控制条
        var ctrl = new HBoxContainer { CustomMinimumSize = new Vector2(0, 54) };
        ctrl.AddThemeConstantOverride("separation", 12);
        ctrl.Alignment = BoxContainer.AlignmentMode.Center;
        col.AddChild(ctrl);

        var prev = Ui.MakeButton("⏮", () => { Music?.PlayPrev(fromStart: true); UpdateSongInfo(); }, 22);
        prev.CustomMinimumSize = new Vector2(64, 50);
        ctrl.AddChild(prev);

        _playBtn = Ui.MakeButton("▶", () => { Music?.TogglePause(); }, 22);
        _playBtn.CustomMinimumSize = new Vector2(84, 50);
        _playBtn.AddThemeStyleboxOverride("normal", Ui.Style(0, new Color("1b3240"), Ui.Accent with { A = 0.6f }, 2, 10, 20, 12));
        _playBtn.AddThemeStyleboxOverride("hover", Ui.Style(0, new Color("234052"), Ui.Accent, 2, 10, 20, 12));
        ctrl.AddChild(_playBtn);

        var next = Ui.MakeButton("⏭", () => { Music?.PlayNext(fromStart: true); UpdateSongInfo(); }, 22);
        next.CustomMinimumSize = new Vector2(64, 50);
        ctrl.AddChild(next);

        ctrl.AddChild(Ui.HSpacer(16));

        _modeBtn = Ui.MakeButton("", CyclePlayMode, 15);
        _modeBtn.CustomMinimumSize = new Vector2(0, 46);
        ctrl.AddChild(_modeBtn);
        UpdateModeButton();

        _styleBtn = Ui.MakeButton(Ui.T("listen.style", StyleName(_visual.Style)), CycleStyle, 15);
        _styleBtn.CustomMinimumSize = new Vector2(0, 46);
        ctrl.AddChild(_styleBtn);

        ctrl.AddChild(Ui.HSpacer(16));

        var volLabel = Ui.MakeLabel(Ui.T("listen.volume"), 14, TextDim);
        volLabel.VerticalAlignment = VerticalAlignment.Center;
        ctrl.AddChild(volLabel);

        var vol = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.01,
            CustomMinimumSize = new Vector2(150, 24),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            NudgeStep = 0.05,
        };
        vol.SetValueSilent(Settings.VolumeMusic);
        vol.WithDefault(0.35);
        vol.ValueChanged += v => Settings.SetVolumeMusic((float)v);
        ctrl.AddChild(vol);

        // 初始化曲库与播放
        StartListening();
        UpdateSongInfo();
    }

    private void StartListening()
    {
        var music = Music;
        if (music == null) return;

        var songs = ChartLibrary.Scan();
        music.SetLibrary(songs);

        if (music.CurrentSong == null)
        {
            if (songs.Count == 0) return;
            SongSet start = songs[0];
            string last = Settings.LastSongFolder;
            if (last.Length > 0)
            {
                foreach (var s in songs)
                    if (string.Equals(s.FolderPath, last, StringComparison.OrdinalIgnoreCase)) { start = s; break; }
            }
            // 听歌模式：第一首从头播放
            music.PlayFromStart(start);
        }
        else if (!music.IsPlaying && !music.IsPaused)
        {
            music.PlayFromStart(music.CurrentSong);
        }

        // 听歌模式属于「全局播放」：播完按全局切歌方式切歌，切歌从头播放
        music.PreviewMode = false;
    }

    private void CycleStyle()
    {
        _visual.Style = (VisualizerStyle)(((int)_visual.Style + 1) % 4);
        if (_styleBtn != null) _styleBtn.Text = Ui.T("listen.style", StyleName(_visual.Style));
    }

    /// <summary>切歌方式的循环顺序：随机 → 循环 → 单曲循环 → 随机。</summary>
    private static readonly Settings.PlayEndMode[] PlayModes =
    {
        Settings.PlayEndMode.Shuffle,
        Settings.PlayEndMode.Sequential,
        Settings.PlayEndMode.LoopOne,
    };

    /// <summary>点击切歌方式按钮：按「随机 → 循环 → 单曲循环」轮换，并记忆到设置。</summary>
    private void CyclePlayMode()
    {
        int i = Array.IndexOf(PlayModes, Settings.PlayEnd);
        var next = PlayModes[(i + 1 + PlayModes.Length) % PlayModes.Length];
        Settings.SetPlayEnd(next);
        UpdateModeButton();
    }

    private void UpdateModeButton()
    {
        if (_modeBtn == null) return;
        _modeBtn.Text = Ui.T("listen.mode", PlayModeName(Settings.PlayEnd));
        _modeBtn.TooltipText = Ui.T("listen.modeTip");
    }

    private static string PlayModeName(Settings.PlayEndMode mode) => mode switch
    {
        Settings.PlayEndMode.LoopOne => Ui.T("listen.modeOne"),
        Settings.PlayEndMode.Sequential => Ui.T("listen.modeLoop"),
        _ => Ui.T("listen.modeShuffle"),
    };

    private static string StyleName(VisualizerStyle s) => s switch
    {
        VisualizerStyle.Wave => Ui.T("listen.style.wave"),
        VisualizerStyle.SWave => Ui.T("listen.style.swave"),
        VisualizerStyle.Bars => Ui.T("listen.style.bars"),
        _ => Ui.T("listen.style.radial"),
    };

    private void UpdateSongInfo()
    {
        var music = Music;
        var song = music?.CurrentSong;
        if (song == null)
        {
            _title.Text = Ui.T("listen.empty");
            _artist.Text = "";
            _bg.Texture = null;
            _lastFolder = "";
            return;
        }

        _title.Text = song.Title;
        _artist.Text = song.Artist;
        if (!string.Equals(_lastFolder, song.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastFolder = song.FolderPath;
            _bg.Texture = ChartLibrary.LoadTexture(song.BackgroundPath);
        }
    }

    public override void _Process(double delta)
    {
        var music = Music;
        if (music == null) return;

        var song = music.CurrentSong;
        if (song != null && !string.Equals(_lastFolder, song.FolderPath, StringComparison.OrdinalIgnoreCase))
            UpdateSongInfo();

        double dur = music.Duration;
        double pos = music.PositionMs;

        if (!_dragging && dur > 0.01)
            _progress.SetValueSilent(Math.Clamp(pos / (dur * 1000.0), 0, 1));

        _timeTotal.Text = TimeText(dur);
        _timeNow.Text = _dragging ? TimeText(_progress.Value * dur) : TimeText(pos / 1000.0);

        bool playing = music.IsPlaying;
        string want = playing ? "⏸" : "▶";
        if (_playBtn.Text != want) _playBtn.Text = want;
    }

    private static string TimeText(double seconds)
    {
        int s = (int)Math.Round(Math.Max(0, seconds));
        return $"{s / 60}:{s % 60:00}";
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (KeyBindings.Matches(key, BindAction.ListeningPlayPause))
        {
            Music?.TogglePause();
            AcceptEvent();
            return;
        }
        if (KeyBindings.Matches(key, BindAction.ListeningPrev))
        {
            Music?.PlayPrev(fromStart: true);
            UpdateSongInfo();
            AcceptEvent();
            return;
        }
        if (KeyBindings.Matches(key, BindAction.ListeningNext))
        {
            Music?.PlayNext(fromStart: true);
            UpdateSongInfo();
            AcceptEvent();
            return;
        }
        if (KeyBindings.Matches(key, BindAction.ListeningVisual))
        {
            CycleStyle();
            AcceptEvent();
            return;
        }
        if (KeyBindings.Matches(key, BindAction.ListeningBack))
        {
            Game.Instance?.ShowMainMenu();
            AcceptEvent();
        }
    }
}
