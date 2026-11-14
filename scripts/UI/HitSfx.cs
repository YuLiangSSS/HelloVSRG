using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>代码生成的打击音效，避免额外美术/音频资源。</summary>
public sealed class HitSfx
{
    private readonly List<AudioStreamPlayer> _players = new();
    private int _next;

    public HitSfx(Node parent, int voices = 8)
    {
        var stream = BuildClick(880f, 0.055f, 0.35f);

        for (int i = 0; i < voices; i++)
        {
            var player = new AudioStreamPlayer
            {
                Stream = stream,
                VolumeDb = -6f,
                Bus = "Master",
            };
            parent.AddChild(player);
            _players.Add(player);
        }
    }

    public void Play(float pitch = 1f)
    {
        if (_players.Count == 0) return;

        var player = _players[_next];
        _next = (_next + 1) % _players.Count;
        player.PitchScale = pitch;
        player.Play();
    }

    /// <summary>生成一段带指数衰减的 PCM16 单声道点击音。</summary>
    private static AudioStreamWav BuildClick(float frequency, float duration, float volume)
    {
        const int rate = 44100;
        int count = Math.Max(1, (int)(rate * duration));
        var data = new byte[count * 2];
        var rng = new Random(1234);

        for (int i = 0; i < count; i++)
        {
            float t = i / (float)rate;
            float env = Mathf.Exp(-t * 55f);
            // 正弦主体 + 一点噪声，听感更接近敲击而不是纯音
            float wave = Mathf.Sin(Mathf.Tau * frequency * t) * 0.8f
                         + (float)(rng.NextDouble() * 2.0 - 1.0) * 0.2f;
            short sample = (short)Math.Clamp(wave * env * volume * short.MaxValue, short.MinValue, short.MaxValue);
            data[i * 2] = (byte)(sample & 0xFF);
            data[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
            Data = data,
        };
    }
}
