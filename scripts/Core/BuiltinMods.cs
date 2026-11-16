using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>镜像：可设置「镜像概率」，未命中概率时保留原谱，降低反复同一键型的手癖。</summary>
public sealed class MirrorMod : ModDef
{
    public override string Id => "mirror";
    public override string NameKey => "mods.mirror";
    public override string DescKey => "mods.mirrorNote";
    public override ModCategory Category => ModCategory.Mirror;
    public override int Order => -100;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("chance", "mods.mirrorChance", 0, 100, 100, 5),
        ModOption.Text("seed", "mods.seed"),
    };

    public override void ApplyColumnMap(int[] map, ModContext ctx)
    {
        int chance = Math.Clamp(ctx.Int("chance", 100), 0, 100);
        if (chance <= 0) return;
        if (chance < 100 && ctx.Rng.Next(100) >= chance) return; // 本次不镜像

        for (int i = 0; i < ctx.KeyCount; i++)
            map[i] = ctx.KeyCount - 1 - map[i];
    }

    public override string Label(GameMods mods) => "MIR";
}

/// <summary>随机列：按种子打乱轨道；种子为空时每次游玩都不同。</summary>
public sealed class RandomMod : ModDef
{
    public override string Id => "random";
    public override string NameKey => "mods.random";
    public override string DescKey => "mods.randomNote";
    public override ModCategory Category => ModCategory.Random;
    public override int Order => -100;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Text("seed", "mods.seed"),
    };

    public override void ApplyColumnMap(int[] map, ModContext ctx)
    {
        for (int i = ctx.KeyCount - 1; i > 0; i--)
        {
            int j = ctx.Rng.Next(i + 1);
            (map[i], map[j]) = (map[j], map[i]);
        }
    }

    public override string Label(GameMods mods) => "RND";
}

/// <summary>Constant Speed：忽略谱面所有 BPM / SV 变速。</summary>
public sealed class ConstantSpeedMod : ModDef
{
    public override string Id => "constant";
    public override string NameKey => "mods.constant";
    public override string DescKey => "mods.constantNote";
    public override ModCategory Category => ModCategory.Visual;
    public override bool IgnoresScrollVelocity => true;

    public override string Label(GameMods mods) => "CS";
}

/// <summary>自动游玩（不作为可勾选 Mod，由「自动回放」按钮控制）。</summary>
public sealed class AutoplayMod : ModDef
{
    public override string Id => "autoplay";
    public override string NameKey => "mods.autoplay";
    public override string DescKey => "mods.autoplayNote";
    public override ModCategory Category => ModCategory.Fun;
    public override bool ShowInPanel => false;

    public override string Label(GameMods mods) => "AUTO";
}
