using Godot;

using System;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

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

    /// <summary>长条尾巴纹理是否垂直翻转（下滚时用）。</summary>
    public bool FlipHoldTail { get; set; } = true;

    /// <summary>
    /// 面尾拼接渲染（osu 原生机制）。
    ///
    /// osu 的面尾图靠「底部透明留白」把贴图主体推到尾巴位置，
    /// 玩家往往要手动加透明才能对准。开启后自动检测贴图的不透明区域，
    /// 用内容边界对齐尾巴末端，因此不需要手动加透明。
    /// </summary>
    public bool AlignHoldTail { get; set; } = true;

    /// <summary>拼接对齐的额外微调（逻辑像素，正值让尾巴往外伸）。</summary>
    public float HoldTailOffset { get; set; }

    public static SkinTuning Default => new();

    public static SkinTuning Load(SkinInfo skin)
    {
        if (skin.IsDefault) return new SkinTuning();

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
        if (skin.IsDefault) return;

        try
        {
            string path = Path.Combine(skin.FolderPath, FileName);
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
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
