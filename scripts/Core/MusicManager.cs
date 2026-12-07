using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 全局音乐播放器。持有一个常驻 AudioStreamPlayer，负责：
/// - 选歌界面试听、以及跨界面继续播放；
/// - 记录/恢复上次播放的歌曲与进度；
/// - 歌曲播完后的处理：选歌界面里循环当前预览；其余界面按全局切歌方式（单曲循环 / 随机 / 循环）。
///
/// 挂在 Game 下常驻，不随界面销毁，所以换界面音乐不会断。
/// </summary>
public sealed partial class MusicManager : Node
{
    public static MusicManager? Instance { get; private set; }

    private AudioStreamPlayer _player = null!;

    /// <summary>失焦音量渐变的时长（秒）。降低与恢复共用同一速度。</summary>
    public const float FocusFadeSeconds = 0.35f;

    /// <summary>当前窗口是否处于焦点状态。</summary>
    private bool _applicationFocused = true;

    /// <summary>当前音乐增益：聚焦为 1，失焦时逐渐降到 1 - 设定的降低比例。</summary>
    private float _focusGain = 1f;

    /// <summary>已经写到音频总线上的增益，避免每帧重复设置。</summary>
    private float _appliedFocusGain = -1f;

    /// <summary>曲库（由选歌界面扫描后灌入，供随机/顺序播放用）。</summary>
    private readonly List<SongSet> _library = new();

    /// <summary>当前正在播放的歌曲（为 null 表示没在放）。</summary>
    public SongSet? CurrentSong { get; private set; }

    /// <summary>当前正在播放的难度（倍速版本可能对应不同音频）。</summary>
    public ChartInfo? CurrentChart { get; private set; }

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

    /// <summary>
    /// 游玩结束后接管当前歌曲：播放到本曲结束就停，不进入全局切歌。
    /// </summary>
    private bool _stopAfterCurrent;

    /// <summary>当前是否处于「结算页接续播放」状态。</summary>
    public bool IsContinuationActive => _stopAfterCurrent;

    /// <summary>当前歌曲是否已经自然播放结束（用于回到选歌时重新起预览）。</summary>
    public bool HasEnded { get; private set; }

    private double _playbackRate = 1.0;

    /// <summary>播放中位置（毫秒）。</summary>
    public double PositionMs => _player == null ? 0 : _player.GetPlaybackPosition() * 1000.0;

    /// <summary>供 UI 显示的播放位置：暂停时保留暂停点，而不是回到 0。</summary>
    public double DisplayPositionMs => IsPaused ? _pauseMs : PositionMs;

    public bool IsPlaying => _player != null && _player.Playing;

    private bool _paused;
    private double _pauseMs;

    /// <summary>是否处于「听歌模式」的手动暂停（保留进度）。</summary>
    public bool IsPaused => _paused && CurrentSong != null;

    public void Init()
    {
        Instance = this;

        // 不再给界面音乐单独压 -10 dB：菜单 / 选歌 / 游玩共用 Music 总线的同一音量。
        _player = new AudioStreamPlayer { Bus = AudioBuses.Music };
        AddChild(_player);
        _player.Finished += OnFinished;

        _focusGain = _applicationFocused ? 1f : 1f - Settings.MusicFocusDuck;
        AudioBuses.SetGain(AudioBuses.Music, _focusGain);
        _appliedFocusGain = _focusGain;
    }

    /// <summary>由 Game 在窗口焦点变化时通知；实际渐变在 _Process 中推进。</summary>
    public void SetApplicationFocused(bool focused) => _applicationFocused = focused;

    /// <summary>推进失焦音乐渐变，并把结果作为 Music 总线附加增益。</summary>
    private void UpdateFocusGain(double delta)
    {
        float target = _applicationFocused ? 1f : 1f - Settings.MusicFocusDuck;

        if (!Mathf.IsEqualApprox(_focusGain, target))
        {
            // 限幅单帧时长：即使掉帧/窗口刚恢复，也不会一帧内跳完整个渐变。
            float frameDelta = Mathf.Clamp((float)delta, 0f, 0.1f);
            float step = FocusFadeSeconds <= 0f ? 1f : frameDelta / FocusFadeSeconds;
            _focusGain = Mathf.MoveToward(_focusGain, target, step);
        }

        if (Mathf.Abs(_focusGain - _appliedFocusGain) > 0.0001f)
        {
            AudioBuses.SetGain(AudioBuses.Music, _focusGain);
            _appliedFocusGain = _focusGain;
        }
    }

