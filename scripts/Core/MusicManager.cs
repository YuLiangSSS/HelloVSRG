using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 全局音乐播放器。持有一个常驻 AudioStreamPlayer，负责：
/// - 选歌界面试听、以及「全局播放」开启时跨界面继续播放；
/// - 记录/恢复上次播放的歌曲与进度；
/// - 歌曲播完后的处理：单曲循环 / 随机播放 / 顺序循环。
///
/// 挂在 Game 下常驻，不随界面销毁，所以换界面音乐不会断。
/// </summary>
public sealed partial class MusicManager : Node
{
    public static MusicManager? Instance { get; private set; }

    private AudioStreamPlayer _player = null!;

    /// <summary>曲库（由选歌界面扫描后灌入，供随机/顺序播放用）。</summary>
    private readonly List<SongSet> _library = new();

    /// <summary>当前正在播放的歌曲（为 null 表示没在放）。</summary>
    public SongSet? CurrentSong { get; private set; }

    /// <summary>当前播放用的音频文件路径（用于持久化后再次加载）。</summary>
    private string _audioPath = "";

    /// <summary>当前音频总时长（秒）。</summary>
    public double Duration { get; private set; }

    /// <summary>试听起点（毫秒），歌曲播完或重新打开时从这里开始。</summary>
    private double _startMs;

    /// <summary>最近一次落盘的时间（秒），避免每帧写盘。</summary>
    private double _saveTimer;

    /// <summary>是否因为我们主动 Stop 而停止（区别于自然播完）。</summary>
    private bool _stoppingIntentionally;

    /// <summary>播放中位置（毫秒）。</summary>
    public double PositionMs => _player == null ? 0 : _player.GetPlaybackPosition() * 1000.0;

    public bool IsPlaying => _player != null && _player.Playing;

    private bool _paused;
    private double _pauseMs;

    /// <summary>是否处于「听歌模式」的手动暂停（保留进度）。</summary>
    public bool IsPaused => _paused && CurrentSong != null;

    public void Init()
    {
        Instance = this;
        _player = new AudioStreamPlayer { Bus = AudioBuses.Music, VolumeDb = -10f };
        AddChild(_player);
        _player.Finished += OnFinished;
    }

    /// <summary>由选歌界面把扫描到的曲库交给音乐管理器（供随机/顺序播放）。</summary>
    public void SetLibrary(List<SongSet> songs)
    {
        _library.Clear();
        _library.AddRange(songs);
    }

    public IReadOnlyList<SongSet> Library => _library;

    /// <summary>
    /// 自动续播/切歌时是否从头开始。
    /// 听歌模式（一把把当播放器用）为 true；选歌界面试听为 false（从谱面预览点起）。
    /// 歌曲自然播完后的「单曲循环 / 随机 / 顺序」都遵循这个标记。
    /// </summary>
    public bool AutoAdvanceFromStart { get; set; }

    /// <summary>
    /// 播放一首歌。<paramref name="startMs"/> 小于 0 时用谱面的 PreviewTime 起步。
    /// 选歌界面试听走这里：从谱面预览点开始，续播也按预览点。
    /// </summary>
    public void Play(SongSet song, double startMs) => PlayInternal(song, startMs, fromStart: false);

    /// <summary>从头开始播放（听歌模式切歌 / 重新起播用）。</summary>
    public void PlayFromStart(SongSet song) => PlayInternal(song, 0, fromStart: true);

    private void PlayInternal(SongSet song, double startMs, bool fromStart)
    {
        if (song == null || song.Charts.Count == 0) return;

        var chart = song.Charts[0];
        if (chart.AudioPath.Length == 0) return;

        CurrentSong = song;

        // 只有换了音频文件才重新加载（同一次运行内反复播同一首不用重读）
        if (_audioPath != chart.AudioPath || _player.Stream == null)
        {
            _audioPath = chart.AudioPath;
            _player.Stream = ChartLibrary.LoadAudio(chart.AudioPath);
        }
        if (_player.Stream == null)
        {
            CurrentSong = null;
            return;
        }

        Duration = _player.Stream.GetLength();
        _startMs = startMs >= 0 ? startMs
            : (chart.PreviewTime > 0 ? chart.PreviewTime : 0);
        AutoAdvanceFromStart = fromStart;

        _stoppingIntentionally = false;
        _paused = false;
        _player.Play((float)(_startMs / 1000.0));
        PersistNow();
    }

    /// <summary>听歌模式：暂停并保留当前进度。</summary>
    public void PauseKeep()
    {
        if (!IsPlaying) return;
        _pauseMs = PositionMs;
        _stoppingIntentionally = true;
        _player.Stop();
        _paused = true;
    }

    /// <summary>听歌模式：从暂停处继续。</summary>
    public void ResumeKeep()
    {
        if (!_paused) return;
        _stoppingIntentionally = false;
        _paused = false;
        _player.Play((float)(_pauseMs / 1000.0));
    }

    /// <summary>听歌模式：播放/暂停切换。</summary>
    public void TogglePause()
    {
        if (IsPlaying) PauseKeep();
        else ResumeKeep();
    }

