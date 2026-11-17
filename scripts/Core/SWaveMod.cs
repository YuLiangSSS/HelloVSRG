using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// S 形扭曲（Wave）：纯视觉 Mod。把笔直的轨道按高度做正弦横向偏移，
/// 变成波浪 / S 形；可调波浪数量、幅度、流动速度，以及只扭曲轨道还是整屏（含 HUD）。
/// </summary>
public sealed class SWaveMod : ModDef
{
    public override string Id => "swave";
    public override string NameKey => "mods.swave";
    public override string DescKey => "mods.swaveNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        // 扭曲幅度
        ModOption.Int("amplitude", "mods.swave.amplitude", 0, 100, 40, 5),
        // 波浪数量：越多越密，越少越平缓
        ModOption.Int("waves", "mods.swave.waves", 1, 12, 3, 1),
        // 波形方向：横向 / 斜向
        ModOption.Choice("direction", "mods.swave.direction", "horizontal",
            new ModOptionChoice("horizontal", "mods.swave.dirHorizontal"),
            new ModOptionChoice("diagonal", "mods.swave.dirDiagonal")),
        // 波峰左右偏移（-100 ~ 100）
        ModOption.Int("crest", "mods.swave.crest", -100, 100, 0, 5),
        // 流动速度，0 = 静止（保持固定 S 形）
        ModOption.Int("speed", "mods.swave.speed", 0, 300, 0, 10),
        // 只扭曲轨道 / 整屏（含 HUD）
        ModOption.Choice("scope", "mods.swave.scope", "tracks",
            new ModOptionChoice("tracks", "mods.swave.scopeTracks"),
            new ModOptionChoice("all", "mods.swave.scopeAll")),
    };

    public override string Label(GameMods mods) => "WAVE";
}
