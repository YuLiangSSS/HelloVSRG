using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 火焰（Fire）：纯视觉 Mod。屏幕下方覆盖烤火效果——升腾的火焰、暖光与火星，
/// 并叠一层高温导致的光线波动/扭曲。可调火势、火焰高度、热扰动强度与速度、
/// 火星密度、火焰颜色，以及是否连 HUD 一起扭曲。
/// </summary>
public sealed class FireMod : ModDef
{
    public override string Id => "fire";
    public override string NameKey => "mods.fire";
    public override string DescKey => "mods.fireNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("strength", "mods.fire.strength", 0, 100, 55, 5),
        ModOption.Int("height", "mods.fire.height", 0, 100, 35, 5),
        ModOption.Int("shimmer", "mods.fire.shimmer", 0, 100, 45, 5),
        ModOption.Int("speed", "mods.fire.speed", 20, 300, 100, 10),
        ModOption.Int("embers", "mods.fire.embers", 0, 100, 40, 5),
        ModOption.ColorHex("color", "mods.fire.color", "#FF7A2F"),
        ModOption.Toggle("distortHud", "mods.fire.distortHud", true),
        ModOption.Toggle("comboLink", "mods.fire.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "FIRE";
}
