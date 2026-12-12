using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 音频总线：Master ← Music / Sfx / HitSound。
///
/// Godot 默认只有一条 Master 总线，这里在运行时代码建出另外三条并挂到 Master 下，
/// 这样不需要维护 default_bus_layout.tres 资源，纯代码工程更好维护。
/// </summary>
public static class AudioBuses
{
    public const string Master = "Master";
    public const string Music = "Music";
    public const string Sfx = "Sfx";
    public const string HitSound = "HitSound";

    private static readonly string[] All = { Music, Sfx, HitSound };

    private static bool _initialized;

    /// <summary>Music 总线的变调补偿效果（关闭「变速变调」时使用）。</summary>
    private static AudioEffectPitchShift? _musicPitchEffect;
    private static int _musicPitchEffectIndex = -1;
    private static bool _musicPitchEffectActive;

    // 变调补偿的 FFT 尺寸/过采样。FFT 越小延迟越低；512 + 4x 仍有可接受的音质，
    // 估算延迟 = fft * (1 - 1 / oversampling) / mixRate，PlayScreen 会据此修正判定时钟。
    private const int PitchShiftFftSize = 512;
    private const int PitchShiftOversampling = 4;

    /// <summary>
    /// 当前 Music 总线变调补偿引入的延迟（毫秒）。效果旁路时为 0。
    /// 这是实时时间，换算到谱面时间时还要乘播放速率。
    /// </summary>
    public static double MusicPitchShiftLatencyMs
    {
        get
        {
            if (!_musicPitchEffectActive) return 0.0;
            float mixRate = AudioServer.GetMixRate();
            if (mixRate <= 0f) return 0.0;
            return PitchShiftFftSize * (1.0 - 1.0 / PitchShiftOversampling) * 1000.0 / mixRate;
        }
    }

    /// <summary>各总线由设置决定的基准音量（0~1）。</summary>
    private static readonly Dictionary<string, float> BaseVolumes = new(StringComparer.Ordinal);

    /// <summary>附加增益（例如失焦渐变），最终音量 = 基准音量 × 增益。</summary>
    private static readonly Dictionary<string, float> Gains = new(StringComparer.Ordinal);

    /// <summary>创建总线（幂等）。必须在任何播放器创建之前调用一次。</summary>
    public static void EnsureCreated()
    {
        if (_initialized) return;
        _initialized = true;

        foreach (var name in All)
        {
            if (AudioServer.GetBusIndex(name) >= 0) continue;

            int index = AudioServer.BusCount;
            AudioServer.AddBus(index);
            AudioServer.SetBusName(index, name);
            AudioServer.SetBusSend(index, Master);
        }
    }

    /// <summary>
    /// 设置 Music 总线的变调补偿。传入 1 表示不补偿（效果旁路），
    /// 传入 1/Rate 时抵消 AudioStreamPlayer.PitchScale 带来的音高变化。
    /// </summary>
    public static void SetMusicPitchCompensation(float pitchScale)
    {
        EnsureCreated();

        int bus = AudioServer.GetBusIndex(Music);
        if (bus < 0) return;

        if (_musicPitchEffect == null)
        {
            _musicPitchEffect = new AudioEffectPitchShift
            {
                FftSize = AudioEffectPitchShift.FftSizeEnum.Size512,
                Oversampling = PitchShiftOversampling,
            };
            AudioServer.AddBusEffect(bus, _musicPitchEffect);
            _musicPitchEffectIndex = AudioServer.GetBusEffectCount(bus) - 1;
        }

        bool active = Mathf.Abs(pitchScale - 1f) > 0.0001f;
        _musicPitchEffect.PitchScale = Mathf.Clamp(pitchScale, 0.1f, 4f);
        _musicPitchEffectActive = active;
        if (_musicPitchEffectIndex >= 0)
            AudioServer.SetBusEffectEnabled(bus, _musicPitchEffectIndex, active);
    }

    /// <summary>把某条总线的基准音量设成 0~1 的线性值（内部转 dB）。</summary>
    public static void SetVolume(string bus, float linear)
    {
        EnsureCreated();

        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;

        BaseVolumes[bus] = Math.Clamp(linear, 0f, 1f);
        ApplyVolume(bus);
    }

    /// <summary>
    /// 给某条总线叠加一个 0~1 的增益，和 <see cref="SetVolume"/> 的基准值相乘后生效。
    /// 用于失焦音乐渐变等临时衰减，不会覆盖用户在设置里调的音量。
    /// </summary>
    public static void SetGain(string bus, float gain)
    {
        EnsureCreated();

        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;

        Gains[bus] = Math.Clamp(gain, 0f, 1f);
        ApplyVolume(bus);
    }

    private static void ApplyVolume(string bus)
    {
        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;

        float baseVolume = BaseVolumes.TryGetValue(bus, out float stored) ? stored : 1f;
        float gain = Gains.TryGetValue(bus, out float storedGain) ? storedGain : 1f;
        float linear = Math.Clamp(baseVolume * gain, 0f, 1f);

        // 0 直接静音，避免 log(0)
        AudioServer.SetBusMute(index, linear <= 0.0001f);
        AudioServer.SetBusVolumeDb(index, linear <= 0.0001f
            ? -80f
            : Mathf.LinearToDb(linear));
    }

    /// <summary>取总线当前的线性音量（0~1）。</summary>
    public static float GetVolume(string bus)
    {
        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return 0f;

        if (AudioServer.IsBusMute(index)) return 0f;
        return Mathf.DbToLinear(AudioServer.GetBusVolumeDb(index));
    }
}
