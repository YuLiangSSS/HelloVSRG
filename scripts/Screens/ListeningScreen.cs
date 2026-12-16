using Godot;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 听歌模式：左侧唱片封面与曲目信息，右侧全幅可视化，底部独立播放控制台。
/// 仍使用全局 MusicManager，因此切页不会中断音乐。
/// </summary>
public sealed partial class ListeningScreen : Screen
{
    private MusicManager? Music => Game.Instance?.Music ?? MusicManager.Instance;

    private MusicVisualizer _visual = null!;
    private CoverArt _art = null!;
    private Label _title = null!;
    private Label _artist = null!;
    private Label _timeNow = null!;
    private Label _timeTotal = null!;
    private ValueSlider _progress = null!;
    private TransportButton _playBtn = null!;
    private Button _styleBtn = null!;
    private Button _modeBtn = null!;
    private bool _dragging;
    private string _lastTrackKey = "";

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("listen.title"), () => Game.Instance?.ShowMainMenu(),
            out var trailing, "HELLOVSRG / LISTENING ROOM", 30);
        column.AddChild(header);

        var hint = Ui.MakeMonoLabel(Ui.T("listen.hint"), Ui.Fs(9), TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(hint);

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(body);

        body.AddChild(BuildTrackCard());
        body.AddChild(BuildVisualCard());
        column.AddChild(BuildControlDeck());

        StartListeningAsync();
        UpdateSongInfo();
    }

    private Control BuildTrackCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 18, 0);
        card.CustomMinimumSize = new Vector2(Ui.Px(400), 0);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.TooltipText = Ui.T("listen.footerTip");

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker("NOW PLAYING", Ui.Pink));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(head);

        _art = new CoverArt
        {
            CustomMinimumSize = new Vector2(0, Ui.Px(330)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Tint = Ui.Accent,
            Label = "HELLO VSRG",
        };
        box.AddChild(_art);

        _title = Ui.MakeDisplayLabel("", Ui.Fs(27), Colors.White);
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(_title);

        _artist = Ui.MakeLabel("", Ui.Fs(14), Ui.Accent);
        box.AddChild(_artist);

        var meta = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(24)) };
        meta.AddThemeConstantOverride("separation", Ui.Px(6));
        box.AddChild(meta);
        meta.AddChild(Ui.MakeChip("AUDIO / 48K", Ui.TextDim, 9));
        meta.AddChild(Ui.MakeChip(Ui.T("listen.localLibrary"), Ui.TextDim, 9));

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        return card;
    }

    private Control BuildVisualCard()
    {
        var card = Ui.MakeCard(new Color("0a0806"), new Color("3a3329"), 14, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;

        var wrapper = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        wrapper.AddThemeConstantOverride("separation", Ui.Px(5));
        card.AddChild(wrapper);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker("LIVE VISUAL / 01", Ui.Accent));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeMonoLabel(Ui.T("listen.vKeyHint"), Ui.Fs(9), TextDim));
        wrapper.AddChild(head);

        var stage = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ClipContents = true,
            CustomMinimumSize = new Vector2(0, Ui.Px(360)),
        };
        wrapper.AddChild(stage);

        _visual = new MusicVisualizer();
        Ui.Fill(_visual);
        stage.AddChild(_visual);

        return card;
    }

    private Control BuildControlDeck()
    {
        var deck = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 16, 0);
        deck.CustomMinimumSize = new Vector2(0, Ui.Px(118));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(8));
        deck.AddChild(box);

        var progRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(24)) };
        progRow.AddThemeConstantOverride("separation", Ui.Px(9));
        box.AddChild(progRow);

        _timeNow = Ui.MakeMonoLabel("0:00", Ui.Fs(10), TextDim);
        _timeNow.CustomMinimumSize = new Vector2(Ui.Px(50), 0);
        _timeNow.VerticalAlignment = VerticalAlignment.Center;
        progRow.AddChild(_timeNow);

        _progress = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.001,
            CustomMinimumSize = new Vector2(0, Ui.Px(24)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _progress.DragEnded += dragging =>
        {
            _dragging = dragging;
            if (!dragging && Music != null) Music.Seek(_progress.Value * Music.Duration * 1000.0);
        };
        progRow.AddChild(_progress);

        _timeTotal = Ui.MakeMonoLabel("0:00", Ui.Fs(10), TextDim);
        _timeTotal.CustomMinimumSize = new Vector2(Ui.Px(50), 0);
        _timeTotal.VerticalAlignment = VerticalAlignment.Center;
        _timeTotal.HorizontalAlignment = HorizontalAlignment.Right;
        progRow.AddChild(_timeTotal);

        var controls = new HBoxContainer();
        controls.AddThemeConstantOverride("separation", Ui.Px(7));
        box.AddChild(controls);

        var prev = new TransportButton { Kind = TransportKind.Previous, Tint = Ui.Text };
        prev.Pressed += () => { Music?.PlayPrev(fromStart: true); UpdateSongInfo(); };
        prev.TooltipText = Ui.T("listen.prev");
        controls.AddChild(prev);

        _playBtn = new TransportButton { Kind = TransportKind.PlayPause, Tint = Ui.Accent };
        _playBtn.CustomMinimumSize = new Vector2(Ui.Px(48), Ui.Px(38));
        _playBtn.Pressed += () => Music?.TogglePause();
        _playBtn.TooltipText = Ui.T("listen.play");
        controls.AddChild(_playBtn);

        var next = new TransportButton { Kind = TransportKind.Next, Tint = Ui.Text };
        next.Pressed += () => { Music?.PlayNext(fromStart: true); UpdateSongInfo(); };
        next.TooltipText = Ui.T("listen.next");
        controls.AddChild(next);

        controls.AddChild(Ui.HSpacer(Ui.Px(8)));

        _modeBtn = Ui.MakeGhostButton("", CyclePlayMode, Ui.Fs(12));
        _modeBtn.CustomMinimumSize = new Vector2(Ui.Px(94), Ui.Px(38));
        controls.AddChild(_modeBtn);
        UpdateModeButton();

        _styleBtn = Ui.MakeGhostButton("", CycleStyle, Ui.Fs(12));
        _styleBtn.CustomMinimumSize = new Vector2(Ui.Px(102), Ui.Px(38));
        controls.AddChild(_styleBtn);
        _styleBtn.Text = Ui.T("listen.style", StyleName(_visual.Style));

        controls.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var volLabel = Ui.MakeMonoLabel(Ui.T("listen.volume"), Ui.Fs(10), TextDim);
        volLabel.VerticalAlignment = VerticalAlignment.Center;
        controls.AddChild(volLabel);

        var vol = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.01,
            CustomMinimumSize = new Vector2(Ui.Px(180), Ui.Px(22)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            NudgeStep = 0.05,
        };
        vol.SetValueSilent(Settings.VolumeMusic);
        vol.WithDefault(0.35);
        vol.ValueChanged += v => Settings.SetVolumeMusic((float)v);
        controls.AddChild(vol);

        return deck;
    }

    private async void StartListeningAsync()
    {
        var music = Music;
        if (music == null) return;

        List<SongSet> songs;
        try
        {
            // 等启动预热快照，不在听歌页主线程重新扫盘。
            songs = new List<SongSet>(await SongLibraryCache.GetAsync());
        }
        catch (Exception e)
        {
            GD.PushWarning($"听歌模式读取曲库失败：{e.Message}");
            return;
        }

        if (!IsInstanceValid(this) || music != Music) return;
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
            music.PlayFromStart(start);
        }
        else if (!music.IsPlaying && !music.IsPaused)
        {
            music.PlayFromStart(music.CurrentSong, music.CurrentChart ?? music.CurrentSong.Charts[0]);
        }

        music.PreviewMode = false;
        UpdateSongInfo();
    }

    private void CycleStyle()
    {
        _visual.Style = (VisualizerStyle)(((int)_visual.Style + 1) % 4);
        if (_styleBtn != null) _styleBtn.Text = Ui.T("listen.style", StyleName(_visual.Style));
    }

    private static readonly Settings.PlayEndMode[] PlayModes =
    {
        Settings.PlayEndMode.Shuffle,
        Settings.PlayEndMode.Sequential,
        Settings.PlayEndMode.LoopOne,
    };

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
            _art.Artwork = null;
            _art.Label = "HELLO VSRG";
            _lastTrackKey = "";
            return;
        }

        var chart = music?.CurrentChart;
        if (chart == null && song.Charts.Count > 0) chart = song.Charts[0];
        _title.Text = chart != null
            ? SongTracks.DisplayTitle(new SongTrack(song, chart))
            : song.DisplayTitle;
        _artist.Text = song.DisplayArtist;
        _art.Label = "";
        string trackKey = song.FolderPath + "\n" + (chart?.AudioPath ?? "");
        if (!string.Equals(_lastTrackKey, trackKey, StringComparison.Ordinal))
        {
            _lastTrackKey = trackKey;
            _art.Artwork = ChartLibrary.LoadTexture(chart != null && chart.BackgroundPath.Length > 0
                ? chart.BackgroundPath
                : song.BackgroundPath);
        }
    }

    public override void _Process(double delta)
    {
        _visual.SetLowPerformanceMode(Settings.LowPerformanceMode);
        var music = Music;
        if (music == null) return;

        var song = music.CurrentSong;
        if (song != null)
        {
            string trackKey = song.FolderPath + "\n" + (music.CurrentChart?.AudioPath ?? "");
            if (!string.Equals(_lastTrackKey, trackKey, StringComparison.Ordinal))
                UpdateSongInfo();
        }

        double dur = music.Duration;
        double pos = music.PositionMs;

        if (!_dragging && dur > 0.01)
            _progress.SetValueSilent(Math.Clamp(pos / (dur * 1000.0), 0, 1));

        _timeTotal.Text = TimeText(dur);
        _timeNow.Text = _dragging ? TimeText(_progress.Value * dur) : TimeText(pos / 1000.0);

        bool playing = music.IsPlaying;
        if (_playBtn.Playing != playing) _playBtn.Playing = playing;
        _playBtn.QueueRedraw();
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
