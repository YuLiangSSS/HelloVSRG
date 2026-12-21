using Godot;

using System;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// HUD 元素的布局与外观参数。
/// 参考 YAVSRG 的做法：位置支持「相对轨道」或「相对屏幕」两种锚点，
/// 尺寸/偏移用像素，换分辨率时自动缩放。
/// 存到皮肤目录 hud.json（与 noteskin 微调分开，互不干扰）。
/// </summary>
public sealed class HudConfig
{
    public const string FileName = "hud.json";

    /// <summary>默认皮肤专用的 HUD 配置（游戏目录 UserData 下，不依赖皮肤目录）。</summary>
    private const string UserPath = "hud_default.json";

    // ---------- 元素开关 ----------

    public bool ShowJudgeCounter { get; set; } = true;
    public bool ShowErrorBar { get; set; } = true;
    public bool ShowJudgeText { get; set; } = true;
    public bool ShowCombo { get; set; } = true;
    public bool ShowAccuracy { get; set; } = true;
    public bool ShowReady { get; set; } = true;

    /// <summary>是否显示底部歌曲进度条（原来的顶部进度条已移除）。</summary>
    public bool ShowProgressBar { get; set; } = true;

    // ---------- 底部进度条 ----------

    /// <summary>进度条宽度（像素，基准 1600 宽，居中）。</summary>
    public float ProgressBarWidth { get; set; } = 1200;

    /// <summary>进度条高度（像素，基准 900 高）。</summary>
    public float ProgressBarHeight { get; set; } = 22;

    /// <summary>距屏幕底部的距离（像素）。</summary>
    public float ProgressBarBottom { get; set; } = 6;

    /// <summary>进度条整体透明度 0~1。</summary>
    public float ProgressBarOpacity { get; set; } = 0.9f;

    /// <summary>进度条样式：0=密度波形 1=霓虹渐变 2=分段 3=密度柱状。</summary>
    public int ProgressBarStyle { get; set; } = 0;

    // ---------- 快/慢显示（YuHUDFastSlowDisplay） ----------

    public bool ShowFastSlow { get; set; } = true;

    /// <summary>中心 X 相对轨道中心的偏移（基准 1600 宽）。</summary>
    public float FastSlowX { get; set; } = 0;

    /// <summary>纵向位置（基准 900 高，距顶部）。</summary>
    public float FastSlowY { get; set; } = 360;

    public float FastSlowFontSize { get; set; } = 25;

    /// <summary>Fast / Slow 相对中心的间隙（像素）。</summary>
    public float FastSlowGap { get; set; } = 50;

    /// <summary>淡出时长（毫秒）。</summary>
    public float FastSlowFade { get; set; } = 430;

    /// <summary>true=垂直布局，false=水平布局。</summary>
    public bool FastSlowVertical { get; set; } = false;

    public string FastSlowFastText { get; set; } = "Fast";
    public string FastSlowSlowText { get; set; } = "Slow";
    public string FastSlowFastColor { get; set; } = "#97A5FF";
    public string FastSlowSlowColor { get; set; } = "#D1FF74";

    /// <summary>快/慢颜色风格：0=单色 1=水平渐变 2=垂直渐变。</summary>
    public int FastSlowFastStyle { get; set; } = 0;
    public int FastSlowSlowStyle { get; set; } = 0;

    /// <summary>渐变第二色。</summary>
    public string FastSlowFastColorGrad { get; set; } = "#FFC0CB";
    public string FastSlowSlowColorGrad { get; set; } = "#E0FFFF";

    /// <summary>长条尾部单独文本开关。</summary>
    public bool FastSlowLnSwitch { get; set; } = false;
    public string FastSlowFastTextLn { get; set; } = "Fast";
    public string FastSlowSlowTextLn { get; set; } = "Slow";

    /// <summary>测试预览：显示 TestText。</summary>
    public bool FastSlowTest { get; set; } = false;
    public string FastSlowTestText { get; set; } = "Test";

    /// <summary>一次只显示一个文本。</summary>
    public bool FastSlowOnlyOne { get; set; } = false;

