using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 全局音乐播放器。持有一对常驻 AudioStreamPlayer，负责：
/// - 选歌界面试听、以及跨界面继续播放；
/// - 切歌时双轨交叉淡化，启动 / 恢复播放时淡入，暂停 / 失焦时淡出；
/// - 记录/恢复上次播放的歌曲与进度；
/// - 歌曲播完后的处理：选歌界面里循环当前预览；其余界面按全局切歌方式（单曲循环 / 随机 / 循环）。
///
/// 两个播放器让「旧歌淡出」和「新歌淡入」可以同时进行，避免切歌时出现硬切或空白。
/// 单曲淡入淡出直接写播放器音量，不占用 Music 总线增益；总线增益仍专门用于失焦衰减，
/// 因此焦点衰减可以独立作用于整条 Music 总线，也不会覆盖用户设置的音量。
/// 挂在 Game 下常驻，不随界面销毁，所以换界面音乐不会断。
/// </summary>
public sealed partial class MusicManager : Node
{
    /// <summary>一路音乐声部：播放器 + 当前淡入淡出增益。</summary>
    private sealed class Voice
    {
        public AudioStreamPlayer Player = null!;
        public string AudioPath = "";

        /// <summary>当前淡入淡出增益（0~1）；总线音量在它之上再乘失焦增益。</summary>
        public float Gain = 1f;

        public float FadeFrom = 1f;
        public float FadeTo = 1f;
        public double FadeElapsed;
        public double FadeDuration;
        public bool Fading;
        public Action? FadeCompleted;
    }

    public static MusicManager? Instance { get; private set; }

    /// <summary>当前正在播放的声部。</summary>
    private Voice _active = null!;

    /// <summary>
    /// 另一路空闲声部；交叉淡化时它就是正在淡出的旧歌。
    /// 始终保留两个声部，保证下一次切歌时马上有第二路可用。
    /// </summary>
    private Voice? _previous;

    /// <summary>当前窗口是否处于焦点状态。</summary>
    private bool _applicationFocused = true;

    /// <summary>当前音乐总线增益：聚焦为 1，失焦时逐渐降到 1 - 设定的降低比例。</summary>
    private float _focusGain = 1f;

    /// <summary>已经写到音频总线上的增益，避免每帧重复设置。</summary>
    private float _appliedFocusGain = -1f;

    /// <summary>曲库（由选歌界面扫描后灌入，供随机/顺序播放用）。</summary>
    private readonly List<SongSet> _library = new();

    /// <summary>当前正在播放的歌曲（为 null 表示没在放）。</summary>
    public SongSet? CurrentSong { get; private set; }

    /// <summary>当前正在播放的难度（倍速版本可能对应不同音频）。</summary>
    public ChartInfo? CurrentChart { get; private set; }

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

    /// <summary>皮肤编辑器实时预览的自动回放：歌曲播完不切歌，由 PlayScreen 统一从头重播。</summary>
    private bool _autoplayPreviewLoop;

    public void SetAutoplayPreviewLoop(bool enabled) => _autoplayPreviewLoop = enabled;

    /// <summary>当前歌曲是否已经自然播放结束（用于回到选歌时重新起预览）。</summary>
    public bool HasEnded { get; private set; }

    private double _playbackRate = 1.0;

    /// <summary>播放中位置（毫秒）。</summary>
    public double PositionMs => _active == null ? 0 : _active.Player.GetPlaybackPosition() * 1000.0;

    /// <summary>供 UI 显示的播放位置：暂停时保留暂停点，而不是回到 0。</summary>
    public double DisplayPositionMs => IsPaused ? _pauseMs : PositionMs;

    public bool IsPlaying => !_paused && CurrentSong != null && _active != null && _active.Player.Playing;

    private bool _paused;
    private double _pauseMs;

    /// <summary>是否处于「听歌模式」的手动暂停（保留进度）。</summary>
    public bool IsPaused => _paused && CurrentSong != null;

    /// <summary>暂停时正在做淡出；等淡出走完再真正停播放器。</summary>
    private bool _pauseFadingOut;

