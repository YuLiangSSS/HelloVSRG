using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 打击音播放器。按「全局打击音效设置 + 单谱面打击音模式」解析每个音符要播的样本。
/// 支持 osu 的 hitnormal / hitclap / hitfinish / hitwhistle 分层播放。
/// 播放走 HitSound 总线，受「打击音」音量控制。
/// </summary>
public sealed class HitSfx
{
    private readonly List<AudioStreamPlayer> _players = new();
    private int _next;

    /// <summary>皮肤里的打击音；为空时用内置合成音。</summary>
    private AudioStream? _stream;

    private ChartInfo? _chart;
    private ChartHitSoundMode _chartMode = ChartHitSoundMode.Settings;
    private HitSoundSource _hitSoundSource = HitSoundSource.BuiltinClassic;
    private SkinInfo? _skin;
    private bool _chartConfigured;
    private readonly Dictionary<NoteHitSound, HitSoundLayer[]> _layerCache = new();

    public HitSfx(Node parent, int voices = 8)
    {
        AudioBuses.EnsureCreated();

        for (int i = 0; i < voices; i++)
        {
            var player = new AudioStreamPlayer
            {
                VolumeDb = 0f,
                Bus = AudioBuses.HitSound,
            };
            parent.AddChild(player);
            _players.Add(player);
        }
    }

    /// <summary>
    /// 按皮肤配置换打击音。会按 osu 的命名顺序找：
    /// 先看 skin.ini 的 HitSound 设置，再退回 normal-hitnormal。
    /// </summary>
    public void LoadFromSkin(SkinInfo? skin)
    {
        _chartConfigured = false;
        _layerCache.Clear();
        _stream = null;
        if (skin is { IsDefault: false })
            _stream = SkinLibrary.LoadHitSound(skin);

        if (_stream == null) _stream = BuildClick(880f, 0.055f, 0.35f);

        foreach (var player in _players) player.Stream = _stream;
    }

    /// <summary>设置界面「试听」：按当前选择的音源取一声。</summary>
    public void LoadPreview(HitSoundSource source, SkinInfo? skin)
    {
        _chartConfigured = false;
        _layerCache.Clear();
        _stream = HitSoundLibrary.GetPreviewStream(source, skin);
        foreach (var player in _players) player.Stream = _stream;
    }

    /// <summary>进入游玩时按当前谱面和设置装载打击音规则。</summary>
    public void LoadForChart(ChartInfo chart, SkinInfo? skin)
    {
        _chart = chart;
        _skin = skin;
        _chartMode = Settings.GetChartHitSoundMode(chart.ChartPath);
        _hitSoundSource = Settings.HitSoundSource;
        _chartConfigured = true;
        _layerCache.Clear();
        _stream = null;
        foreach (var player in _players) player.Stream = null;
    }

    public void Play(float pitch = 1f)
    {
        if (_players.Count == 0) return;

        var player = _players[_next];
        if (player.Stream == null) return;
        _next = (_next + 1) % _players.Count;
        player.VolumeDb = 0f;
        player.PitchScale = pitch;
        player.Play();
    }

    /// <summary>按这个音符的打击音设置播放（可能同时叠 normal + clap + whistle 等几层）。</summary>
    public void PlayNote(ChartNote note, float pitch = 1f)
    {
        if (!_chartConfigured || _chart == null)
        {
            Play(pitch);
            return;
        }

        if (!_layerCache.TryGetValue(note.HitSound, out var layers))
        {
            layers = HitSoundResolver.Resolve(_chart, note, _chartMode, _hitSoundSource, _skin);
            _layerCache[note.HitSound] = layers;
        }
        foreach (var layer in layers)
        {
            if (layer.Stream == null) continue;
            var player = _players[_next];
            _next = (_next + 1) % _players.Count;
            player.Stream = layer.Stream;
            player.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(layer.Volume, 0.001f, 1f));
            player.PitchScale = pitch;
            player.Play();
        }
    }

    /// <summary>生成一段带指数衰减的 PCM16 单声道点击音。</summary>
    public static AudioStreamWav BuildClick(float frequency, float duration, float volume)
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
