using Godot;

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HelloVSRG.Core;

/// <summary>面尾渲染方式。以后新增模式时只需追加枚举值，并在皮肤编辑器里补对应文案。</summary>
public enum HoldTailRenderMode
{
    /// <summary>拼接自动对齐：自动检测面尾贴图的不透明内容，把内容底边对齐到长条末端。本游戏扩展，不是 osu 原生机制。</summary>
    StitchAuto = 0,

    /// <summary>osu 原生：整张贴图以尾巴位置为中心绘制，保留贴图自身的透明留白。</summary>
    OsuNative = 1,
}

/// <summary>轨道光效（按下时的渐变光）的颜色来源。</summary>
public enum LaneLightColorSource
{
    /// <summary>使用皮肤自带的 ColumnLight（ColourLightN）颜色。</summary>
    Skin = 0,

    /// <summary>使用游戏设置里的自定义轨道光颜色。</summary>
    Custom = 1,

    /// <summary>不使用轨道光效。</summary>
    Off = 2,
}

/// <summary>
/// 皮肤微调参数。参考 YAVSRG 的 noteskin 配置：
/// 只存「相对布局量」（列宽比例等），这样换分辨率不用重调。
///
/// 存到皮肤目录下的 hellovsrgtuning.json，不影响原 skin.ini，
/// 重载皮肤时也一起读回来。
///
/// 注意：字段必须是 **属性**（get/set），System.Text.Json 默认不序列化裸字段。
/// </summary>
public sealed class SkinTuning
{
    public const string FileName = "hellovsrgtuning.json";

    /// <summary>长条缩尾：单位是列宽比例。正值缩短尾巴，负值加长。范围 -1.0 ~ 3.0。</summary>
    public float HoldTrim { get; set; }

    /// <summary>列宽整体缩放（相对 skin.ini 的 ColumnWidth）。</summary>
    public float ColumnWidthScale { get; set; } = 1.0f;

    /// <summary>列间距缩放。</summary>
    public float ColumnSpacingScale { get; set; } = 1.0f;

    /// <summary>判定线位置（占画布高度的比例）。</summary>
    public float JudgeLineRatio { get; set; } = 0.84f;

    /// <summary>音符高度缩放。</summary>
    public float NoteHeightScale { get; set; } = 1.0f;

    /// <summary>长条断面身后的变暗程度（0 = 不变色，1 = 完全变暗）。</summary>
    public float BrokenBodyFade { get; set; } = 0.55f;

    /// <summary>长条尾巴纹理是否垂直翻转（下滚时用）。</summary>
    public bool FlipHoldTail { get; set; } = true;

    /// <summary>
    /// 旧版「拼接自动对齐」开关。保留它只为兼容已有的 hellovsrgtuning.json：
    /// 旧存档没有 TailRenderMode 字段时，用它迁移到对应渲染方式。
    /// </summary>
    public bool AlignHoldTail { get; set; } = true;

    /// <summary>
    /// 面尾渲染方式（HoldTailRenderMode）。-1 = 旧存档没有该字段，按 AlignHoldTail 迁移。
    /// </summary>
    public int TailRenderMode { get; set; } = -1;

    /// <summary>实际生效的面尾渲染方式。</summary>
    [JsonIgnore]
    public HoldTailRenderMode EffectiveTailRenderMode
    {
        get
        {
            if (Enum.IsDefined(typeof(HoldTailRenderMode), TailRenderMode))
                return (HoldTailRenderMode)TailRenderMode;
            return AlignHoldTail ? HoldTailRenderMode.StitchAuto : HoldTailRenderMode.OsuNative;
        }
    }

    /// <summary>切换面尾渲染方式，同时同步旧字段供旧版本/旧存档读取。</summary>
    public void SetTailRenderMode(HoldTailRenderMode mode)
    {
        TailRenderMode = (int)mode;
        AlignHoldTail = mode == HoldTailRenderMode.StitchAuto;
    }

    /// <summary>拼接对齐的额外微调（逻辑像素，正值让尾巴往外伸）。仅拼接自动对齐模式生效。</summary>
    public float HoldTailOffset { get; set; }

    /// <summary>
    /// 短面自动消除面尾。
    /// 关闭（默认）：面身过短时仍绘制面尾，只把面尾缩进面头，露出一小截面尾；
    /// 开启：面身被压缩完毕的短面直接不再绘制面身与面尾，只保留面头。
    /// </summary>
    public bool HideShortHoldTail { get; set; }

    // ---------- 上隐 / 下隐（视觉，不做成 Mod） ----------

    /// <summary>上隐（Sudden）：顶部隐藏区域高度，占「判定线到屏幕顶部」的比例（0~0.9）。</summary>
    public float SuddenHeight { get; set; } = 0.18f;

    /// <summary>是否启用上隐。</summary>
    public bool SuddenEnabled { get; set; }

    /// <summary>上隐高度是否跟随当前 SV 倍率缩放（参考 beatoraja 上隐跟随 SV）。</summary>
    public bool SuddenFollowSv { get; set; }

