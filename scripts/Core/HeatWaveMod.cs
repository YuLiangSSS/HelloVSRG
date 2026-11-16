using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 热浪（Heat Wave）：纯视觉 Mod。
///
/// 连击越高，热浪的覆盖高度从屏幕底部往上增长，满连击时覆盖整屏。
/// 具体渲染由 <see cref="HelloVSRG.UI.HeatWaveEffect"/> 完成；本类只负责
/// 声明 id、分类与可调参数，Mod 菜单会自动生成对应控件并随存档记录。
/// </summary>
public sealed class HeatWaveMod : ModDef
{
    public override string Id => "heatwave";
    public override string NameKey => "mods.heatwave";
    public override string DescKey => "mods.heatwaveNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        // 整体强度（同时缩放折射与暖光）
        ModOption.Int("strength", "mods.heatwave.strength", 0, 100, 65, 5),
        // 折射幅度倍率（%）
        ModOption.Int("amplitude", "mods.heatwave.amplitude", 10, 300, 100, 10),
        // 波纹密度倍率（%）
        ModOption.Int("frequency", "mods.heatwave.frequency", 20, 300, 100, 10),
        // 动画速度倍率（%）
        ModOption.Int("speed", "mods.heatwave.speed", 20, 400, 100, 10),
        // 暖光/提亮强度（%）
        ModOption.Int("glow", "mods.heatwave.glow", 0, 100, 35, 5),
        // 染色颜色（#rrggbb）
        ModOption.ColorHex("tint", "mods.heatwave.tint", "#FFD9A8"),
        // 染色强度（%）
        ModOption.Int("tintStrength", "mods.heatwave.tintStrength", 0, 100, 100, 5),
        // 色温：0 冷（偏蓝） ↔ 100 暖（偏橙）
        ModOption.Int("temperature", "mods.heatwave.temperature", 0, 100, 50, 5),
        // 覆盖边缘过渡带宽度（%）
        ModOption.Int("softness", "mods.heatwave.softness", 5, 60, 22, 1),
        // 纵向折射比例（%）
        ModOption.Int("vertical", "mods.heatwave.vertical", 0, 100, 40, 5),
        // 模糊强度（%）
        ModOption.Int("blur", "mods.heatwave.blur", 0, 100, 15, 5),
        // 达到满屏所需的连击数（0 = 不需要连击，一直覆盖整屏）
        ModOption.Int("fullCombo", "mods.heatwave.fullCombo", 0, 1000, 150, 10),
        // 覆盖过渡速度（%）：越大覆盖上升/回落越快
        ModOption.Int("ease", "mods.heatwave.ease", 20, 300, 100, 10),
        // 是否连 HUD 一起扭曲（关 = 分数/连击文字保持清晰）
        ModOption.Toggle("distortHud", "mods.heatwave.distortHud", true),
    };

    public override string Label(GameMods mods) => "HEAT";
}
