using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 波光（Light Rays）：纯视觉 Mod。从屏幕顶端洒下一道道随水波缓缓晃动的光柱，
/// 顶端最亮、越往下越淡，光柱会随着往下而微微张开。可调：
/// 光的强度、光的密度、往下延伸（照到多深）、往下扩散（张开程度）、
/// 光柱宽度、倾斜角度、摇摆幅度、明暗波动、流动速度、顶部光晕、颜色与作用范围。
///
/// 渲染由 <see cref="HelloVSRG.UI.RaysOverlay"/> 完成（全屏 shader 加色叠加）。
/// </summary>
public sealed class RaysMod : ModDef
{
    public override string Id => "rays";
    public override string NameKey => "mods.rays";
    public override string DescKey => "mods.raysNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("strength", "mods.rays.strength", 0, 100, 55, 5),
        ModOption.Int("density", "mods.rays.density", 10, 100, 55, 5),
        ModOption.Int("depth", "mods.rays.depth", 10, 100, 65, 5),
        ModOption.Int("spread", "mods.rays.spread", 0, 100, 35, 5),
        ModOption.Int("width", "mods.rays.width", 20, 300, 100, 10),
        ModOption.Int("angle", "mods.rays.angle", -40, 40, 0, 1),
        ModOption.Int("sway", "mods.rays.sway", 0, 100, 35, 5),
        ModOption.Int("flicker", "mods.rays.flicker", 0, 100, 45, 5),
        ModOption.Int("speed", "mods.rays.speed", 20, 300, 100, 10),
        ModOption.Int("topGlow", "mods.rays.topGlow", 0, 100, 40, 5),
        ModOption.ColorHex("color", "mods.rays.color", "#A8D8F0"),
        ModOption.Choice("scope", "mods.rays.scope", "all",
            new ModOptionChoice("all", "mods.rays.scopeAll"),
            new ModOptionChoice("tracks", "mods.rays.scopeTracks")),
        ModOption.Toggle("comboLink", "mods.rays.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "RAYS";
}
