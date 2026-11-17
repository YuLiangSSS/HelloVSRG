using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 画面撕裂（Tear）：纯视觉 Mod。随机间歇触发——画面横向断裂、条带错位一小段时间后复原，
/// 隔一阵再次出现。可调幅度、条带数、密度、间隔、持续时长、刷新速度，以及整屏/仅轨道。
/// </summary>
public sealed class TearMod : ModDef
{
    public override string Id => "tear";
    public override string NameKey => "mods.tear";
    public override string DescKey => "mods.tearNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("amount", "mods.tear.amount", 0, 100, 45, 5),
        ModOption.Int("bands", "mods.tear.bands", 2, 60, 14, 1),
        ModOption.Int("chance", "mods.tear.chance", 0, 100, 55, 5),
        ModOption.Int("interval", "mods.tear.interval", 1, 30, 6, 1),
        ModOption.Int("duration", "mods.tear.duration", 30, 1000, 200, 10),
        ModOption.Int("refresh", "mods.tear.refresh", 20, 300, 100, 10),
        ModOption.Toggle("chroma", "mods.tear.chroma", true),
        ModOption.Int("chromaAmount", "mods.tear.chromaAmount", 0, 100, 45, 5),
        ModOption.Choice("scope", "mods.tear.scope", "all",
            new ModOptionChoice("all", "mods.tear.scopeAll"),
            new ModOptionChoice("tracks", "mods.tear.scopeTracks")),
    };

    public override string Label(GameMods mods) => "TEAR";
}
