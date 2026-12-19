using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using HelloVSRG.App;
using HelloVSRG.Core;
using HelloVSRG.Screens;
using HelloVSRG.UI;

namespace HelloVSRG;

/// <summary>根节点：切换界面、全局拖拽导入、右上角通知。</summary>
public sealed partial class Game : Control
{
    public static Game? Instance { get; private set; }

    private Screen? _current;

    /// <summary>暂停菜单打开设置/皮肤编辑时被保留的游玩界面（同一个实例，返回后原样继续）。</summary>
    private PlayScreen? _pausedPlayBack;
    private int _pausedHistoryCount;

    private ScreenTransitionOverlay _transitionOverlay = null!;

    private bool _transitioning;
    private bool _quitting;
    private bool _quitRequestedDuringTransition;
    private Screen? _pendingScreen;
    private bool _pendingScreenPushHistory;

    /// <summary>
    /// 导航栈：记录来路，供各页面的「返回」使用。
    /// 之前每处返回都写死跳主页/选歌，导致「选歌→曲库→返回」会跳回主页。
    /// </summary>
    private readonly List<Type> _history = new();

    private NotificationCenter _notifications = null!;

    /// <summary>启动时曲库预热任务：后台扫描 + 难度库快照，界面和启动音乐都等它。</summary>
    private Task _libraryWarmup = Task.CompletedTask;

    /// <summary>全局音乐播放器（常驻，换界面不断）。</summary>
    public MusicManager Music { get; private set; } = null!;

    /// <summary>启动时是否仍在准备曲库（主菜单用它显示加载中，而不是空曲库）。</summary>
    public bool LibraryWarmupPending => !SongLibraryCache.IsReady;

    /// <summary>全局通知中心（右上角通知按钮 / 历史）。</summary>
    public NotificationCenter Notifications => _notifications;

    /// <summary>当前游戏窗口是否获得焦点，用于决定音乐是否进入失焦衰减。</summary>
    private bool _applicationFocused = true;

    /// <summary>Alt+滚轮调音量时弹出的覆盖层。</summary>
    private VolumeOverlay _volumeOverlay = null!;

    /// <summary>F1 弹出的快捷键速查浮层。</summary>
    private HelpOverlay _helpOverlay = null!;

    public override void _Ready()
    {
        Instance = this;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // 先确保数据目录存在，再读设置、建主题
        AppPaths.EnsureDataDirectories();
        // 歌曲文件夹注册表要在任何一次 ChartLibrary.Scan() 之前载入（启动音乐就会扫曲库）
        SongFolders.Load();
        // 全库难度/PP 预计算缓存放到游戏目录，启动时直接载入，选歌列表无需等待点击计算
        ChartDifficulty.LoadPersistentCache();
        // 大曲库（尤其 1GB+ 的 lazer realm）在后台预热，主菜单/选歌页先保持可响应。
        // 先启动 lazer 读取；选歌曲库快照在下方设置载入后启动，避免用默认设置去匹配难度缓存。
        _libraryWarmup = LazerLibrary.WarmupRegisteredAsync();

        // 先读设置再建主题：语言决定了界面文案
        Settings.ApplyOnStartup();

        // 皮肤目录也提前在后台扫一遍；之后 Settings.ResolveSkin / 下拉框直接读缓存。
        _ = SkinLibrary.WarmupAsync();

        // 扫描结果由 SongLibraryCache 统一持有：选歌界面与启动音乐共用同一份快照，
        // 切界面不再重复扫盘；难度 SQLite 也只加载这一次。
        _libraryWarmup = SongLibraryCache.WarmupAsync();

        // 节奏游戏对输入时序敏感：不按帧合并输入事件，保证同一帧内的多次按键也能按原始顺序到达。
        Input.UseAccumulatedInput = false;

        // 节奏游戏对主线程停顿极敏感：尽量把 .NET 的完整 GC 压到后台，
        // 减少游玩中途出现 20~50ms 的不可控卡顿。
        try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; }
        catch { /* 非工作站 GC 配置下可能不支持 */ }
        // 界面缩放：在 BuildTheme 之前生效，所有字号/内边距按它换算
        Ui.SetScale(Settings.UiScale);
        JudgeSets.Load();
        ScoreStore.Load();
        Theme = Ui.BuildTheme();
        RenderingServer.SetDefaultClearColor(Ui.Bg);

        // 显式设置窗口标题，去掉编辑器版引擎自动追加的 "(DEBUG)" 后缀。
        GetWindow().Title = "HelloVSRG";

