using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>
/// 长条判定机制。参考 YAVSRG 的 HoldMechanics 可插拔设计。
/// </summary>
public enum HoldMechanicKind
{
    /// <summary>
    /// 头尾结合（osu score v1 风格）：头尾各自记误差，
    /// 结算时取「|头| 与头尾均值」双重约束从好到差扫档。
    /// 一个长条只产生一条判定记录。
    /// </summary>
    V1 = 0,

    /// <summary>
    /// 头尾分开（osu score v2 风格）：面头按普通音符判定，
    /// 面尾用「乘数」扩窗后再判。一个长条产生两条判定记录（头一条尾一条）。
    /// </summary>
    V2 = 1,
}

/// <summary>
/// 长条判定机制的参数。跟随当前判定集存档。
///
/// V2 语义（对齐 osu score v2）：
/// - 面头按普通音符判
/// - 面尾窗口 = 普通窗口 × TailWindowMultiplier（osu 默认 1.5x）
/// - 一直按着不松：超过「不松阈值」判 Miss（osu 就是这么惩罚不放尾的）
/// - 未到尾就松手：先算 Miss；如果在「补按窗口」内补按了，
///   最多只能给到「补按档位」（默认倒数第二档）
/// </summary>
public sealed class HoldMechanics
{
    /// <summary>当前机制种类。</summary>
    public HoldMechanicKind Kind = HoldMechanicKind.V1;

    /// <summary>
    /// V2 面尾窗口乘数：面尾窗口 = 普通窗口 × 这个值。
    /// osu score v2 默认 1.5x。
    /// </summary>
    public double TailWindowMultiplier = 1.5;

    /// <summary>
    /// V2「按住不松」阈值：长条尾之后继续按住超过这个毫秒数就判 Miss。
    /// 设 0 表示永不因不松判 Miss（只影响结算延迟）。
    /// </summary>
    public double OverholdMissMs = 120;

    /// <summary>
    /// V2「补按档位」：未到尾松手后如果补按了，最高只能判到这一档。
    /// 用「从最好档数起的索引」，0 = 最好档，1 = 倒数第二好的实义档…
    /// 默认 1（即倒第二档，osu 的行为）。
    /// </summary>
    public int ReboundMaxTier = 1;

    /// <summary>
    /// V2 补按窗口：松手后多久之内补按算有效（毫秒）。超过则维持 Miss。
    /// </summary>
    public double ReboundWindowMs = 200;

    public HoldMechanics Clone() => new()
    {
        Kind = Kind,
        TailWindowMultiplier = TailWindowMultiplier,
        OverholdMissMs = OverholdMissMs,
        ReboundMaxTier = ReboundMaxTier,
        ReboundWindowMs = ReboundWindowMs,
    };
}
