using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 沙尘暴（Sandstorm）：纯视觉 Mod。漫天沙尘——飞沙贴地高速掠过、
/// 沙雾罩黄整屏（越靠下越浓）、几道尘带横向滚动，阵风让沙暴一阵一阵。
/// 可调沙暴强度、飞沙密度、沙雾浓度、阵风起伏、风速、风向与沙尘颜色；
/// 可开启连击联动（连击越高沙暴越猛）。风声复用刮风的合成音效。
///
/// 渲染由 <see cref="HelloVSRG.UI.SandstormOverlay"/> 完成。
/// </summary>
public sealed class SandstormMod : ModDef
{
    public override string Id => "sandstorm";
    public override string NameKey => "mods.sandstorm";
    public override string DescKey => "mods.sandstormNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("strength", "mods.sandstorm.strength", 0, 100, 55, 5),
        ModOption.Int("particles", "mods.sandstorm.particles", 0, 100, 60, 5),
        ModOption.Int("haze", "mods.sandstorm.haze", 0, 100, 45, 5),
        ModOption.Int("gust", "mods.sandstorm.gust", 0, 100, 45, 5),
        ModOption.Int("speed", "mods.sandstorm.speed", 20, 300, 120, 10),
        ModOption.Choice("direction", "mods.sandstorm.direction", "right",
            new ModOptionChoice("right", "mods.sandstorm.dirRight"),
            new ModOptionChoice("left", "mods.sandstorm.dirLeft")),
        ModOption.ColorHex("color", "mods.sandstorm.color", "#C89B5E"),
        ModOption.Toggle("sound", "mods.sandstorm.sound", true),
        ModOption.Int("soundVolume", "mods.sandstorm.soundVolume", 0, 100, 45, 5),
        ModOption.Toggle("comboLink", "mods.sandstorm.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "SAND";
}
