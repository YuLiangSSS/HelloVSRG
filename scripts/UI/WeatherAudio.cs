using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 天气音效：雨声 / 雷声 / 风声，全部由代码合成，不依赖音频资源。
///
/// - 雨声 / 风声是可无缝循环的环境底噪，音量随雨量/风力缩放
/// - 雷声是一次性轰鸣，闪电时随机音高播放
/// - 走 Sfx 总线，受设置里的「音效」音量与各 Mod 的开关/音量共同控制
/// </summary>
public sealed class WeatherAudio
{
    private static AudioStreamWav? _rainLoop;
    private static AudioStreamWav? _windLoop;
    private static AudioStreamWav? _thunder;

    private readonly AudioStreamPlayer _rainPlayer;
    private readonly AudioStreamPlayer _windPlayer;
    private readonly AudioStreamPlayer[] _thunderPlayers;
    private int _thunderNext;

    public WeatherAudio(Node parent)
    {
        AudioBuses.EnsureCreated();

        _rainLoop ??= BuildRainLoop();
        _windLoop ??= BuildWindLoop();
        _thunder ??= BuildThunder();

        _rainPlayer = new AudioStreamPlayer { Bus = AudioBuses.Sfx, Stream = _rainLoop };
        _windPlayer = new AudioStreamPlayer { Bus = AudioBuses.Sfx, Stream = _windLoop };
        parent.AddChild(_rainPlayer);
        parent.AddChild(_windPlayer);

        _thunderPlayers = new AudioStreamPlayer[3];
        for (int i = 0; i < _thunderPlayers.Length; i++)
        {
            var p = new AudioStreamPlayer { Bus = AudioBuses.Sfx, Stream = _thunder };
            parent.AddChild(p);
            _thunderPlayers[i] = p;
        }
    }

    /// <summary>设置雨声音量（0..1，0 = 停止）。</summary>
    public void SetRainLevel(float level)
    {
        level = Mathf.Clamp(level, 0f, 1f);
        if (level <= 0.002f)
        {
            if (_rainPlayer.Playing) _rainPlayer.Stop();
            return;
        }
        _rainPlayer.VolumeDb = Mathf.LinearToDb(level);
        if (!_rainPlayer.Playing) _rainPlayer.Play();
    }

    /// <summary>设置风声音量（0..1）与风力（影响音高）。</summary>
    public void SetWindLevel(float level, float strength01)
    {
        level = Mathf.Clamp(level, 0f, 1f);
        if (level <= 0.002f)
        {
            if (_windPlayer.Playing) _windPlayer.Stop();
            return;
        }
        _windPlayer.VolumeDb = Mathf.LinearToDb(level);
        _windPlayer.PitchScale = 0.85f + 0.45f * Mathf.Clamp(strength01, 0f, 1f);
        if (!_windPlayer.Playing) _windPlayer.Play();
    }

    /// <summary>播放一次雷声；volume01 = 0 时静音不播。</summary>
    public void PlayThunder(float volume01)
    {
        if (volume01 <= 0.002f) return;
        var player = _thunderPlayers[_thunderNext];
        _thunderNext = (_thunderNext + 1) % _thunderPlayers.Length;
        player.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(volume01, 0f, 1f));
        player.PitchScale = 0.85f + (float)GD.RandRange(0.0, 0.35);
        player.Play();
    }

    public void SetPaused(bool paused)
    {
        _rainPlayer.StreamPaused = paused;
        _windPlayer.StreamPaused = paused;
        if (paused)
            foreach (var p in _thunderPlayers) p.Stop();
    }

    public void StopAll()
    {
        _rainPlayer.Stop();
        _windPlayer.Stop();
        foreach (var p in _thunderPlayers) p.Stop();
    }

    // ---------- 合成 ----------

    private const int Rate = 22050;

    /// <summary>生成可循环的雨声（高通白噪声 + 轻微起伏）。</summary>
    private static AudioStreamWav BuildRainLoop()
    {
        const float seconds = 4f;
        int n = (int)(Rate * seconds);
        int fade = Rate / 4;
        var src = new float[n + fade];
        var rng = new Random(20261117);
        float lp = 0f;

        for (int i = 0; i < src.Length; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += 0.06f * (noise - lp);
            float hiss = noise - lp;                       // 高通后的沙沙声
            float env = 0.78f + 0.22f * Mathf.Sin(Mathf.Tau * t * 0.13f + 0.7f)
                                + 0.08f * Mathf.Sin(Mathf.Tau * t * 0.41f);
            src[i] = hiss * env * 0.55f;
        }

        return BuildLoopWav(src, n, fade);
    }

    /// <summary>生成可循环的风声（低频噪声 + 阵风起伏 + 一点呼啸）。</summary>
    private static AudioStreamWav BuildWindLoop()
    {
        const float seconds = 5f;
        int n = (int)(Rate * seconds);
        int fade = Rate / 3;
        var src = new float[n + fade];
        var rng = new Random(777);
        float lp = 0f, lp2 = 0f, phase = 0f;

        for (int i = 0; i < src.Length; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += 0.02f * (noise - lp);
            lp2 += 0.003f * (noise - lp2);

            float gust = 0.55f + 0.30f * Mathf.Sin(Mathf.Tau * t * 0.18f)
                                + 0.15f * Mathf.Sin(Mathf.Tau * t * 0.47f + 1.1f);
            float whistleFreq = 190f + 70f * Mathf.Sin(Mathf.Tau * t * 0.11f);
            phase += Mathf.Tau * whistleFreq / Rate;
            float whistle = Mathf.Sin(phase) * 0.10f;

            src[i] = (lp * 2.2f + lp2 * 1.4f + whistle) * gust * 0.55f;
        }

        return BuildLoopWav(src, n, fade);
    }

    /// <summary>生成一次性雷声：尖锐炸裂 + 低频滚动。</summary>
    private static AudioStreamWav BuildThunder()
    {
        const float seconds = 2.8f;
        int n = (int)(Rate * seconds);
        var data = new byte[n * 2];
        var rng = new Random(4242);
        float lp = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += 0.012f * (noise - lp);

            float crack = noise * Mathf.Exp(-t * 26f) * 0.75f;
            float rumble = lp * Mathf.Exp(-t * 1.5f) * 2.2f;
            float sub = Mathf.Sin(Mathf.Tau * 46f * t) * Mathf.Exp(-t * 2.2f) * 0.45f;
            float v = Mathf.Clamp((crack + rumble + sub) * 0.72f, -1f, 1f);

            short sample = (short)(v * short.MaxValue);
            data[i * 2] = (byte)(sample & 0xFF);
            data[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = Rate,
            Stereo = false,
            Data = data,
        };
    }

    private static AudioStreamWav BuildLoopWav(float[] src, int n, int fade)
    {
        var data = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            float v = src[i];
            if (i < fade)
            {
                // 尾部淡入开头，消除循环接缝
                float w = i / (float)fade;
                v = src[i] * w + src[n + i] * (1f - w);
            }
            short sample = (short)(Mathf.Clamp(v, -1f, 1f) * short.MaxValue);
            data[i * 2] = (byte)(sample & 0xFF);
            data[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = Rate,
            Stereo = false,
            Data = data,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopBegin = 0,
            LoopEnd = n,
        };
    }
}
