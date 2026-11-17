using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 方波（Square Wave）：纯视觉 Mod。和 <see cref="SWaveMod"/> / <see cref="ZigzagMod"/>
/// 一样按高度做横向偏移，但波形是方波：轨道被分成一段段水平错开的直条，
/// 相邻两段之间是竖直的突变台阶（像方波波形）。
/// 可调方波幅度、周期数、占空比、台阶连接（上下缝隙）、台阶偏移与流动速度。
/// </summary>
public sealed class SquareWaveMod : ModDef
{
    public override string Id => "squarewave";
    public override string NameKey => "mods.squarewave";
    public override string DescKey => "mods.squarewaveNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        // 方波幅度（负值 = 反方向）
        ModOption.Int("amplitude", "mods.squarewave.amplitude", -100, 100, 40, 5),
        // 周期数：纵向一个完整高低算一个周期
        ModOption.Int("waves", "mods.squarewave.waves", 1, 12, 3, 1),
        // 占空比：高电平段占一个周期的比例
        ModOption.Int("duty", "mods.squarewave.duty", 10, 90, 50, 5),
        // 台阶连接：上下两段之间的连接/过渡高度（0 = 硬切完全断开，越大连接越明显）
        ModOption.Int("gap", "mods.squarewave.gap", 0, 10, 2, 1),
        // 方波方向：横向 / 斜向
        ModOption.Choice("direction", "mods.squarewave.direction", "horizontal",
            new ModOptionChoice("horizontal", "mods.squarewave.dirHorizontal"),
            new ModOptionChoice("diagonal", "mods.squarewave.dirDiagonal")),
        // 台阶左右偏移（-100 ~ 100）
        ModOption.Int("crest", "mods.squarewave.crest", -100, 100, 0, 5),
        // 流动速度，0 = 静止
        ModOption.Int("speed", "mods.squarewave.speed", 0, 300, 0, 10),
    };

    public override string Label(GameMods mods) => "SQR";
}
