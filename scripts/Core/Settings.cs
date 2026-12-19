using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// 用户设置：渲染分辨率、窗口模式、语言、滚动速度、音频偏移。
/// 存到游戏目录 UserData/settings.cfg，启动时自动读回。快捷键单独存在 keys.cfg。
///
/// 分辨率同时决定「渲染分辨率」和窗口化时的「窗口尺寸」，两者都走 Window.ContentScaleSize：
/// 只改窗口大小不会改变渲染分辨率（stretch 模式下 viewport 是固定基准），
/// 想真正降低显卡负载必须动 ContentScaleSize。
/// </summary>
public static class Settings
{
    private const string Path = "settings.cfg";
    private const string Section = "settings";
    private const string PerChartSection = "charts";

    /// <summary>可选渲染分辨率。低档位留给配置不高的机器。</summary>
    public static readonly Vector2I[] Resolutions =
    {
        new(854, 480),
        new(960, 540),
        new(1280, 720),
        // 16:10 屏幕常用档位。全屏时选与屏幕同比例的档位，避免上下黑边。
        new(1280, 800),
        new(1600, 900),
        new(1680, 1050),
        new(1920, 1080),
        new(1920, 1200),
        new(2560, 1440),
        new(2560, 1600),
        new(3840, 2160),
    };

    private static readonly Vector2I DefaultResolution = new(1600, 900);

    /// <summary>滚动速度范围：音符从出现到判定线所需的毫秒数。数值越小下落越快。</summary>
    public const double MinScrollMs = 180;
    public const double MaxScrollMs = 1600;

    /// <summary>快捷键单次调整量：1ms，保证微调精度。</summary>
    public const double ScrollStep = 1;

    /// <summary>前摇 / 空段落范围（毫秒）：开始游玩前额外插入的空白准备时间，步长 100ms。</summary>
    public const double MinPreRollMs = 0;
    public const double MaxPreRollMs = 3000;
    public const double PreRollStepMs = 100;

    /// <summary>音频偏移范围（毫秒）。正值 = 音符整体延后。</summary>
    public const double MinOffsetMs = -200;
    public const double MaxOffsetMs = 200;

    /// <summary>快捷键单次调整量：1ms。</summary>
    public const double OffsetStep = 1;

    /// <summary>重试延迟范围（毫秒）：开启后需要按住重试键达到该时长才触发重试。</summary>
    public const double MinRetryDelayMs = 100;
    public const double MaxRetryDelayMs = 1000;
    public const double RetryDelayStepMs = 10;

    private static Vector2I _resolution = DefaultResolution;
    private static bool _fullscreen;
    private static string _language = Loc.ZhCn;
    private static double _scrollMs = 700;

    /// <summary>重试延迟开关：开启后按住重试键达到设定时长才触发重试，防止误触。</summary>
    private static bool _retryDelayEnabled = true;

    /// <summary>重试延迟时长（毫秒），默认 600。</summary>
    private static double _retryDelayMs = 600;

    /// <summary>关闭非必要的界面动效，减少低配置设备的渲染开销。</summary>
    private static bool _lowPerformanceMode;

    /// <summary>
    /// 性能优先调度：提高进程/主线程优先级、关闭 Windows 能效节流、
    /// 提高计时器精度，并让全屏游玩使用独占全屏。
    /// </summary>
    private static bool _performanceMode = true;

    /// <summary>界面控件（CheckBox、ComboBox、按钮反馈等）是否播放微动画。</summary>
    private static bool _uiControlAnimationsEnabled = true;

    /// <summary>是否把本次运行的日志写到游戏目录 Log/ 下。默认关闭。</summary>
    private static bool _logEnabled;

    /// <summary>界面切换时是否播放转场。</summary>
    private static bool _screenTransitionsEnabled = true;

    /// <summary>界面转场样式标识：fade、wipe 或 scanline。</summary>
    private static string _screenTransitionStyle = "fade";

    public static bool LowPerformanceMode => _lowPerformanceMode;
    public static bool PerformanceMode => _performanceMode;
    public static bool UiControlAnimationsEnabled => _uiControlAnimationsEnabled;
    public static bool LogEnabled => _logEnabled;
    public static bool ScreenTransitionsEnabled => _screenTransitionsEnabled;
    public static string ScreenTransitionStyle => _screenTransitionStyle;

    public static void SetLowPerformanceMode(bool enabled)
    {
        _lowPerformanceMode = enabled;
        MarkModified();
        Save();
    }

    public static void SetPerformanceMode(bool enabled)
    {
        _performanceMode = enabled;
        if (enabled) WindowsPerformance.Apply();
        else WindowsPerformance.Shutdown();

        MarkModified();
        Save();
    }

    public static void SetUiControlAnimationsEnabled(bool enabled)
    {
        if (_uiControlAnimationsEnabled == enabled) return;
        _uiControlAnimationsEnabled = enabled;
        MarkModified();
        Save();
    }

    public static void SetLogEnabled(bool enabled)
    {
        if (_logEnabled == enabled) return;
        _logEnabled = enabled;
        GameLog.SetEnabled(enabled);
        MarkModified();
        Save();
    }

    public static void SetScreenTransitionsEnabled(bool enabled)
    {
        _screenTransitionsEnabled = enabled;
        MarkModified();
        Save();
    }

    public static void SetScreenTransitionStyle(string style)
    {
        _screenTransitionStyle = style is "fade" or "wipe" or "scanline" ? style : "fade";
        MarkModified();
        Save();
    }

    public static void SetOverlayOpenAnimation(OverlayAnimationStyle style)
    {
        _overlayOpenAnimation = style is OverlayAnimationStyle.Fade or OverlayAnimationStyle.Signal
            ? style
            : OverlayAnimationStyle.Signal;
        MarkModified();
        Save();
    }

    public static void SetOverlayCloseAnimation(OverlayAnimationStyle style)
    {
        _overlayCloseAnimation = style is OverlayAnimationStyle.Fade
            or OverlayAnimationStyle.Signal or OverlayAnimationStyle.Shards
            ? style
            : OverlayAnimationStyle.Signal;
        MarkModified();
        Save();
    }

    /// <summary>变速时音调是否跟随速率变化（关闭 = 保持原音高）。</summary>
    private static bool _pitchFollowsRate = true;

    /// <summary>前摇 / 空段落（毫秒）：额外插入在歌曲开始前的空白准备时间。</summary>
    private static double _preRollMs = 2000;
    private static double _globalOffsetMs;

    /// <summary>当前选中的皮肤 Id（空串 = 内置默认皮肤）。</summary>
    private static string _skinId = SkinLibrary.DefaultId;

    /// <summary>当前选中的判定集 id（空串 = 跟随谱面 OD）。</summary>
    private static string _judgeSetId = "";

    /// <summary>判定文字是否播放 pop 放大动画。</summary>
    private static bool _judgePopup = true;

    /// <summary>界面按键操控：↑/↓ 选择按钮或列表项，Enter 确认。不写入快捷键绑定。</summary>
    private static bool _uiKeyboardNavigation = true;

    /// <summary>结算界面切换判定集时，是否把更改同步到全局判定集。</summary>
    private static bool _resultJudgeSync = false;

    /// <summary>主菜单按 Esc 直接退出游戏。</summary>
    private static bool _escQuitsOnMainMenu = true;

    /// <summary>主菜单按 Esc 时是否先弹退出确认（关掉就直接退）。</summary>
    private static bool _mainMenuEscConfirm = true;

    /// <summary>选歌界面搜索的延迟刷新开关。</summary>
    private static bool _searchDelayEnabled = true;

    /// <summary>搜索延迟秒数（0~1，0.01 精度）。</summary>
    private static double _searchDelaySeconds = 0.25;

    // ---------- 选歌列表显示 ----------

    /// <summary>列表项高度档位：窄 / 中 / 宽（宽档以后可放更多信息）。</summary>
    public enum SongRowHeight
    {
        Narrow = 0,
        Medium = 1,
        Wide = 2,
    }

    /// <summary>歌曲列表是否显示艺术家。</summary>
    private static bool _listShowArtist = true;

    /// <summary>歌曲列表是否显示时长。</summary>
    private static bool _listShowDuration = true;

    /// <summary>歌曲列表是否显示键数（如 [4K] 或 [5K, 8K]）。</summary>
    private static bool _listShowKeys = true;

    /// <summary>歌曲列表项高度档位。</summary>
    private static SongRowHeight _listRowHeight = SongRowHeight.Medium;
    private static bool _keepSelectionOnFilter = true;

    /// <summary>是否把选歌界面的搜索/筛选/分组条件写入本地，退出游戏后再回来仍保留。</summary>
    private static bool _rememberSongSelectFilters;

    public static bool ListShowArtist => _listShowArtist;
    public static bool ListShowDuration => _listShowDuration;
    public static bool ListShowKeys => _listShowKeys;
    public static SongRowHeight ListRowHeight => _listRowHeight;
    public static bool KeepSelectionOnFilter => _keepSelectionOnFilter;
    public static bool RememberSongSelectFilters => _rememberSongSelectFilters;

    /// <summary>界面缩放比例（0.75 ~ 1.5）。1.0 = 标准。</summary>
    private static float _uiScale = 1.0f;

    /// <summary>滑条防误触：开启时第一次点击只选中，第二次才拖动。</summary>
    private static bool _sliderGuard = true;

    /// <summary>主题主色（hex）。SIGNAL 默认信号橙。</summary>
    private static string _themeAccent = "ff5838";

    /// <summary>可选主题主色：hex + 显示名 key。</summary>
    public static readonly (string Hex, string Key)[] AccentPresets =
    {
        ("ff5838", "theme.orange"),
        ("d8ef5a", "theme.green"),
        ("ff9f1c", "theme.amber"),
        ("ff6f91", "theme.pink"),
        ("b9a7ff", "theme.purple"),
        ("ff6b6b", "theme.red"),
    };

    public static string ThemeAccent => _themeAccent;

    public static void SetThemeAccent(string hex)
    {
        _themeAccent = hex;
        UI.Ui.SetAccent(new Color(hex));
        MarkModified();
        Save();
    }

    /// <summary>游玩界面显示 Pacemaker（与最佳成绩的实时差值）。</summary>
    private static bool _pacemaker = true;

    public static bool PacemakerEnabled => _pacemaker;

    public static void SetPacemakerEnabled(bool on)
    {
        _pacemaker = on;
        MarkModified();
        Save();
    }

    // ---------- 难度算法（Sunny Star + osu!mania Star） ----------

    /// <summary>实时重算用 OD 的来源（不参与难度库持久化）。</summary>
    public enum DiffOdSource
    {
        /// <summary>用谱面自带 OD。</summary>
        Chart = 0,
        /// <summary>用当前判定集对应的 OD（非 osu 判定时回退到谱面 OD）。</summary>
        Judge = 1,
        /// <summary>手动指定一个 OD（强制覆盖，不参考谱面/判定）。</summary>
        Custom = 2,
    }

    /// <summary>选歌难度区间所使用的星级算法。</summary>
    public enum DifficultyFilterMetric
    {
        Sunny = 0,
        Osu = 1,
    }

    private static DiffOdSource _diffOdSource = DiffOdSource.Chart;
    private static DifficultyFilterMetric _difficultyFilterMetric = DifficultyFilterMetric.Sunny;
    private static double _diffCustomOd = 8.0;
    private static bool _showSunnyStar = true;
    private static bool _showOsuStar = true;

