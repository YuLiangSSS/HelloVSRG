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

    private readonly List<AudioStreamPlayer> _players = new();
    private int _next;

    private AudioStream? _click;
    private AudioStream? _switch;

    private UiSounds(Node parent, int voices = 6)
    {
        AudioBuses.EnsureCreated();

        // 点击：短促清脆；切换：稍低一点、更有分量
        _click = HitSfx.BuildClick(1320f, 0.035f, 0.22f);
        _switch = HitSfx.BuildClick(660f, 0.070f, 0.26f);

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

    private void Play(AudioStream? stream, float pitch)
    {
        if (stream == null || _players.Count == 0) return;

        var player = _players[_next];
        _next = (_next + 1) % _players.Count;
        player.Stream = stream;
        player.PitchScale = pitch;
        player.Play();
    }

    /// <summary>
    /// 给一棵界面树里的所有按钮挂上点击音。
    /// 用于界面构建完成后一次性接线。
    /// </summary>
    public static void AttachToButtons(Node root)
    {
        if (root is BaseButton button && button is not KeyBindButton)
        {
            // 避免重复挂
            if (!button.HasMeta("ui_sound"))
            {
                button.SetMeta("ui_sound", true);
                button.Pressed += Click;
            }
        }

        foreach (var child in root.GetChildren()) AttachToButtons(child);
    }
}
