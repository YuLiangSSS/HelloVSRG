using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 用户设置：渲染分辨率、窗口模式、语言、滚动速度、音频偏移。
/// 存到 user://settings.cfg，启动时自动读回。快捷键单独存在 keys.cfg。
///
/// 分辨率同时决定「渲染分辨率」和窗口化时的「窗口尺寸」，两者都走 Window.ContentScaleSize：
/// 只改窗口大小不会改变渲染分辨率（stretch 模式下 viewport 是固定基准），
/// 想真正降低显卡负载必须动 ContentScaleSize。
/// </summary>
public static class Settings
{
    private const string Path = "user://settings.cfg";
    private const string Section = "settings";
    private const string PerChartSection = "charts";

    /// <summary>可选渲染分辨率。低档位留给配置不高的机器。</summary>
    public static readonly Vector2I[] Resolutions =
    {
        new(854, 480),
        new(960, 540),
        new(1280, 720),
        new(1600, 900),
        new(1920, 1080),
        new(2560, 1440),
        new(3840, 2160),
    };

    private static readonly Vector2I DefaultResolution = new(1600, 900);

    /// <summary>滚动速度范围：音符从出现到判定线所需的毫秒数。数值越小下落越快。</summary>
    public const double MinScrollMs = 180;
    public const double MaxScrollMs = 1600;

    /// <summary>快捷键单次调整量：1ms，保证微调精度。</summary>
    public const double ScrollStep = 1;

    /// <summary>音频偏移范围（毫秒）。正值 = 音符整体延后。</summary>
    public const double MinOffsetMs = -200;
    public const double MaxOffsetMs = 200;

    /// <summary>快捷键单次调整量：1ms。</summary>
    public const double OffsetStep = 1;

    private static Vector2I _resolution = DefaultResolution;
    private static bool _fullscreen;
    private static string _language = Loc.ZhCn;
    private static double _scrollMs = 700;
    private static double _globalOffsetMs;

    /// <summary>当前选中的皮肤 Id（空串 = 内置默认皮肤）。</summary>
    private static string _skinId = SkinLibrary.DefaultId;

    /// <summary>游玩中按偏移快捷键时，是否同时改全局偏移。</summary>
    private static bool _offsetAffectsGlobal;

    /// <summary>每个谱面的偏移，key = 谱面绝对路径。</summary>
    private static readonly Dictionary<string, double> ChartOffsets = new(StringComparer.OrdinalIgnoreCase);

    public static Vector2I Resolution => _resolution;

    public static bool Fullscreen => _fullscreen;

    public static string Language => _language;

    public static double ScrollMs => _scrollMs;

    public static double GlobalOffsetMs => _globalOffsetMs;

    public static bool OffsetAffectsGlobal => _offsetAffectsGlobal;

    /// <summary>当前皮肤 Id，空串表示内置默认皮肤。</summary>
    public static string SkinId => _skinId;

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

    private static FrameMode _frameMode = FrameMode.Unlimited;
    private static int _frameLimit = 240;

    public static FrameMode FrameRateMode => _frameMode;

    public static int FrameLimit => _frameLimit;

    /// <summary>上一次实际应用出去的渲染分辨率，供设置界面显示。</summary>
    public static Vector2I AppliedResolution { get; private set; }

    public static void Load()
    {
        ChartOffsets.Clear();

        var config = new ConfigFile();
        if (config.Load(Path) != Error.Ok) return;

        var res = config.GetValue(Section, "resolution", DefaultResolution);
        if (res.VariantType == Variant.Type.Vector2I) _resolution = (Vector2I)res;

        _fullscreen = (bool)config.GetValue(Section, "fullscreen", false);
        _scrollMs = Math.Clamp((double)config.GetValue(Section, "scroll_ms", 700.0), MinScrollMs, MaxScrollMs);
        _globalOffsetMs = Math.Clamp((double)config.GetValue(Section, "global_offset_ms", 0.0), MinOffsetMs, MaxOffsetMs);
        _offsetAffectsGlobal = (bool)config.GetValue(Section, "offset_affects_global", false);
        _skinId = (string)config.GetValue(Section, "skin", SkinLibrary.DefaultId);

        int mode = (int)config.GetValue(Section, "frame_mode", (int)FrameMode.Unlimited);
        _frameMode = mode is >= 0 and <= 2 ? (FrameMode)mode : FrameMode.Unlimited;
        _frameLimit = Math.Clamp((int)config.GetValue(Section, "frame_limit", 240), 30, 480);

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
    }

