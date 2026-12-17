using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// UI 交互音效：按钮点击、切歌等。
/// 播放走 Sfx 总线，受「音效」音量控制；声音由代码合成，不依赖音频资源。
/// </summary>
public sealed class UiSounds
{
    private static UiSounds? _instance;
    private const string CustomSoundMeta = "ui_sound_custom";

    private readonly List<AudioStreamPlayer> _players = new();
    private int _next;

    private AudioStream? _click;
    private AudioStream? _switch;
    private AudioStream? _switchOn;
    private AudioStream? _switchOff;
    private AudioStream? _overlayOpen;
    private AudioStream? _overlayExplode;

    private UiSounds(Node parent, int voices = 6)
    {
        AudioBuses.EnsureCreated();

        // 点击：短促清脆；切换：稍低一点、更有分量
        _click = HitSfx.BuildClick(1320f, 0.035f, 0.22f);
        _switch = HitSfx.BuildClick(660f, 0.070f, 0.26f);
        _switchOn = BuildSwitchStream(true);
        _switchOff = BuildSwitchStream(false);
        _overlayOpen = BuildOverlayOpenStream();
        _overlayExplode = BuildOverlayExplodeStream();

        for (int i = 0; i < voices; i++)
        {
            var player = new AudioStreamPlayer
            {
                VolumeDb = 0f,
                Bus = AudioBuses.Sfx,
                Stream = _click,
            };
            parent.AddChild(player);
            _players.Add(player);
        }
    }

    /// <summary>在 Game 根节点初始化一次。</summary>
    public static void Init(Node parent) => _instance ??= new UiSounds(parent);

    /// <summary>按钮点击音。</summary>
    public static void Click() => _instance?.Play(_instance._click, 1f);

    /// <summary>切换选歌 / 切难度音。</summary>
    public static void Switch() => _instance?.Play(_instance._switch, 1f);

    public static void SwitchOn() => _instance?.Play(_instance._switchOn, 1f);

    public static void SwitchOff() => _instance?.Play(_instance._switchOff, 1f);

    public static void OverlayOpen() => _instance?.Play(_instance._overlayOpen, 1f);

    public static void OverlayExplode() => _instance?.Play(_instance._overlayExplode, 1f);

    private void Play(AudioStream? stream, float pitch)
    {
        if (stream == null || _players.Count == 0) return;

        var player = _players[_next];
        _next = (_next + 1) % _players.Count;
        player.Stream = stream;
        player.PitchScale = pitch;
        player.Play();
    }

    private static AudioStreamWav BuildSwitchStream(bool enabled)
    {
        const float duration = 0.095f;
        float startFrequency = enabled ? 510f : 690f;
        float endFrequency = enabled ? 840f : 390f;
        var random = new Random(enabled ? 4319 : 8271);

        return BuildWave(duration, sampleRate =>
        {
            float attack = Mathf.Min(1f, sampleRate * 420f);
            float envelope = Mathf.Exp(-sampleRate * 27f) * attack;
            float phase = Mathf.Tau * (startFrequency * sampleRate
                + (endFrequency - startFrequency) * sampleRate * sampleRate / (2f * duration));
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            float transient = noise * Mathf.Exp(-sampleRate * 165f) * 0.12f;
            float tone = Mathf.Sin(phase) * 0.72f + Mathf.Sin(phase * 2.02f) * 0.12f;
            return (tone + transient) * envelope * 0.19f;
        });
    }

    private static AudioStreamWav BuildOverlayOpenStream()
    {
        const float duration = 0.24f;
        var random = new Random(2903);

        return BuildWave(duration, sampleRate =>
        {
            float progress = sampleRate / duration;
            float envelope = Mathf.Pow(Mathf.Sin(Mathf.Pi * progress), 0.8f);
            float bodyPhase = Mathf.Tau * (350f * sampleRate + 470f * sampleRate * sampleRate / (2f * duration));
            float shimmerPhase = Mathf.Tau * (1260f * sampleRate + 1040f * sampleRate * sampleRate / (2f * duration));
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            float body = Mathf.Sin(bodyPhase) * 0.62f + Mathf.Sin(bodyPhase * 1.51f) * 0.15f;
            float shimmer = Mathf.Sin(shimmerPhase) * 0.18f;
            float air = noise * Mathf.Exp(-sampleRate * 35f) * 0.035f;
            return (body + shimmer + air) * envelope * 0.16f;
        });
    }