    /// <summary>下隐（Hidden）：判定线上方隐藏区域高度比例（0~0.9）。</summary>
    public float HiddenHeight { get; set; } = 0.12f;

    /// <summary>是否启用下隐。</summary>
    public bool HiddenEnabled { get; set; }

    /// <summary>下隐高度是否跟随当前 SV 倍率缩放（beatoraja 没有，这里补上）。</summary>
    public bool HiddenFollowSv { get; set; }

    /// <summary>上隐形式：true = 渐变淡入（矩形渐变带 = 淡入时长），false = 纯色块硬切。</summary>
    public bool SuddenGradient { get; set; } = true;

    /// <summary>下隐形式：true = 渐变淡出，false = 纯色块硬切。</summary>
    public bool HiddenGradient { get; set; } = true;

    // ---------- 音符判定后的消失方式（纯视觉/手感偏好） ----------

    /// <summary>米（单点）判定后的消失方式：0 = 滚出屏幕，1 = 命中瞬间，2 = 过判定线。</summary>
    public int TapDisappear { get; set; } = 1;

    /// <summary>面尾结算后的消失方式：0 = 滚出屏幕（默认，判 Miss 后不整根突然消失），1 = 结算瞬间，2 = 过判定线。</summary>
    public int HoldTailDisappear { get; set; } = 0;

    // ---------- 轨道光效（按下时从判定线向上渐隐，不再整条轨道闪烁） ----------

    /// <summary>光效高度，占判定线到顶部距离的比例（0.02 ~ 0.8）。</summary>
    public float LaneLightHeight { get; set; } = 0.18f;

    /// <summary>光效最大不透明度（0~1）。</summary>
    public float LaneLightOpacity { get; set; } = 0.55f;

    /// <summary>旧版：是否跟随皮肤自带的 ColumnLight 颜色。保留用于兼容旧存档。</summary>
    public bool LaneLightUseSkinColor { get; set; } = true;

    /// <summary>
    /// 轨道光效颜色来源（LaneLightColorSource）。-1 = 旧存档没有该字段，按 LaneLightUseSkinColor 迁移。
    /// </summary>
    public int LaneLightColorMode { get; set; } = -1;

    /// <summary>实际生效的轨道光效颜色来源。</summary>
    [JsonIgnore]
    public LaneLightColorSource EffectiveLaneLightColorSource
    {
        get
        {
            if (Enum.IsDefined(typeof(LaneLightColorSource), LaneLightColorMode))
                return (LaneLightColorSource)LaneLightColorMode;
            return LaneLightUseSkinColor ? LaneLightColorSource.Skin : LaneLightColorSource.Custom;
        }
    }

    public void SetLaneLightColorSource(LaneLightColorSource source)
    {
        LaneLightColorMode = (int)source;
        LaneLightUseSkinColor = source == LaneLightColorSource.Skin;
    }

    /// <summary>自定义光效颜色（hex，LaneLightColorSource.Custom 时生效）。</summary>
    public string LaneLightColor { get; set; } = "ff5838";

    public static SkinTuning Default => new();

    private const string UserPath = "skin_tuning_default.json";

    public static SkinTuning Load(SkinInfo skin)
    {
        // 默认皮肤没有皮肤目录，微调存到游戏目录 UserData，保证内置皮肤也能用上隐/下隐
        if (skin.IsDefault)
        {
            try
            {
                string userPath = AppPaths.UserDataPath(UserPath);
                if (!File.Exists(userPath)) return new SkinTuning();
                return JsonSerializer.Deserialize<SkinTuning>(File.ReadAllText(userPath)) ?? new SkinTuning();
            }
            catch (Exception e)
            {
                GD.PushWarning($"默认皮肤微调读取失败：{e.Message}");
                return new SkinTuning();
            }
        }

        try
        {
            string path = Path.Combine(skin.FolderPath, FileName);
            if (!File.Exists(path)) return new SkinTuning();

            var tuning = JsonSerializer.Deserialize<SkinTuning>(File.ReadAllText(path));
            return tuning ?? new SkinTuning();
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤微调读取失败：{e.Message}");
            return new SkinTuning();
        }
    }

    public static void Save(SkinInfo skin, SkinTuning tuning)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        if (skin.IsDefault)
        {
            try
            {
                File.WriteAllText(AppPaths.UserDataPath(UserPath),
                    JsonSerializer.Serialize(tuning, options));
            }
            catch (Exception e)
            {
                GD.PushWarning($"默认皮肤微调保存失败：{e.Message}");
            }
            return;
        }

        try
        {
            string path = Path.Combine(skin.FolderPath, FileName);
            File.WriteAllText(path, JsonSerializer.Serialize(tuning, options));
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤微调保存失败：{e.Message}");
        }
    }

    /// <summary>当前激活皮肤对应的微调参数（供游玩界面读取）。</summary>
    public static SkinTuning ForCurrentSkin()
        => Load(Settings.ResolveSkin());
}
