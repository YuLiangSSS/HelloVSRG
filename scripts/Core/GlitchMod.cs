using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 故障（Glitch）：纯视觉 Mod。随机把画面切成方形区块并替换/错位，概率叠加 RGB 色差；
/// 还可把进入游玩前「选歌界面」的截图作为方块素材随机贴到画面上。
/// </summary>
public sealed class GlitchMod : ModDef
{
    public override string Id => "glitch";
    public override string NameKey => "mods.glitch";
    public override string DescKey => "mods.glitchNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("probability", "mods.glitch.probability", 0, 100, 30, 5),
        ModOption.Int("block", "mods.glitch.block", 4, 160, 48, 2),
        ModOption.Int("speed", "mods.glitch.speed", 20, 300, 100, 10),
        ModOption.Int("shift", "mods.glitch.shift", 0, 100, 60, 5),
        ModOption.Int("chromaChance", "mods.glitch.chromaChance", 0, 100, 55, 5),
        ModOption.Int("chromaStrength", "mods.glitch.chromaStrength", 0, 100, 45, 5),
        ModOption.Toggle("useSnapshot", "mods.glitch.useSnapshot", true),
        ModOption.Int("screenChance", "mods.glitch.screenChance", 0, 100, 50, 5),
    };

    public override string Label(GameMods mods) => "GLITCH";
}