    /// <summary>下一首（顺序，循环）。<paramref name="fromStart"/> 为 true 时从头播放。</summary>
    public void PlayNext(bool fromStart = false)
    {
        if (_library.Count == 0) return;
        int i = CurrentSong == null ? -1 : IndexOf(CurrentSong);
        PlayQueued(_library[(i + 1 + _library.Count) % _library.Count], fromStart);
    }

    /// <summary>上一首（顺序，循环）。<paramref name="fromStart"/> 为 true 时从头播放。</summary>
    public void PlayPrev(bool fromStart = false)
    {
        if (_library.Count == 0) return;
        int i = CurrentSong == null ? 0 : IndexOf(CurrentSong);
        PlayQueued(_library[(i - 1 + _library.Count) % _library.Count], fromStart);
    }

    /// <summary>切到一首指定歌：fromStart 从头，否则按谱面预览点。</summary>
    private void PlayQueued(SongSet song, bool fromStart)
    {
        if (fromStart) PlayFromStart(song);
        else Play(song, -1);
    }

    /// <summary>
    /// 恢复上次播放的歌曲。返回是否成功。
    /// </summary>
    public bool ResumeLast()
    {
        string folder = Settings.LastSongFolder;
        if (folder.Length == 0) return false;

        var song = FindSong(folder);
        if (song == null) return false;

        Play(song, Settings.LastSongPosMs);
        return true;
    }

    /// <summary>随机播放一首（用于启动时「随机播放」或听歌随机切歌）。</summary>
    public bool PlayRandom(bool fromStart = false)
    {
        if (_library.Count == 0) return false;
        var song = _library[Random.Shared.Next(_library.Count)];
        PlayQueued(song, fromStart);
        return true;
    }

    /// <summary>停止并清空当前歌曲（例如进入游玩界面时）。</summary>
    public void Stop(string? reason = null)
    {
        _stoppingIntentionally = true;
        _player?.Stop();
    }

    /// <summary>暂停（保留进度）。</summary>
    public void Pause()
    {
        // 必须先记录位置：Stop 之后 GetPlaybackPosition() 会归零
        if (CurrentSong != null)
            Settings.SetLastSong(CurrentSong.FolderPath, PositionMs);
        _stoppingIntentionally = true;
        _player?.Stop();
    }

    /// <summary>从当前位置继续（如果之前暂停了）。</summary>
    public void ResumeIfPaused()
    {
        if (CurrentSong == null || _player == null) return;
        if (_player.Playing) return;
        if (_player.Stream == null) return;

        float pos = (float)(Settings.LastSongPosMs / 1000.0);
        _stoppingIntentionally = false;
        _player.Play(pos);
    }

    public void Seek(double ms)
    {
        if (_player?.Stream == null) return;
        _player.Seek((float)(Math.Clamp(ms, 0, Duration * 1000.0) / 1000.0));
    }

    private SongSet? FindSong(string folder)
    {
        foreach (var s in _library)
            if (string.Equals(s.FolderPath, folder, StringComparison.OrdinalIgnoreCase))
                return s;
        return null;
    }

    /// <summary>歌曲自然播完：按设置决定下一首。</summary>
    private void OnFinished()
    {
        if (_stoppingIntentionally)
        {
            _stoppingIntentionally = false;
            return;
        }

        switch (Settings.PlayEnd)
        {
            case Settings.PlayEndMode.LoopOne:
                if (CurrentSong != null)
                {
                    // 听歌模式循环从头，试听循环从预览点
                    if (AutoAdvanceFromStart) PlayFromStart(CurrentSong);
                    else Play(CurrentSong, _startMs);
                }
                break;

            case Settings.PlayEndMode.Shuffle:
                if (!PlayRandom(AutoAdvanceFromStart)) StopAfterEnd();
                break;

            case Settings.PlayEndMode.Sequential:
                PlayNextSequential();
                break;
        }
    }

    private void PlayNextSequential()
    {
        if (_library.Count == 0) { StopAfterEnd(); return; }

        int index = CurrentSong == null ? -1 : IndexOf(CurrentSong);
        int next = index < 0 ? 0 : (index + 1) % _library.Count;
        PlayQueued(_library[next], AutoAdvanceFromStart);
    }

    private int IndexOf(SongSet song)
    {
        for (int i = 0; i < _library.Count; i++)
            if (ReferenceEquals(_library[i], song) ||
                string.Equals(_library[i].FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private void StopAfterEnd()
    {
        _stoppingIntentionally = true;
        _player.Stop();
    }

    public override void _Process(double delta)
    {
        if (_player == null || !_player.Playing) return;

        // 每 2 秒把当前进度落盘一次，供下次启动续播
        _saveTimer += delta;
        if (_saveTimer >= 2.0)
        {
            _saveTimer = 0;
            PersistNow();
        }
    }

    private void PersistNow()
    {
        if (CurrentSong == null) return;
        Settings.SetLastSong(CurrentSong.FolderPath, PositionMs);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest || what == NotificationPredelete)
            PersistNow();
    }
}
