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
        // 折射强度 / 暖光强度
        ModOption.Int("strength", "mods.heatwave.strength", 0, 100, 65, 5),
        // 达到满屏所需的连击数
        ModOption.Int("fullCombo", "mods.heatwave.fullCombo", 10, 1000, 150, 10),
        // 动画速度倍率（%）
        ModOption.Int("speed", "mods.heatwave.speed", 20, 400, 100, 10),
    };

    public override string Label(GameMods mods) => "HEAT";
}