    /// <summary>选中歌曲时是否在后台重算当前谱包的难度（默认开；关掉后只读已有缓存）。</summary>
    private static bool _difficultyRealtimeRecalc = true;

    // Sunny Star 可调参数（对应算法里的魔数，默认值 = 原论文）
    private static double _sunnyHighThreshold = 9.0;      // rescale_high 阈值
    private static double _sunnyHighFactor = 1.0 / 1.2;   // rescale_high 斜率
    private static double _sunnyFinalScale = 0.975;       // 最终系数
    private static double _sunnyLengthBonus = 60.0;       // 长度补偿常数

    public static DiffOdSource DifficultyOdSource => _diffOdSource;
    public static DifficultyFilterMetric SongSelectDifficultyMetric => _difficultyFilterMetric;
    public static double DifficultyCustomOd => _diffCustomOd;
    public static bool ShowSunnyStar => _showSunnyStar;
    public static bool ShowOsuStar => _showOsuStar;
    public static bool DifficultyRealtimeRecalc => _difficultyRealtimeRecalc;
    public static bool RequiresSunnyStar => _showSunnyStar
        || _difficultyFilterMetric == DifficultyFilterMetric.Sunny;

    public static event Action? SongSelectDifficultyMetricChanged;
    public static double SunnyHighThreshold => _sunnyHighThreshold;
    public static double SunnyHighFactor => _sunnyHighFactor;
    public static double SunnyFinalScale => _sunnyFinalScale;
    public static double SunnyLengthBonus => _sunnyLengthBonus;

    public const double MinCustomOd = 0.0;
    public const double MaxCustomOd = 10.0;
    public const double MinSunnyThreshold = 4.0;
    public const double MaxSunnyThreshold = 16.0;
    public const double MinSunnyFactor = 0.4;
    public const double MaxSunnyFactor = 1.0;
    public const double MinSunnyFinalScale = 0.5;
    public const double MaxSunnyFinalScale = 1.5;
    public const double MinSunnyLengthBonus = 0.0;
    public const double MaxSunnyLengthBonus = 300.0;

