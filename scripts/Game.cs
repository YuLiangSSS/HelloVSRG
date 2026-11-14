using Godot;

using System;
using System.IO;

using HelloVSRG.Core;
using HelloVSRG.Screens;
using HelloVSRG.UI;

namespace HelloVSRG;

/// <summary>根节点：切换界面、全局拖拽导入、右上角通知。</summary>
public sealed partial class Game : Control
{
    public static Game? Instance { get; private set; }

    private Screen? _current;
    private NotificationCenter _notifications = null!;

    public override void _Ready()
    {
        Instance = this;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // 先确保数据目录存在，再读设置、建主题
        AppPaths.EnsureDataDirectories();

        // 先读设置再建主题：语言决定了界面文案
        Settings.ApplyOnStartup();
        JudgeSets.Load();
        Theme = Ui.BuildTheme();
        RenderingServer.SetDefaultClearColor(Ui.Bg);

        // 显式设置窗口标题，去掉编辑器版引擎自动追加的 "(DEBUG)" 后缀。
        // 那个后缀是引擎构建类型的标识（编辑器版 = debug），跟 C# 的 Debug/Release
        // 配置无关，但容易让人误以为游戏跑的是 Debug 版。
        GetWindow().Title = "HelloVSRG";

        // 通知层要盖在所有界面之上
        var layer = new CanvasLayer { Layer = 10 };
        AddChild(layer);
        _notifications = new NotificationCenter();
        layer.AddChild(_notifications);

        // UI 音效（按钮点击等），走 Sfx 总线
        UiSounds.Init(this);

        GetWindow().FilesDropped += OnFilesDropped;

        ShowMainMenu();
    }

    public override void _ExitTree()
    {
        // 退出时兜底存一次设置，避免最后几步改动没落盘
        Settings.FlushOnExit();
        KeyBindings.Save();

        GetWindow().FilesDropped -= OnFilesDropped;
        if (Instance == this) Instance = null;
    }

    private Screen Swap(Screen next)
    {
        if (_current != null)
        {
            RemoveChild(_current);
            _current.QueueFree();
        }

        _current = next;
        next.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(next);
        return next;
    }

    public void ShowMainMenu() => Swap(new MainMenuScreen());

    public void ShowSongSelect() => Swap(new SongSelectScreen());

    public void ShowLibrary() => Swap(new LibraryScreen());

    public void ShowGuide() => Swap(new GuideScreen());

    /// <summary>打开判定集编辑器；onBack 决定返回时回到哪一屏。</summary>
    public void ShowJudgeEditor(Action? onBack)
        => Swap(new JudgeEditorScreen { OnBack = onBack ?? ShowMainMenu });

    /// <summary>打开 HUD 编辑器；onBack 决定返回时回到哪一屏。</summary>
    public void ShowHudEditor(Action? onBack)
        => Swap(new HudEditorScreen { OnBack = onBack ?? ShowMainMenu });

    /// <summary>打开全谱预览覆盖页。</summary>
    public void ShowChartPreview(ChartInfo chart, Action? onBack)
    {
        var screen = new ChartPreviewScreen { OnBack = onBack ?? ShowSongSelect };
        screen.Setup(chart);
        Swap(screen);
    }

    /// <summary>打开轨道配色编辑。</summary>
    public void ShowColorEditor(Action? onBack)
        => Swap(new ColorEditorScreen { OnBack = onBack ?? ShowSongSelect });

    /// <summary>打开皮肤编辑器；onBack 决定返回时回到哪一屏。</summary>
    public void ShowSkinEditor(Action? onBack)
        => Swap(new SkinEditorScreen { OnBack = onBack ?? ShowSongSelect });

    /// <summary>打开设置；onBack 决定返回时回到哪一屏。</summary>
    public void ShowSettings(Action? onBack)
        => Swap(new SettingsScreen { OnBack = onBack ?? ShowMainMenu });

    /// <summary>弹出右上角通知。</summary>
    public void Notify(string message, string kind = "info")
        => _notifications?.Notify(message, kind);

    public void StartPlay(ChartInfo chart)
    {
        if (chart.Notes.Length == 0)
        {
            GD.PushWarning($"谱面没有音符，无法开始：{chart.ChartPath}");
            ShowSongSelect();
            return;
        }

        var play = new PlayScreen();
        play.Setup(chart);
        Swap(play);
    }

    /// <summary>
    /// 进入自动回放模式：观看谱面，输入无效，判定按当前判定集自动计算。
    /// </summary>
    /// <param name="chart">要回放的谱面</param>
    /// <param name="startMs">起始时间（毫秒）——选歌界面预览到的位置</param>
    public void StartAutoplay(ChartInfo chart, double startMs)
    {
        if (chart.Notes.Length == 0)
        {
            GD.PushWarning($"谱面没有音符，无法回放：{chart.ChartPath}");
            ShowSongSelect();
            return;
        }

        var autoplay = new Play.Autoplay(chart, JudgeSets.Resolve(chart.OverallDifficulty),
            Math.Clamp(chart.KeyCount, 1, 18));
        autoplay.Seek(startMs);
        autoplay.Playing = true;

        var play = new PlayScreen();
        play.Setup(chart, autoplay);
        Swap(play);
    }

    /// <summary>任何界面拖入 .osz / .osk 都走这里。</summary>
    private void OnFilesDropped(string[] paths)
    {
        bool any = false;
        foreach (var path in paths)
        {
            if (LibraryScreen.IsSupported(path)) { any = true; break; }
        }

        if (!any)
        {
            Notify(Ui.T("notify.nothing"), "error");
            return;
        }

        // 游玩中不打断，只提示
        if (_current is PlayScreen)
        {
            Notify(Ui.T("notify.playBlocked"), "error");
            return;
        }

        if (_current is LibraryScreen library) library.ImportDropped(paths);
        else ((LibraryScreen)Swap(new LibraryScreen())).ImportDropped(paths);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // F11 切换全屏，不管在哪一屏都可用
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.F11)
        {
            Settings.SetFullscreen(!Settings.Fullscreen);

            // 设置页开着的话刷新一下控件状态（保留原来的返回目标）
            if (_current is SettingsScreen settings) ShowSettings(settings.OnBack);
            AcceptEvent();
        }
    }
}