    public void Init()
    {
        Instance = this;

        _active = CreateVoice();
        _previous = CreateVoice();
        _focusGain = _applicationFocused ? 1f : 1f - Settings.MusicFocusDuck;
        AudioBuses.SetGain(AudioBuses.Music, _focusGain);
        _appliedFocusGain = _focusGain;
    }

    private Voice CreateVoice()
    {
        var voice = new Voice();
        var player = new AudioStreamPlayer
        {
            Bus = AudioBuses.Music,
            VolumeDb = -80f,
        };
        AddChild(player);
        voice.Player = player;
        player.Finished += () => OnVoiceFinished(voice);
        return voice;
    }

    /// <summary>由 Game 在窗口焦点变化时通知；实际渐变在 _Process 中推进。</summary>
    public void SetApplicationFocused(bool focused) => _applicationFocused = focused;

    /// <summary>推进失焦音乐渐变，并把结果作为 Music 总线附加增益。</summary>
    private void UpdateFocusGain(double delta)
    {
        float target = _applicationFocused ? 1f : 1f - Settings.MusicFocusDuck;

        if (!Settings.MusicFadeEnabled)
        {
            // 关掉淡入淡出时，失焦也立即生效，不保留一个“半淡出”的尾巴。
            _focusGain = target;
        }
        else if (!Mathf.IsEqualApprox(_focusGain, target))
        {
            // 限幅单帧时长：即使掉帧/窗口刚恢复，也不会一帧内跳完整个渐变。
            float frameDelta = Mathf.Clamp((float)delta, 0f, 0.1f);
            float duration = Mathf.Max(0.001f, Settings.MusicFadeSeconds);
            float step = frameDelta / duration;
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

        bool canCrossfade = Settings.MusicFadeEnabled && _active.Player.Playing && !_paused;
        Voice newVoice = canCrossfade ? _previous! : _active;
        Voice? oldVoice = canCrossfade ? _active : null;

        // 先把音频准备好，加载失败时保留当前正在播放的歌，避免出现“旧歌停了、新歌没声”。
        bool needsLoad = newVoice.AudioPath != chart.AudioPath || newVoice.Player.Stream == null;
        AudioStream? loaded = null;
        if (needsLoad)
        {
            loaded = ChartLibrary.LoadAudio(chart.AudioPath);
            if (loaded == null) return;
        }

        // 如果上一轮交叉淡化还没结束，直接收掉更早的旧声部；只保留本次切歌的两路。
        if (_previous != null && _previous != newVoice)
            StopVoice(_previous);
        StopVoice(newVoice);

        if (loaded != null)
        {
            newVoice.Player.Stream = loaded;
            newVoice.AudioPath = chart.AudioPath;
        }

        if (newVoice.Player.Stream == null) return;

        _active = newVoice;
        // 没有交叉淡化时保留另一路空闲声部；有旧歌时才把旧声部记为淡出声部。
        if (oldVoice != null) _previous = oldVoice;
        CurrentSong = song;
        CurrentChart = chart;

        // 普通播放会重新建立全局语境，清掉结算页交接状态。
        _stopAfterCurrent = false;
        HasEnded = false;
        _playbackRate = 1.0;
        _active.Player.PitchScale = 1f;
        AudioBuses.SetMusicPitchCompensation(1f);

        Duration = _active.Player.Stream.GetLength();
        _startMs = startMs >= 0 ? startMs
            : (chart.PreviewTime > 0 ? chart.PreviewTime : 0);

        _stoppingIntentionally = false;
        _paused = false;
        _pauseFadingOut = false;
        CancelVoiceFade(_active);

        // 新歌一律从 0 音量起播；有旧歌时两者同时做等时交叉淡化。
        SetVoiceGain(_active, Settings.MusicFadeEnabled ? 0f : 1f);
        _active.Player.Play((float)(_startMs / 1000.0));

        if (Settings.MusicFadeEnabled)
        {
            double fadeSeconds = Settings.MusicFadeSeconds;
            FadeVoice(_active, 1f, fadeSeconds);
            if (oldVoice != null)
            {
                FadeVoice(oldVoice, 0f, fadeSeconds, () =>
                {
                    if (ReferenceEquals(_previous, oldVoice)) StopVoice(oldVoice);
                });
            }
        }
        else if (oldVoice != null)
        {
            StopVoice(oldVoice);
        }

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

        if (_previous != null) StopVoice(_previous);
        StopVoice(_active);
        CancelVoiceFade(_active);

        CurrentSong = song;
        CurrentChart = chart;

        bool needsLoad = _active.AudioPath != chart.AudioPath || _active.Player.Stream == null;
        if (needsLoad)
        {
            var stream = ChartLibrary.LoadAudio(chart.AudioPath);
            if (stream == null)
            {
                CurrentSong = null;
                CurrentChart = null;
                return false;
            }

            _active.Player.Stream = stream;
            _active.AudioPath = chart.AudioPath;
        }

        if (_active.Player.Stream == null)
        {
            CurrentSong = null;
            CurrentChart = null;
            return false;
        }

        Duration = _active.Player.Stream.GetLength();
        double maxMs = Duration * 1000.0;
        if (!double.IsFinite(positionMs) || maxMs <= 0 || positionMs >= maxMs - 50)
        {
            HasEnded = true;
            _stopAfterCurrent = false;
            _stoppingIntentionally = true;
            _active.Player.Stop();
            ResetPlaybackPitch();
            return false;
        }

        _playbackRate = Math.Clamp(rate, GameMods.MinRate, GameMods.MaxRate);
        _active.Player.PitchScale = (float)_playbackRate;
        AudioBuses.SetMusicPitchCompensation(Settings.PitchFollowsRate
            ? 1f
            : (float)(1.0 / Math.Max(0.001, _playbackRate)));

        _startMs = 0;
        _paused = false;
        _pauseFadingOut = false;
        _stoppingIntentionally = false;
        _stopAfterCurrent = true;
        HasEnded = false;

        // 结算页接续播放要无缝衔接刚刚结束的游玩音轨，不做淡入，直接恢复到原音量。
        SetVoiceGain(_active, 1f);
        _active.Player.Play((float)(Math.Clamp(positionMs, 0, maxMs) / 1000.0));
        _saveTimer = 0;
        PersistNow();
        return true;
    }

    /// <summary>听歌模式：暂停并保留当前进度。先淡出再真正停播放器。</summary>
    public void PauseKeep()
    {
        if (!IsPlaying) return;

        if (_previous != null) StopVoice(_previous);
        _paused = true;
        _pauseMs = PositionMs;

        if (!Settings.MusicFadeEnabled)
        {
            FinishPauseFade();
            return;
        }

        _pauseFadingOut = true;
        FadeVoice(_active, 0f, Settings.MusicFadeSeconds, FinishPauseFade);
    }

    /// <summary>淡出结束后落暂停点并停止播放器。</summary>
    private void FinishPauseFade()
    {
        _pauseMs = PositionMs;
        if (CurrentSong != null) Settings.SetLastSong(CurrentSong.FolderPath, _pauseMs);
        _pauseFadingOut = false;
        _stoppingIntentionally = true;
        _active.Player.Stop();
    }

    /// <summary>听歌模式：从暂停处继续，并从 0 音量淡入。</summary>
    public void ResumeKeep()
    {
        if (!_paused) return;

        _paused = false;
        _pauseFadingOut = false;
        CancelVoiceFade(_active);

        if (_active.Player.Stream == null) return;

        if (!_active.Player.Playing)
        {
            _stoppingIntentionally = false;
            double maxMs = Math.Max(0, Duration * 1000.0);
            double resumeMs = Math.Clamp(_pauseMs, 0, maxMs);
            SetVoiceGain(_active, Settings.MusicFadeEnabled ? 0f : 1f);
            _active.Player.Play((float)(resumeMs / 1000.0));
        }

        if (Settings.MusicFadeEnabled)
            FadeVoice(_active, 1f, Settings.MusicFadeSeconds);
        else
            SetVoiceGain(_active, 1f);
    }

    /// <summary>自动回放实时预览用：立即暂停（无淡出），返回暂停时的播放位置（毫秒）。</summary>
    public double PauseImmediate()
    {
        double pos = PositionMs;
        _pauseMs = pos;
        _paused = true;
        _pauseFadingOut = false;
        _stoppingIntentionally = true;
        CancelVoiceFade(_active);
        _active?.Player.Stop();
        return pos;
    }

    /// <summary>自动回放实时预览用：从指定歌曲时间立即恢复（无淡入），用于暂停后的重新对齐。</summary>
    public void ResumeAt(double positionMs)
    {
        if (!_paused) return;
        _paused = false;
        _pauseFadingOut = false;
        _stoppingIntentionally = false;
        CancelVoiceFade(_active);
        if (_active?.Player.Stream == null) return;

        double maxMs = Math.Max(0, Duration * 1000.0);
        _pauseMs = Math.Clamp(positionMs, 0, maxMs);
        SetVoiceGain(_active, 1f);
        _active.Player.Play((float)(_pauseMs / 1000.0));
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
        var tracks = SongTracks.Flatten(_library);
        if (tracks.Count == 0) return;
        int i = CurrentSong == null ? -1 : SongTracks.IndexOf(tracks, CurrentSong, CurrentChart);
        PlayQueued(tracks[(i + 1 + tracks.Count) % tracks.Count], fromStart);
    }

    /// <summary>上一首（顺序，循环）。<paramref name="fromStart"/> 为 true 时从头播放。</summary>
    public void PlayPrev(bool fromStart = false)
    {
        var tracks = SongTracks.Flatten(_library);
        if (tracks.Count == 0) return;
        int i = CurrentSong == null ? 0 : SongTracks.IndexOf(tracks, CurrentSong, CurrentChart);
        if (i < 0) i = 0;
        PlayQueued(tracks[(i - 1 + tracks.Count) % tracks.Count], fromStart);
    }

    /// <summary>切到一首指定歌：fromStart 从头，否则按谱面预览点。</summary>
    private void PlayQueued(SongTrack track, bool fromStart)
    {
        if (fromStart) PlayFromStart(track.Song, track.Chart);
        else Play(track.Song, track.Chart, -1);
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
        var tracks = SongTracks.Flatten(_library);
        if (tracks.Count == 0) return false;
        PlayQueued(tracks[Random.Shared.Next(tracks.Count)], fromStart);
        return true;
    }

    /// <summary>停止当前歌曲（例如进入游玩界面时）。这里保持硬停，避免和游玩音轨叠在一起。</summary>
    public void Stop(string? reason = null)
    {
        if (_previous != null) StopVoice(_previous);
        CancelVoiceFade(_active);
        _active?.Player.Stop();

        _stopAfterCurrent = false;
        HasEnded = false;
        _paused = false;
        _pauseFadingOut = false;
        ResetPlaybackPitch();
        _stoppingIntentionally = true;
    }

    /// <summary>暂停（保留进度）。</summary>
    public void Pause()
    {
        // 必须先记录位置：Stop 之后 GetPlaybackPosition() 会归零
        _pauseMs = PositionMs;
        if (CurrentSong != null)
            Settings.SetLastSong(CurrentSong.FolderPath, _pauseMs);
        _stoppingIntentionally = true;
        _paused = true;
        _pauseFadingOut = false;
        CancelVoiceFade(_active);
        _active?.Player.Stop();
    }

    /// <summary>从当前位置继续（如果之前暂停了）。</summary>
    public void ResumeIfPaused()
    {
        if (CurrentSong == null || _active == null) return;
        if (_active.Player.Playing) return;
        if (_active.Player.Stream == null) return;

        if (HasEnded)
        {
            // 结算页接续播放已经自然结束：回选歌时从预览点重新开始，而不是从末尾续播。
            Play(CurrentSong, CurrentChart ?? CurrentSong.Charts[0], -1);
            return;
        }

        float pos = (float)(Settings.LastSongPosMs / 1000.0);
        _stoppingIntentionally = false;
        _paused = false;
        _pauseFadingOut = false;
        SetVoiceGain(_active, Settings.MusicFadeEnabled ? 0f : 1f);
        _active.Player.Play(pos);
        if (Settings.MusicFadeEnabled)
            FadeVoice(_active, 1f, Settings.MusicFadeSeconds);
    }

    public void Seek(double ms)
    {
        if (_active?.Player.Stream == null) return;
        double clamped = Math.Clamp(ms, 0, Duration * 1000.0);
        _active.Player.Seek((float)(clamped / 1000.0));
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
    private void OnVoiceFinished(Voice voice)
    {
        if (!ReferenceEquals(voice, _active))
        {
            // 交叉淡化中的旧歌自然结束，直接回收即可，不能触发切歌。
            if (ReferenceEquals(voice, _previous)) StopVoice(voice);
            return;
        }

        if (_pauseFadingOut)
        {
            FinishPauseFade();
            return;
        }

        if (_stoppingIntentionally)
        {
            _stoppingIntentionally = false;
            return;
        }

        if (_paused) return;

        // 皮肤编辑器实时预览：自然播完不按全局切歌方式切歌，等 PlayScreen 把谱面和音频一起从头重播。
        if (_autoplayPreviewLoop) return;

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
            _active.Player.Stop();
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
        var tracks = SongTracks.Flatten(_library);
        if (tracks.Count == 0) { StopAfterEnd(); return; }

        int index = CurrentSong == null ? -1 : SongTracks.IndexOf(tracks, CurrentSong, CurrentChart);
        int next = index < 0 ? 0 : (index + 1) % tracks.Count;
        PlayFromStart(tracks[next].Song, tracks[next].Chart);
    }

    private void StopAfterEnd()
    {
        _stopAfterCurrent = false;
        HasEnded = true;
        _stoppingIntentionally = true;
        _active.Player.Stop();
        ResetPlaybackPitch();
    }

    private void ResetPlaybackPitch()
    {
        _playbackRate = 1.0;
        if (_active != null) _active.Player.PitchScale = 1f;
        AudioBuses.SetMusicPitchCompensation(1f);
    }

    // ---------- 淡入淡出 ----------

    private static float SmoothStep01(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static void SetVoiceGain(Voice voice, float gain)
    {
        voice.Gain = Mathf.Clamp(gain, 0f, 1f);
        voice.Player.VolumeDb = voice.Gain <= 0.0001f
            ? -80f
            : Mathf.LinearToDb(voice.Gain);
    }

    private static void CancelVoiceFade(Voice? voice)
    {
        if (voice == null) return;
        voice.Fading = false;
        voice.FadeCompleted = null;
    }

    private static void FadeVoice(Voice voice, float target, double seconds, Action? completed = null)
    {
        target = Mathf.Clamp(target, 0f, 1f);
        CancelVoiceFade(voice);
        voice.FadeFrom = voice.Gain;
        voice.FadeTo = target;
        voice.FadeElapsed = 0;
        voice.FadeDuration = Math.Max(0, seconds);
        voice.FadeCompleted = completed;

        if (voice.FadeDuration <= 0.000001
            || Mathf.Abs(voice.FadeFrom - voice.FadeTo) <= 0.0001f)
        {
            SetVoiceGain(voice, target);
            voice.FadeCompleted = null;
            completed?.Invoke();
            return;
        }

        voice.Fading = true;
    }

    private static void UpdateVoiceFade(Voice? voice, double delta)
    {
        if (voice == null || !voice.Fading) return;

        voice.FadeElapsed += Math.Max(0, delta);
        float t = voice.FadeDuration <= 0
            ? 1f
            : (float)Math.Clamp(voice.FadeElapsed / voice.FadeDuration, 0.0, 1.0);
        float eased = SmoothStep01(t);
        SetVoiceGain(voice, Mathf.Lerp(voice.FadeFrom, voice.FadeTo, eased));

        if (t < 1f) return;

        voice.Fading = false;
        Action? completed = voice.FadeCompleted;
        voice.FadeCompleted = null;
        completed?.Invoke();
    }

    private void StopVoice(Voice? voice)
    {
        if (voice == null) return;
        CancelVoiceFade(voice);
        voice.Player.Stop();
    }

    public override void _Process(double delta)
    {
        // 即使当前没有播放，也要推进渐变：可能刚好切歌/暂停，增益仍需保持正确。
        UpdateFocusGain(delta);
        UpdateVoiceFade(_active, delta);
        UpdateVoiceFade(_previous, delta);

        // 暂停淡出期间 UI 的进度条跟随实际播放位置，淡出完成时正好停在暂停点。
        if (_pauseFadingOut && _active.Player.Playing)
            _pauseMs = PositionMs;

        // 播放器可能正在做交叉淡化中的旧轨淡出，但进度落盘只跟随当前歌曲。
        if (_active == null || !_active.Player.Playing) return;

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