        // 通知层要盖在所有界面之上
        var layer = new CanvasLayer { Layer = 10 };
        AddChild(layer);
        _notifications = new NotificationCenter();
        layer.AddChild(_notifications);

        // 音量覆盖层要盖在通知之上，单独开一层
        var volumeLayer = new CanvasLayer { Layer = 20 };
        AddChild(volumeLayer);
        _volumeOverlay = new VolumeOverlay();
        volumeLayer.AddChild(_volumeOverlay);

        // F1 快捷键速查浮层：盖在最上层
        var helpLayer = new CanvasLayer { Layer = 30 };
        AddChild(helpLayer);
        _helpOverlay = new HelpOverlay();
        helpLayer.AddChild(_helpOverlay);

        // 页面切换和退出共用的转场层，必须高于所有页面与全局浮层。
        var transitionLayer = new CanvasLayer { Layer = 100 };
        AddChild(transitionLayer);
        _transitionOverlay = new ScreenTransitionOverlay();
        transitionLayer.AddChild(_transitionOverlay);

        // 系统关闭按钮也走统一退出动画。
        GetTree().AutoAcceptQuit = false;
        GetWindow().CloseRequested += OnWindowCloseRequested;

        // UI 音效（按钮点击等），走 Sfx 总线
        UiSounds.Init(this);

        // 全局音乐播放器：常驻，跨界面不断
        Music = new MusicManager();
        AddChild(Music);
        Music.Init();

        // 窗口焦点在 _Ready 阶段还没稳定，真正的焦点状态要等一帧再读取。
        // 否则批量脚本启动时会误判为失焦，把启动音乐永久静音。
        GetWindow().FilesDropped += OnFilesDropped;

        ShowMainMenu();