    /// <summary>未击打的 Miss 也显示快/慢（按偏晚处理）。</summary>
    public bool FastSlowShowMiss { get; set; } = false;

    /// <summary>列选择：0=按上下界 1=左半 2=右半 3=中间。</summary>
    public int FastSlowColumnMode { get; set; } = 0;

    public int FastSlowLower { get; set; } = 1;
    public int FastSlowUpper { get; set; } = 18;

    /// <summary>
    /// 快慢显示的判定档阈值：判定为所选档位或更差时显示快/慢。
    /// 值为当前判定集的档位索引（0 = 最好档，默认 0 表示全部显示）。
    /// </summary>
    public int FastSlowJudgeThreshold { get; set; } = 0;

    /// <summary>字体：0=默认 1=Inter。</summary>
    public int FastSlowFont { get; set; } = 0;

    // ---------- 计数条 ----------

    /// <summary>计数条宽度（像素，基准 900p，会随分辨率缩放）。</summary>
    public float JudgeCounterWidth { get; set; } = 200;

    /// <summary>行高。</summary>
    public float JudgeCounterRowHeight { get; set; } = 22;

    /// <summary>距屏幕右缘的距离。</summary>
    public float JudgeCounterRight { get; set; } = 56;

    /// <summary>垂直位置（0 = 顶部，1 = 底部）。</summary>
    public float JudgeCounterY { get; set; } = 0.24f;

    /// <summary>整体透明度 0~1。</summary>
    public float JudgeCounterOpacity { get; set; } = 1.0f;

    // ---------- 误差条 ----------

    /// <summary>误差条宽度（像素，基准 1600 宽）。</summary>
    public float ErrorBarWidth { get; set; } = 720;

    /// <summary>误差条高度。</summary>
    public float ErrorBarHeight { get; set; } = 64;

    /// <summary>距屏幕底部距离。</summary>
    public float ErrorBarBottom { get; set; } = 28;

    /// <summary>透明度。</summary>
    public float ErrorBarOpacity { get; set; } = 1.0f;

    // ---------- 判定文字 ----------

    /// <summary>距判定线的垂直偏移（像素，基准 900p）。</summary>
    public float JudgeTextOffset { get; set; } = 210;

    /// <summary>字号。</summary>
    public int JudgeTextSize { get; set; } = 30;

    /// <summary>判定文字是否播 pop 动画。</summary>
    public bool JudgePopup { get; set; } = true;

    /// <summary>pop 放大倍数。</summary>
    public float JudgePopScale { get; set; } = 1.6f;

    // ---------- 连击 ----------

    public float ComboY { get; set; } = 301;

    public int ComboSize { get; set; } = 60;

    // ---------- 准确率 ----------

    /// <summary>准确率 HUD 的纵向位置（基准 900 高）。沿用旧字段名 ScorePos，保持旧 hud.json 兼容。</summary>
    public float ScorePos { get; set; } = 24;

    public float AccRight { get; set; } = 40;

    // ---------- 文本组件 ----------

    public bool ShowText { get; set; }
    public string TextContent { get; set; } = "Hello VSRG";
    /// <summary>文本左上角 X（基准 1600 宽）。</summary>
    public float TextX { get; set; } = 100;
    /// <summary>文本左上角 Y（基准 900 高）。</summary>
    public float TextY { get; set; } = 100;
    /// <summary>字号（基准 900 高）。</summary>
    public int TextSize { get; set; } = 32;
    /// <summary>文本颜色（#rrggbb）。</summary>
    public string TextColor { get; set; } = "#ffffff";

    // ---------- 图片组件 ----------

    public bool ShowImage { get; set; }
    /// <summary>图片文件名（位于 HudAssets/picture 下）。</summary>
    public string ImageFile { get; set; } = "";
    public float ImageX { get; set; } = 200;
    public float ImageY { get; set; } = 200;
    public float ImageWidth { get; set; } = 240;
    public float ImageHeight { get; set; } = 240;
    public float ImageOpacity { get; set; } = 1f;

    // ---------- KPS 组件 ----------

