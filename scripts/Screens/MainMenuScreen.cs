using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

public sealed partial class MainMenuScreen : Screen
{
    /// <summary>背景轻微飘动的光斑相位。</summary>
    private double _t;

    private Control _backdrop = null!;

    protected override void Build()
    {
        // 背景装饰层（自绘渐变 + 光斑）
        _backdrop = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(_backdrop);
        _backdrop.Draw += DrawBackdrop;
        AddChild(_backdrop);

        var root = new VBoxContainer();
        Ui.Fill(root);
        root.AddThemeConstantOverride("separation", 0);
        AddChild(root);

        // 右上角快捷入口：全屏 / 音量 / 设置（不打断主菜单布局，随手可及）
        root.AddChild(BuildQuickBar());

        // 顶部标题区
        var header = new VBoxContainer { CustomMinimumSize = new Vector2(0, 220) };
        header.AddThemeConstantOverride("separation", 6);
        root.AddChild(header);

        header.AddChild(Ui.Spacer(28));

        var title = Ui.MakeLabel("HelloVSRG", 92, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        // 轻微字距 + 描边，让大标题更有存在感
        title.AddThemeConstantOverride("outline_size", 0);
        header.AddChild(title);

        var accentBar = new ColorRect
        {
            Color = Ui.Accent,
            CustomMinimumSize = new Vector2(120, 3),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        header.AddChild(new CenterContainer { CustomMinimumSize = new Vector2(0, 22) }.Also(c => c.AddChild(accentBar)));

        var subtitle = Ui.MakeLabel(Ui.T("menu.subtitle"), 20, TextDim);
        subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        header.AddChild(subtitle);

        header.AddChild(Ui.Spacer(26));

        // 中间菜单
        var center = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(center);

        var menu = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        menu.AddThemeConstantOverride("separation", 14);
        center.AddChild(menu);

        // 「继续」主卡片：有上次播放/最近游玩的歌时出现
        var hero = MakeContinueCard();
        if (hero != null) menu.AddChild(hero);

        AddMenuButton(menu, Ui.T("menu.play"), () => Game.Instance?.ShowSongSelect(), isPrimary: true);
        AddMenuButton(menu, Ui.T("menu.listen"), () => Game.Instance?.ShowListening());
        AddMenuButton(menu, Ui.T("menu.library"), () => Game.Instance?.ShowLibrary());
        AddMenuButton(menu, Ui.T("menu.stats"), () => Game.Instance?.ShowStats());
        AddMenuButton(menu, Ui.T("menu.keystats"), () => Game.Instance?.ShowKeyStats());
        AddMenuButton(menu, Ui.T("menu.guide"), () => Game.Instance?.ShowGuide());
        AddMenuButton(menu, Ui.T("common.settings"), () => Game.Instance?.ShowSettings());
        AddMenuButton(menu, Ui.T("menu.quit"), () => GetTree().Quit());

        // 底部状态
        var footer = new CenterContainer { CustomMinimumSize = new Vector2(0, 100) };
        root.AddChild(footer);

        var info = Ui.MakeLabel(StatusText(), 16, TextDim);
        info.HorizontalAlignment = HorizontalAlignment.Center;
        footer.AddChild(info);
    }

    /// <summary>右上角快捷条：全屏切换、音量调节、设置，无需进设置页即可随手操作。</summary>
    private Control BuildQuickBar()
    {
        var wrap = new MarginContainer { CustomMinimumSize = new Vector2(0, 56) };
        wrap.AddThemeConstantOverride("margin_left", Ui.Px(Ui.ScreenMarginX));
        wrap.AddThemeConstantOverride("margin_right", Ui.Px(Ui.ScreenMarginX));
        wrap.AddThemeConstantOverride("margin_top", Ui.Px(18));

        var bar = new HBoxContainer();
        wrap.AddChild(bar);
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        // 全屏切换
        var full = Ui.MakeButton(Settings.Fullscreen ? Ui.T("common.windowed") : Ui.T("common.fullscreen"),
            () =>
            {
                Settings.SetFullscreen(!Settings.Fullscreen);
                Game.Instance?.ShowMainMenu();
            }, 15);
        full.CustomMinimumSize = new Vector2(0, 40);
        bar.AddChild(full);

        // 音量 -/+ 快捷键
        var volDown = Ui.MakeButton(Ui.T("menu.volDown"), () => NudgeVolume(-0.1f), 15);
        volDown.CustomMinimumSize = new Vector2(0, 40);
        bar.AddChild(volDown);

        var volUp = Ui.MakeButton(Ui.T("menu.volUp"), () => NudgeVolume(0.1f), 15);
        volUp.CustomMinimumSize = new Vector2(0, 40);
        bar.AddChild(volUp);

        var settings = Ui.MakeButton(Ui.T("common.settings"), () => Game.Instance?.ShowSettings(), 15);
        settings.CustomMinimumSize = new Vector2(0, 40);
        bar.AddChild(settings);

        var help = Ui.MakeButton(Ui.T("menu.help"), () => Game.Instance?.ShowHelp(), 15);
        help.CustomMinimumSize = new Vector2(0, 40);
        help.TooltipText = "F1";
        bar.AddChild(help);

        return wrap;
    }

    private static void NudgeVolume(float delta)
    {
        float next = Mathf.Clamp(Settings.VolumeMaster + delta, 0f, 1f);
        Settings.SetVolumeMaster(next);
        Game.Instance?.Notify(Ui.T("menu.volume", $"{next * 100:0}"), "info", 1.5);
    }

    /// <summary>主操作按钮：略高、字体更大、主色描边；其余是普通大按钮。</summary>
    private static void AddMenuButton(VBoxContainer menu, string text, Action onPressed, bool isPrimary = false)
    {
        var button = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, isPrimary ? 62 : 54),
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        button.AddThemeFontSizeOverride("font_size", isPrimary ? 22 : 20);
        button.Pressed += onPressed;
        if (isPrimary)
        {
            button.AddThemeStyleboxOverride("normal", Ui.Style(0, new Color("1b3240"), Ui.Accent with { A = 0.6f }, 2, 10, 28, 16));
            button.AddThemeStyleboxOverride("hover", Ui.Style(0, new Color("234052"), Ui.Accent, 2, 10, 28, 16));
        }
        button.AddThemeConstantOverride("alignment", (int)HorizontalAlignment.Left);
        menu.AddChild(button);
    }

    /// <summary>
    /// 「继续上次」卡片：有最近播放/游玩的歌就显示一首，点击直达选歌并选中它。
    /// </summary>
    private static Control? MakeContinueCard()
    {
        var song = LatestSong();
        if (song == null) return null;

        var card = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.35f }, 20, 14);
        card.CustomMinimumSize = new Vector2(0, 84);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        card.AddChild(row);

