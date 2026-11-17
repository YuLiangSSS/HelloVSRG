using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 折线波浪（Zigzag）：纯视觉 Mod。和 <see cref="SWaveMod"/> 一样按高度做横向偏移，
/// 但波形不是平滑正弦，而是带尖角的折线（三角波）：轨道被折成一段段直线，转折处是硬拐角。
/// 可调折线段数、幅度、折峰偏移与流动速度。
/// </summary>
public sealed class ZigzagMod : ModDef
{
    public override string Id => "zigzag";
    public override string NameKey => "mods.zigzag";
    public override string DescKey => "mods.zigzagNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        // 折线幅度（负值 = 反方向折）
        ModOption.Int("amplitude", "mods.zigzag.amplitude", -100, 100, 40, 5),
        // 折线段数：一个完整上下来回算一段，越多越密
        ModOption.Int("waves", "mods.zigzag.waves", 1, 12, 3, 1),
        // 折线方向：横向 / 斜向
        ModOption.Choice("direction", "mods.zigzag.direction", "horizontal",
            new ModOptionChoice("horizontal", "mods.zigzag.dirHorizontal"),
            new ModOptionChoice("diagonal", "mods.zigzag.dirDiagonal")),
        // 折峰左右偏移（-100 ~ 100）
        ModOption.Int("crest", "mods.zigzag.crest", -100, 100, 0, 5),
        // 流动速度，0 = 静止（保持固定折线形）
        ModOption.Int("speed", "mods.zigzag.speed", 0, 300, 0, 10),
    };

    public override string Label(GameMods mods) => "ZIG";
}
