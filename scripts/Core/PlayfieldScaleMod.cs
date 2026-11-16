using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 轨宽缩放（Playfield Scale）：纯视觉 Mod，参考 Ez2Lazer 的
/// <c>ManiaModPlayfieldTransformation</c>。
///
/// 连击越高，整条轨道的宽度按玩家选择变窄或变宽（列中心向中心收拢/外扩），
/// 判定与音符时间完全不变。具体横向缩放在 <c>PlayScreen.PlayArea.EnsureLayout</c> 中应用。
/// </summary>
public sealed class PlayfieldScaleMod : ModDef
{
    public override string Id => "playfieldscale";
    public override string NameKey => "mods.playfieldScale";
    public override string DescKey => "mods.playfieldScaleNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        // 变窄 / 变宽
        ModOption.Choice("direction", "mods.playfieldScale.direction", "narrow",
            new ModOptionChoice("narrow", "mods.playfieldScale.narrow"),
            new ModOptionChoice("wide", "mods.playfieldScale.wide")),
        // 变化幅度：0 不变；100 时变窄到 0.3x / 变宽到 2.0x
        ModOption.Int("strength", "mods.playfieldScale.strength", 0, 100, 70, 5),
        // 达到最大变化所需的连击数
        ModOption.Int("fullCombo", "mods.playfieldScale.fullCombo", 10, 1000, 300, 10),
    };

    public override string Label(GameMods mods) => "PFT";
}