        CallDeferred(nameof(InitializeWindowFocus));
        // 启动播放：随机播放，或继续上次的歌（从预览点开始）
        CallDeferred(nameof(StartLaunchMusic));
        // 自动接上上次没算完的难度库（即使上次点了停止/直接关游戏）
        CallDeferred(nameof(StartDifficultyResume));
    }

    private async void StartDifficultyResume()
    {
        try { await _libraryWarmup; }
        catch (Exception e) { GD.PushWarning($"启动曲库预热失败: {e.Message}"); }
        if (!IsInstanceValid(this)) return;
        DifficultyPrefillService.ScheduleStartupResume();
    }

    /// <summary>
    /// 启动后主动把游戏窗口拉到前台并同步真实的焦点状态。
    /// Windows 从 run.bat / 终端启动时，_Ready 里查询焦点经常还是 false，
    /// 而随后的 FocusIn 通知又可能早于节点初始化，导致音乐一直按失焦静音。
    /// </summary>
    private void InitializeWindowFocus()
    {
        var window = GetWindow();
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowMoveToForeground(window.GetWindowId());
            window.GrabFocus();
        }

        _applicationFocused = DisplayServer.GetName() == "headless"
            || DisplayServer.WindowIsFocused(window.GetWindowId());
        Music.SetApplicationFocused(_applicationFocused);
    }

    /// <summary>按设置决定启动时是否/如何播放音乐；必须等曲库预热完成。</summary>
    private async void StartLaunchMusic()
    {
        bool waitedForLibrary = !_libraryWarmup.IsCompleted;
        try { await _libraryWarmup; }
        catch (Exception e) { GD.PushWarning($"启动曲库预热失败: {e.Message}"); }
        if (!IsInstanceValid(this) || Music == null) return;

        // 直接用预热好的快照；不在这里重新 Scan，否则大曲库会卡主线程。
        var snapshot = SongLibraryCache.TryGetSnapshot();
        var library = snapshot != null
            ? LibraryVisibility.FilterForSelection(snapshot)
            : new List<SongSet>();
        Music.SetLibrary(library);

        if (Settings.PlayOnLaunch == Settings.PlayOnLaunchMode.Random)
        {
            if (!Music.PlayRandom() && library.Count > 0) Music.Play(library[0], -1);
        }
        else
        {
            // 继续上次；没有记录则随机一封
            if (!Music.ResumeLast() && library.Count > 0)
                Music.PlayRandom();
        }

        // 主菜单已在预热前构建，曲库稳定后重建一次，刷新 LIB/谱面数/Now Playing。
        if (waitedForLibrary && _current is MainMenuScreen)
            ShowMainMenu();
    }

    public override void _ExitTree()
    {
        _pendingScreen?.Free();
        _pendingScreen = null;

        // 先停掉常驻音乐播放器，释放 AudioStreamPlayback，避免退出时残留音频对象
        Music?.Stop();

        // 恢复为进程启动前的调度状态，避免把高优先级/1ms 计时器留在别的程序里。
        WindowsPerformance.Shutdown();

        // 退出时兜底存一次设置，避免最后几步改动没落盘
        SongSelectScreen.PersistSessionStateOnExit();
        Settings.FlushOnExit();
        KeyBindings.Save();
        ScoreStore.Save();
        StatsStore.Flush();
        ChartDifficulty.SavePersistentCache();
        ChartLibrary.ClearResourceCaches();
        SkinLibrary.ClearCaches();
        GameLog.Shutdown();

        GetWindow().FilesDropped -= OnFilesDropped;
        GetWindow().CloseRequested -= OnWindowCloseRequested;
        if (Instance == this) Instance = null;
    }

    /// <summary>窗口焦点变化：交给音乐管理器做平滑的失焦衰减/恢复。</summary>
    public override void _Notification(int what)
    {
        switch (what)
        {
            case (int)NotificationApplicationFocusIn:
                _applicationFocused = true;
                Music?.SetApplicationFocused(true);
                break;

            case (int)NotificationApplicationFocusOut:
                _applicationFocused = false;
                Music?.SetApplicationFocused(false);
                break;
        }
    }

    // ---------- 导航 ----------

    /// <summary>切换界面；pushHistory = true 时把当前页记进返回栈。</summary>
    private Screen Swap(Screen next, bool pushHistory = false)
    {
        if (_quitting || _quitRequestedDuringTransition)
        {
            next.Free();
            return _current ?? next;
        }

        if (_transitioning)
        {
            // 页面仍被遮罩盖住时，只保留最后一个导航目标。
            _pendingScreen?.Free();
            _pendingScreen = next;
            _pendingScreenPushHistory = pushHistory;
            return next;
        }

        if (_current == null || !Settings.ScreenTransitionsEnabled)
            return SwapImmediate(next, pushHistory);

        _transitioning = true;
        _ = TransitionSwapAsync(next, pushHistory);
        return next;
    }

    private async Task TransitionSwapAsync(Screen next, bool pushHistory)
    {
        string style = TransitionStyle();
        await _transitionOverlay.CoverAsync(style, Settings.LowPerformanceMode);

        if (!IsInsideTree() || _quitting)
        {
            _transitioning = false;
            next.Free();
            _pendingScreen?.Free();
            _pendingScreen = null;
            return;
        }

        if (_quitRequestedDuringTransition)
        {
            next.Free();
            await _transitionOverlay.RevealAsync(style, Settings.LowPerformanceMode);
            _transitioning = false;
            _quitRequestedDuringTransition = false;
            QuitWithTransition();
            return;
        }

        if (_pendingScreen != null)
        {
            next.Free();
            next = _pendingScreen;
            pushHistory = _pendingScreenPushHistory;
            _pendingScreen = null;
        }

        SwapImmediate(next, pushHistory);
        await _transitionOverlay.RevealAsync(style, Settings.LowPerformanceMode);
        _transitioning = false;

        if (_quitting)
        {
            _pendingScreen?.Free();
            _pendingScreen = null;
            return;
        }

        if (_quitRequestedDuringTransition)
        {
            _quitRequestedDuringTransition = false;
            QuitWithTransition();
            return;
        }

        if (_pendingScreen != null)
        {
            var pending = _pendingScreen;
            bool pushHistoryForPending = _pendingScreenPushHistory;
            _pendingScreen = null;
            Swap(pending, pushHistoryForPending);
        }
    }

    private Screen SwapImmediate(Screen next, bool pushHistory)
    {
        // 游玩时把后台难度预计算降速，优先保证判定/渲染
        ChartDifficulty.BackgroundLowPriority = next is PlayScreen;

        // 游玩时临时提高采样帧率并切独占全屏，离开游玩恢复设置页的显示/帧率选项。
        if (_current is PlayScreen && next is not PlayScreen)
        {
            Settings.RestorePlayFrameRate();
            Settings.RestorePlayDisplayMode();
        }
        if (next is PlayScreen)
        {
            Settings.ApplyPlayDisplayMode();
            Settings.ApplyPlayFrameRate();
        }

        // 音乐与界面切换协调：
        // 全局音乐常驻播放，切任何界面都继续放，不因离开选歌/回主菜单而暂停或重启——
        // 只有进入游玩界面才停（游玩自带音轨）。
        if (next is PlayScreen)
        {
            Music?.Stop();
            if (Music != null) Music.PreviewMode = false;
        }
        else if (_current is SongSelectScreen && next is not SongSelectScreen
                 && next is not ChartPreviewScreen)
        {
            // 离开选歌但音乐还在放：切到「全局播放」语境，之后播完按全局切歌方式（从头）切歌。
            // 谱面预览只是选歌的临时查看页，应继承选歌界面的预览循环语境，不能在这里改掉。
            if (Music != null) Music.PreviewMode = false;
        }

        if (_current != null)
        {
            if (pushHistory) _history.Add(_current.GetType());

            RemoveChild(_current);
            _current.QueueFree();
        }

        _current = next;
        next.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(next);
        return next;
    }

    private static string TransitionStyle()
        => Settings.LowPerformanceMode ? "fade" : Settings.ScreenTransitionStyle;

    private void OnWindowCloseRequested() => QuitWithTransition();

    /// <summary>用当前选定的转场效果退出到桌面。</summary>
    public void QuitWithTransition()
    {
        if (_quitting) return;
        if (_transitioning)
        {
            _quitRequestedDuringTransition = true;
            return;
        }

        if (!Settings.ScreenTransitionsEnabled || DisplayServer.GetName() == "headless")
        {
            _quitting = true;
            _pendingScreen?.Free();
            _pendingScreen = null;
            GetTree().Quit();
            return;
        }

        _quitting = true;
        _pendingScreen?.Free();
        _pendingScreen = null;
        _ = TransitionQuitAsync();
    }

    private async Task TransitionQuitAsync()
    {
        string style = TransitionStyle();
        await _transitionOverlay.CoverAsync(style, Settings.LowPerformanceMode);
        if (!IsInsideTree()) return;

        // 遮罩盖满后隐藏应用内容，再淡出到主题背景色后退出。
        // 不再开启 per-pixel transparency：透明交换链会强制 Windows 走 DWM 合成，
        // 在副屏有动图/视频时正是帧时间尖刺的重要来源。
        if (_current != null) _current.Visible = false;
        if (_notifications != null) _notifications.Visible = false;
        if (_volumeOverlay != null) _volumeOverlay.Visible = false;
        if (_helpOverlay != null) _helpOverlay.Visible = false;

        await _transitionOverlay.RevealAsync(style, Settings.LowPerformanceMode);
        if (IsInsideTree()) GetTree().Quit();
    }

    /// <summary>
    /// 回到上一页。栈空时退回主菜单。
    /// 用类型重建页面（页面不保存输入状态，重建最省事且不会持有失效引用）。
    /// </summary>
    public void GoBack()
    {
        if (_pausedPlayBack != null)
        {
            ReturnToPausedPlay();
            return;
        }

        if (_history.Count == 0)
        {
            ShowMainMenu();
            return;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);

        // 重建上一页时不把它再压栈
        var screen = CreateScreen(previous);
        if (screen == null)
        {
            ShowMainMenu();
            return;
        }

        Swap(screen);
    }

    private static Screen? CreateScreen(Type type) => ScreenCatalog.Create(type);

    /// <summary>清空返回栈（回主菜单时用）。</summary>
    private void ResetHistory() => _history.Clear();

    public void ShowMainMenu()
    {
        ResetHistory();
        Swap(new MainMenuScreen());
    }

    public void ShowSongSelect(string? jumpFolderPath = null)
    {
        var screen = new SongSelectScreen();
        if (!string.IsNullOrWhiteSpace(jumpFolderPath)) screen.InitialJumpFolder = jumpFolderPath;
        Swap(screen, pushHistory: true);
    }

    /// <summary>从通知的「跳转」按钮跳到选歌界面并选中指定歌曲文件夹。</summary>
    public void JumpToSongFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        if (_current is SongSelectScreen current)
        {
            current.JumpToSongFolder(folderPath);
            return;
        }
        ShowSongSelect(folderPath);
    }

    /// <summary>听歌模式（音乐播放器 + 可视化）。</summary>
    public void ShowListening() => Swap(new ListeningScreen(), pushHistory: true);

    public void ShowLibrary() => Swap(new LibraryScreen(), pushHistory: true);

    public void ShowGuide() => Swap(new GuideScreen(), pushHistory: true);

    public void ShowStats() => Swap(new StatsScreen(), pushHistory: true);

    public void ShowKeyStats() => Swap(new KeyStatsScreen(), pushHistory: true);

    /// <summary>打开判定集编辑器。chart 用于按当前选中歌曲的 BPM 预览判定窗口。</summary>
    public void ShowJudgeEditor(Action? onBack = null, ChartInfo? chart = null)
        => Swap(new JudgeEditorScreen { OnBack = onBack ?? GoBack, Chart = chart }, pushHistory: true);

    /// <summary>打开延迟校准向导。</summary>
    public void ShowCalibration()
        => Swap(new CalibrationScreen(), pushHistory: true);

    /// <summary>打开 HUD 编辑器。</summary>
    public void ShowHudEditor(Action? onBack = null)
        => Swap(new HudEditorScreen { OnBack = onBack ?? GoBack }, pushHistory: true);

    /// <summary>
    /// 打开全谱预览覆盖页。onPracticeRange 非空时，预览页可以在选中的时间区间上直接开始练习。
    /// </summary>
    public void ShowChartPreview(ChartInfo chart, Action<double, double, bool, GameMods>? onPracticeRange = null,
        Action? onBack = null, bool openPracticeMode = false, GameMods? mods = null)
    {
        var screen = new ChartPreviewScreen
        {
            OnBack = onBack ?? GoBack,
            OnPracticeRange = onPracticeRange,
            OpenInPracticeMode = openPracticeMode,
        };
        screen.Setup(chart, mods);
        Swap(screen, pushHistory: true);
    }

    /// <summary>打开谱面技巧分析（雷达 + 评分）。</summary>
    public void ShowChartAnalysis(ChartInfo chart, GameMods? mods = null)
    {
        var screen = new ChartAnalysisScreen();
        screen.Setup(chart, mods ?? Settings.CurrentMods());
        Swap(screen, pushHistory: true);
    }

    /// <summary>打开轨道配色编辑。</summary>
    public void ShowColorEditor(Action? onBack = null)
        => Swap(new ColorEditorScreen { OnBack = onBack ?? GoBack }, pushHistory: true);

    /// <summary>打开皮肤编辑器（合并进 HUD 编辑器，默认落在皮肤页）。</summary>
    public void ShowSkinEditor(Action? onBack = null)
        => Swap(new HudEditorScreen
        {
            OnBack = onBack ?? GoBack,
            StartOnSkinPage = true,
        }, pushHistory: true);

    /// <summary>打开设置。</summary>
    public void ShowSettings(Action? onBack = null)
    {
        var currentSettings = _current as SettingsScreen;
        var screen = currentSettings?.CreateRefresh()
            ?? new SettingsScreen { OnBack = onBack ?? GoBack };
        if (onBack != null) screen.OnBack = onBack;
        Swap(screen, pushHistory: currentSettings == null);
    }

    // ---------- 暂停菜单 → 设置 / 皮肤编辑（保留暂停中的 PlayScreen） ----------

    /// <summary>
    /// 暂停菜单 → 设置：不销毁当前游玩界面（同一个 PlayScreen 实例原样保留），
    /// 返回时回到原来的暂停画面，可以接着玩。
    /// </summary>
    public void ShowSettingsFromPause(PlayScreen play)
    {
        if (!ReferenceEquals(_current, play) || _pausedPlayBack != null) return;

        _pausedPlayBack = play;
        _pausedHistoryCount = _history.Count;
        play.SuspendForOverlay();
        play.Visible = false;

        ChartDifficulty.BackgroundLowPriority = false;
        Settings.RestorePlayFrameRate();
        Settings.RestorePlayDisplayMode();

        var screen = new SettingsScreen { OnBack = ReturnToPausedPlay };
        _current = screen;
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(screen);
    }

    /// <summary>
    /// 暂停菜单 → 皮肤编辑：把当前暂停的 PlayScreen 原样交给 HUD/皮肤编辑器当预览。
    /// 编辑期间 PlayScreen 处于冻结状态（不处理输入、不推进时间、不播音），返回后接回原暂停界面。
    /// </summary>
    public void ShowSkinEditorFromPause(PlayScreen play)
    {
        if (!ReferenceEquals(_current, play) || _pausedPlayBack != null) return;

        _pausedPlayBack = play;
        _pausedHistoryCount = _history.Count;
        play.SuspendForOverlay();

        ChartDifficulty.BackgroundLowPriority = false;
        Settings.RestorePlayFrameRate();
        Settings.RestorePlayDisplayMode();

        // 移到编辑器之前先摘下来：编辑器 Build 时会把同一个实例装进右侧预览容器。
        RemoveChild(play);
        var screen = new HudEditorScreen
        {
            StartOnSkinPage = true,
            PausedPreview = play,
            OnBack = ReturnToPausedPlay,
        };
        _current = screen;
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(screen);
    }

    /// <summary>从暂停菜单打开的设置 / 皮肤编辑返回：接回同一个 PlayScreen 实例（仍停在暂停界面）。</summary>
    public void ReturnToPausedPlay()
    {
        var play = _pausedPlayBack;
        if (play == null) return;
        _pausedPlayBack = null;
        // 《设置》里可能又进过别的子页（配色编辑等），那些导航栈记录不带到回到游玩之后。
        if (_history.Count > _pausedHistoryCount)
            _history.RemoveRange(_pausedHistoryCount, _history.Count - _pausedHistoryCount);

        if (_current is HudEditorScreen editor) editor.ReleasePausedPreview();

        if (_current != null)
        {
            RemoveChild(_current);
            _current.QueueFree();
        }

        _current = play;
        if (play.GetParent() != this) AddChild(play);
        play.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        ChartDifficulty.BackgroundLowPriority = true;
        Music?.Stop();
        if (Music != null) Music.PreviewMode = false;
        Settings.ApplyPlayDisplayMode();
        Settings.ApplyPlayFrameRate();

        play.ResumeFromOverlay();
        play.RefreshSettingsAfterOverlay();
    }

    /// <summary>重建设置主题（字体/配色变化后应用到整棵树）。</summary>
    public void ApplyTheme() => Theme = Ui.BuildTheme();

    /// <summary>弹出右上角通知。</summary>
    public int Notify(string message, string kind = "info", double life = 4.0)
        => _notifications?.Notify(message, kind, life) ?? 0;

    /// <summary>给通知挂一个动作按钮（例如「跳转」）。</summary>
    public void AttachNotificationAction(int id, string label, Action action)
        => _notifications?.AttachAction(id, label, action);

    /// <summary>给通知挂子通知列表（通知历史里鼠标悬浮时展开）。</summary>
    public void AttachNotificationChildren(int id, IReadOnlyList<NotificationChild> children)
        => _notifications?.AttachChildren(id, children);

    /// <summary>给一条导入类通知挂子通知列表与「跳转」按钮。</summary>
    public void AttachImportNotification(int id, IReadOnlyList<ImportedSongInfo> imported)
    {
        if (id <= 0 || imported.Count == 0) return;

        var children = new List<NotificationChild>(imported.Count);
        foreach (var song in imported)
        {
            string path = song.FolderPath;
            children.Add(new NotificationChild
            {
                Text = Ui.T("notify.importChild", song.DisplayName, song.Charts),
                ActionLabel = Ui.T("notify.jump"),
                Action = () => JumpToSongFolder(path),
            });
        }
        _notifications?.AttachChildren(id, children);
        _notifications?.AttachAction(id, Ui.T("notify.jump"),
            () => JumpToSongFolder(imported[0].FolderPath));
    }

    /// <summary>打开 F1 快捷键速查浮层。</summary>
    public void ShowHelp() => _helpOverlay?.Open();

    /// <summary>开始一条带进度条的常驻通知，返回句柄。onCancel 非空时显示「停止」按钮。</summary>
    public int BeginProgress(string message, string kind = "info", Action? onCancel = null)
        => _notifications?.BeginProgress(message, kind, onCancel) ?? 0;

    /// <summary>更新进度通知。比例 &lt; 0 表示不确定进度。</summary>
    public void UpdateProgress(int id, float ratio, string? detail = null, string? message = null)
        => _notifications?.UpdateProgress(id, ratio, detail, message);

    /// <summary>结束进度通知，换成结果提示。</summary>
    public void FinishProgress(int id, string message, string kind = "success", double life = 5.0)
        => _notifications?.FinishProgress(id, message, kind, life);

    public void StartPlay(ChartInfo chart, GameMods? mods = null, PracticeSettings? practice = null)
    {
        // 空谱面容错：解析不出音符（格式千奇百怪 / 文件损坏）就留在原地并提示，
        // 不强行换屏（在选歌界面时不要重建整个界面）。
        if (chart.Notes.Length == 0)
        {
            GD.PushWarning($"谱面没有音符，无法开始：{chart.ChartPath}");
            Notify(Ui.T("notify.emptyChart"), "error");
            if (_current is not SongSelectScreen) ShowSongSelect();
            return;
        }

        var play = new PlayScreen();
        var effectiveMods = mods ?? Settings.CurrentMods();
        // 故障 Mod：进游玩前先截一张当前界面（通常是选歌），供游玩中打方块
        if (effectiveMods.IsActive("glitch")) GlitchSnapshot.Capture(GetViewport());
        play.Setup(chart, null, effectiveMods, practice);
        Swap(play);
    }

    /// <summary>进入自动回放模式：观谱面，输入无效，判定按当前判定集自动计算。</summary>
    public void StartAutoplay(ChartInfo chart, double startMs, GameMods? mods = null)
    {
        if (chart.Notes.Length == 0)
        {
            GD.PushWarning($"谱面没有音符，无法回放：{chart.ChartPath}");
            Notify(Ui.T("notify.emptyChart"), "error");
            if (_current is not SongSelectScreen) ShowSongSelect();
            return;
        }

        var effective = (mods ?? Settings.CurrentMods()).Clone();
        effective.Autoplay = true;
        effective.FreezeRandomSeeds();
        if (effective.IsActive("glitch")) GlitchSnapshot.Capture(GetViewport());

        // 先算一次转谱结果，让 Autoplay 与 PlayScreen 使用同一份音符（避免随机 Mod 两次结果不同）
        var previewNotes = effective.Apply(chart, chart.Notes, out int previewKeys);

        var autoplay = new Play.Autoplay(chart, JudgeSets.Resolve(chart.OverallDifficulty),
            Mathf.Clamp(previewKeys, 1, 18), previewNotes);
        autoplay.Seek(startMs);
        autoplay.Playing = true;

        var play = new PlayScreen();
        play.Setup(chart, autoplay, effective, null, previewNotes, previewKeys);
        Swap(play);
    }

    /// <summary>打开独立结算页面。onBack 指定返回目标（为空则回选歌）。</summary>
    public void ShowResult(ChartInfo chart, ScoreRecord record, ScoreRecord? previousBest, bool isNewBest, Action? onBack = null)
    {
        var screen = new ResultScreen { OnBack = onBack };
        screen.Setup(chart, record, previousBest, isNewBest);
        // 结算页「返回」回到打开前的界面（默认选歌）
        Swap(screen);
    }

    /// <summary>播放一份保存的自动回放（重放玩家输入）。</summary>
    public void ShowReplay(ChartInfo chart, ReplayData replay)
    {
        if (chart.Notes.Length == 0) { ShowSongSelect(); return; }
        var play = new PlayScreen();
        play.SetupReplay(chart, replay);
        Swap(play);
    }

    // ---------- 拖拽导入 ----------

    /// <summary>是否正在后台导入（避免重复触发）。</summary>
    private bool _importing;

    /// <summary>
    /// 任何界面拖入 .osz / .osk 都走这里。
    /// 不再跳转到曲库页，改为后台导入 + 右上角通知，玩家当前在做的事不被打断。
    /// </summary>
    private async void OnFilesDropped(string[] paths)
    {
        var targets = new List<string>();
        foreach (var path in paths)
        {
            if (LibraryScreen.IsSupported(path) && File.Exists(path)) targets.Add(path);
        }

        if (targets.Count == 0)
        {
            Notify(Ui.T("notify.nothing"), "error");
            return;
        }

        // 游玩中不打断
        if (_current is PlayScreen)
        {
            Notify(Ui.T("notify.playBlocked"), "error");
            return;
        }

        if (_importing)
        {
            Notify(Ui.T("notify.importBusy"), "info");
            return;
        }

        _importing = true;

        // 进度条常驻通知：总进度按文件数摊，单个文件内部的进度用回调顶替这一份额度
        int total = targets.Count;
        int progressId = BeginProgress(
            total > 1 ? Ui.T("notify.importTitle", 0, total) : Ui.T("notify.importTitleOne"));

        int songs = 0, charts = 0, skins = 0;
        var failures = new List<string>();
        var importedSongs = new List<ImportedSongInfo>();

        for (int i = 0; i < total; i++)
        {
            var target = targets[i];
            string name = Path.GetFileName(target);
            string ext = Path.GetExtension(target).ToLowerInvariant();
            string headline = total > 1 ? Ui.T("notify.importTitle", i + 1, total) : Ui.T("notify.importTitleOne");

            // 文件内进度映射到 [i, i+1) 这一段；明细文字由导入器给出（已含文件名）
            int index = i;
            void OnFileProgress(float ratio, string detail)
            {
                if (ratio < 0)
                {
                    UpdateProgress(progressId, -1f, detail, headline);
                    return;
                }

                float overall = (index + Mathf.Clamp(ratio, 0, 1)) / total;
                UpdateProgress(progressId, overall, detail, headline);
            }

            try
            {
                if (ext == ".osk")
                {
                    UpdateProgress(progressId, i / (float)total,
                        Loc.T("import.unpacking", name), headline);

                    var result = await Task.Run(() => SkinLibrary.ImportOsk(target));
                    if (result.Ok) skins++;
                    else failures.Add(name);
                }
                else
                {
                    var summary = await OszImporter.ImportWithSettingsAsync(target, OnFileProgress);
                    songs += summary.Songs;
                    charts += summary.Charts;
                    importedSongs.AddRange(summary.Imported);
                    if (summary.Songs == 0) failures.Add(name);
                }
            }
            catch (Exception e)
            {
                GD.PushWarning($"导入失败 {target}: {e.Message}");
                failures.Add(name);
            }

            UpdateProgress(progressId, (i + 1) / (float)total, name, headline);
        }

        _importing = false;

        // 导入改变了曲库：清扫描缓存与选歌快照，返回选歌/主菜单时能看到新歌；
        // 设置开启时广播「导入完成」，选歌界面当场重扫（不用回主页再进）
        ChartLibrary.InvalidateCache();
        SongLibraryCache.Invalidate();
        if (Settings.ImportAutoRefresh) ChartLibrary.NotifyImported();
        DifficultyPrefillService.ScheduleImportedWarmup();

        // 完成通知：把进度条换成一句话结果
        if (failures.Count == 0)
        {
            FinishProgress(progressId,
                Ui.T("notify.importDone", songs, charts, skins), "success", 5.0);
        }
        else
        {
            FinishProgress(progressId,
                Ui.T("notify.importDoneWithErrors", songs, charts, skins, failures.Count), "error", 6.0);
        }
        AttachImportNotification(progressId, importedSongs);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_transitioning || _quitting) return;

        if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            // 全局通知卡片覆盖层（默认 F2，可在设置里改）
            if (KeyBindings.Matches(key, BindAction.ToggleNotifications))
            {
                _notifications.Toggle();
                AcceptEvent();
                return;
            }

            // 快捷键速查浮层（默认 F1，可在设置里改；游玩中不弹出，避免干扰）
            if (KeyBindings.Matches(key, BindAction.ToggleHelp))
            {
                if (_current is PlayScreen)
                {
                    Notify(Ui.T("help.inPlay"), "info", 2.0);
                }
                else if (_helpOverlay.IsOpen) _helpOverlay.Close();
                else _helpOverlay.Open();
                AcceptEvent();
                return;
            }

            // 全屏切换（默认 F11，可在设置里改）
            if (KeyBindings.Matches(key, BindAction.ToggleFullscreen))
            {
                Settings.SetFullscreen(!Settings.Fullscreen);

                // 游玩中按 F11 重新进全屏时，继续保持独占全屏这条低干扰呈现路径。
                if (_current is PlayScreen && Settings.Fullscreen)
                    Settings.ApplyPlayDisplayMode();

                // 设置页开着的话刷新一下控件状态（保留原来的返回目标）
                if (_current is SettingsScreen settings) ShowSettings(settings.OnBack);
                AcceptEvent();
            }
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_transitioning || _quitting)
            GetViewport().SetInputAsHandled();
    }

    /// <summary>
    /// 全局输入：Alt + 鼠标滚轮调整主音量，任何界面都可用。
    /// 用 _Input 而不是 _UnhandledInput，保证即使滚轮在 ScrollContainer / 滑条上也能被截获。
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (_transitioning || _quitting) return;

        if (@event is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex != MouseButton.WheelUp && mb.ButtonIndex != MouseButton.WheelDown) return;
        if (!mb.Pressed) return;
        if (!mb.AltPressed) return;

        // 每格 ±5%
        float step = mb.ButtonIndex == MouseButton.WheelUp ? 0.05f : -0.05f;
        float next = Mathf.Clamp(Settings.VolumeMaster + step, 0f, 1f);
        Settings.SetVolumeMaster(next);

        _volumeOverlay?.Flash(next);

        // 吃掉事件，避免同时滚动列表/拖动滑条
        GetViewport().SetInputAsHandled();
    }
}
