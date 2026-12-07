using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 主菜单：SIGNAL 视觉语言。左侧是带编号的功能目录，右侧是 Now Playing 与快速设置；
/// 整体按两条纵向基线对齐，重心落在屏幕中部，不再是一列系统按钮。
/// </summary>
public sealed partial class MainMenuScreen : Screen
{
    private readonly Color _hair = new(1f, 0.95f, 0.86f, 0.09f);
    private bool _compact;
    private QuitConfirmOverlay? _quitOverlay;
    private TransportButton? _npPlay;
    private AudioPulseBars? _npPulse;
    private GameProgressBar? _npProgress;
    private double _npDurationMs;
    private bool _npScrubbing;

    protected override void Build()
    {
        _compact = GetViewportRect().Size.Y < 980;
        var margin = Ui.MakeScreenMargin(52, _compact ? 16 : 24);
        AddChild(margin);

        var root = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", Ui.Px(_compact ? 9 : 14));
        margin.AddChild(root);

        root.AddChild(BuildTopBar());

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(20));
        root.AddChild(body);

        var primary = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.58f,
        };
        primary.AddThemeConstantOverride("separation", Ui.Px(9));
        body.AddChild(primary);

        primary.AddChild(BuildHero());
        primary.AddChild(BuildReadouts());
        primary.AddChild(BuildMenuIndex());

        var side = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.96f,
        };
        side.AddThemeConstantOverride("separation", Ui.Px(9));
        body.AddChild(side);

        side.AddChild(BuildNowPlaying());
        side.AddChild(BuildQuickSettings());
        side.AddChild(BuildShortcutCard());

        root.AddChild(BuildFooter());
    }

    // ---------------------------------------------------------------------
    // 顶栏
    // ---------------------------------------------------------------------

    private Control BuildTopBar()
    {
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 44 : 50)) };
        bar.AddThemeConstantOverride("separation", Ui.Px(11));

        bar.AddChild(new BrandMark { CustomMinimumSize = new Vector2(Ui.Px(44), Ui.Px(44)) });

        var brand = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        brand.AddThemeConstantOverride("separation", -1);
        brand.AddChild(Ui.MakeDisplayLabel("HELLO VSRG", Ui.Fs(17), Colors.White));
        brand.AddChild(Ui.MakeKicker("RHYTHM / SYSTEM v2.0", Ui.TextDim));
        bar.AddChild(brand);

        var divider = new ColorRect
        {
            Color = _hair,
            CustomMinimumSize = new Vector2(1, Ui.Px(22)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bar.AddChild(divider);

        var library = SongLibraryCache.TryGetSnapshot();
        int songs = library?.Count ?? 0;
        bool loading = library == null;
        var count = Ui.MakeChip(loading ? Ui.T("menu.libLoading") : Ui.T("menu.libCount", songs), Ui.Accent, 11);
        count.TooltipText = ChartLibrary.MapsetPath;
        bar.AddChild(count);

        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var hint = Ui.MakeMonoLabel(Ui.T("menu.volumeShort", Settings.VolumeMaster * 100), 11, Ui.TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        bar.AddChild(hint);

        bar.AddChild(Ui.MakeGhostButton("F1", () => Game.Instance?.ShowHelp(), Ui.Fs(11)));
        bar.AddChild(Ui.MakeGhostButton(Settings.Fullscreen ? Ui.T("common.windowed") : Ui.T("common.fullscreen"),
            ToggleFullscreen, Ui.Fs(11)));
        bar.AddChild(Ui.MakeGhostButton(Ui.T("common.settings"), () => Game.Instance?.ShowSettings(), Ui.Fs(11)));

        var bell = new NavBellButton();
        bell.TooltipText = Ui.T("notify.button");
        var notifications = Game.Instance?.Notifications;
        if (notifications != null)
        {
            bell.Unread = notifications.UnreadCount;
            bell.Pressed += () => notifications.Toggle();
            notifications.UnreadChanged += () =>
            {
                if (GodotObject.IsInstanceValid(bell)) bell.Unread = notifications.UnreadCount;
            };
        }
        bar.AddChild(bell);
        return bar;
    }

    // ---------------------------------------------------------------------
    // 主视觉 / 数据读数 / 目录
    // ---------------------------------------------------------------------

    private Control BuildHero()
    {
        var card = Ui.MakeCard(Ui.Presets.AccentCardBg, Ui.Accent with { A = 0.55f }, 24, 0);
        card.CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 196 : 224));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Ui.Px(18));
        card.AddChild(row);

        var copy = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        copy.AddThemeConstantOverride("separation", Ui.Px(6));
        row.AddChild(copy);

        copy.AddChild(Ui.MakeKicker(Ui.T("menu.heroKicker")));
        var title = Ui.MakeDisplayLabel(Ui.T("menu.heroTitle"), Ui.Fs(_compact ? 32 : 37), Colors.White);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        copy.AddChild(title);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", Ui.Px(9));
        copy.AddChild(actions);

        var play = Ui.MakePrimaryButton(Ui.T("menu.start"), () => Game.Instance?.ShowSongSelect(), Ui.Fs(16));
        play.CustomMinimumSize = new Vector2(Ui.Px(214), Ui.Px(48));
        actions.AddChild(play);

        var listen = Ui.MakeGhostButton(Ui.T("menu.listen"), () => Game.Instance?.ShowListening(), Ui.Fs(13));
        listen.CustomMinimumSize = new Vector2(Ui.Px(132), Ui.Px(48));
        actions.AddChild(listen);

        // 右侧的巨型编号是纯排版装饰，不抢主按钮的点击面积。
        var marker = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(Ui.Px(118), 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        marker.AddThemeConstantOverride("separation", 0);
        var number = Ui.MakeMonoLabel("01", Ui.Fs(70), Ui.Accent with { A = 0.9f });
        number.HorizontalAlignment = HorizontalAlignment.Right;
        marker.AddChild(number);
        row.AddChild(marker);

        return card;
    }

    private Control BuildReadouts()
    {
        var library = SongLibraryCache.TryGetSnapshot();
        int songs = library?.Count ?? 0;
        int charts = 0;
        if (library != null)
            foreach (var song in library) charts += song.Charts.Count;
        bool loading = library == null;

        var wrap = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 58 : 70)) };
        wrap.AddThemeConstantOverride("separation", Ui.Px(14));
        wrap.AddChild(Readout(Ui.T("menu.statSongs"), loading ? "..." : songs.ToString("000"), Ui.Accent));
        wrap.AddChild(Readout(Ui.T("menu.statCharts"), loading ? "..." : charts.ToString("000"), Ui.Pink));
        wrap.AddChild(Readout(Ui.T("menu.statPlays"), StatsStore.TotalPlays.ToString("000"), Ui.Success));
        return wrap;
    }

    private Control Readout(string label, string value, Color color)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 0);
        var top = Ui.MakeMonoLabel(label.ToUpperInvariant(), Ui.Fs(10), Ui.TextDim);
        box.AddChild(top);
        var number = Ui.MakeMonoLabel(value, Ui.Fs(29), color);
        box.AddChild(number);
        var underline = new ColorRect
        {
            Color = color with { A = 0.5f },
            CustomMinimumSize = new Vector2(Ui.Px(22), 2),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(underline);
        return box;
    }

    private Control BuildMenuIndex()
    {
        var wrap = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        wrap.AddThemeConstantOverride("separation", Ui.Px(4));

        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(24)) };
        head.AddThemeConstantOverride("separation", Ui.Px(10));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("menu.explore"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        wrap.AddChild(head);

        var list = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        wrap.AddChild(list);

        int i = 2;
        list.AddChild(IndexRow(i++, Ui.T("menu.listen"), Ui.T("menu.listenDesc"), Ui.Pink, () => Game.Instance?.ShowListening(), false));
        list.AddChild(IndexRow(i++, Ui.T("menu.library"), Ui.T("menu.libraryDesc"), Ui.Accent, () => Game.Instance?.ShowLibrary(), false));
        list.AddChild(IndexRow(i++, Ui.T("menu.stats"), Ui.T("menu.statsDesc"), Ui.Gold, () => Game.Instance?.ShowStats(), false));
        list.AddChild(IndexRow(i++, Ui.T("menu.keystats"), Ui.T("menu.keystatsDesc"), Ui.Success, () => Game.Instance?.ShowKeyStats(), false));
        list.AddChild(IndexRow(i++, Ui.T("menu.guide"), Ui.T("menu.guideDesc"), Ui.TextDim, () => Game.Instance?.ShowGuide(), false));
        list.AddChild(IndexRow(i, Ui.T("common.settings"), Ui.T("menu.settingsDesc"), Ui.Accent, () => Game.Instance?.ShowSettings(), false));
        return wrap;
    }

    private MenuTileButton IndexRow(int index, string title, string tooltip,
        Color tint, Action action, bool featured)
    {
        var row = new MenuTileButton
        {
            Index = index.ToString("00"),
            Title = title,
            Tint = tint,
            Featured = featured,
            CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 44 : 50)),
            TooltipText = tooltip,
        };
        row.Pressed += action;
        return row;
    }

    // ---------------------------------------------------------------------
    // Now Playing / 快速设置
    // ---------------------------------------------------------------------

    private Control BuildNowPlaying()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 18, 0);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 274 : 380));

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(10));
        card.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", Ui.Px(8));
        header.AddChild(Ui.MakeKicker(Ui.T("menu.nowPlaying"), Ui.Pink));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var playing = Game.Instance?.Music?.IsPlaying == true;
        header.AddChild(Ui.MakeChip(playing ? Ui.T("menu.playing") : Ui.T("menu.idle"),
            playing ? Ui.Success : Ui.TextDim, 10));
        box.AddChild(header);

        var song = Game.Instance?.Music?.CurrentSong ?? LatestSong();
        if (song == null)
        {
            bool loading = SongLibraryCache.TryGetSnapshot() == null;
            var empty = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            empty.AddThemeConstantOverride("separation", Ui.Px(8));
            empty.Alignment = BoxContainer.AlignmentMode.Center;

            var art = new CoverArt
            {
                CustomMinimumSize = new Vector2(Ui.Px(148), Ui.Px(118)),
                SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
                Tint = Ui.Accent,
                Label = "HELLO VSRG",
            };
            empty.AddChild(art);
            var title = Ui.MakeDisplayLabel(
                loading ? Ui.T("menu.libraryLoading") : Ui.T("menu.libraryEmptyTitle"),
                Ui.Fs(19), Colors.White);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            empty.AddChild(title);
            var desc = Ui.MakeLabel(
                loading ? Ui.T("menu.libraryLoadingDesc") : Ui.T("menu.libraryEmptyDesc"),
                Ui.Fs(12), Ui.TextDim, true);
            desc.HorizontalAlignment = HorizontalAlignment.Center;
            empty.AddChild(desc);
            if (!loading)
            {
                var import = Ui.MakePrimaryButton(Ui.T("menu.import"), () => Game.Instance?.ShowLibrary(), Ui.Fs(13), compact: true);
                import.CustomMinimumSize = new Vector2(Ui.Px(174), Ui.Px(40));
                import.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
                empty.AddChild(import);
            }
            box.AddChild(empty);
            return card;
        }

        var cover = new CoverArt
        {
            Artwork = ChartLibrary.LoadTexture(song.BackgroundPath),
            CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 150 : 190)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Tint = Ui.Pink,
            ShowLabel = false,
        };
        box.AddChild(cover);

        var meta = new VBoxContainer();
        meta.AddThemeConstantOverride("separation", Ui.Px(2));
        box.AddChild(meta);
        var titleLabel = Ui.MakeDisplayLabel(song.DisplayTitle, Ui.Fs(24), Colors.White);
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        meta.AddChild(titleLabel);
        meta.AddChild(Ui.MakeLabel(song.DisplayArtist, Ui.Fs(13), Ui.Accent));

        var chips = new HBoxContainer();
        chips.AddThemeConstantOverride("separation", Ui.Px(6));
        if (song.Charts.Count > 0)
            chips.AddChild(Ui.MakeChip(song.Charts[0].DiffTag, Ui.Accent, 10));
        chips.AddChild(Ui.MakeChip(Ui.T("menu.chartCount", song.Charts.Count), Ui.TextDim, 10));
        meta.AddChild(chips);

        box.AddChild(Ui.MakeDivider());
        var bottom = new HBoxContainer();
        bottom.AddThemeConstantOverride("separation", Ui.Px(9));
        var pulse = new AudioPulseBars
        {
            Active = playing,
            Tint = Ui.Accent,
            CustomMinimumSize = new Vector2(Ui.Px(58), Ui.Px(20)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _npPulse = pulse;
        bottom.AddChild(pulse);
        bottom.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var open = Ui.MakeGhostButton(Ui.T("menu.openSelect"), () => Game.Instance?.ShowSongSelect(), Ui.Fs(11));
        bottom.AddChild(open);
        box.AddChild(bottom);

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeMonoLabel(Ui.T("menu.upNext"), Ui.Fs(9), Ui.TextDim));
        foreach (var row in UpNext(song, _compact ? 2 : 4))
            box.AddChild(row);

        // 播放控制：上一首 / 播放暂停 / 下一首，固定在卡片底部。
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        box.AddChild(Ui.MakeDivider());

        // 进度条：点在轨道上或拖动圆点即可跳到歌曲对应位置。
        _npProgress = new GameProgressBar
        {
            CustomMinimumSize = new Vector2(0, Ui.Px(26)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Style = 0,
        };
        _npDurationMs = Math.Max(1, (Game.Instance?.Music?.Duration ?? 0) * 1000.0);
        _npProgress.Configure(_npDurationMs, Array.Empty<double>());
        _npProgress.SeekRequested += ratio =>
        {
            var music = Game.Instance?.Music;
            if (music == null || music.Duration <= 0) return;
            music.Seek(ratio * music.Duration * 1000.0);
        };
        _npProgress.DragToggled += dragging => _npScrubbing = dragging;
        box.AddChild(_npProgress);

        var transport = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(44)) };
        transport.AddThemeConstantOverride("separation", Ui.Px(7));
        box.AddChild(transport);

        var prev = new TransportButton { Kind = TransportKind.Previous, Tint = Ui.TextDim };
        prev.Pressed += () => Game.Instance?.Music?.PlayPrev(fromStart: true);
        prev.TooltipText = Ui.T("listen.prev");
        transport.AddChild(prev);

        var play = new TransportButton { Kind = TransportKind.PlayPause, Tint = Ui.Accent };
        play.Playing = Game.Instance?.Music?.IsPlaying == true;
        play.Pressed += () => Game.Instance?.Music?.TogglePause();
        play.TooltipText = Ui.T("listen.play");
        _npPlay = play;
        transport.AddChild(play);

        var next = new TransportButton { Kind = TransportKind.Next, Tint = Ui.TextDim };
        next.Pressed += () => Game.Instance?.Music?.PlayNext(fromStart: true);
        next.TooltipText = Ui.T("listen.next");
        transport.AddChild(next);

        transport.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var openSelect = Ui.MakeGhostButton(Ui.T("menu.openSelect"), () => Game.Instance?.ShowSongSelect(), Ui.Fs(11));
        openSelect.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        transport.AddChild(openSelect);
        return card;
    }

    private static IEnumerable<Control> UpNext(SongSet current, int count)
    {
        var library = SongLibraryCache.TryGetSnapshot();
        if (library == null) yield break;

        var songs = library
            .Where(s => !string.Equals(s.FolderPath, current.FolderPath, StringComparison.OrdinalIgnoreCase))
            .Take(count)
            .ToList();
        if (songs.Count == 0)
        {
            yield return Ui.MakeMonoLabel(Ui.T("menu.queueEmpty"), Ui.Fs(9), Ui.TextDim);
            yield break;
        }

        int i = 1;
        foreach (var song in songs)
        {
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(26)) };
            row.AddThemeConstantOverride("separation", Ui.Px(8));
            var index = Ui.MakeMonoLabel((++i).ToString("00"), Ui.Fs(9), Ui.Accent);
            index.CustomMinimumSize = new Vector2(Ui.Px(18), 0);
            row.AddChild(index);
            var title = Ui.MakeLabel(song.DisplayName, Ui.Fs(11), Ui.Text);
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            title.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(title);
            var charts = Ui.MakeMonoLabel(Ui.T("menu.chartCount", song.Charts.Count), Ui.Fs(8), Ui.TextDim);
            charts.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(charts);
            yield return row;
        }
    }

    private Control BuildQuickSettings()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("332c23"), 18, 0);
        card.CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 150 : 178));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(6));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("menu.quickSettings"), 15));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeGhostButton(Ui.T("common.settings"), () => Game.Instance?.ShowSettings(), Ui.Fs(11)));
        box.AddChild(head);

        box.AddChild(VolumeRow(Ui.T("menu.masterVolume"), Settings.VolumeMaster,
            value => Settings.SetVolumeMaster((float)value)));
        box.AddChild(VolumeRow(Ui.T("menu.musicVolume"), Settings.VolumeMusic,
            value => Settings.SetVolumeMusic((float)value)));
        return card;
    }

    private static Control VolumeRow(string label, double value, Action<double> changed)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(32)) };
        row.AddThemeConstantOverride("separation", Ui.Px(8));

        var name = Ui.MakeMonoLabel(label, Ui.Fs(10), Ui.TextDim);
        name.CustomMinimumSize = new Vector2(Ui.Px(58), 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(name);

        var slider = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.01,
            NudgeStep = 0.05,
            CustomMinimumSize = new Vector2(0, Ui.Px(22)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(value);
        row.AddChild(slider);

        var number = Ui.MakeMonoLabel($"{value * 100:000}", Ui.Fs(11), Ui.Accent);
        number.CustomMinimumSize = new Vector2(Ui.Px(36), 0);
        number.HorizontalAlignment = HorizontalAlignment.Right;
        number.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(number);

        slider.ValueChanged += v =>
        {
            number.Text = $"{v * 100:000}";
            changed(v);
        };
        return row;
    }

    private Control BuildShortcutCard()
    {
        var card = Ui.MakePanel(new Color("0d0b08"), 12);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Ui.Px(8));
        card.AddChild(row);

        row.AddChild(Ui.MakeMonoLabel("F1", Ui.Fs(10), Ui.Accent));
        var hint = Ui.MakeMonoLabel(Ui.T("menu.shortcutHint"), Ui.Fs(9), Ui.TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(hint);

        var quit = Ui.MakeGhostButton(Ui.T("menu.quit"), ShowQuitConfirm, Ui.Fs(11));
        row.AddChild(quit);
        return card;
    }

    private Control BuildFooter()
    {
        var footer = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(_compact ? 17 : 20)) };
        footer.AddThemeConstantOverride("separation", Ui.Px(8));
        footer.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        footer.AddChild(Ui.MakeMonoLabel(Ui.T("menu.escHint"), Ui.Fs(9), Ui.TextDim));
        return footer;
    }

    // ---------------------------------------------------------------------
    // 行为
    // ---------------------------------------------------------------------

    private static SongSet? LatestSong()
    {
        var songs = SongLibraryCache.TryGetSnapshot();
        if (songs == null || songs.Count == 0) return null;

        SongSet? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var song in songs)
        {
            if (song.LastPlayedUtc > bestTime)
            {
                bestTime = song.LastPlayedUtc;
                best = song;
            }
        }
        if (best != null) return best;

        string lastFolder = Settings.LastSongFolder;
        if (lastFolder.Length > 0)
        {
            foreach (var song in songs)
                if (string.Equals(song.FolderPath, lastFolder, StringComparison.OrdinalIgnoreCase))
                    return song;
        }
        return songs[0];
    }

    private void ToggleFullscreen()
    {
        Settings.SetFullscreen(!Settings.Fullscreen);
        Game.Instance?.ShowMainMenu();
    }

    public override void _Process(double delta)
    {
        var music = Game.Instance?.Music;
        if (music == null) return;
        if (_npPlay != null && _npPlay.Playing != music.IsPlaying)
        {
            _npPlay.Playing = music.IsPlaying;
            _npPlay.QueueRedraw();
        }
        if (_npPulse != null) _npPulse.Active = music.IsPlaying;

        if (_npProgress != null && music.Duration > 0)
        {
            double durationMs = music.Duration * 1000.0;
            if (Math.Abs(durationMs - _npDurationMs) > 1.0)
            {
                _npDurationMs = durationMs;
                _npProgress.Configure(durationMs, Array.Empty<double>());
            }
            if (!_npScrubbing)
                _npProgress.SetRatioSilent(music.DisplayPositionMs / durationMs);
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Settings.EscQuitsOnMainMenu) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (key.Keycode == Key.Escape)
        {
            // 浮层开着时 Esc 只负责关浮层；否则按设置决定弹确认还是直接退。
            if (_quitOverlay is { IsOpen: true }) CloseQuitConfirm();
            else if (Settings.MainMenuEscConfirm) ShowQuitConfirm();
            else GetTree().Quit();
            AcceptEvent();
        }
    }

    /// <summary>退出确认浮层：Esc / 再搓会 / 点暗幕都不退，「退出」才真的退。</summary>
    public void ShowQuitConfirm()
    {
        if (_quitOverlay == null)
        {
            _quitOverlay = new QuitConfirmOverlay();
            Ui.Fill(_quitOverlay);
            AddChild(_quitOverlay);
            _quitOverlay.StayRequested += CloseQuitConfirm;
        }
        _quitOverlay.Open();
    }

    private void CloseQuitConfirm() => _quitOverlay?.Close();
}

