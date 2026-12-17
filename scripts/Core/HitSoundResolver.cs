using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 每种谱面格式自己的打击音识别器。以后新增格式时实现这个接口并加进 <see cref="HitSoundResolver.Providers"/> 即可，
/// 不需要改设置界面或播放逻辑。
/// </summary>
public interface IChartHitSoundProvider
{
    bool Supports(ChartInfo chart);

    /// <summary>用 osu 系音源（osu 默认 / 皮肤打击音）按这个谱面的音符打击音设置取样本。</summary>
    HitSoundLayer[] Resolve(ChartInfo chart, ChartNote note, HitSoundSource source, SkinInfo? skin);

    /// <summary>用「谱面打击音」：按这个谱面自己的打击音设置和谱包内的样本文件取样本。</summary>
    HitSoundLayer[] ResolveChartSamples(ChartInfo chart, ChartNote note, SkinInfo? skin);
}

/// <summary>
/// 打击音解析入口：把「全局音源设置 + 单谱面打击音来源 + 当前音符」解析成要同时播放的样本层。
/// </summary>
public static class HitSoundResolver
{
    private static readonly IChartHitSoundProvider[] Providers =
    {
        new OsuChartHitSoundProvider(),
    };

    public static HitSoundLayer[] Resolve(ChartInfo chart, ChartNote note,
        ChartHitSoundMode chartMode, HitSoundSource globalSource, SkinInfo? skin)
    {
        switch (chartMode)
        {
            case ChartHitSoundMode.None:
                return Array.Empty<HitSoundLayer>();
            case ChartHitSoundMode.Skin:
                return ResolveWithSource(chart, note, HitSoundSource.Skin, skin);
            case ChartHitSoundMode.Chart:
            {
                var provider = FindProvider(chart);
                if (provider != null) return provider.ResolveChartSamples(chart, note, skin);
                // 这个格式还没有专属识别器时，退回「设置打击音」。
                return ResolveWithSource(chart, note, globalSource, skin);
            }
            default:
                return ResolveWithSource(chart, note, globalSource, skin);
        }
    }

    private static HitSoundLayer[] ResolveWithSource(ChartInfo chart, ChartNote note,
        HitSoundSource source, SkinInfo? skin)
    {
        if (source == HitSoundSource.None) return Array.Empty<HitSoundLayer>();

        if (HitSoundLibrary.IsBuiltinSource(source))
        {
            var builtin = HitSoundLibrary.GetBuiltinStream(source);
            return builtin == null ? Array.Empty<HitSoundLayer>() : new[] { new HitSoundLayer(builtin, 1f) };
        }

        var provider = FindProvider(chart);
        if (provider != null) return provider.Resolve(chart, note, source, skin);

        // 非 osu 谱面：使用 osu 系音源时默认统一用 normal-hitnormal.wav，
        // 没有就按 soft-hitnormal.wav -> drum-hitnormal.wav 的顺序找皮肤里的。
        var fallback = source == HitSoundSource.Skin
            ? HitSoundLibrary.GetSkinFallbackStream(skin) ?? HitSoundLibrary.GetOsuDefaultFallbackStream()
            : HitSoundLibrary.GetOsuDefaultFallbackStream();
        return fallback == null ? Array.Empty<HitSoundLayer>() : new[] { new HitSoundLayer(fallback, 1f) };
    }

    private static IChartHitSoundProvider? FindProvider(ChartInfo chart)
    {
        foreach (var provider in Providers)
            if (provider.Supports(chart)) return provider;
        return null;
    }

    /// <summary>osu!mania 的 HitObjects hitSound 位标志 + hitSample 样本组识别。</summary>
    private sealed class OsuChartHitSoundProvider : IChartHitSoundProvider
    {
        public bool Supports(ChartInfo chart) => chart.IsOsu;

        public HitSoundLayer[] Resolve(ChartInfo chart, ChartNote note, HitSoundSource source, SkinInfo? skin)
        {
            var specs = EnumerateNames(note.HitSound);
            var result = new List<HitSoundLayer>(specs.Count);
            foreach (var (name, bank) in specs)
            {
                var stream = source == HitSoundSource.Skin
                    ? HitSoundLibrary.GetSkinSample(skin, bank, name, note.HitSound.SampleIndex)
                      ?? HitSoundLibrary.GetOsuDefaultStream(bank, name, note.HitSound.SampleIndex)
                    : HitSoundLibrary.GetOsuDefaultStream(bank, name, note.HitSound.SampleIndex);
                if (stream != null) result.Add(new HitSoundLayer(stream, VolumeOf(note.HitSound)));
            }
            return result.ToArray();
        }

        public HitSoundLayer[] ResolveChartSamples(ChartInfo chart, ChartNote note, SkinInfo? skin)
        {
            var result = new List<HitSoundLayer>(4);
            foreach (var (name, bank) in EnumerateNames(note.HitSound))
            {
                var stream = HitSoundLibrary.GetBeatmapSample(chart, bank, name, note.HitSound.SampleIndex,
                    name == "hitnormal" ? note.HitSound.Filename : null);
                stream ??= HitSoundLibrary.GetOsuDefaultStream(bank, name, note.HitSound.SampleIndex);
                if (stream != null) result.Add(new HitSoundLayer(stream, VolumeOf(note.HitSound)));
            }
            return result.ToArray();
        }

        /// <summary>
        /// osu 的 hitSound 位标志 → 样本名。
        /// 无标志的普通音符播 hitnormal；有附加音时按 lazer convertSoundType 的顺序加对应样本。
        /// osu!mania 不自动补 layered hitnormal（只有 Normal 位或空标志才有 hitnormal）。
        /// </summary>
        private static List<(string Name, string Bank)> EnumerateNames(NoteHitSound hs)
        {
            var list = new List<(string, string)>(4);
            string mainBank = BankName(hs.Bank);
            string addBank = hs.AdditionBank <= 0 ? mainBank : BankName(hs.AdditionBank);

            if (hs.Flags == HitSoundFlags.None || (hs.Flags & HitSoundFlags.Normal) != 0)
                list.Add(("hitnormal", mainBank));
            if ((hs.Flags & HitSoundFlags.Finish) != 0) list.Add(("hitfinish", addBank));
            if ((hs.Flags & HitSoundFlags.Whistle) != 0) list.Add(("hitwhistle", addBank));
            if ((hs.Flags & HitSoundFlags.Clap) != 0) list.Add(("hitclap", addBank));
            if (list.Count == 0) list.Add(("hitnormal", mainBank));
            return list;
        }

        private static string BankName(int bank) => bank switch
        {
            2 => "soft",
            3 => "drum",
            _ => "normal",
        };

        private static float VolumeOf(NoteHitSound hs)
            => Math.Clamp(hs.Volume <= 0 ? 100 : hs.Volume, 1, 100) / 100f;
    }
}
