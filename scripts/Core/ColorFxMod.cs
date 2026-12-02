using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 变色（Color FX）：纯视觉 Mod。
///
/// 两种方式：
/// - 双色渐变（gradient）：颜色 A 停住 → 渐变到 B → 停住 → 再渐变回 A，循环往复
///   （类似《泰拉瑞亚》大师模式圣遗物 / 专家宝藏袋物品名的闪烁渐变）。
/// - 彩虹渐变（rainbow）：色相随时间连续流转。
///
/// 作用范围可选「只变音符与长条颜色」（默认）或「整屏染色」。
/// 具体颜色随时间在 <see cref="ColorFx"/> 里计算，渲染由 PlayScreen 完成。
/// </summary>
public sealed class ColorFxMod : ModDef
{
    public override string Id => "colorfx";
    public override string NameKey => "mods.colorfx";
    public override string DescKey => "mods.colorfxNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Choice("mode", "mods.colorfx.mode", "gradient",
            new ModOptionChoice("gradient", "mods.colorfx.modeGradient"),
            new ModOptionChoice("rainbow", "mods.colorfx.modeRainbow")),

        ModOption.Choice("scope", "mods.colorfx.scope", "notes",
            new ModOptionChoice("notes", "mods.colorfx.scopeNotes"),
            new ModOptionChoice("screen", "mods.colorfx.scopeScreen")),

        ModOption.ColorHex("colorA", "mods.colorfx.colorA", "#ff5fa2"),
        ModOption.ColorHex("colorB", "mods.colorfx.colorB", "#ff9f1c"),

        // 双色渐变：每次变色耗时 / 每个颜色停留时间（秒）
        ModOption.Float("fade", "mods.colorfx.fade", 0.1, 5.0, 0.9, 0.05),
        ModOption.Float("hold", "mods.colorfx.hold", 0.0, 5.0, 1.1, 0.05),

        // 彩虹：每秒转几圈色相 / 饱和度 / 亮度
        ModOption.Float("speed", "mods.colorfx.speed", 0.02, 2.0, 0.25, 0.01),
        ModOption.Int("saturation", "mods.colorfx.saturation", 0, 100, 85, 5),
        ModOption.Int("value", "mods.colorfx.value", 0, 100, 100, 5),

        // 整屏染色强度（%），仅 scope=screen 时有效
        ModOption.Int("screenAlpha", "mods.colorfx.screenAlpha", 0, 100, 22, 1),

        // 高级：每列不同相位（彩虹/双色沿轨道波浪）
        ModOption.Toggle("columnWave", "mods.colorfx.columnWave", false),
        ModOption.Float("columnSpread", "mods.colorfx.columnSpread", 0.0, 2.0, 0.15, 0.01),

        // 高级：长条头尾不同色（面头 = 头时刻颜色，面尾 = 尾时刻颜色，面身渐变过渡）
        ModOption.Toggle("holdGradient", "mods.colorfx.holdGradient", false),
    };

    public override string Label(GameMods mods) => "CFX";
}

/// <summary>变色 Mod 的颜色计算（时间 → 颜色）。</summary>
public static class ColorFx
{
    /// <summary>
    /// 根据时间计算当前颜色。
    /// </summary>
    /// <param name="tSeconds">歌曲时间（秒，可负）。</param>
    /// <param name="rainbow">true = 彩虹渐变；false = 双色往返渐变。</param>
    public static Color Compute(double tSeconds, bool rainbow, Color a, Color b,
        double fade, double hold, double speed, double saturation, double value)
    {
        if (rainbow)
        {
            double hue = tSeconds * speed;
            hue -= Math.Floor(hue); // 0..1
            return Color.FromHsv((float)hue, (float)Math.Clamp(saturation, 0, 1), (float)Math.Clamp(value, 0, 1));
        }

        return Gradient(tSeconds, a, b, fade, hold);
    }

    /// <summary>双色往返：A(停 hold) → 渐变到 B(fade) → B(停 hold) → 渐变回 A(fade) → 循环。</summary>
    public static Color Gradient(double tSeconds, Color a, Color b, double fade, double hold)
    {
        fade = Math.Max(0, fade);
        hold = Math.Max(0, hold);
        double cycle = 2.0 * (hold + fade);
        if (cycle < 1e-5) return a;

        double t = tSeconds % cycle;
        if (t < 0) t += cycle;

        if (t < hold) return a;
        t -= hold;

        if (t < fade)
            return a.Lerp(b, (float)(t / fade));
        t -= fade;

        if (t < hold) return b;
        t -= hold;

        if (t < fade)
            return b.Lerp(a, (float)(t / fade));

        return a;
    }
}
