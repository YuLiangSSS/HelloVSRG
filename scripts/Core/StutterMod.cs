using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 卡顿（Stutter）：纯视觉 Mod。音符下落时假装「帧数不够」——
/// 视觉位置按低帧率更新，note 一顿一顿地跳；判定仍以音频时间为准，不影响成绩。
///
/// 两种模式：
/// - 均匀低帧：视觉始终按「卡顿帧率」更新（如 15fps），全程一顿一顿
/// - 随机掉帧：大部分时间流畅，按概率随机冻结 1~3 个视觉帧间隔
/// </summary>
public sealed class StutterMod : ModDef
{
    public override string Id => "stutter";
    public override string NameKey => "mods.stutter";
    public override string DescKey => "mods.stutterNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Choice("mode", "mods.stutter.mode", "uniform",
            new ModOptionChoice("uniform", "mods.stutter.uniform"),
            new ModOptionChoice("random", "mods.stutter.random")),
        ModOption.Int("fps", "mods.stutter.fps", 3, 60, 15, 1),
        ModOption.Int("drop", "mods.stutter.drop", 0, 100, 30, 5),
    };

    public override string Label(GameMods mods) => "STUT";
}
