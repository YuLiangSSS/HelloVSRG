using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 水下（Underwater）：纯视觉 Mod。模拟潜入水底——焦散光影一晃一晃、水波折射、
/// 柔焦模糊、蓝绿色调、深度暗角与上升气泡。可调各效果强度与作用范围（整屏或仅轨道）。
/// </summary>
public sealed class UnderwaterMod : ModDef
{
    public override string Id => "underwater";
    public override string NameKey => "mods.underwater";
    public override string DescKey => "mods.underwaterNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("strength", "mods.underwater.strength", 0, 100, 60, 5),
        ModOption.Int("caustics", "mods.underwater.caustics", 0, 100, 45, 5),
        ModOption.Int("causticsScale", "mods.underwater.causticsScale", 30, 300, 100, 10),
        ModOption.Int("blur", "mods.underwater.blur", 0, 100, 25, 5),
        ModOption.ColorHex("tint", "mods.underwater.tint", "#59B8EB"),
        ModOption.Int("tintStrength", "mods.underwater.tintStrength", 0, 100, 35, 5),
        ModOption.Int("depth", "mods.underwater.depth", 0, 100, 40, 5),
        ModOption.Int("bubbles", "mods.underwater.bubbles", 0, 100, 35, 5),
        ModOption.Int("wobble", "mods.underwater.wobble", 0, 100, 35, 5),
        ModOption.Int("speed", "mods.underwater.speed", 20, 300, 100, 10),
        ModOption.Choice("scope", "mods.underwater.scope", "all",
            new ModOptionChoice("all", "mods.underwater.scopeAll"),
            new ModOptionChoice("tracks", "mods.underwater.scopeTracks")),
        ModOption.Toggle("comboLink", "mods.underwater.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "WATER";
}
