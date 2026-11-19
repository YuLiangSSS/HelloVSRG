using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 刮风（Wind）：纯视觉 Mod。风把游玩区域像大树一样吹弯（底部不动、越往上偏得越多），
/// 也可以让 HUD 一起倾斜；另有淡淡的风痕飘过。风力可调，微风只是轻微弯曲，
/// 方向可选左 / 右 / 随机。
///
/// 游玩区域弯曲由 <see cref="HelloVSRG.UI.PlayfieldWarpEffect"/> 完成，风痕由
/// <see cref="HelloVSRG.UI.WindLinesOverlay"/> 完成，HUD 倾斜在 PlayScreen 里处理。
/// </summary>
public sealed class WindMod : ModDef
{
    public override string Id => "wind";
    public override string NameKey => "mods.wind";
    public override string DescKey => "mods.windNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Choice("direction", "mods.wind.direction", "right",
            new ModOptionChoice("left", "mods.wind.left"),
            new ModOptionChoice("right", "mods.wind.right"),
            new ModOptionChoice("random", "mods.wind.random"),
            new ModOptionChoice("swing", "mods.wind.swing")),
        ModOption.Choice("curve", "mods.wind.curve", "arc",
            new ModOptionChoice("straight", "mods.wind.curveStraight"),
            new ModOptionChoice("s", "mods.wind.curveS"),
            new ModOptionChoice("arc", "mods.wind.curveArc")),
        ModOption.Int("strength", "mods.wind.strength", 0, 100, 35, 5),
        ModOption.Toggle("bendPlayfield", "mods.wind.bendPlayfield", true),
        ModOption.Toggle("bendHud", "mods.wind.bendHud", true),
        ModOption.Int("gust", "mods.wind.gust", 0, 100, 35, 5),
        ModOption.Int("speed", "mods.wind.speed", 20, 300, 100, 10),
        ModOption.Int("lines", "mods.wind.lines", 0, 100, 35, 5),
        ModOption.Toggle("sound", "mods.wind.sound", true),
        ModOption.Int("soundVolume", "mods.wind.soundVolume", 0, 100, 45, 5),
        ModOption.Toggle("comboLink", "mods.wind.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "WIND";
}