    /// <summary>由选歌界面把扫描到的曲库交给音乐管理器（供随机/顺序播放）。</summary>
    public void SetLibrary(List<SongSet> songs)
    {
        _library.Clear();
        _library.AddRange(songs);
    }

    public IReadOnlyList<SongSet> Library => _library;

    /// <summary>
    /// true = 选歌界面预览语境：歌曲播完会从当前选曲的预览点重新循环；
    /// false = 全局播放语境（主菜单 / 听歌模式等）：播完按全局切歌方式切歌，且切歌一律从头播放。
    /// </summary>
    private bool _previewMode;

    public bool PreviewMode
    {
        get => _previewMode;
        set
        {
            _previewMode = value;
            // 回到选歌界面后由选歌预览接管播完行为，不再沿用结算页的“本曲结束即停”。
            if (value) _stopAfterCurrent = false;
        }
    }

    /// <summary>
    /// 播放一首歌。<paramref name="startMs"/> 小于 0 时用谱面的 PreviewTime 起步。
    /// 选歌界面试听走这里：从谱面预览点开始。
    /// </summary>
    public void Play(SongSet song, double startMs) => PlayInternal(song, null, startMs);

    /// <summary>播放指定难度（同一歌曲的倍速版本可能有不同音频文件）。</summary>
    public void Play(SongSet song, ChartInfo chart, double startMs) => PlayInternal(song, chart, startMs);

    /// <summary>从头开始播放（听歌模式切歌 / 全局切歌用）。</summary>
    public void PlayFromStart(SongSet song) => PlayInternal(song, null, 0);

    public void PlayFromStart(SongSet song, ChartInfo chart) => PlayInternal(song, chart, 0);

    private void PlayInternal(SongSet song, ChartInfo? chart, double startMs)
    {
        if (song == null || song.Charts.Count == 0) return;

        chart ??= song.Charts[0];
        if (chart.AudioPath.Length == 0) return;

        CurrentSong = song;
        CurrentChart = chart;

        // 普通播放会重新建立全局语境，清掉结算页交接状态。
        _stopAfterCurrent = false;
        HasEnded = false;
        _playbackRate = 1.0;
        _player.PitchScale = 1f;
        AudioBuses.SetMusicPitchCompensation(1f);

        // 只有换了音频文件才重新加载（同一次运行内反复播同一首不用重读）
        if (_audioPath != chart.AudioPath || _player.Stream == null)
        {
            _audioPath = chart.AudioPath;
            _player.Stream = ChartLibrary.LoadAudio(chart.AudioPath);
        }
        if (_player.Stream == null)
        {
            CurrentSong = null;
            CurrentChart = null;
            return;
        }

        Duration = _player.Stream.GetLength();
        _startMs = startMs >= 0 ? startMs
            : (chart.PreviewTime > 0 ? chart.PreviewTime : 0);

        _stoppingIntentionally = false;
        _paused = false;
        _player.Play((float)(_startMs / 1000.0));
        PersistNow();
    }

