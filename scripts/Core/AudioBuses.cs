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

    /// <summary>把某条总线的音量设成 0~1 的线性值（内部转 dB）。</summary>
    public static void SetVolume(string bus, float linear)
    {
        EnsureCreated();

        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;

        linear = Math.Clamp(linear, 0f, 1f);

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