        // 曲绘缩略
        var thumb = new TextureRect
        {
            CustomMinimumSize = new Vector2(64, 64),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ClipContents = true,
            Texture = ChartLibrary.LoadTexture(song.BackgroundPath),
        };
        row.AddChild(thumb);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", 2);
        info.AddChild(Ui.MakeLabel(Ui.T("menu.continueLabel"), 13, Ui.Accent));
        var name = Ui.MakeLabel(song.DisplayName, 19, Colors.White);
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        info.AddChild(name);
        row.AddChild(info);

        var play = Ui.MakeButton(Ui.T("menu.continuePlay"), () =>
        {
            Game.Instance?.ShowSongSelect();
        }, 17);
        play.CustomMinimumSize = new Vector2(140, 52);
        play.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(play);

        // 整卡可点
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Game.Instance?.ShowSongSelect();
        };
        card.MouseFilter = MouseFilterEnum.Stop;
        return card;
    }

    /// <summary>挑一首「继续」的候选：优先最近游玩，其次音乐管理器当前/上次的歌。</summary>
    private static SongSet? LatestSong()
    {
        var songs = ChartLibrary.Scan();
        if (songs.Count == 0) return null;

        SongSet? best = null;
        DateTime bestTime = DateTime.MinValue;

        // 音乐管理器记得的上次播放
        var lastFolder = Settings.LastSongFolder;
        foreach (var s in songs)
        {
            if (s.LastPlayedUtc > bestTime)
            {
                bestTime = s.LastPlayedUtc;
                best = s;
            }
        }
        if (best != null) return best;

        if (lastFolder.Length > 0)
        {
            foreach (var s in songs)
                if (string.Equals(s.FolderPath, lastFolder, StringComparison.OrdinalIgnoreCase))
                    return s;
        }
        return songs.Count > 0 ? songs[0] : null;
    }

    private void DrawBackdrop()
    {
        var size = _backdrop.Size;
        if (size.X < 2 || size.Y < 2) return;

        // 竖向渐变：顶部偏蓝、底部更深（用若干条渐变色带拼，避免 shader）
        const int bands = 24;
        var top = new Color("0d1320");
        var bottom = Ui.Bg;
        float h = size.Y / bands;
        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)(bands - 1);
            _backdrop.DrawRect(new Rect2(0, i * h, size.X, h + 1), top.Lerp(bottom, t));
        }

        // 飘动光斑
        float phase = (float)Math.Sin(_t * 0.4);
        var c1 = new Vector2(size.X * (0.22f + 0.03f * phase), size.Y * 0.30f);
        var c2 = new Vector2(size.X * (0.80f - 0.03f * phase), size.Y * 0.70f);
        DrawGlow(c1, 420, Ui.Accent, 0.075f);
        DrawGlow(c2, 520, Ui.Pink, 0.05f);
    }

    private void DrawGlow(Vector2 center, float radius, Color color, float alpha)
    {
        const int rings = 10;
        for (int i = rings; i >= 1; i--)
        {
            float r = radius * i / rings;
            float a = alpha * (1f - i / (float)rings) * 0.35f;
            _backdrop.DrawCircle(center, r, color with { A = a });
        }
    }

    public override void _Process(double delta)
    {
        _t += delta;
        _backdrop?.QueueRedraw();
    }

    private static string StatusText()
    {
        var songs = ChartLibrary.Scan();
        int charts = 0;
        foreach (var s in songs) charts += s.Charts.Count;
        return songs.Count == 0
            ? Ui.T("menu.empty", ChartLibrary.MapsetPath)
            : Ui.T("menu.status", songs.Count, charts);
    }

    /// <summary>
    /// Esc 直接退出游戏。是否启用由设置决定（默认开启），
    /// 关掉后主菜单对 Esc 不做任何响应。
    /// </summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Settings.EscQuitsOnMainMenu) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (key.Keycode == Key.Escape)
        {
            GetTree().Quit();
            AcceptEvent();
        }
    }
}

/// <summary>链式配置的小工具（CenterContainer 里塞一个子节点并返回自身）。</summary>
internal static class ControlChainExtensions
{
    public static T Also<T>(this T control, Action<T> configure) where T : Control
    {
        configure(control);
        return control;
    }
}