    /// <summary>
    /// 从游玩界面接管当前歌曲：从指定播放位置继续，直到本曲结束就停，不自动切下一首。
    /// 回到选歌界面后由选歌预览重新接管播完行为。
    /// </summary>
    public bool ContinueFromGameplay(SongSet song, ChartInfo chart, double positionMs, double rate)
    {
        if (song == null || chart == null || string.IsNullOrWhiteSpace(chart.AudioPath))
            return false;

        CurrentSong = song;
        CurrentChart = chart;

        if (_audioPath != chart.AudioPath || _player.Stream == null)
        {
            _audioPath = chart.AudioPath;
            _player.Stream = ChartLibrary.LoadAudio(chart.AudioPath);
        }

        if (_player.Stream == null)
        {
            CurrentSong = null;
            CurrentChart = null;
            return false;
        }

        Duration = _player.Stream.GetLength();
        double maxMs = Duration * 1000.0;
        if (!double.IsFinite(positionMs) || maxMs <= 0 || positionMs >= maxMs - 50)
        {
            HasEnded = true;
            _stopAfterCurrent = false;
            _stoppingIntentionally = true;
            _player.Stop();
            ResetPlaybackPitch();
            return false;
        }

        _playbackRate = Math.Clamp(rate, GameMods.MinRate, GameMods.MaxRate);
        _player.PitchScale = (float)_playbackRate;
        AudioBuses.SetMusicPitchCompensation(Settings.PitchFollowsRate
            ? 1f
            : (float)(1.0 / Math.Max(0.001, _playbackRate)));

        _startMs = 0;
        _paused = false;
        _stoppingIntentionally = false;
        _stopAfterCurrent = true;
        HasEnded = false;
        _player.Play((float)(Math.Clamp(positionMs, 0, maxMs) / 1000.0));
        _saveTimer = 0;
        PersistNow();
        return true;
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
    /// 恢复上次播放的歌曲，从谱面预览点开始。返回是否成功。
    /// </summary>
    public bool ResumeLast()
    {
        string folder = Settings.LastSongFolder;
        if (folder.Length == 0) return false;

        var song = FindSong(folder);
        if (song == null) return false;

        Play(song, -1);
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
        _stopAfterCurrent = false;
        HasEnded = false;
        ResetPlaybackPitch();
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

        if (HasEnded)
        {
            // 结算页接续播放已经自然结束：回选歌时从预览点重新开始，而不是从末尾续播。
            Play(CurrentSong, CurrentChart ?? CurrentSong.Charts[0], -1);
            return;
        }

        float pos = (float)(Settings.LastSongPosMs / 1000.0);
        _stoppingIntentionally = false;
        _paused = false;
        _player.Play(pos);
    }

    public void Seek(double ms)
    {
        if (_player?.Stream == null) return;
        double clamped = Math.Clamp(ms, 0, Duration * 1000.0);
        _player.Seek((float)(clamped / 1000.0));
        // 暂停状态下也要更新暂停点，否则 ResumeKeep 会跳回旧位置。
        if (IsPaused) _pauseMs = clamped;
    }

    private SongSet? FindSong(string folder)
    {
        foreach (var s in _library)
            if (string.Equals(s.FolderPath, folder, StringComparison.OrdinalIgnoreCase))
                return s;
        return null;
    }

    /// <summary>歌曲自然播完：结算页接续播放只停本曲，选歌界面循环预览，其余界面按全局切歌方式。</summary>
    private void OnFinished()
    {
        if (_stoppingIntentionally)
        {
            _stoppingIntentionally = false;
            return;
        }

        // 选歌界面：始终循环当前选曲的预览（从预览点重新开始），不跟随全局切歌方式
        if (PreviewMode && CurrentSong != null)
        {
            Play(CurrentSong, CurrentChart ?? CurrentSong.Charts[0], PreviewStartMs);
            return;
        }

        // 结算页接管：当前歌曲播完就停，不切下一首。
        if (_stopAfterCurrent)
        {
            _stopAfterCurrent = false;
            HasEnded = true;
            _stoppingIntentionally = true;
            _player.Stop();
            ResetPlaybackPitch();
            return;
        }

        // 其他界面（全局播放）：按全局切歌方式切歌，且一律从头播放
        switch (Settings.PlayEnd)
        {
            case Settings.PlayEndMode.LoopOne:
                if (CurrentSong != null) PlayFromStart(CurrentSong, CurrentChart ?? CurrentSong.Charts[0]);
                break;

            case Settings.PlayEndMode.Shuffle:
                if (!PlayRandom(fromStart: true)) StopAfterEnd();
                break;

            case Settings.PlayEndMode.Sequential:
                PlayNextSequential();
                break;
        }
    }

    /// <summary>当前歌曲的预览起点（毫秒）：谱面 PreviewTime，没有则从头。</summary>
    private double PreviewStartMs
    {
        get
        {
            if (CurrentSong == null || CurrentSong.Charts.Count == 0) return 0;
            double p = (CurrentChart ?? CurrentSong.Charts[0]).PreviewTime;
            return p > 0 ? p : 0;
        }
    }

    private void PlayNextSequential()
    {
        if (_library.Count == 0) { StopAfterEnd(); return; }

        int index = CurrentSong == null ? -1 : IndexOf(CurrentSong);
        int next = index < 0 ? 0 : (index + 1) % _library.Count;
        PlayFromStart(_library[next]);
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
        _stopAfterCurrent = false;
        HasEnded = true;
        _stoppingIntentionally = true;
        _player.Stop();
        ResetPlaybackPitch();
    }

    private void ResetPlaybackPitch()
    {
        _playbackRate = 1.0;
        if (_player != null) _player.PitchScale = 1f;
        AudioBuses.SetMusicPitchCompensation(1f);
    }

    public override void _Process(double delta)
    {
        // 即使当前没有播放，也要推进渐变：可能刚好切歌/暂停，增益仍需保持正确。
        UpdateFocusGain(delta);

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