    /// <summary>是否显示 KPS 组件。</summary>
    public bool ShowKps { get; set; } = true;

    /// <summary>KPS 组件左上角 X（基准 1600 宽）。</summary>
    public float KpsX { get; set; } = 24;

    /// <summary>KPS 组件左上角 Y（基准 900 高）。</summary>
    public float KpsY { get; set; } = 700;

    /// <summary>KPS 组件整体缩放。</summary>
    public float KpsScale { get; set; } = 1.0f;

    /// <summary>拆分模式：每个按键格子单独摆放（用下面的偏移）。</summary>
    public bool KpsSplit { get; set; }

    /// <summary>拆分模式下，每个键格相对默认槽位的 X 偏移（基准 1600 宽）。</summary>
    public float[] KpsKeyX { get; set; } = new float[18];

    /// <summary>拆分模式下，每个键格相对默认槽位的 Y 偏移（基准 900 高）。</summary>
    public float[] KpsKeyY { get; set; } = new float[18];

    // ---------- 缩放辅助 ----------

    /// <summary>
    /// 控件自己的画布尺寸。优先用 Control.Size，而不是整个窗口的 Viewport：
    /// HUD 编辑器会把完整游玩界面嵌进小屏预览，此时两者并不相同。
    /// </summary>
    private static Vector2 CanvasSize(Control c)
    {
        var size = c.Size;
        if (size.X < 1f || size.Y < 1f) size = c.GetViewportRect().Size;
        return size;
    }

    /// <summary>把基准 900p 的值换算到当前画布高度。</summary>
    public static float ScaleY(Control c, float v)
        => v * CanvasSize(c).Y / 900f;

    public static float ScaleX(Control c, float v)
        => v * CanvasSize(c).X / 1600f;

    // ---------- 存取 ----------

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static HudConfig Load(SkinInfo? skin)
    {
        // 默认皮肤没有皮肤目录，HUD 布局存到游戏目录 UserData 下，保证不开皮肤也能自定义并持久化
        if (skin == null || skin.IsDefault)
        {
            try
            {
                string userPath = AppPaths.UserDataPath(UserPath);
                if (!File.Exists(userPath)) return new HudConfig();
                return JsonSerializer.Deserialize<HudConfig>(File.ReadAllText(userPath)) ?? new HudConfig();
            }
            catch (Exception e)
            {
                GD.PushWarning($"默认 HUD 配置读取失败：{e.Message}");
                return new HudConfig();
            }
        }

        try
        {
            string path = Path.Combine(skin.FolderPath, FileName);
            if (!File.Exists(path)) return new HudConfig();

            return JsonSerializer.Deserialize<HudConfig>(File.ReadAllText(path)) ?? new HudConfig();
        }
        catch (Exception e)
        {
            GD.PushWarning($"HUD 配置读取失败：{e.Message}");
            return new HudConfig();
        }
    }

    public static void Save(SkinInfo skin, HudConfig config)
    {
        if (skin == null || skin.IsDefault)
        {
            try
            {
                File.WriteAllText(AppPaths.UserDataPath(UserPath),
                    JsonSerializer.Serialize(config, JsonOptions));
            }
            catch (Exception e)
            {
                GD.PushWarning($"默认 HUD 配置保存失败：{e.Message}");
            }
            return;
        }

        try
        {
            string path = Path.Combine(skin.FolderPath, FileName);
            File.WriteAllText(path, JsonSerializer.Serialize(config, JsonOptions));
        }
        catch (Exception e)
        {
            GD.PushWarning($"HUD 配置保存失败：{e.Message}");
        }
    }

    public static HudConfig ForCurrentSkin() => Load(Settings.ResolveSkin());

    public HudConfig Clone()
    {
        var copy = (HudConfig)MemberwiseClone();
        // 数组要深拷贝，否则拖拽起始快照会和实时配置共享同一份数据
        copy.KpsKeyX = (float[])KpsKeyX.Clone();
        copy.KpsKeyY = (float[])KpsKeyY.Clone();
        return copy;
    }
}
