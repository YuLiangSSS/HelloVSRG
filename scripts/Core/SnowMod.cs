using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 下雪（Snow）：纯视觉 Mod。屏幕上层飘雪——雪花缓慢下落、左右飘动，
/// 可被风吹得斜着落。可调雪量、下落速度、雪花大小、飘动幅度、
/// 风吹角度、透明度与颜色；可开启连击联动（连击越高雪越大）。
///
/// 渲染由 <see cref="HelloVSRG.UI.SnowOverlay"/> 完成。
/// </summary>
public sealed class SnowMod : ModDef
{
    public override string Id => "snow";
    public override string NameKey => "mods.snow";
    public override string DescKey => "mods.snowNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("amount", "mods.snow.amount", 0, 100, 50, 5),
        ModOption.Int("speed", "mods.snow.speed", 20, 300, 70, 10),
        ModOption.Int("size", "mods.snow.size", 50, 300, 100, 10),
        ModOption.Int("sway", "mods.snow.sway", 0, 100, 60, 5),
        ModOption.Int("angle", "mods.snow.angle", 0, 45, 10, 1),
        ModOption.Int("opacity", "mods.snow.opacity", 20, 100, 90, 5),
        ModOption.ColorHex("color", "mods.snow.color", "#FFFFFF"),
        ModOption.Toggle("comboLink", "mods.snow.comboLink", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "SNOW";
}
