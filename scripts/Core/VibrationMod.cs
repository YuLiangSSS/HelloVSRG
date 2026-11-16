using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 震动（Vibration / Screen Shake）：纯视觉 Mod。
/// 类似 Boss 落地那种地震：按得越快（KPS 越高），屏幕震动越快、越强。
/// 幅度、满震动所需 KPS、震动频率、旋转量、响应速度都可调。
///
/// 实现方式：每帧按当前 KPS 计算强度与相位，直接改写 viewport 的 CanvasTransform
/// （等价于平移/旋转整块画布），在 PlayScreen 中处理。
/// </summary>
public sealed class VibrationMod : ModDef
{
    public override string Id => "vibration";
    public override string NameKey => "mods.vibration";
    public override string DescKey => "mods.vibrationNote";
    public override ModCategory Category => ModCategory.Visual;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("strength", "mods.vibration.strength", 0, 100, 45, 5),
        ModOption.Int("kpsRef", "mods.vibration.kpsRef", 1, 30, 8, 1),
        ModOption.Int("frequency", "mods.vibration.frequency", 20, 300, 100, 10),
        ModOption.Int("rotation", "mods.vibration.rotation", 0, 100, 35, 5),
        ModOption.Int("response", "mods.vibration.response", 10, 300, 100, 10),
    };

    public override string Label(GameMods mods) => "SHAKE";
}
