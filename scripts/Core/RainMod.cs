using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 下雨（Rain）：纯视觉 Mod。屏幕上层绘制随机雨丝，可调雨量/速度/长度/倾斜/颜色，
/// 并可开启打雷（全屏白闪）；打雷时可选让音符瞬间变纯黑，利用黑白对比帮助读谱。
///
/// 渲染由 <see cref="HelloVSRG.UI.RainOverlay"/> 完成，闪电计时由 PlayScreen 管理。
/// </summary>
public sealed class RainMod : ModDef
{
    public override string Id => "rain";
    public override string NameKey => "mods.rain";
    public override string DescKey => "mods.rainNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("amount", "mods.rain.amount", 0, 100, 50, 5),
        ModOption.Int("speed", "mods.rain.speed", 20, 300, 100, 10),
        ModOption.Int("opacity", "mods.rain.opacity", 0, 100, 60, 5),
        ModOption.Int("length", "mods.rain.length", 20, 250, 100, 10),
        ModOption.Int("angle", "mods.rain.angle", 0, 45, 12, 1),
        ModOption.ColorHex("color", "mods.rain.color", "#BCD6FF"),
        ModOption.Toggle("thunder", "mods.rain.thunder", false),
        ModOption.Int("thunderMin", "mods.rain.thunderMin", 3, 120, 15, 1),
        ModOption.Int("thunderMax", "mods.rain.thunderMax", 3, 180, 35, 1),
        ModOption.Int("flashMs", "mods.rain.flashMs", 40, 400, 140, 10),
        ModOption.Toggle("flashBlackNotes", "mods.rain.flashBlackNotes", true),
        ModOption.Toggle("sound", "mods.rain.sound", true),
        ModOption.Int("soundVolume", "mods.rain.soundVolume", 0, 100, 55, 5),
        ModOption.Toggle("soundThunder", "mods.rain.soundThunder", true),
        ModOption.Toggle("comboRain", "mods.rain.comboRain", false),
        ModOption.Toggle("comboThunder", "mods.rain.comboThunder", false),
        ModOption.Int("comboFull", "mods.comboFull", 10, 2000, 150, 10),
    };

    public override string Label(GameMods mods) => "RAIN";
}