    private static AudioStreamWav BuildOverlayExplodeStream()
    {
        const float duration = 0.58f;
        const int grainCount = 18;
        var random = new Random(6517);
        var grainCenters = new float[grainCount];
        var grainFrequencies = new float[grainCount];
        var grainAmplitudes = new float[grainCount];

        for (int index = 0; index < grainCount; index++)
        {
            grainCenters[index] = 0.025f + (float)random.NextDouble() * 0.34f;
            grainFrequencies[index] = 520f + (float)random.NextDouble() * 1360f;
            grainAmplitudes[index] = 0.018f + (float)random.NextDouble() * 0.026f;
        }

        return BuildWave(duration, sampleRate =>
        {
            float attack = Mathf.Min(1f, sampleRate * 300f);
            float bodyEnvelope = Mathf.Exp(-sampleRate * 7.3f) * attack;
            float bassPhase = Mathf.Tau * (126f * sampleRate - 44f * sampleRate * sampleRate / (2f * duration));
            float bass = (Mathf.Sin(bassPhase) * 0.60f + Mathf.Sin(bassPhase * 1.94f) * 0.12f) * bodyEnvelope;
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            float burst = noise * Mathf.Exp(-sampleRate * 58f) * 0.24f;
            float grains = 0f;

            for (int index = 0; index < grainCount; index++)
            {
                float distance = sampleRate - grainCenters[index];
                float grainEnvelope = Mathf.Exp(-distance * distance * 3400f);
                grains += Mathf.Sin(Mathf.Tau * grainFrequencies[index] * distance)
                    * grainEnvelope * grainAmplitudes[index];
            }

            float tail = noise * Mathf.Exp(-sampleRate * 8.5f) * 0.035f;
            return (bass + burst + grains + tail) * 0.17f;
        });
    }

    private static AudioStreamWav BuildWave(float duration, Func<float, float> sampleAtTime)
    {
        const int sampleRate = 44100;
        int sampleCount = Math.Max(1, (int)(sampleRate * duration));
        var data = new byte[sampleCount * 2];

        for (int index = 0; index < sampleCount; index++)
        {
            float sample = Math.Clamp(sampleAtTime(index / (float)sampleRate), -1f, 1f);
            short pcm = (short)(sample * short.MaxValue);
            data[index * 2] = (byte)(pcm & 0xFF);
            data[index * 2 + 1] = (byte)((pcm >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = sampleRate,
            Stereo = false,
            Data = data,
        };
    }

    /// <summary>
    /// 给一棵界面树里的所有按钮挂上点击音。
    /// 用于界面构建完成后一次性接线。
    /// </summary>
    public static void AttachToButtons(Node root)
    {
        if (!root.HasMeta("ui_sound_child_hook"))
        {
            root.SetMeta("ui_sound_child_hook", true);
            root.ChildEnteredTree += AttachChildButtons;
        }

        if (root is BaseButton button && button is not KeyBindButton && button is not SignalSwitch)
        {
            // 避免重复挂
            if (!button.HasMeta("ui_sound") && !button.HasMeta(CustomSoundMeta))
            {
                button.SetMeta("ui_sound", true);
                button.Pressed += Click;
            }

            if (!button.HasMeta("signal_feedback"))
            {
                var feedback = new SignalButtonFeedback();
                button.SetMeta("signal_feedback", true);
                button.AddChild(feedback);
                button.ButtonDown += () => TriggerButtonFeedback(button, feedback);
            }
        }

        foreach (var child in root.GetChildren()) AttachToButtons(child);
    }

    /// <summary>
    /// 标记按钮自己负责发声：AttachToButtons 不给它挂通用点击音。
    /// 用于「试听」这类要播指定音效的按钮，免得和默认按钮音叠在一起。
    /// </summary>
    public static void MarkCustomSound(BaseButton button) => button.SetMeta(CustomSoundMeta, true);

    private static void AttachChildButtons(Node child) => AttachToButtons(child);

    private static void TriggerButtonFeedback(BaseButton button, SignalButtonFeedback feedback)
    {
        if (!GodotObject.IsInstanceValid(feedback)) return;
        Vector2 mouse = button.GetLocalMousePosition();
        float origin = button.GetRect().HasPoint(mouse) ? mouse.X : button.Size.X * 0.5f;
        feedback.Trigger(origin);
    }
}
