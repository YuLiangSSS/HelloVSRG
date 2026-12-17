using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>音频设置里「打击音效」可选的音源。数值会写进 settings.cfg。</summary>
public enum HitSoundSource
{
    BuiltinClassic = 0,
    BuiltinCrisp = 1,
    BuiltinWood = 2,
    BuiltinDeep = 3,
    BuiltinGlass = 4,
    Skin = 5,
    OsuDefault = 6,
    None = 7,
}

/// <summary>单个谱面的打击音来源设置（选歌界面「谱面设置」里的下拉框）。</summary>
public enum ChartHitSoundMode
{
    Chart = 0,
    Settings = 1,
    Skin = 2,
    None = 3,
}

/// <summary>osu! 谱面 HitObjects 行第 5 列 hitSound 的位标志。</summary>
[Flags]
public enum HitSoundFlags
{
    None = 0,
    Normal = 1,
    Whistle = 2,
    Finish = 4,
    Clap = 8,
}

/// <summary>从 .osu HitObjects 行解析出的、已经按时间点补全默认值的打击音配置。</summary>
public struct NoteHitSound
{
    /// <summary>hitSound 位标志：Normal=1 / Whistle=2 / Finish=4 / Clap=8。</summary>
    public HitSoundFlags Flags;

    /// <summary>主样本组：1 normal / 2 soft / 3 drum。</summary>
    public int Bank;

    /// <summary>附加音样本组（Whistle / Finish / Clap 用）：1 normal / 2 soft / 3 drum。</summary>
    public int AdditionBank;

    /// <summary>自定义样本序号（>=2 时会在文件名后加序号）。</summary>
    public int SampleIndex;

    /// <summary>该音符的样本音量：0~100。</summary>
    public int Volume;

    /// <summary>hitSample 的 filename 字段（自定义样本文件），没有则为空。</summary>
    public string? Filename;
}

/// <summary>一次打击要同时播放的一层声音：流 + 该层线性音量（0~1）。</summary>
public readonly struct HitSoundLayer
{
    public readonly AudioStream Stream;
    public readonly float Volume;

    public HitSoundLayer(AudioStream stream, float volume)
    {
        Stream = stream;
        Volume = volume;
    }
}
