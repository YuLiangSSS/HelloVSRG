using Godot;

namespace HelloVSRG.Core;

/// <summary>
/// 音乐总线频谱采样：给听歌模式的可视化用。
/// 在 Music 总线上挂一个 AudioEffectSpectrumAnalyzer，逐帧取若干频段的幅度。
/// 无音频设备 / 取不到数据时返回 false，调用方用合成波形兜底。
/// </summary>
public static class AudioSpectrum
{
    private static int _bus = -1;
    private static int _effect = -1;

    public static void Ensure()
    {
        if (_bus >= 0 && _effect >= 0) return;

        _bus = AudioServer.GetBusIndex(AudioBuses.Music);
        if (_bus < 0) return;

        for (int i = 0; i < AudioServer.GetBusEffectCount(_bus); i++)
        {
            if (AudioServer.GetBusEffect(_bus, i) is AudioEffectSpectrumAnalyzer)
            {
                _effect = i;
                return;
            }
        }

        var eff = new AudioEffectSpectrumAnalyzer { BufferLength = 0.12f };
        AudioServer.AddBusEffect(_bus, eff);
        _effect = AudioServer.GetBusEffectCount(_bus) - 1;
    }

    /// <summary>采样到 outBands（0~1）。成功返回 true。</summary>
    public static bool Sample(float[] outBands)
    {
        Ensure();
        if (_bus < 0 || _effect < 0) return false;

        if (AudioServer.GetBusEffectInstance(_bus, _effect) is not AudioEffectSpectrumAnalyzerInstance inst)
            return false;

        int n = outBands.Length;
        const float fmin = 40f;
        const float fmax = 16000f;
        for (int i = 0; i < n; i++)
        {
            float f0 = fmin * Mathf.Pow(fmax / fmin, (float)i / n);
            float f1 = fmin * Mathf.Pow(fmax / fmin, (float)(i + 1) / n);
            Vector2 mag = inst.GetMagnitudeForFrequencyRange(f0, f1, AudioEffectSpectrumAnalyzerInstance.MagnitudeMode.Average);
            float m = (mag.X + mag.Y) * 0.5f;
            outBands[i] = Mathf.Clamp(m * 4f, 0f, 1f);
        }
        return true;
    }
}