    public static void SetDifficultyOdSource(DiffOdSource source)
    {
        _diffOdSource = source is >= DiffOdSource.Chart and <= DiffOdSource.Custom ? source : DiffOdSource.Chart;
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetSongSelectDifficultyMetric(DifficultyFilterMetric metric)
    {
        var next = metric is DifficultyFilterMetric.Sunny or DifficultyFilterMetric.Osu
            ? metric
            : DifficultyFilterMetric.Sunny;
        if (_difficultyFilterMetric == next) return;

        bool requiredSunnyBefore = RequiresSunnyStar;
        _difficultyFilterMetric = next;
        if (requiredSunnyBefore != RequiresSunnyStar)
        {
            ChartDifficulty.Invalidate();
            DifficultyPrefillService.ScheduleSettingsWarmup();
        }
        MarkModified();
        Save();
        SongSelectDifficultyMetricChanged?.Invoke();
    }

    public static void SetDifficultyCustomOd(double od)
    {
        _diffCustomOd = Math.Clamp(od, MinCustomOd, MaxCustomOd);
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetShowSunnyStar(bool on)
    {
        bool requiredSunnyBefore = RequiresSunnyStar;
        _showSunnyStar = on;
        ChartDifficulty.Invalidate();
        if (requiredSunnyBefore != RequiresSunnyStar)
            DifficultyPrefillService.ScheduleSettingsWarmup();
        MarkModified();
        Save();
    }

    public static void SetShowOsuStar(bool on)
    {
        _showOsuStar = on;
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetDifficultyRealtimeRecalc(bool on)
    {
        _difficultyRealtimeRecalc = on;
        MarkModified();
        Save();
    }

    public static void SetSunnyHighThreshold(double value)
    {
        _sunnyHighThreshold = Math.Clamp(value, MinSunnyThreshold, MaxSunnyThreshold);
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetSunnyHighFactor(double value)
    {
        _sunnyHighFactor = Math.Clamp(value, MinSunnyFactor, MaxSunnyFactor);
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetSunnyFinalScale(double value)
    {
        _sunnyFinalScale = Math.Clamp(value, MinSunnyFinalScale, MaxSunnyFinalScale);
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    public static void SetSunnyLengthBonus(double value)
    {
        _sunnyLengthBonus = Math.Clamp(value, MinSunnyLengthBonus, MaxSunnyLengthBonus);
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    // ---------- 谱面分析（技巧雷达） ----------

    private static bool _showAnalysis = true;
    private static double _analysisRadarMax = 10.0;
    private static bool _showPp = true;

    public static bool ShowAnalysis => _showAnalysis;
    public static double AnalysisRadarMax => _analysisRadarMax;
    public static bool ShowPp => _showPp;

    public const double MinAnalysisRadarMax = 5.0;
    public const double MaxAnalysisRadarMax = 16.0;

    public static void SetShowAnalysis(bool on)
    {
        _showAnalysis = on;
        MarkModified();
        Save();
    }

    public static void SetShowPp(bool on)
    {
        _showPp = on;
        MarkModified();
        Save();
    }

    public static void SetAnalysisRadarMax(double value)
    {
        _analysisRadarMax = Math.Clamp(value, MinAnalysisRadarMax, MaxAnalysisRadarMax);
        MarkModified();
        Save();
    }

    // ---------- 谱面概览显示 ----------

    private static bool _vizShowBars = true;
    private static bool _vizShowKps = true;
    private static bool _vizShowRadar = true;
    private static bool _vizShowDan = true;

    /// <summary>选歌界面 KPS 曲线悬浮提示的平均时间窗口（秒）。</summary>
    private static double _kpsHoverWindowSec = 2.0;

    /// <summary>选歌界面 KPS 曲线的横轴长度来源。</summary>
    public enum KpsLengthMode
    {
        /// <summary>按整首歌曲长度显示，尾部空白也会保留为 0。</summary>
        Song = 0,

        /// <summary>按谱面长度显示，只到最后一个音符结束位置。</summary>
        Chart = 1,
    }

    private static KpsLengthMode _kpsLengthMode = KpsLengthMode.Song;

    public static bool VizShowBars => _vizShowBars;
    public static bool VizShowKps => _vizShowKps;
    public static bool VizShowRadar => _vizShowRadar;
    public static bool VizShowDan => _vizShowDan;
    public static double KpsHoverWindowSec => _kpsHoverWindowSec;
    public static KpsLengthMode KpsLength => _kpsLengthMode;

    public const double MinKpsHoverWindowSec = 0.5;
    public const double MaxKpsHoverWindowSec = 10.0;

    public static void SetVizShowBars(bool on) { _vizShowBars = on; MarkModified(); Save(); }
    public static void SetVizShowKps(bool on) { _vizShowKps = on; MarkModified(); Save(); }
    public static void SetVizShowRadar(bool on) { _vizShowRadar = on; MarkModified(); Save(); }
    public static void SetVizShowDan(bool on) { _vizShowDan = on; MarkModified(); Save(); }

    public static void SetKpsHoverWindowSec(double sec)
    {
        sec = Math.Round(sec / 0.5) * 0.5;
        _kpsHoverWindowSec = Math.Clamp(sec, MinKpsHoverWindowSec, MaxKpsHoverWindowSec);
        MarkModified();
        Save();
    }

    public static void SetKpsLengthMode(KpsLengthMode mode)
    {
        _kpsLengthMode = mode == KpsLengthMode.Chart ? KpsLengthMode.Chart : KpsLengthMode.Song;
        MarkModified();
        Save();
    }

    // ---------- 每键型段位表来源 ----------

    private static readonly int[] _danTable = new int[19];

    /// <summary>默认：4/6/7K 用自身；其它奇数借 7K、偶数借 6K。</summary>
    private static void ResetDanTableDefaults()
    {
        for (int k = 0; k < _danTable.Length; k++)
            _danTable[k] = (k is 4 or 6 or 7) ? k : (k % 2 == 1 ? 7 : 6);
    }

    private static int ClampTable(int v) => v is 4 or 6 or 7 ? v : ChartDan.NormalizeTable(v);

    /// <summary>某键型算段位时使用哪套 4/6/7K 表与图片。</summary>
    public static int DanTableFor(int key)
        => key >= 0 && key < _danTable.Length && _danTable[key] >= 4 ? _danTable[key] : ChartDan.NormalizeTable(key);

    public static void SetDanTableFor(int key, int table)
    {
        if (key < 0 || key >= _danTable.Length) return;
        _danTable[key] = ClampTable(table);
        MarkModified();
        Save();
    }

    /// <summary>LN 计算阈值（%）：谱面长条占比低于此值时不算 LN 段位（直接空着）。</summary>
    private static double _danLnThreshold = 30.0;

    public static double DanLnThresholdPercent => _danLnThreshold;

    public static void SetDanLnThresholdPercent(double value)
    {
        _danLnThreshold = Math.Clamp(value, 0, 100);
        MarkModified();
        Save();
    }

    // ---------- Mod 菜单右侧面板 ----------

    /// <summary>右侧面板是否堆叠显示所有已启用 Mod 的参数（否则只显示当前选中的 Mod）。</summary>
    private static bool _modPanelShowAll;

    /// <summary>是否隐藏右侧面板里 Mod 名称下方的详细说明文字。</summary>
    private static bool _modPanelHideDesc;

    public static bool ModPanelShowAll => _modPanelShowAll;
    public static bool ModPanelHideDesc => _modPanelHideDesc;

    public static void SetModPanelShowAll(bool on)
    {
        _modPanelShowAll = on;
        MarkModified();
        Save();
    }

    public static void SetModPanelHideDesc(bool on)
    {
        _modPanelHideDesc = on;
        MarkModified();
        Save();
    }

    // ---------- 斜轨 / KPS 显示 ----------

    /// <summary>斜轨倾斜度：-100 ~ 100，0 = 不倾斜。作用于游玩区域的伪 3D 斜轨。</summary>
    private static float _slant;

    public static float Slant => _slant;
    public const float MinSlant = -100f;
    public const float MaxSlant = 100f;

    public static void SetSlant(float value)
    {
        _slant = Math.Clamp(value, MinSlant, MaxSlant);
        MarkModified();
        Save();
    }

    /// <summary>游玩中 KPS 组件显示模式。</summary>
    public enum KpsDisplayMode
    {
        Off = 0,
        Total = 1,
        PerKey = 2,
    }

    private static KpsDisplayMode _kpsMode = KpsDisplayMode.Total;

    public static KpsDisplayMode KpsMode => _kpsMode;

    public static void SetKpsMode(KpsDisplayMode mode)
    {
        _kpsMode = mode is >= KpsDisplayMode.Off and <= KpsDisplayMode.PerKey ? mode : KpsDisplayMode.Total;
        MarkModified();
        Save();
    }

    // ---------- 选歌界面记住的 Mod ----------

    /// <summary>上次选择的速率。</summary>
    private static double _modRate = 1.0;

    /// <summary>速率调节步长（0.05 / 0.025 / 0.01），默认 0.025。</summary>
    public static readonly double[] RateSteps = { 0.05, 0.025, 0.01 };

    private static double _rateStep = 0.025;

    public static double RateStep => _rateStep;

    public static void SetRateStep(double step)
    {
        _rateStep = NormalizeRateStep(step);
        MarkModified();
        Save();
    }

    private static double NormalizeRateStep(double step)
    {
        double best = RateSteps[0];
        double bestDiff = double.MaxValue;
        foreach (double option in RateSteps)
        {
            double diff = Math.Abs(option - step);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = option;
            }
        }
        return best;
    }

    /// <summary>上次保存的 Mod 状态（GameMods.StorageLabel 格式）。</summary>
    private static string _modState = "";

    public static double ModRate => _modRate;

    /// <summary>当前记住的 mod 组合（不含 Autoplay）。</summary>
    public static GameMods CurrentMods()
    {
        var mods = GameMods.FromStorage(_modState);
        if (Math.Abs(mods.Rate - 1.0) < 1e-6 && Math.Abs(_modRate - 1.0) > 1e-6)
            mods.Rate = _modRate;
        return mods;
    }

    /// <summary>保存一整组 Mod 状态（速率 + 启用的 Mod + 参数）。</summary>
    public static void SetActiveMods(GameMods mods)
    {
        _modRate = Math.Clamp(mods.Rate, GameMods.MinRate, GameMods.MaxRate);
        _modState = mods.StorageLabel();
        MarkModified();
        Save();
    }

    public static void SetModRate(double rate)
    {
        var mods = CurrentMods();
        mods.Rate = Math.Clamp(rate, GameMods.MinRate, GameMods.MaxRate);
        SetActiveMods(mods);
    }

    public static void SetModMirror(bool on)
    {
        var mods = CurrentMods();
        mods.Mirror = on;
        SetActiveMods(mods);
    }

    public static void SetModRandom(bool on)
    {
        var mods = CurrentMods();
        mods.Random = on;
        SetActiveMods(mods);
    }

    /// <summary>可选的界面缩放档位（给设置页下拉用）。</summary>
    public static readonly float[] UiScales = { 0.85f, 1.0f, 1.15f, 1.25f, 1.5f };

    public static float UiScale => _uiScale;

    /// <summary>滑条防误触辅助（默认开启）。</summary>
    public static bool SliderGuard => _sliderGuard;

    public static void SetSliderGuard(bool enabled)
    {
        _sliderGuard = enabled;
        MarkModified();
        Save();
    }

    public static void SetUiScale(float scale)
    {
        _uiScale = Math.Clamp(scale, 0.75f, 1.5f);
        UI.Ui.SetScale(_uiScale);
        MarkModified();
        Save();
    }

    // ---------- 界面字体 ----------

    public enum UiFontKind
    {
        Default = 0,
        Inter = 1,
    }

    private static UiFontKind _uiFont = UiFontKind.Default;

    public static UiFontKind UiFont => _uiFont;

    public static void SetUiFont(UiFontKind kind)
    {
        _uiFont = kind is UiFontKind.Default or UiFontKind.Inter ? kind : UiFontKind.Default;
        MarkModified();
        Save();
    }

    // ---------- 跳段（前奏 / 休息段） ----------

    /// <summary>休息段判定阈值（秒）：相邻音符间隔超过它就算一段休息。</summary>
    private static double _restSkipThresholdSec = 5.0;

    public static double RestSkipThresholdSec => _restSkipThresholdSec;

    public const double MinRestSkipThreshold = 1.0;
    public const double MaxRestSkipThreshold = 30.0;

    /// <summary>游玩中按偏移快捷键时，是否同时改全局偏移。</summary>
    private static bool _offsetAffectsGlobal;

    /// <summary>自动回放是否从选歌界面的预览进度开始（false = 从头开始）。</summary>
    private static bool _autoplayFromPreview = true;

    /// <summary>自动回放时是否强制关闭皮肤的上下隐（回放只看完整轨道）。</summary>
    private static bool _replayClearCover;

    /// <summary>启动时的音乐播放模式。</summary>
    public enum PlayOnLaunchMode
    {
        /// <summary>继续播放上次的歌（从谱面预览点开始）。</summary>
        ResumeLast,
        /// <summary>随机播放一首。</summary>
        Random,
    }

    /// <summary>歌曲播放完毕后的行为。</summary>
    public enum PlayEndMode
    {
        /// <summary>单曲循环：重复当前这首。</summary>
        LoopOne,
        /// <summary>随机播放：随机换一首。</summary>
        Shuffle,
        /// <summary>顺序循环：按曲库顺序播下一首，到底回到第一首。</summary>
        Sequential,
    }

    private static PlayOnLaunchMode _playOnLaunch = PlayOnLaunchMode.ResumeLast;
    private static PlayEndMode _playEnd = PlayEndMode.Sequential;

    /// <summary>弹层打开时的动画。</summary>
    public enum OverlayAnimationStyle
    {
        /// <summary>整体淡入淡出。</summary>
        Fade,
        /// <summary>现有的 SIGNAL 动效：打开为切角光圈展开，关闭为闪光粒子爆散。</summary>
        Signal,
        /// <summary>关闭时把弹层切成碎片，按抛物线飞散并旋转坠落。</summary>
        Shards,
    }

    private static OverlayAnimationStyle _overlayOpenAnimation = OverlayAnimationStyle.Signal;
    private static OverlayAnimationStyle _overlayCloseAnimation = OverlayAnimationStyle.Signal;

    /// <summary>选歌界面是否按听歌模式播放（播完按全局切歌方式、从当前预览点开始）。</summary>
    private static bool _songSelectAsPlayer;

    /// <summary>上次播放的歌曲文件夹路径（用于启动续播）。</summary>
    private static string _lastSongFolder = "";

    /// <summary>上次播放的歌曲进度（毫秒，用于启动续播）。</summary>
    private static double _lastSongPosMs;

    /// <summary>osz 导入的目标位置。</summary>
    public enum OszImportTarget
    {
        /// <summary>游戏自己的 Mapset 文件夹（默认）。</summary>
        Mapset = 0,
        /// <summary>osu!stable 的 Songs 文件夹。</summary>
        OsuSongs = 1,
        /// <summary>osu!lazer / ez2lazer 的 lazerdata（写入 files 并更新 realm 记录）。</summary>
        LazerData = 2,
    }

    private static OszImportTarget _oszTarget = OszImportTarget.Mapset;
    private static string _osuSongsFolder = DefaultOsuSongsFolder();
    private static string _lazerDataRoot = DefaultLazerDataRoot();
    private static readonly List<string> _lazerRealms = new();

    /// <summary>导入完成后是否立即刷新歌曲列表（关掉则保持旧行为：重进选歌界面才看到新歌）。</summary>
    private static bool _importAutoRefresh = true;

    /// <summary>曲库扫描缓存的存放方式。</summary>
    public enum LibraryCacheMode
    {
        /// <summary>只使用本次进程内的内存缓存。</summary>
        Process = 0,
        /// <summary>使用跨启动的磁盘扫描缓存（默认）。</summary>
        External = 1,
        /// <summary>关闭曲库扫描缓存，每次重新扫描。</summary>
        Off = 2,
    }

    private static LibraryCacheMode _libraryCacheMode = LibraryCacheMode.External;

    public static OszImportTarget OszTarget => _oszTarget;
    public static string OsuSongsFolder => _osuSongsFolder;
    public static string LazerDataRoot => _lazerDataRoot;
    public static IReadOnlyList<string> LazerRealms => _lazerRealms;
    public static bool ImportAutoRefresh => _importAutoRefresh;
    public static LibraryCacheMode SongLibraryCacheMode => _libraryCacheMode;

    public static void SetImportAutoRefresh(bool on)
    {
        _importAutoRefresh = on;
        MarkModified();
        Save();
    }

    public static void SetLibraryCacheMode(LibraryCacheMode mode)
    {
        var next = mode is LibraryCacheMode.Process or LibraryCacheMode.External or LibraryCacheMode.Off
            ? mode
            : LibraryCacheMode.External;
        if (_libraryCacheMode == next) return;

        _libraryCacheMode = next;
        // 切换缓存策略后旧的扫描缓存不再适用，清掉让下一次扫描按新模式执行。
        ChartLibrary.InvalidateCache();
        MarkModified();
        Save();
    }

    public static void SetOszTarget(OszImportTarget target)
    {
        _oszTarget = target;
        Save();
    }

    public static void SetOsuSongsFolder(string path)
    {
        _osuSongsFolder = path ?? "";
        Save();
    }

    public static void SetLazerDataRoot(string path)
    {
        _lazerDataRoot = path ?? "";
        Save();
    }

    public static bool IsLazerRealmSelected(string realmPath)
        => _lazerRealms.Any(p => string.Equals(p, realmPath, StringComparison.OrdinalIgnoreCase));

    public static void SetLazerRealmSelected(string realmPath, bool selected)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return;
        bool changed = false;
        if (selected)
        {
            if (!IsLazerRealmSelected(realmPath)) { _lazerRealms.Add(realmPath); changed = true; }
        }
        else
        {
            changed = _lazerRealms.RemoveAll(p => string.Equals(p, realmPath, StringComparison.OrdinalIgnoreCase)) > 0;
        }
        if (changed) Save();
    }

    private static string DefaultOsuSongsFolder()
        => System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "osu!", "Songs");

    private static string DefaultLazerDataRoot()
        => System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);

    /// <summary>每个谱面的偏移，key = 谱面绝对路径。</summary>
    private static readonly Dictionary<string, double> ChartOffsets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>每个谱面的打击音来源覆盖，key = 谱面绝对路径。没存 = 用「设置打击音」。</summary>
    private static readonly Dictionary<string, ChartHitSoundMode> ChartHitSoundModes = new(StringComparer.OrdinalIgnoreCase);

    private const string ChartHitSoundSection = "chart_hitsound";

    public static Vector2I Resolution => _resolution;

    public static bool Fullscreen => _fullscreen;

    public static string Language => _language;

    public static double ScrollMs => _scrollMs;

    /// <summary>是否启用重试延迟（按住重试键达到时长才触发）。</summary>
    public static bool RetryDelayEnabled => _retryDelayEnabled;

    /// <summary>重试延迟时长（毫秒）。</summary>
    public static double RetryDelayMs => _retryDelayMs;

    /// <summary>变速时音调是否跟随速率变化（关闭 = 保持原音高）。</summary>
    public static bool PitchFollowsRate => _pitchFollowsRate;

    /// <summary>前摇 / 空段落（毫秒）：歌曲开始前额外插入的空白准备时间。</summary>
    public static double PreRollMs => _preRollMs;

    public static double GlobalOffsetMs => _globalOffsetMs;

    public static bool OffsetAffectsGlobal => _offsetAffectsGlobal;

    /// <summary>自动回放是否接着选歌界面的预览进度开始。</summary>
    public static bool AutoplayFromPreview => _autoplayFromPreview;
    public static bool ReplayClearCover => _replayClearCover;

    public static PlayOnLaunchMode PlayOnLaunch => _playOnLaunch;

    public static PlayEndMode PlayEnd => _playEnd;

    /// <summary>弹层打开动画。</summary>
    public static OverlayAnimationStyle OverlayOpenAnimation => _overlayOpenAnimation;

    /// <summary>弹层关闭动画。</summary>
    public static OverlayAnimationStyle OverlayCloseAnimation => _overlayCloseAnimation;

    /// <summary>选歌界面是否按听歌模式播放（播完按全局切歌方式）。</summary>
    public static bool SongSelectAsPlayer => _songSelectAsPlayer;

    /// <summary>上次播放的歌曲文件夹（空串表示无）。</summary>
    public static string LastSongFolder => _lastSongFolder;

    /// <summary>上次播放进度（毫秒）。</summary>
    public static double LastSongPosMs => _lastSongPosMs;

    /// <summary>当前皮肤 Id，空串表示内置默认皮肤。</summary>
    public static string SkinId => _skinId;

    /// <summary>当前判定集 id，空串表示跟随谱面 OD。</summary>
    public static string JudgeSetId => _judgeSetId;

    /// <summary>判定文字是否播 pop 动画。</summary>
    public static bool JudgePopupEnabled => _judgePopup;

    /// <summary>界面按键操控开关。</summary>
    public static bool UiKeyboardNavigation => _uiKeyboardNavigation;

    /// <summary>结算界面切换判定集时是否同步到全局判定集。</summary>
    public static bool ResultJudgeSyncGlobal => _resultJudgeSync;

    /// <summary>主菜单按 Esc 是否直接退出。</summary>
    public static bool EscQuitsOnMainMenu => _escQuitsOnMainMenu;

    /// <summary>主菜单 Esc 是否先弹退出确认。</summary>
    public static bool MainMenuEscConfirm => _mainMenuEscConfirm;

    public static bool SearchDelayEnabled => _searchDelayEnabled;

    public static double SearchDelaySeconds => _searchDelaySeconds;

    /// <summary>帧率模式。</summary>
    public enum FrameMode
    {
        /// <summary>跟随显示器垂直同步。</summary>
        Vsync,

        /// <summary>不限制帧率。</summary>
        Unlimited,

        /// <summary>限制到指定 FPS。</summary>
        Limited,
    }

    /// <summary>可选的帧率上限。</summary>
    public static readonly int[] FrameLimits = { 60, 75, 90, 120, 144, 165, 240 };

    /// <summary>显示器当前刷新率（取整）。</summary>
    public static int ScreenRefreshRate()
    {
        double rate = DisplayServer.ScreenGetRefreshRate(DisplayServer.WindowGetCurrentScreen());
        if (rate < 20 || rate > 500) rate = 60;
        return Mathf.RoundToInt((float)rate);
    }

    /// <summary>把帧率限制到显示器刷新率，避免无意义地渲染上千帧。</summary>
    public static void MatchScreenRefreshRate()
    {
        _frameMode = FrameMode.Limited;
        _frameLimit = ScreenRefreshRate();
        ApplyFrameRate();
        MarkModified();
        Save();
    }

    private static FrameMode _frameMode = FrameMode.Limited;

    /// <summary>默认锁到 165（常见高刷）；首次启动会用显示器实际刷新率覆盖。</summary>
    private static int _frameLimit = 165;

    /// <summary>是否已经按显示器刷新率初始化过默认帧率。</summary>
    private static bool _frameLimitInitialized;

    // ---------- 音量（0~1 线性值） ----------

    private static float _volumeMaster = 0.2f;
    private static float _volumeMusic = 0.35f;
    private static float _volumeSfx = 0.85f;
    private static float _volumeHitSound = 0f;

    /// <summary>全局「打击音效」音源（内置声音之一 / 皮肤 / osu 默认 / 无）。</summary>
    private static HitSoundSource _hitSoundSource = HitSoundSource.BuiltinClassic;

    /// <summary>窗口失焦时音乐降低的比例（0 = 不降低，1 = 完全静音）。</summary>
    private static float _musicFocusDuck = 1f;

    /// <summary>歌曲淡入淡出总开关（默认开启）。</summary>
    private static bool _musicFadeEnabled = true;

    /// <summary>歌曲淡入淡出时长（毫秒），同时用于切歌、暂停/播放、启动与窗口焦点变化。</summary>
    private static double _musicFadeMs = 800;

    public const double MinMusicFadeMs = 100;
    public const double MaxMusicFadeMs = 2000;
    public const double MusicFadeStepMs = 10;

    /// <summary>主音量（全局）。</summary>
    public static float VolumeMaster => _volumeMaster;

    /// <summary>失焦时音乐降低的比例（0~1）。</summary>
    public static float MusicFocusDuck => _musicFocusDuck;

    /// <summary>是否启用歌曲淡入淡出。</summary>
    public static bool MusicFadeEnabled => _musicFadeEnabled;

    /// <summary>歌曲淡入淡出时长（毫秒）。</summary>
    public static double MusicFadeMs => _musicFadeMs;

    /// <summary>把淡入淡出时长换算成秒，供音频节点直接使用。</summary>
    public static float MusicFadeSeconds => (float)(_musicFadeMs / 1000.0);

    public static void SetMusicFadeEnabled(bool enabled)
    {
        if (_musicFadeEnabled == enabled) return;
        _musicFadeEnabled = enabled;
        MarkModified();
        Save();
    }

    public static void SetMusicFadeMs(double ms)
    {
        if (!double.IsFinite(ms)) ms = 800;
        ms = Math.Round(ms / MusicFadeStepMs) * MusicFadeStepMs;
        ms = Math.Clamp(ms, MinMusicFadeMs, MaxMusicFadeMs);
        if (Math.Abs(_musicFadeMs - ms) < 0.0001) return;
        _musicFadeMs = ms;
        MarkModified();
        Save();
    }

    public static float VolumeMusic => _volumeMusic;

    public static float VolumeSfx => _volumeSfx;

    /// <summary>打击音音量。</summary>
    public static float VolumeHitSound => _volumeHitSound;

    /// <summary>全局「打击音效」音源。</summary>
    public static HitSoundSource HitSoundSource => _hitSoundSource;

    public static FrameMode FrameRateMode => _frameMode;

    public static int FrameLimit => _frameLimit;

    /// <summary>上一次实际应用出去的渲染分辨率，供设置界面显示。</summary>
    public static Vector2I AppliedResolution { get; private set; }

    public static void Load()
    {
        ChartOffsets.Clear();
        ChartHitSoundModes.Clear();

        // 先把内存重置成默认值：读档失败时不能残留上一次的旧值，
        // 否则退出时的兜底保存会把旧值写回磁盘，把用户的设置冲掉。
        ResetToDefaults();

        var config = new ConfigFile();
        var err = config.Load(AppPaths.UserDataPath(Path));
        if (err != Error.Ok)
        {
            // 首次启动时文件本来就不存在，这不算错误，静默用默认值即可。
            // 只有「文件存在但读不出来」才算损坏，那时先备份再退回默认值。
            if (File.Exists(AppPaths.UserDataPath(Path)))
            {
                BackupCorruptFile();
                GD.PushWarning($"设置读取失败，已备份并改用默认值：{Path}");
            }

            return;
        }

        var res = config.GetValue(Section, "resolution", DefaultResolution);
        if (res.VariantType == Variant.Type.Vector2I) _resolution = (Vector2I)res;

        _fullscreen = (bool)config.GetValue(Section, "fullscreen", false);
        _scrollMs = Math.Clamp((double)config.GetValue(Section, "scroll_ms", 700.0), MinScrollMs, MaxScrollMs);
        _retryDelayEnabled = (bool)config.GetValue(Section, "retry_delay_enabled", true);
        _retryDelayMs = Math.Clamp((double)config.GetValue(Section, "retry_delay_ms", 600.0),
            MinRetryDelayMs, MaxRetryDelayMs);
        _lowPerformanceMode = (bool)config.GetValue(Section, "low_performance_mode", false);
        _performanceMode = (bool)config.GetValue(Section, "performance_mode", true);
        _uiControlAnimationsEnabled = (bool)config.GetValue(Section, "ui_control_animations", true);
        _logEnabled = (bool)config.GetValue(Section, "log_enabled", false);
        _screenTransitionsEnabled = (bool)config.GetValue(Section, "screen_transitions_enabled", true);
        string transitionStyle = (string)config.GetValue(Section, "screen_transition_style", "fade");
        _screenTransitionStyle = transitionStyle is "fade" or "wipe" or "scanline" ? transitionStyle : "fade";
        int overlayOpen = (int)config.GetValue(Section, "overlay_open_animation",
            (int)OverlayAnimationStyle.Signal);
        _overlayOpenAnimation = overlayOpen is >= 0 and <= 1
            ? (OverlayAnimationStyle)overlayOpen
            : OverlayAnimationStyle.Signal;
        int overlayClose = (int)config.GetValue(Section, "overlay_close_animation",
            (int)OverlayAnimationStyle.Signal);
        _overlayCloseAnimation = overlayClose is >= 0 and <= 2
            ? (OverlayAnimationStyle)overlayClose
            : OverlayAnimationStyle.Signal;
        _pitchFollowsRate = (bool)config.GetValue(Section, "pitch_follows_rate", true);
        _preRollMs = Math.Clamp((double)config.GetValue(Section, "pre_roll_ms", 2000.0), MinPreRollMs, MaxPreRollMs);
        _globalOffsetMs = Math.Clamp((double)config.GetValue(Section, "global_offset_ms", 0.0), MinOffsetMs, MaxOffsetMs);
        _offsetAffectsGlobal = (bool)config.GetValue(Section, "offset_affects_global", false);
        _autoplayFromPreview = (bool)config.GetValue(Section, "autoplay_from_preview", true);
        _replayClearCover = (bool)config.GetValue(Section, "replay_clear_cover", false);
        int launchMode = (int)config.GetValue(Section, "play_on_launch", (int)PlayOnLaunchMode.ResumeLast);
        _playOnLaunch = launchMode is >= 0 and <= 1 ? (PlayOnLaunchMode)launchMode : PlayOnLaunchMode.ResumeLast;
        int endMode = (int)config.GetValue(Section, "play_end", (int)PlayEndMode.Sequential);
        _playEnd = endMode is >= 0 and <= 2 ? (PlayEndMode)endMode : PlayEndMode.Sequential;
        _songSelectAsPlayer = (bool)config.GetValue(Section, "song_select_as_player", false);
        _lastSongFolder = (string)config.GetValue(Section, "last_song_folder", "");
        _lastSongPosMs = Math.Max(0, (double)config.GetValue(Section, "last_song_pos_ms", 0.0));

        int oszTarget = (int)config.GetValue(Section, "osz_import_target", (int)OszImportTarget.Mapset);
        _oszTarget = oszTarget is >= 0 and <= 2 ? (OszImportTarget)oszTarget : OszImportTarget.Mapset;
        _importAutoRefresh = (bool)config.GetValue(Section, "import_auto_refresh", true);
        int cacheMode = (int)config.GetValue(Section, "library_cache_mode", (int)LibraryCacheMode.External);
        _libraryCacheMode = cacheMode is >= 0 and <= 2 ? (LibraryCacheMode)cacheMode : LibraryCacheMode.External;
        _osuSongsFolder = (string)config.GetValue(Section, "osu_songs_folder", DefaultOsuSongsFolder());
        _lazerDataRoot = (string)config.GetValue(Section, "lazer_data_root", DefaultLazerDataRoot());
        _lazerRealms.Clear();
        string realms = (string)config.GetValue(Section, "lazer_realms", "");
        foreach (var r in realms.Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (!_lazerRealms.Any(x => string.Equals(x, r, StringComparison.OrdinalIgnoreCase))) _lazerRealms.Add(r);
        _skinId = (string)config.GetValue(Section, "skin", SkinLibrary.DefaultId);
        _judgeSetId = (string)config.GetValue(Section, "judge_set", "");
        _judgePopup = (bool)config.GetValue(Section, "judge_popup", true);
        _uiKeyboardNavigation = (bool)config.GetValue(Section, "ui_keyboard_navigation", true);
        _resultJudgeSync = (bool)config.GetValue(Section, "result_judge_sync", false);
        _escQuitsOnMainMenu = (bool)config.GetValue(Section, "esc_quits_main_menu", true);
        _mainMenuEscConfirm = (bool)config.GetValue(Section, "main_menu_esc_confirm", true);
        _searchDelayEnabled = (bool)config.GetValue(Section, "search_delay_enabled", true);
        _searchDelaySeconds = Math.Clamp((double)config.GetValue(Section, "search_delay_seconds", 0.25), 0, 1);

        _modPanelShowAll = (bool)config.GetValue(Section, "mod_panel_show_all", false);
        _modPanelHideDesc = (bool)config.GetValue(Section, "mod_panel_hide_desc", false);

        _listShowArtist = (bool)config.GetValue(Section, "list_show_artist", true);
        _listShowDuration = (bool)config.GetValue(Section, "list_show_duration", true);
        _listShowKeys = (bool)config.GetValue(Section, "list_show_keys", true);
        int rowH = (int)config.GetValue(Section, "list_row_height", (int)SongRowHeight.Medium);
        _listRowHeight = rowH is >= 0 and <= 2 ? (SongRowHeight)rowH : SongRowHeight.Medium;
        _keepSelectionOnFilter = (bool)config.GetValue(Section, "keep_selection_on_filter", true);
        _rememberSongSelectFilters = (bool)config.GetValue(Section, "remember_song_select_filters", false);

        _uiScale = Math.Clamp((float)(double)config.GetValue(Section, "ui_scale", 1.0), 0.75f, 1.5f);
        _sliderGuard = (bool)config.GetValue(Section, "slider_guard", true);
        int uiFont = (int)config.GetValue(Section, "ui_font", 0);
        _uiFont = uiFont is >= 0 and <= 1 ? (UiFontKind)uiFont : UiFontKind.Default;
        _themeAccent = (string)config.GetValue(Section, "theme_accent", "ff5838");
        // 旧版默认青色迁移到 SIGNAL 默认信号橙；换肤后不再回到“经典蓝”。
        if (string.Equals(_themeAccent, "4fd6ff", StringComparison.OrdinalIgnoreCase))
            _themeAccent = "ff5838";
        if (_themeAccent.Length != 6) _themeAccent = "ff5838";
        _pacemaker = (bool)config.GetValue(Section, "pacemaker", true);

        int odSource = (int)config.GetValue(Section, "diff_od_source", (int)DiffOdSource.Chart);
        _diffOdSource = odSource is >= 0 and <= 2 ? (DiffOdSource)odSource : DiffOdSource.Chart;
        int filterMetric = (int)config.GetValue(Section, "diff_filter_metric", (int)DifficultyFilterMetric.Sunny);
        _difficultyFilterMetric = filterMetric is >= 0 and <= 1
            ? (DifficultyFilterMetric)filterMetric
            : DifficultyFilterMetric.Sunny;
        _diffCustomOd = Math.Clamp((double)config.GetValue(Section, "diff_custom_od", 8.0), MinCustomOd, MaxCustomOd);
        _showSunnyStar = (bool)config.GetValue(Section, "diff_show_sunny", true);
        _showOsuStar = (bool)config.GetValue(Section, "diff_show_osu", true);
        _difficultyRealtimeRecalc = (bool)config.GetValue(Section, "diff_realtime_recalc", true);
        _sunnyHighThreshold = Math.Clamp((double)config.GetValue(Section, "sunny_high_threshold", 9.0), MinSunnyThreshold, MaxSunnyThreshold);
        _sunnyHighFactor = Math.Clamp((double)config.GetValue(Section, "sunny_high_factor", 1.0 / 1.2), MinSunnyFactor, MaxSunnyFactor);
        _sunnyFinalScale = Math.Clamp((double)config.GetValue(Section, "sunny_final_scale", 0.975), MinSunnyFinalScale, MaxSunnyFinalScale);
        _sunnyLengthBonus = Math.Clamp((double)config.GetValue(Section, "sunny_length_bonus", 60.0), MinSunnyLengthBonus, MaxSunnyLengthBonus);

        _showAnalysis = (bool)config.GetValue(Section, "show_analysis", true);
        _analysisRadarMax = Math.Clamp((double)config.GetValue(Section, "analysis_radar_max", 10.0), MinAnalysisRadarMax, MaxAnalysisRadarMax);
        _showPp = (bool)config.GetValue(Section, "show_pp", true);
        _vizShowBars = (bool)config.GetValue(Section, "viz_bars", true);
        _vizShowKps = (bool)config.GetValue(Section, "viz_kps", true);
        _vizShowRadar = (bool)config.GetValue(Section, "viz_radar", true);
        _vizShowDan = (bool)config.GetValue(Section, "viz_dan", true);
        int kpsLengthMode = (int)config.GetValue(Section, "kps_length_mode", (int)KpsLengthMode.Song);
        _kpsLengthMode = kpsLengthMode == (int)KpsLengthMode.Chart
            ? KpsLengthMode.Chart
            : KpsLengthMode.Song;
        _kpsHoverWindowSec = Math.Clamp((double)config.GetValue(Section, "kps_hover_window_sec", 2.0),
            MinKpsHoverWindowSec, MaxKpsHoverWindowSec);

        for (int k = 4; k <= 10; k++)
            _danTable[k] = ClampTable((int)config.GetValue(Section, "dan_table_" + k, _danTable[k]));
        _danLnThreshold = Math.Clamp((double)config.GetValue(Section, "dan_ln_threshold", 30.0), 0, 100);

        _slant = Math.Clamp((float)(double)config.GetValue(Section, "slant", 0.0), MinSlant, MaxSlant);
        int kpsMode = (int)config.GetValue(Section, "kps_mode", (int)KpsDisplayMode.Total);
        _kpsMode = kpsMode is >= 0 and <= 2 ? (KpsDisplayMode)kpsMode : KpsDisplayMode.Total;

        _modRate = Math.Clamp((double)config.GetValue(Section, "mod_rate", 1.0), GameMods.MinRate, GameMods.MaxRate);
        _rateStep = NormalizeRateStep((double)config.GetValue(Section, "rate_step", 0.025));
        _modState = (string)config.GetValue(Section, "mod_state", "");
        if (_modState.Length == 0)
        {
            // 兼容旧存档：以前存 active_mods（id 列表）+ mod_mirror / mod_random
            var legacy = new GameMods();
            string oldActive = (string)config.GetValue(Section, "active_mods", "");
            foreach (var id in oldActive.Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (ModRegistry.Find(id) != null) legacy.SetActive(id, true);
            if ((bool)config.GetValue(Section, "mod_mirror", false)) legacy.SetActive("mirror", true);
            if ((bool)config.GetValue(Section, "mod_random", false)) legacy.SetActive("random", true);
            legacy.Rate = Math.Clamp((double)config.GetValue(Section, "mod_rate", 1.0), GameMods.MinRate, GameMods.MaxRate);
            _modState = legacy.StorageLabel();
        }

        _restSkipThresholdSec = Math.Clamp((double)config.GetValue(Section, "rest_skip_threshold_sec", 5.0),
            MinRestSkipThreshold, MaxRestSkipThreshold);

        int mode = (int)config.GetValue(Section, "frame_mode", (int)FrameMode.Limited);
        _frameMode = mode is >= 0 and <= 2 ? (FrameMode)mode : FrameMode.Limited;
        _frameLimit = Math.Clamp((int)config.GetValue(Section, "frame_limit", 165), 30, 480);

        // 老存档（或首次启动）没有匹配过刷新率时，自动对齐显示器，
        // 避免默认停在「无限制」把 GPU 跑满引出微抖动。
        _frameLimitInitialized = (bool)config.GetValue(Section, "frame_limit_initialized", false);

        _volumeMaster = ReadVolume(config, "volume_master", 0.2f);
        _volumeMusic = ReadVolume(config, "volume_music", 0.35f);
        _volumeSfx = ReadVolume(config, "volume_sfx", 0.85f);
        _volumeHitSound = ReadVolume(config, "volume_hit", 0f);
        int hitSoundSource = (int)config.GetValue(Section, "hit_sound_source", (int)HitSoundSource.BuiltinClassic);
        _hitSoundSource = Enum.IsDefined(typeof(HitSoundSource), hitSoundSource)
            ? (HitSoundSource)hitSoundSource
            : HitSoundSource.BuiltinClassic;
        _musicFocusDuck = ReadVolume(config, "music_focus_duck", 1f);
        _musicFadeEnabled = (bool)config.GetValue(Section, "music_fade_enabled", true);
        double fadeMs = (double)config.GetValue(Section, "music_fade_ms", 800.0);
        if (!double.IsFinite(fadeMs)) fadeMs = 800;
        _musicFadeMs = Math.Clamp(
            Math.Round(fadeMs / MusicFadeStepMs) * MusicFadeStepMs,
            MinMusicFadeMs, MaxMusicFadeMs);

        string locale = (string)config.GetValue(Section, "language", Loc.ZhCn);
        _language = locale == Loc.En ? Loc.En : Loc.ZhCn;

        if (config.HasSection(PerChartSection))
        {
            foreach (var key in config.GetSectionKeys(PerChartSection))
            {
                var value = config.GetValue(PerChartSection, key, 0.0);
                if (value.VariantType is Variant.Type.Float or Variant.Type.Int)
                    ChartOffsets[key] = Math.Clamp((double)value, MinOffsetMs, MaxOffsetMs);
            }
        }

        if (config.HasSection(ChartHitSoundSection))
        {
            foreach (var key in config.GetSectionKeys(ChartHitSoundSection))
            {
                var value = config.GetValue(ChartHitSoundSection, key, -1);
                if (value.VariantType != Variant.Type.Int) continue;
                int raw = (int)value;
                if (Enum.IsDefined(typeof(ChartHitSoundMode), raw))
                    ChartHitSoundModes[key] = (ChartHitSoundMode)raw;
            }
        }

        // 刚读完档视为「没有未保存改动」，否则退出时会白写一次
        _modified = false;
    }

    /// <summary>把读不出来的存档备份成 .bak，别让下一次保存直接覆盖掉原文件。</summary>
    private static void BackupCorruptFile()
    {
        try
        {
            string abs = AppPaths.UserDataPath(Path);
            if (!File.Exists(abs)) return;

            string backup = abs + ".bak";
            File.Copy(abs, backup, true);
            GD.PushWarning($"已备份损坏的设置文件到 {backup}");
        }
        catch (Exception e)
        {
            GD.PushWarning($"备份设置文件失败：{e.Message}");
        }
    }

    /// <summary>把内存状态重置为出厂默认值。</summary>
    private static void ResetToDefaults()
    {
        _resolution = DefaultResolution;
        _fullscreen = false;
        _language = Loc.ZhCn;
        _scrollMs = 700;
        _retryDelayEnabled = true;
        _retryDelayMs = 600;
        _lowPerformanceMode = false;
        _performanceMode = true;
        _uiControlAnimationsEnabled = true;
        _logEnabled = false;
        _screenTransitionsEnabled = true;
        _screenTransitionStyle = "fade";
        _overlayOpenAnimation = OverlayAnimationStyle.Signal;
        _overlayCloseAnimation = OverlayAnimationStyle.Signal;
        _pitchFollowsRate = true;
        _preRollMs = 2000;
        _globalOffsetMs = 0;
        _offsetAffectsGlobal = false;
        _autoplayFromPreview = true;
        _replayClearCover = false;
        _playOnLaunch = PlayOnLaunchMode.ResumeLast;
        _playEnd = PlayEndMode.Sequential;
        _songSelectAsPlayer = false;
        _lastSongFolder = "";
        _lastSongPosMs = 0;
        _oszTarget = OszImportTarget.Mapset;
        _importAutoRefresh = true;
        _libraryCacheMode = LibraryCacheMode.External;
        _osuSongsFolder = DefaultOsuSongsFolder();
        _lazerDataRoot = DefaultLazerDataRoot();
        _lazerRealms.Clear();
        _skinId = SkinLibrary.DefaultId;
        _judgeSetId = "";
        _judgePopup = true;
        _uiKeyboardNavigation = true;
        _resultJudgeSync = false;
        _escQuitsOnMainMenu = true;
        _mainMenuEscConfirm = true;
        _searchDelayEnabled = true;
        _searchDelaySeconds = 0.25;
        _modPanelShowAll = false;
        _modPanelHideDesc = false;
        _listShowArtist = true;
        _listShowDuration = true;
        _listShowKeys = true;
        _listRowHeight = SongRowHeight.Medium;
        _keepSelectionOnFilter = true;
        _rememberSongSelectFilters = false;
        _uiScale = 1.0f;
        _sliderGuard = true;
        _uiFont = UiFontKind.Default;
        _themeAccent = "ff5838";
        _pacemaker = true;
        _diffOdSource = DiffOdSource.Chart;
        _difficultyFilterMetric = DifficultyFilterMetric.Sunny;
        _diffCustomOd = 8.0;
        _showSunnyStar = true;
        _showOsuStar = true;
        _difficultyRealtimeRecalc = true;
        _sunnyHighThreshold = 9.0;
        _sunnyHighFactor = 1.0 / 1.2;
        _sunnyFinalScale = 0.975;
        _sunnyLengthBonus = 60.0;
        _showAnalysis = true;
        _analysisRadarMax = 10.0;
        _showPp = true;
        _vizShowBars = true;
        _vizShowKps = true;
        _vizShowRadar = true;
        _vizShowDan = true;
        _kpsLengthMode = KpsLengthMode.Song;
        _kpsHoverWindowSec = 2.0;
        ResetDanTableDefaults();
        _danLnThreshold = 30.0;
        _slant = 0f;
        _kpsMode = KpsDisplayMode.Total;
        _modRate = 1.0;
        _rateStep = 0.025;
        _modState = "";
        _restSkipThresholdSec = 5.0;
        _frameMode = FrameMode.Limited;
        _frameLimit = 165;
        _frameLimitInitialized = false;
        _volumeMaster = 0.2f;
        _volumeMusic = 0.35f;
        _volumeSfx = 0.85f;
        _volumeHitSound = 0f;
        _hitSoundSource = HitSoundSource.BuiltinClassic;
        _musicFocusDuck = 1f;
        _musicFadeEnabled = true;
        _musicFadeMs = 800;
        ChartOffsets.Clear();
        ChartHitSoundModes.Clear();
    }

    public static void Save()
    {
        // 落盘前先合并磁盘上已有的谱面偏移：
        // 多个实例（或旧版本写过的值）不会因为一方不认识的 key 被整体覆盖。
        MergeChartOffsetsFromDisk();
        MergeChartHitSoundModesFromDisk();

        var config = new ConfigFile();
        config.SetValue(Section, "resolution", _resolution);
        config.SetValue(Section, "fullscreen", _fullscreen);
        config.SetValue(Section, "language", _language);
        config.SetValue(Section, "scroll_ms", _scrollMs);
        config.SetValue(Section, "retry_delay_enabled", _retryDelayEnabled);
        config.SetValue(Section, "retry_delay_ms", _retryDelayMs);
        config.SetValue(Section, "low_performance_mode", _lowPerformanceMode);
        config.SetValue(Section, "performance_mode", _performanceMode);
        config.SetValue(Section, "ui_control_animations", _uiControlAnimationsEnabled);
        config.SetValue(Section, "log_enabled", _logEnabled);
        config.SetValue(Section, "screen_transitions_enabled", _screenTransitionsEnabled);
        config.SetValue(Section, "screen_transition_style", _screenTransitionStyle);
        config.SetValue(Section, "overlay_open_animation", (int)_overlayOpenAnimation);
        config.SetValue(Section, "overlay_close_animation", (int)_overlayCloseAnimation);
        config.SetValue(Section, "pitch_follows_rate", _pitchFollowsRate);
        config.SetValue(Section, "pre_roll_ms", _preRollMs);
        config.SetValue(Section, "global_offset_ms", _globalOffsetMs);
        config.SetValue(Section, "offset_affects_global", _offsetAffectsGlobal);
        config.SetValue(Section, "autoplay_from_preview", _autoplayFromPreview);
        config.SetValue(Section, "replay_clear_cover", _replayClearCover);
        config.SetValue(Section, "play_on_launch", (int)_playOnLaunch);
        config.SetValue(Section, "play_end", (int)_playEnd);
        config.SetValue(Section, "song_select_as_player", _songSelectAsPlayer);
        config.SetValue(Section, "last_song_folder", _lastSongFolder);
        config.SetValue(Section, "last_song_pos_ms", _lastSongPosMs);
        config.SetValue(Section, "osz_import_target", (int)_oszTarget);
        config.SetValue(Section, "import_auto_refresh", _importAutoRefresh);
        config.SetValue(Section, "library_cache_mode", (int)_libraryCacheMode);
        config.SetValue(Section, "osu_songs_folder", _osuSongsFolder);
        config.SetValue(Section, "lazer_data_root", _lazerDataRoot);
        config.SetValue(Section, "lazer_realms", string.Join('|', _lazerRealms));
        config.SetValue(Section, "skin", _skinId);
        config.SetValue(Section, "judge_set", _judgeSetId);
        config.SetValue(Section, "judge_popup", _judgePopup);
        config.SetValue(Section, "ui_keyboard_navigation", _uiKeyboardNavigation);
        config.SetValue(Section, "result_judge_sync", _resultJudgeSync);
        config.SetValue(Section, "esc_quits_main_menu", _escQuitsOnMainMenu);
        config.SetValue(Section, "main_menu_esc_confirm", _mainMenuEscConfirm);
        config.SetValue(Section, "search_delay_enabled", _searchDelayEnabled);
        config.SetValue(Section, "search_delay_seconds", _searchDelaySeconds);
        config.SetValue(Section, "mod_panel_show_all", _modPanelShowAll);
        config.SetValue(Section, "mod_panel_hide_desc", _modPanelHideDesc);
        config.SetValue(Section, "list_show_artist", _listShowArtist);
        config.SetValue(Section, "list_show_duration", _listShowDuration);
        config.SetValue(Section, "list_show_keys", _listShowKeys);
        config.SetValue(Section, "list_row_height", (int)_listRowHeight);
        config.SetValue(Section, "keep_selection_on_filter", _keepSelectionOnFilter);
        config.SetValue(Section, "remember_song_select_filters", _rememberSongSelectFilters);
        config.SetValue(Section, "ui_scale", (double)_uiScale);
        config.SetValue(Section, "slider_guard", _sliderGuard);
        config.SetValue(Section, "ui_font", (int)_uiFont);
        config.SetValue(Section, "theme_accent", _themeAccent);
        config.SetValue(Section, "pacemaker", _pacemaker);
        config.SetValue(Section, "diff_od_source", (int)_diffOdSource);
        config.SetValue(Section, "diff_filter_metric", (int)_difficultyFilterMetric);
        config.SetValue(Section, "diff_custom_od", _diffCustomOd);
        config.SetValue(Section, "diff_show_sunny", _showSunnyStar);
        config.SetValue(Section, "diff_show_osu", _showOsuStar);
        config.SetValue(Section, "diff_realtime_recalc", _difficultyRealtimeRecalc);
        config.SetValue(Section, "sunny_high_threshold", _sunnyHighThreshold);
        config.SetValue(Section, "sunny_high_factor", _sunnyHighFactor);
        config.SetValue(Section, "sunny_final_scale", _sunnyFinalScale);
        config.SetValue(Section, "sunny_length_bonus", _sunnyLengthBonus);
        config.SetValue(Section, "show_analysis", _showAnalysis);
        config.SetValue(Section, "analysis_radar_max", _analysisRadarMax);
        config.SetValue(Section, "show_pp", _showPp);
        config.SetValue(Section, "viz_bars", _vizShowBars);
        config.SetValue(Section, "viz_kps", _vizShowKps);
        config.SetValue(Section, "viz_radar", _vizShowRadar);
        config.SetValue(Section, "viz_dan", _vizShowDan);
        config.SetValue(Section, "kps_length_mode", (int)_kpsLengthMode);
        config.SetValue(Section, "kps_hover_window_sec", _kpsHoverWindowSec);
        for (int k = 4; k <= 10; k++)
            config.SetValue(Section, "dan_table_" + k, DanTableFor(k));
        config.SetValue(Section, "dan_ln_threshold", _danLnThreshold);
        config.SetValue(Section, "slant", (double)_slant);
        config.SetValue(Section, "kps_mode", (int)_kpsMode);
        config.SetValue(Section, "mod_rate", _modRate);
        config.SetValue(Section, "rate_step", _rateStep);
        config.SetValue(Section, "mod_state", _modState);
        // 旧字段继续写一份，回退到旧版本时不会丢镜像/随机
        config.SetValue(Section, "mod_mirror", _modState.Contains("mirror", StringComparison.OrdinalIgnoreCase));
        config.SetValue(Section, "mod_random", _modState.Contains("random", StringComparison.OrdinalIgnoreCase));
        config.SetValue(Section, "rest_skip_threshold_sec", _restSkipThresholdSec);
        config.SetValue(Section, "frame_mode", (int)_frameMode);
        config.SetValue(Section, "frame_limit", _frameLimit);
        config.SetValue(Section, "frame_limit_initialized", _frameLimitInitialized);
        config.SetValue(Section, "volume_master", _volumeMaster);
        config.SetValue(Section, "volume_music", _volumeMusic);
        config.SetValue(Section, "volume_sfx", _volumeSfx);
        config.SetValue(Section, "volume_hit", _volumeHitSound);
        config.SetValue(Section, "hit_sound_source", (int)_hitSoundSource);
        config.SetValue(Section, "music_focus_duck", _musicFocusDuck);
        config.SetValue(Section, "music_fade_enabled", _musicFadeEnabled);
        config.SetValue(Section, "music_fade_ms", _musicFadeMs);

        foreach (var pair in ChartOffsets)
            config.SetValue(PerChartSection, pair.Key, pair.Value);

        foreach (var pair in ChartHitSoundModes)
            config.SetValue(ChartHitSoundSection, pair.Key, (int)pair.Value);

        var err = config.Save(AppPaths.UserDataPath(Path));
        if (err != Error.Ok) GD.PushWarning($"设置保存失败：{err}");
    }

    /// <summary>
    /// 把磁盘上已存在、但内存里没有的谱面偏移补进来。
    /// 这样即使某次 Save 发生在 Load 之前，也不会把已有记录清空。
    /// </summary>
    private static void MergeChartOffsetsFromDisk()
    {
        // 只在不覆盖内存值的前提下补缺失项
        var disk = new ConfigFile();
        if (disk.Load(AppPaths.UserDataPath(Path)) != Error.Ok) return;
        if (!disk.HasSection(PerChartSection)) return;

        foreach (var key in disk.GetSectionKeys(PerChartSection))
        {
            if (ChartOffsets.ContainsKey(key)) continue;
            var value = disk.GetValue(PerChartSection, key, 0.0);
            if (value.VariantType is Variant.Type.Float or Variant.Type.Int)
                ChartOffsets[key] = Math.Clamp((double)value, MinOffsetMs, MaxOffsetMs);
        }
    }

    private static void MergeChartHitSoundModesFromDisk()
    {
        var disk = new ConfigFile();
        if (disk.Load(AppPaths.UserDataPath(Path)) != Error.Ok) return;
        if (!disk.HasSection(ChartHitSoundSection)) return;

        foreach (var key in disk.GetSectionKeys(ChartHitSoundSection))
        {
            if (ChartHitSoundModes.ContainsKey(key)) continue;
            var value = disk.GetValue(ChartHitSoundSection, key, -1);
            if (value.VariantType != Variant.Type.Int) continue;
            int raw = (int)value;
            if (Enum.IsDefined(typeof(ChartHitSoundMode), raw))
                ChartHitSoundModes[key] = (ChartHitSoundMode)raw;
        }
    }

    /// <summary>
    /// 退出时兜底保存。
    ///
    /// 只在本次会话确实改过设置时才写回：否则一个没动过设置的实例退出时
    /// 会用自己内存里的旧值覆盖另一个实例刚存的新值（多开或编辑器预览时很常见）。
    /// </summary>
    public static void FlushOnExit()
    {
        if (!_modified) return;

        try
        {
            Save();
        }
        catch (Exception e)
        {
            GD.PushWarning($"退出时保存设置失败：{e.Message}");
        }
    }

    /// <summary>本次会话是否改过设置。</summary>
    private static bool _modified;

    /// <summary>标记有改动。所有 Set* 方法都会调它。</summary>
    private static void MarkModified() => _modified = true;

    // ---------- 显示 ----------

    public static void SetResolution(Vector2I resolution)
    {
        _resolution = resolution;
        ApplyDisplay();
        MarkModified();
        Save();
    }

    public static void SetFullscreen(bool fullscreen)
    {
        _fullscreen = fullscreen;
        ApplyDisplay();
        MarkModified();
        Save();
    }

    /// <summary>本次游玩是否临时切到了独占全屏。</summary>
    private static bool _playDisplayOverride;

    /// <summary>
    /// 进入游玩时，在性能模式开启且当前为全屏的情况下切到独占全屏。
    /// 普通 Fullscreen 在 Windows 上仍是 DWM 合成的无边框窗口，
    /// 副屏 QQ 动图、浏览器视频之类的内容会和它抢合成队列；独占全屏可绕开这一层。
    /// </summary>
    public static void ApplyPlayDisplayMode()
    {
        if (!OperatingSystem.IsWindows() || !_performanceMode || !_fullscreen
            || DisplayServer.GetName() == "headless") return;
        if (GetMainWindow() == null) return;

        _playDisplayOverride = true;
        ApplyDisplay();

        var window = GetMainWindow();
        if (window != null
            && DisplayServer.WindowGetMode(window.GetWindowId()) != DisplayServer.WindowMode.ExclusiveFullscreen)
        {
            // 驱动/窗口管理器拒绝独占全屏时回退到普通全屏，不能把玩家卡在黑屏状态。
            _playDisplayOverride = false;
            ApplyDisplay();
            GD.PushWarning("[Perf] 独占全屏不可用，已回退普通全屏");
            return;
        }

        GD.Print("[Perf] Play display mode: ExclusiveFullscreen");
    }

    /// <summary>离开游玩时恢复到设置页选择的普通全屏/窗口模式。</summary>
    public static void RestorePlayDisplayMode()
    {
        if (!_playDisplayOverride) return;
        _playDisplayOverride = false;
        ApplyDisplay();
    }

    public static void SetLanguage(string language)
    {
        _language = language == Loc.En ? Loc.En : Loc.ZhCn;
        Loc.SetLanguage(_language);
        MarkModified();
        Save();
    }

    // ---------- 游玩手感 ----------

    public static void SetScrollMs(double scrollMs)
    {
        _scrollMs = Math.Clamp(scrollMs, MinScrollMs, MaxScrollMs);
        MarkModified();
        Save();
    }

    /// <summary>设置是否启用重试延迟。</summary>
    public static void SetRetryDelayEnabled(bool enabled)
    {
        _retryDelayEnabled = enabled;
        MarkModified();
        Save();
    }

    /// <summary>设置重试延迟（毫秒），按 10ms 步长取整，范围 100~1000ms。</summary>
    public static void SetRetryDelayMs(double ms)
    {
        if (!double.IsFinite(ms)) ms = 600;
        ms = Math.Round(ms / RetryDelayStepMs) * RetryDelayStepMs;
        _retryDelayMs = Math.Clamp(ms, MinRetryDelayMs, MaxRetryDelayMs);
        MarkModified();
        Save();
    }

    /// <summary>设置变速时是否跟随改变音调。</summary>
    public static void SetPitchFollowsRate(bool enabled)
    {
        _pitchFollowsRate = enabled;
        MarkModified();
        Save();
    }

    /// <summary>设置前摇 / 空段落（毫秒），按 100ms 步长取整。</summary>
    public static void SetPreRollMs(double ms)
    {
        ms = Math.Round(ms / PreRollStepMs) * PreRollStepMs;
        _preRollMs = Math.Clamp(ms, MinPreRollMs, MaxPreRollMs);
        MarkModified();
        Save();
    }
    public static void SetGlobalOffsetMs(double offsetMs)
    {
        _globalOffsetMs = Math.Clamp(offsetMs, MinOffsetMs, MaxOffsetMs);
        MarkModified();
        Save();
    }

    public static void SetOffsetAffectsGlobal(bool value)
    {
        _offsetAffectsGlobal = value;
        MarkModified();
        Save();
    }

    public static void SetSkinId(string id)
    {
        _skinId = id ?? SkinLibrary.DefaultId;
        MarkModified();
        Save();
    }

    /// <summary>设置当前判定集（空串 = 跟随谱面 OD）。</summary>
    public static void SetJudgeSetId(string id)
    {
        _judgeSetId = id ?? "";
        ChartDifficulty.Invalidate();
        MarkModified();
        Save();
    }

    /// <summary>开关判定文字的 pop 动画。</summary>
    public static void SetJudgePopupEnabled(bool enabled)
    {
        _judgePopup = enabled;
        MarkModified();
        Save();
    }

    /// <summary>开关界面按键操控（↑/↓ 选择、Enter 确认）。</summary>
    public static void SetUiKeyboardNavigation(bool enabled)
    {
        _uiKeyboardNavigation = enabled;
        MarkModified();
        Save();
    }

    /// <summary>开关「结算界面切换判定集时同步到全局判定集」。</summary>
    public static void SetResultJudgeSyncGlobal(bool enabled)
    {
        _resultJudgeSync = enabled;
        MarkModified();
        Save();
    }

    /// <summary>开关「主菜单按 Esc 退出」。</summary>
    public static void SetEscQuitsOnMainMenu(bool enabled)
    {
        _escQuitsOnMainMenu = enabled;
        MarkModified();
        Save();
    }

    /// <summary>开关主菜单 Esc 退出确认。</summary>
    public static void SetMainMenuEscConfirm(bool enabled)
    {
        _mainMenuEscConfirm = enabled;
        MarkModified();
        Save();
    }

    /// <summary>开关搜索延迟刷新。</summary>
    public static void SetSearchDelayEnabled(bool enabled)
    {
        _searchDelayEnabled = enabled;
        MarkModified();
        Save();
    }

    /// <summary>设置自动回放是否接着选歌界面的预览进度开始。</summary>
    public static void SetAutoplayFromPreview(bool enabled)
    {
        _autoplayFromPreview = enabled;
        MarkModified();
        Save();
    }

    public static void SetReplayClearCover(bool enabled)
    {
        _replayClearCover = enabled;
        MarkModified();
        Save();
    }

    // ---------- 选歌列表显示 ----------

    public static void SetListShowArtist(bool on) { _listShowArtist = on; MarkModified(); Save(); }
    public static void SetListShowDuration(bool on) { _listShowDuration = on; MarkModified(); Save(); }
    public static void SetListShowKeys(bool on) { _listShowKeys = on; MarkModified(); Save(); }
    public static void SetListRowHeight(SongRowHeight h) { _listRowHeight = h; MarkModified(); Save(); }
    public static void SetKeepSelectionOnFilter(bool on) { _keepSelectionOnFilter = on; MarkModified(); Save(); }

    public static void SetRememberSongSelectFilters(bool on)
    {
        if (_rememberSongSelectFilters == on) return;
        _rememberSongSelectFilters = on;
        if (!on) SongSelectStateStore.Delete();
        MarkModified();
        Save();
    }

    // ---------- 跳段 ----------

    public static void SetRestSkipThresholdSec(double sec)
    {
        _restSkipThresholdSec = Math.Clamp(sec, MinRestSkipThreshold, MaxRestSkipThreshold);
        MarkModified();
        Save();
    }

    public static void SetPlayOnLaunch(PlayOnLaunchMode mode)
    {
        _playOnLaunch = mode;
        MarkModified();
        Save();
    }

    public static void SetPlayEnd(PlayEndMode mode)
    {
        _playEnd = mode;
        MarkModified();
        Save();
    }

    /// <summary>设置选歌界面是否按听歌模式播放。</summary>
    public static void SetSongSelectAsPlayer(bool on)
    {
        if (_songSelectAsPlayer == on) return;
        _songSelectAsPlayer = on;
        MarkModified();
        Save();
    }

    /// <summary>记录上次播放的歌曲与进度（供启动续播）。高频调用，标脏但不每次落盘。</summary>
    public static void SetLastSong(string folder, double posMs)
    {
        _lastSongFolder = folder ?? "";
        _lastSongPosMs = Math.Max(0, posMs);
        MarkModified();
    }

    /// <summary>设置搜索延迟秒数（0~1）。</summary>
    public static void SetSearchDelaySeconds(double seconds)
    {
        _searchDelaySeconds = Math.Clamp(seconds, 0, 1);
        MarkModified();
        Save();
    }

    // ---------- 音量 ----------

    public static void SetVolumeMaster(float value) => SetVolumeInternal(ref _volumeMaster, value, AudioBuses.Master);

    public static void SetVolumeMusic(float value) => SetVolumeInternal(ref _volumeMusic, value, AudioBuses.Music);

    public static void SetVolumeSfx(float value) => SetVolumeInternal(ref _volumeSfx, value, AudioBuses.Sfx);

    public static void SetVolumeHitSound(float value) => SetVolumeInternal(ref _volumeHitSound, value, AudioBuses.HitSound);

    /// <summary>设置全局「打击音效」音源。</summary>
    public static void SetHitSoundSource(HitSoundSource source)
    {
        if (!Enum.IsDefined(typeof(HitSoundSource), source) || _hitSoundSource == source) return;
        _hitSoundSource = source;
        MarkModified();
        Save();
    }

    /// <summary>设置失焦时音乐降低的比例（0~1）。渐变由 MusicManager 负责。</summary>
    public static void SetMusicFocusDuck(float value)
    {
        _musicFocusDuck = Math.Clamp(value, 0f, 1f);
        MarkModified();
        Save();
    }

    private static void SetVolumeInternal(ref float field, float value, string bus)
    {
        field = Math.Clamp(value, 0f, 1f);
        AudioBuses.SetVolume(bus, field);
        MarkModified();
        Save();
    }

    /// <summary>把所有音量应用到音频总线上（启动时调用一次）。</summary>
    public static void ApplyVolumes()
    {
        AudioBuses.EnsureCreated();
        AudioBuses.SetVolume(AudioBuses.Master, _volumeMaster);
        AudioBuses.SetVolume(AudioBuses.Music, _volumeMusic);
        AudioBuses.SetVolume(AudioBuses.Sfx, _volumeSfx);
        AudioBuses.SetVolume(AudioBuses.HitSound, _volumeHitSound);
    }

    private static float ReadVolume(ConfigFile config, string key, float fallback)
    {
        var value = config.GetValue(Section, key, fallback);
        if (value.VariantType is Variant.Type.Float or Variant.Type.Int)
            return Math.Clamp((float)(double)value, 0f, 1f);
        return fallback;
    }

    // ---------- 帧率 ----------

    public static void SetFrameMode(FrameMode mode)
    {
        _frameMode = mode;
        ApplyFrameRate();
        MarkModified();
        Save();
    }

    public static void SetFrameLimit(int limit)
    {
        _frameLimit = Math.Clamp(limit, 30, 480);
        if (_frameMode == FrameMode.Limited) ApplyFrameRate();
        MarkModified();
        Save();
    }

    /// <summary>
    /// 进入游玩时的临时帧率覆盖：高刷新显示器下把主循环/输入采样频率拉到限制值的 2 倍，
    /// 既减少按键事件被 165Hz 帧边界量化造成的 6ms 级误差，也给 GPU 保留余量。
    /// 直接跑 1000Hz 会把 GPU 队列塞满，副屏动图一来反而更容易出现帧时间尖刺。
    /// 只在用户选择「限制」且限制值不低于 120 时启用；离开游玩恢复原设置。
    /// </summary>
    private static bool _playFrameOverride;

    private const int PlayFpsMultiplier = 2;
    private const int MinPlayFps = 240;
    private const int MaxPlayFps = 480;

    /// <summary>游玩时实际使用的帧率上限，供设置说明/诊断显示。</summary>
    public static int PlaybackFrameLimit
        => Math.Clamp(_frameLimit * PlayFpsMultiplier, MinPlayFps, MaxPlayFps);

    public static void ApplyPlayFrameRate()
    {
        if (_frameMode != FrameMode.Limited || _frameLimit < 120) return;
        _playFrameOverride = true;
        int target = PlaybackFrameLimit;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = target;
        GD.Print($"[Perf] Play frame cap: {target} FPS (configured {_frameLimit} FPS)");
    }

    public static void RestorePlayFrameRate()
    {
        if (!_playFrameOverride) return;
        _playFrameOverride = false;
        ApplyFrameRate();
    }

    /// <summary>
    /// 应用帧率设置。注意垂直同步在部分机器上会让帧时间严重失配
    /// （实测某台 165Hz 机器开启后掉到约 5FPS），所以默认用「无限制」。
    /// </summary>
    public static void ApplyFrameRate()
    {
        // 首次启动：直接把帧率上限对齐到显示器刷新率
        if (!_frameLimitInitialized && DisplayServer.GetName() != "headless")
        {
            _frameLimitInitialized = true;
            _frameLimit = ScreenRefreshRate();
            _frameMode = FrameMode.Limited;
            Save();
        }

        switch (_frameMode)
        {
            case FrameMode.Vsync:
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled);
                Engine.MaxFps = 0;
                break;

            case FrameMode.Unlimited:
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                Engine.MaxFps = 0;
                break;

            case FrameMode.Limited:
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                Engine.MaxFps = _frameLimit;
                break;
        }
    }

    /// <summary>
    /// 垂直同步的健康检查：某些机器上开启 vsync 后帧率会掉到个位数，
    /// 检测到这种情况就自动退回无限制并提示，避免玩家对着幻灯片玩。
    /// 返回是否发生了降级。
    /// </summary>
    public static bool GuardVsyncHealth()
    {
        if (_frameMode != FrameMode.Vsync) return false;

        // 低于 20FPS 认为 vsync 出了问题（正常 vsync 至少跟随 60Hz）
        if (Engine.GetFramesPerSecond() >= 20) return false;

        _frameMode = FrameMode.Unlimited;
        ApplyFrameRate();
        Save();
        return true;
    }

    /// <summary>解析出当前要用的皮肤对象，找不到时退回内置默认皮肤。</summary>
    public static SkinInfo ResolveSkin()
    {
        if (_skinId.Length > 0)
        {
            var skin = SkinLibrary.Find(_skinId);
            if (skin != null) return skin;
        }

        return new SkinInfo { Id = SkinLibrary.DefaultId, IsDefault = true, Name = Loc.T("skin.default") };
    }

    // ---------- 谱面偏移 ----------

    public static double GetChartOffset(string chartPath)
        => ChartOffsets.TryGetValue(chartPath, out double value) ? value : 0.0;

    public static void SetChartOffset(string chartPath, double offsetMs)
    {
        offsetMs = Math.Clamp(offsetMs, MinOffsetMs, MaxOffsetMs);
        // 不能把 0 从表里删掉：Save() 会先 MergeChartOffsetsFromDisk()，
        // 磁盘上的旧值看到内存里没有这个 key 又会补回来，导致「偏移 +」永远回不到 0。
        // 保留一个 0 值占位，merge 看到 key 存在就不会把旧值救活。
        ChartOffsets[chartPath] = offsetMs;
        MarkModified();
        Save();
    }

    public static void ClearChartOffset(string chartPath)
    {
        SetChartOffset(chartPath, 0);
    }

    /// <summary>谱面最终生效的偏移 = 全局 + 谱面。</summary>
    public static double EffectiveOffset(string chartPath)
        => Math.Clamp(_globalOffsetMs + GetChartOffset(chartPath), MinOffsetMs * 2, MaxOffsetMs * 2);

    // ---------- 谱面打击音 ----------

    public static ChartHitSoundMode GetChartHitSoundMode(string chartPath)
        => ChartHitSoundModes.TryGetValue(chartPath, out var mode) ? mode : ChartHitSoundMode.Settings;

    public static void SetChartHitSoundMode(string chartPath, ChartHitSoundMode mode)
    {
        if (string.IsNullOrEmpty(chartPath)) return;
        if (mode == ChartHitSoundMode.Settings) ChartHitSoundModes.Remove(chartPath);
        else ChartHitSoundModes[chartPath] = mode;
        MarkModified();
        Save();
    }

    // ---------- 窗口 ----------

    /// <summary>屏幕可用区域（已扣除任务栏），用于限制窗口尺寸。</summary>
    public static Vector2I ScreenUsableSize()
    {
        var usable = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen()).Size;
        if (usable.X <= 0 || usable.Y <= 0) usable = DisplayServer.ScreenGetSize();
        return usable;
    }

    /// <summary>窗口化时实际能给的窗口尺寸：设定值超出屏幕可用区域就压到可用区域。</summary>
    public static Vector2I WindowedSize()
    {
        var usable = ScreenUsableSize();
        // 直接顶到可用区域上限即可，不再额外留余量，否则选 1920x1080 会缩成 1872x936 显得没生效
        int maxX = Math.Max(320, usable.X);
        int maxY = Math.Max(240, usable.Y);
        return new Vector2I(Math.Min(_resolution.X, maxX), Math.Min(_resolution.Y, maxY));
    }

    /// <summary>把当前的显示设置应用到窗口上。</summary>
    public static void ApplyDisplay()
    {
        var window = GetMainWindow();
        if (window == null) return;

        if (!_fullscreen) _playDisplayOverride = false;

        if (_fullscreen)
        {
            // 全屏：窗口铺满屏幕，但渲染仍按设定分辨率，画面等比拉伸到全屏。
            // 这是给低配机器留的余地——分辨率调低就是实打实地少渲染像素。
            // 游玩时优先用独占全屏，避免 DWM 把副屏动图合成进同一个呈现队列。
            var mode = _playDisplayOverride && _performanceMode
                ? DisplayServer.WindowMode.ExclusiveFullscreen
                : DisplayServer.WindowMode.Fullscreen;
            DisplayServer.WindowSetMode(mode, window.GetWindowId());
            ApplyRenderScale(window, _resolution, keepAspect: true);
            return;
        }

        // 窗口化：窗口尺寸 = 渲染分辨率（超出屏幕时压缩），画面 1:1。
        // 用户之后手动拉大窗口，画面会等比放大并变糊，这是预期行为。
        var size = WindowedSize();
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetSize(size);
        ApplyRenderScale(window, size, keepAspect: false);
        window.MoveToCenter();
    }

    /// <summary>
    /// 设置渲染分辨率。ContentScaleSize 决定 viewport 实际尺寸，画面再按比例缩放贴合窗口：
    /// 窗口被拉大时画面会变糊，这正是「降低渲染开销」的代价。
    /// </summary>
    private static void ApplyRenderScale(Window window, Vector2I renderSize, bool keepAspect)
    {
        renderSize = new Vector2I(Math.Max(320, renderSize.X), Math.Max(240, renderSize.Y));
        window.ContentScaleSize = renderSize;
        window.ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
        // Fractional = 非整数倍缩放（会糊），但能贴合任意窗口尺寸
        window.ContentScaleStretch = Window.ContentScaleStretchEnum.Fractional;
        // 全屏时保持宽高比留黑边，避免音符与判定线被拉变形；窗口化时跟随窗口比例
        window.ContentScaleAspect = keepAspect
            ? Window.ContentScaleAspectEnum.Keep
            : Window.ContentScaleAspectEnum.Expand;
        AppliedResolution = renderSize;
    }

    /// <summary>启动时调用一次。</summary>
    public static void ApplyOnStartup()
    {
        Load();
        GameLog.SetEnabled(_logEnabled);
        KeyBindings.Load();
        Loc.SetLanguage(_language);
        UI.Ui.SetAccent(new Color(_themeAccent));
        ApplyDisplay();
        ApplyFrameRate();
        ApplyVolumes();
        if (_performanceMode) WindowsPerformance.Apply();
    }

    private static Window? GetMainWindow()
    {
        var tree = Engine.GetMainLoop() as SceneTree;
        return tree?.Root;
    }
}