/// <summary>
/// 主菜单的退出确认浮层。不弹系统对话框，直接用 SIGNAL 卡片盖在当前界面上，
/// 「再搓会」/ Esc / 点暗幕都回到菜单，「退出」才真正退出游戏。
/// </summary>
public sealed partial class QuitConfirmOverlay : Control
{
    public event Action? StayRequested;

    public bool IsOpen { get; private set; }

    public QuitConfirmOverlay()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;
        SetProcessUnhandledKeyInput(true);

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.72f), MouseFilter = MouseFilterEnum.Stop };
        Ui.Fill(dim);
        AddChild(dim);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                StayRequested?.Invoke();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        var card = Ui.MakeCard(Ui.Presets.CardBgHi, Ui.Accent with { A = 0.55f }, 26, 0);
        card.CustomMinimumSize = new Vector2(Ui.Px(420), 0);
        center.AddChild(card);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(8));
        card.AddChild(box);

        box.AddChild(Ui.MakeKicker("QUIT / EXIT"));
        var ask = Ui.MakeDisplayLabel(Ui.T("menu.quitAsk"), Ui.Fs(32), Colors.White);
        box.AddChild(ask);

        var buttons = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(48)) };
        buttons.AddThemeConstantOverride("separation", Ui.Px(9));
        box.AddChild(buttons);

        var stay = Ui.MakePrimaryButton(Ui.T("menu.quitStay"), () => StayRequested?.Invoke(), Ui.Fs(15));
        stay.CustomMinimumSize = new Vector2(Ui.Px(170), Ui.Px(48));
        stay.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(stay);

        var quit = Ui.MakeDangerButton(Ui.T("menu.quit"), () => GetTree().Quit(), Ui.Fs(14));
        quit.CustomMinimumSize = new Vector2(Ui.Px(170), Ui.Px(48));
        quit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(quit);

        box.AddChild(Ui.MakeMonoLabel(Ui.T("menu.quitHint"), Ui.Fs(9), Ui.TextDim));
    }

    public void Open()
    {
        IsOpen = true;
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween();
        tween.TweenProperty(this, "modulate:a", 1.0f, 0.12f)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
    }

    public void Close()
    {
        IsOpen = false;
        Visible = false;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!IsOpen) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            StayRequested?.Invoke();
            AcceptEvent();
        }
    }
}