    public static void Save()
    {
        var config = new ConfigFile();
        config.SetValue(Section, "resolution", _resolution);
        config.SetValue(Section, "fullscreen", _fullscreen);
        config.SetValue(Section, "language", _language);
        config.SetValue(Section, "scroll_ms", _scrollMs);
        config.SetValue(Section, "global_offset_ms", _globalOffsetMs);
        config.SetValue(Section, "offset_affects_global", _offsetAffectsGlobal);
        config.SetValue(Section, "skin", _skinId);
        config.SetValue(Section, "frame_mode", (int)_frameMode);
        config.SetValue(Section, "frame_limit", _frameLimit);

        foreach (var pair in ChartOffsets)
            config.SetValue(PerChartSection, pair.Key, pair.Value);

        var err = config.Save(Path);
        if (err != Error.Ok) GD.PushWarning($"设置保存失败：{err}");
    }

    // ---------- 显示 ----------

    public static void SetResolution(Vector2I resolution)
    {
        _resolution = resolution;
        ApplyDisplay();
        Save();
    }

    public static void SetFullscreen(bool fullscreen)
    {
        _fullscreen = fullscreen;
        ApplyDisplay();
        Save();
    }

    public static void SetLanguage(string language)
    {
        _language = language == Loc.En ? Loc.En : Loc.ZhCn;
        Loc.SetLanguage(_language);
        Save();
    }

    // ---------- 游玩手感 ----------

    public static void SetScrollMs(double scrollMs)
    {
        _scrollMs = Math.Clamp(scrollMs, MinScrollMs, MaxScrollMs);
        Save();
    }

    public static void SetGlobalOffsetMs(double offsetMs)
    {
        _globalOffsetMs = Math.Clamp(offsetMs, MinOffsetMs, MaxOffsetMs);
        Save();
    }

    public static void SetOffsetAffectsGlobal(bool value)
    {
        _offsetAffectsGlobal = value;
        Save();
    }

    public static void SetSkinId(string id)
    {
        _skinId = id ?? SkinLibrary.DefaultId;
        Save();
    }

    // ---------- 帧率 ----------

    public static void SetFrameMode(FrameMode mode)
    {
        _frameMode = mode;
        ApplyFrameRate();
        Save();
    }

    public static void SetFrameLimit(int limit)
    {
        _frameLimit = Math.Clamp(limit, 30, 480);
        if (_frameMode == FrameMode.Limited) ApplyFrameRate();
        Save();
    }

    /// <summary>
    /// 应用帧率设置。注意垂直同步在部分机器上会让帧时间严重失配
    /// （实测某台 165Hz 机器开启后掉到约 5FPS），所以默认用「无限制」。
    /// </summary>
    public static void ApplyFrameRate()
    {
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
        if (Math.Abs(offsetMs) < 0.001) ChartOffsets.Remove(chartPath);
        else ChartOffsets[chartPath] = offsetMs;
        Save();
    }

    public static void ClearChartOffset(string chartPath)
    {
        if (ChartOffsets.Remove(chartPath)) Save();
    }

    /// <summary>谱面最终生效的偏移 = 全局 + 谱面。</summary>
    public static double EffectiveOffset(string chartPath)
        => Math.Clamp(_globalOffsetMs + GetChartOffset(chartPath), MinOffsetMs * 2, MaxOffsetMs * 2);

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

        if (_fullscreen)
        {
            // 全屏：窗口铺满屏幕，但渲染仍按设定分辨率，画面等比拉伸到全屏。
            // 这是给低配机器留的余地——分辨率调低就是实打实地少渲染像素。
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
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
        KeyBindings.Load();
        Loc.SetLanguage(_language);
        ApplyDisplay();
        ApplyFrameRate();
    }

    private static Window? GetMainWindow()
    {
        var tree = Engine.GetMainLoop() as SceneTree;
        return tree?.Root;
    }
}
