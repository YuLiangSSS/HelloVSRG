using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.Play;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 游玩界面：竖向下落式，任意键数（1~10），支持单点与长条。
/// 时间轴以音频播放位置为准。
/// </summary>
public sealed partial class PlayScreen : Screen
{
    protected override bool UseAmbientBackdrop => false;

    private ChartInfo _chart = null!;
    private ChartNote[] _notes = Array.Empty<ChartNote>();
    private int _keyCount = 4;
    private Key[] _keys = Array.Empty<Key>();
    private Key[][] _laneKeys = Array.Empty<Key[]>();
    private readonly HashSet<Key> _downKeys = new();

    private readonly List<RuntimeNote> _visual = new();
    private int _nextIndex;

    /// <summary>LightingN 打击光效的存活实例（谱面时间起点 + 列）。</summary>
    private readonly List<HitLightFx> _hitLights = new();

    private readonly struct HitLightFx
    {
        public readonly int Column;
        public readonly double StartTime;

        public HitLightFx(int column, double startTime)
        {
            Column = column;
            StartTime = startTime;
        }
    }

    private AudioStreamPlayer _audio = null!;
    private HitSfx _sfx = null!;

    /// <summary>音符从出现到判定线的时间（毫秒），运行时可从设置里调整。始终是玩家设定的真实时间。</summary>
    private double _scrollMs = 700;

    /// <summary>
    /// 当前音频/谱面实际播放速率（Rate 叠加 Mod 的额外音频倍率）。
    /// 判定时钟、音频 seek 与视觉滚动都以它为准。
    /// </summary>
    private double AudioPlaybackRate
        => Math.Clamp(_mods.Rate * _mods.AudioRateMultiplier(), GameMods.MinRate, GameMods.MaxRate);

    /// <summary>
    /// 绘制用的谱面滚动时长：Rate 越高，谱面时间相对实时时间跑得越快，
    /// 所以按 Rate 放大谱面时间，保证不同速率下音符落下的真实时长都等于 <see cref="_scrollMs"/>。
    /// </summary>
    private double EffectiveScrollMs => _scrollMs * AudioPlaybackRate;

    /// <summary>当前生效的音频偏移（全局 + 谱面）。</summary>
    private double _offsetMs;

    /// <summary>
    /// 把「实时时间」换算成当前速率下的谱面时间偏移。
    ///
    /// 输出延迟、用户校准偏移、变调补偿延迟都发生在真实时间里：
    /// 1x 时 100ms 延迟对应 100ms 谱面时间；2x 时 100ms 实时只对应 200ms 谱面时间。
    /// 若这里不乘播放速率，倍速下判定时钟会比实际听到的声音超前，表现就是音符偏晚。
    /// </summary>
    private double AudioClockOffsetMs
        => (AudioServer.GetOutputLatency() * 1000.0
            + AudioBuses.MusicPitchShiftLatencyMs
            + _offsetMs) * AudioPlaybackRate;

    /// <summary>谱面的滚动速度时间轴（SV）。无 SV 时是平直时间轴。</summary>
    private SvTimeline _svTimeline = SvTimeline.Flat;

    /// <summary>本局是否启用了 Constant Speed；用于绕过所有 BPM/SV 滚动计算。</summary>
    private bool _constantSpeed;

    /// <summary>第一颗音符的时间（毫秒）。在此之前是前摇，固定 1x，不吃谱面开头的 SV。</summary>
    private double _firstNoteTime = double.PositiveInfinity;

    private Toast _toast = null!;

    private double _songTime;         // 歌曲时间（毫秒），可为负（准备阶段）
    private ulong _songTimeStampUsec; // 上次更新 _songTime 的单调时钟时刻，用于输入事件补间
    /// <summary>准备阶段在谱面时间轴上的长度（毫秒）。由真实前摇按当前速率折算，保证倒计时与游玩共用同一时间尺度。</summary>
    private double _startDelay = 900;
    private bool _started;
    private bool _finished;

    private int _combo;
    private int _maxCombo;
    /// <summary>各档位的命中计数（长度 = 判定集档位数）。</summary>
    private int[] _judgeCounts = Array.Empty<int>();

    /// <summary>当前生效的判定集。</summary>
    private JudgeSet _judgeSet = JudgeDefaults.OsuMania(8);

    /// <summary>本局 Mod（速率 / 镜像 / 随机 / 自动）。</summary>
    private GameMods _mods = new();

    /// <summary>本局练习模式参数。</summary>
    private PracticeSettings _practice = new();

    /// <summary>HUD 编辑器预览使用：不加载/播放自己的音频，跟随外部 MusicManager 当前歌曲。</summary>
    public bool SuppressAudio { get; set; }

    /// <summary>本局实际使用的前摇（毫秒）。练习起跳与跳段落点都统一用它。</summary>
    private double _leadInMs = 500;

    /// <summary>每个音符前缀里的最大结束时间，用于 O(log n) 判断当前空白段的起点。</summary>
    private double[] _prefixMaxEnd = Array.Empty<double>();

    /// <summary>打击误差直方图（41 桶，-200~+200ms，每桶 10ms）。</summary>
    private readonly int[] _hitHistogram = new int[41];

    /// <summary>
    /// 逐音符判定原料：每次某个音符「最终判定」时追加一条。
    /// 用于结算界面 / 全局判定切换时重新换算成绩（参考 YAVSRG 的判定转换）。
    /// </summary>
    private readonly List<NoteVerdict> _verdicts = new();

    /// <summary>BPM 关联判定的解析缓存：同一 BPM（同一红线区间）只解析一次，避免每帧每音符克隆。</summary>
    private readonly Dictionary<double, JudgeSet> _bpmResolveCache = new();

    /// <summary>准确率 / 连击随时间采样（用于结算曲线）。</summary>
    private readonly List<double> _accSamples = new();
    private readonly List<double> _comboSamples = new();
    private double _curveSampleTimer;
    private double _curveTotalMs;

    /// <summary>当前长条判定机制。</summary>
    private HoldMechanics _mechanics = new();

    /// <summary>当前判定集（供 HUD 编辑器读取）。</summary>
    public JudgeSet JudgeSetRef => _judgeSet;

    /// <summary>轨道绘制区（供 HUD 编辑器读取判定线位置）。</summary>
    public Control? GetArea() => _area;

    /// <summary>判定线的 Y 坐标（供 HUD 编辑器与吸附使用）。</summary>
    public float JudgeLineY() => _area?.JudgeLineY() ?? Size.Y * 0.84f;

    /// <summary>轨道中心 X（供 HUD 编辑器与吸附使用）。</summary>
    public float TrackCenterX() => _area?.TrackCenterX() ?? Size.X * 0.5f;

    /// <summary>当前键数（HUD 编辑器计算 KPS 格子布局用）。</summary>
    public int KeyCount => _keyCount;

    /// <summary>自动回放（非 null 时为回放模式，输入被忽略、时间由回放驱动）。</summary>
    private Autoplay? _autoplay;

    /// <summary>变节拍回放（非 null 时为「重放玩家输入」模式）。</summary>
    private ReplayData? _replay;

    /// <summary>回放模式当前已喂到第几条输入。</summary>
    private int _replayCursor;
    private bool _replaySeeking;

    /// <summary>是否处于任何回放模式（自动回放或变节拍回放）。</summary>
    private bool IsReplayMode => _autoplay != null || _replay != null;

    /// <summary>HUD 布局配置。</summary>
    private HudConfig _hudConfig = new();

    /// <summary>判定误差样本（用于覆盖层的散点条）。</summary>
    private readonly List<(double offset, int judge)> _hitErrors = new();
    private double _accuracySum;
    private int _accuracyCount;

    private int _mouseColumn = -1;
    private readonly bool[] _keyHeld = new bool[18];

    private Texture2D? _background;

    /// <summary>当前皮肤按键数解析好的资产；默认皮肤时为 null（全部走内置绘制）。</summary>
    private ManiaSkinAssets? _skin;

    /// <summary>当前皮肤的微调参数（缩尾、列宽缩放等）。</summary>
    private SkinTuning _tuning = new();

    /// <summary>本游戏专用皮肤设置（每列上下滚动方向等）。</summary>
    private VsrgConfig _vsrgConfig = new();

    /// <summary>当前键数下每列是否向上滚动。</summary>
    private bool[] _laneUp = Array.Empty<bool>();

    private PlayArea _area = null!;

    /// <summary>热浪 Mod 的全屏后处理（未启用时为 null）。</summary>
    private HeatWaveEffect? _heatWave;

    /// <summary>热浪达到满屏所需连击数。</summary>
    private int _heatFullCombo = 150;

    /// <summary>轨宽缩放 Mod：当前横向缩放（1 = 原样，&lt;1 变窄，&gt;1 变宽）。</summary>
    private float _playfieldScale = 1f;
    private bool _pfEnabled;
    private bool _pfWiden;
    private float _pfStrength;            // 0..1，最大变化比例
    private int _pfFullCombo = 300;       // 达到最大变化所需连击

    // ---------- 下雨 Mod ----------
    private RainOverlay? _rain;
    private bool _rainThunder;
    private bool _flashBlackNotes;
    private double _thunderTimer;         // 距离下一次闪电（秒）
    private double _flashRemaining;       // 当前白闪剩余时间（秒）
    private int _flashMs = 140;
    private int _thunderMinMs = 15000;
    private int _thunderMaxMs = 35000;
    private float _lightningFlash;        // 0..1 当前白闪强度
    private WeatherAudio? _weatherAudio;
    private bool _rainSound;
    private bool _thunderSound;
    private float _rainVolume;
    private float _rainAmount01 = 0.5f;
    private float _rainAmountBase = 0.5f;
    private bool _windSound;
    private float _windVolume;

    // ---------- 下雪 / 沙尘暴 Mod ----------
    private SnowOverlay? _snow;
    private SandstormOverlay? _sandstorm;
    private bool _sandstormSound = true;
    private float _sandstormVolume = 0.45f;

    // ---------- 天气系连击联动 ----------
    private bool _rainComboRain;
    private bool _rainComboThunder;
    private int _rainComboFull = 150;
    private bool _windCombo;
    private int _windComboFull = 150;
    private bool _windBendField;
    private bool _fireCombo;
    private int _fireComboFull = 150;
    private bool _uwCombo;
    private int _uwComboFull = 150;
    private float _uwBubbles = 0.35f;
    private bool _raysCombo;
    private int _raysComboFull = 150;
    private float _raysStrength = 0.55f;
    private float _raysDensity = 0.55f;
    private bool _snowCombo;
    private int _snowComboFull = 150;
    private float _snowAmount = 0.5f;
    private bool _sandCombo;
    private int _sandComboFull = 150;
    private float _sandStrength = 0.55f;
    private float _sandStrengthEff;
    private float _windStrengthEff;
    private float _thunderComboScale = 1f;   // 雷暴间隔缩放（1 = 原间隔）
    private float _comboLevelRain;
    private float _comboLevelWind;
    private float _comboLevelFire;
    private float _comboLevelUw;
    private float _comboLevelRays;
    private float _comboLevelSnow;
    private float _comboLevelSand;

    // ---------- 刮风 Mod ----------
    private PlayfieldWarpEffect? _playfieldWarp;
    private WindLinesOverlay? _windLines;
    private Control _hudRoot = null!;

    /// <summary>
    /// HUD 的逻辑画布。所有 HUD 元素都按 1600×900 基准坐标布局，
    /// 再由这一层统一缩放到当前 PlayScreen 的实际尺寸。
    /// 这样嵌入 HUD 编辑器的小屏预览时，控件位置/字号/线宽会一起等比缩放。
    /// </summary>
    private Control _hudStage = null!;

    private static readonly Vector2 HudDesignSize = new(1600f, 900f);
    private bool _windEnabled;
    private bool _windBendHud = true;
    private float _windStrength;          // 0..1
    private float _windDir = 1f;          // +1 右 / -1 左
    private float _windGust;              // 0..1
    private float _windSpeed = 1f;        // 倍率
    private float _windLinesAmount;       // 0..1
    private float _windTime;
    private bool _windSwing;              // 风向来回变
    private int _windCurveMode = 2;       // 0 直线 / 1 S形 / 2 树干弧线
    /// <summary>刮风弯曲时承载整个轨道层的离屏画布（只有开「游玩区域弯曲」时创建）。</summary>
    private SubViewport? _playfieldViewport;

    // ---------- S 形扭曲 Mod ----------
    private bool _swEnabled;
    private bool _swAll;
    private float _swAmp;
    private float _swWaves = 3f;
    private float _swSpeed;
    private bool _swDiagonal;
    private float _swCrest;
    private SWaveEffect? _swField;

    // ---------- 折线波浪 Mod ----------
    private bool _zigzagEnabled;
    private float _zigzagAmp;
    private float _zigzagWaves = 3f;
    private float _zigzagSpeed;
    private bool _zigzagDiagonal;
    private float _zigzagCrest;

    // ---------- 方波 Mod ----------
    private bool _squareEnabled;
    private float _squareAmp;
    private float _squareWaves = 3f;
    private float _squareDuty = 0.5f;
    private float _squareGap;             // 台阶上下过渡高度（屏高比例）
    private float _squareSpeed;
    private bool _squareDiagonal;
    private float _squareCrest;

    // ---------- 火焰 Mod ----------
    private bool _fireEnabled;
    private bool _fireDistortHud = true;
    private float _fireStrength;
    private float _fireHeight;
    private float _fireShimmer;
    private float _fireSpeed = 1f;
    private float _fireEmbers;
    private Color _fireColor = new(1f, 0.48f, 0.18f);
    private FireEffect? _fire;

    // ---------- 画面撕裂 Mod ----------
    private bool _tearEnabled;
    private bool _tearAll;
    private float _tearAmount;
    private int _tearBands = 14;
    private float _tearChance;
    private float _tearInterval = 6f;
    private int _tearDurationMs = 200;
    private float _tearRefresh = 1f;
    private float _tearChroma;
    private TearEffect? _tear;

    // ---------- 故障 Mod ----------
    private bool _glitchEnabled;
    private float _glitchProb;
    private int _glitchBlock = 48;
    private float _glitchSpeed = 1f;
    private float _glitchShift;
    private float _glitchChromaChance;
    private float _glitchChroma;
    private bool _glitchUseSnapshot;
    private float _glitchScreenChance;
    private GlitchEffect? _glitch;

    // ---------- 卡顿 Mod ----------
    private bool _stutterEnabled;
    private bool _stutterRandom;
    private double _stutterInterval = 1.0 / 15;
    private double _stutterDropChance;
    private Random _stutterRng = new();
    /// <summary>音符绘制的视觉时间（卡顿 Mod 下按低帧率更新；否则等于 _songTime）。</summary>
    private double _visualSongTime;
    private double _visualHoldUntil;

    // ---------- 水下 Mod ----------
    private bool _uwEnabled;
    private bool _uwAll = true;
    private UnderwaterEffect? _underwater;

    // ---------- 波光 Mod ----------
    private bool _raysEnabled;
    private bool _raysAll = true;
    private RaysOverlay? _rays;

    // ---------- 震动 Mod ----------
    private bool _vibEnabled;
    private float _vibStrength;           // 0..1 幅度
    private float _vibFreq = 1f;          // 频率倍率
    private float _vibRotation;           // 0..1 旋转量
    private float _vibResponse = 1f;      // 响应速度倍率
    private int _vibKpsRef = 8;           // 达到满震动所需 KPS
    private readonly List<double> _pressTimes = new();
    private float _vibIntensity;          // 平滑后的震动强度 0..1
    private float _vibPhase;

    // ---------- 变色 Mod ----------
    private bool _cfxEnabled;
    private bool _cfxRainbow;
    private bool _cfxScreen;              // true = 整屏；false = 只 note / 长条
    private Color _cfxColorA = new("ff5fa2");
    private Color _cfxColorB = new("ff9f1c");
    private double _cfxFade = 0.9;
    private double _cfxHold = 1.1;
    private double _cfxSpeed = 0.25;
    private double _cfxSat = 0.85;
    private double _cfxVal = 1.0;
    private float _cfxScreenAlpha = 0.22f;
    private bool _cfxColumnWave;
    private double _cfxColumnSpread = 0.15;
    private bool _cfxHoldGradient;
    private ColorRect? _cfxOverlay;

    // ---------- 斜轨 / KPS ----------
    private float _slantSlope;            // 斜轨错切斜率（0 = 不倾斜）
    private KpsOverlay? _kps;
    private HudTextOverlay? _hudText;
    private HudImageOverlay? _hudImage;
    private FastSlowOverlay? _fastSlow;
    private readonly List<double>?[] _lanePressTimes = new List<double>?[18];
    private int _songPressCount;

    // KPS HUD 缓存：每帧重建数组 / 字符串是之前最主要的常驻分配来源。
    private float[] _kpsLaneValues = Array.Empty<float>();
    private string[] _kpsLaneLabels = Array.Empty<string>();
    private double _kpsRefreshTimer;
    private int _kpsShownMode = -1;
    private bool _svHudAccent;

    private Label _comboLabel = null!;
    private Label _judgeLabel = null!;
    private Label _accuracyLabel = null!;
    private Label? _bestHudLabel;

    /// <summary>Pacemaker：与最佳成绩的实时差值标签。</summary>
    private Label? _paceLabel;
    private ScoreRecord? _paceBest;
    private int _shownPace = int.MinValue;

    /// <summary>实时 SV 倍率标签。</summary>
    private Label? _svHudLabel;
    private int _shownSvPermille = -1;
    private Label _readyLabel = null!;
    private PanelContainer _skipHintPanel = null!;
    private Label _skipHintTitle = null!;
    private Label _skipHintSeconds = null!;
    private RestProgressBar _skipHintBar = null!;
    private Label _skipHintLabel = null!;
    private string _skipKeyLabel = "";
    private int _lastSkipSeconds = -1;
    private bool _lastSkipIntro;
    private double _lastSkipNextNote = -1;
    private CanvasLayer _pauseLayer = null!;

    /// <summary>暂停界面里可用 ↑/↓ 选择的按钮（按视觉从上到下排列）。</summary>
    private readonly List<Button> _pauseNavButtons = new();
    private int _pauseNavIndex = -1;

    /// <summary>判定覆盖层（逐档计数 + 误差散点）。</summary>
    private JudgeOverlay _hud = null!;
    private Control _pauseRoot = null!;
    private Control _pauseCard = null!;

    /// <summary>暂停弹层已淡出，正在查看静止谱面（再点任意位置恢复暂停弹层）。</summary>
    private bool _pausePeek;
    private Tween? _pauseFadeTween;

    /// <summary>回放进度条（仅自动回放时创建）。</summary>
    private GameProgressBar? _seekBar;

    /// <summary>回放进度条拖动中（拖动时不自动推进，方便定位）。</summary>
    private bool _seekDragging;

    private double _judgeTimer;
    private double _judgeHold;
    private int _lastJudge;

    /// <summary>最近一次判定的档位索引（长条替换判定时用）。</summary>
    private int _lastJudgeIndex = -1;

    /// <summary>最近一次命中的时间误差（毫秒）。</summary>
    private double _lastOffset;
    private double _goTimer;

    private bool _paused;

    /// <summary>自动演示的定格状态：只停止音频与谱面，不显示暂停弹层。</summary>
    private bool _autoplayFrozen;

    /// <summary>自动演示定格时暂停了外部 MusicManager 的音乐（皮肤编辑器实时预览用）。</summary>
    private bool _autoplayFrozenExternalMusic;

    /// <summary>游玩中鼠标静止多久后隐藏（秒）。</summary>
    private const double MouseHideDelaySec = 2.0;
    private double _mouseIdleTimer;
    private bool _gameplayCursorHidden;

    /// <summary>HUD 编辑器里的内嵌回放预览，不启用游玩鼠标自动隐藏。</summary>
    public bool EmbeddedPreview { get; set; }

    private sealed class RuntimeNote
    {
        public ChartNote Data;
        public bool Hit;
        public bool Missed;
        public bool Holding;
        public bool HoldDone;

        /// <summary>头按下的时间误差（毫秒，正 = 晚按）。</summary>
        public double HeadDelta;

        /// <summary>尾松开的时间误差（毫秒，正 = 晚松）。松手时才有意义。</summary>
        public double ReleaseDelta;

        /// <summary>是否按过头（超过长条末端仍在按住）。</summary>
        public bool Overheld;

        /// <summary>是否中途松手（头尾结合机制用）。</summary>
        public bool Dropped;

        /// <summary>命中这个长条头的物理键；长条只能由该键保持。Key.None = 鼠标/回放。</summary>
        public Key OwnerKey = Key.None;

        /// <summary>头命中的歌曲时刻（秒），用于同时按键的左侧优先接管判断。</summary>
        public double HeadHitTime;

        /// <summary>头命中时的预判档位，尾巴结算后用合成结果替换。</summary>
        public int PendingJudge;

        /// <summary>V2：尾巴是否已判定。</summary>
        public bool ReleaseJudged;

        /// <summary>V2：未到尾松手后等待补按。</summary>
        public bool AwaitingRebound;

        /// <summary>V2：松手时刻（song time，毫秒）。</summary>
        public double ReboundAt;

        /// <summary>面尾结算前断过手又续接过（尾判按「面尾续接上限」降级）。</summary>
        public bool Rebounded;

        /// <summary>本根长条发生过断面（视觉变暗；即使续接也保持到长条结束）。</summary>
        public bool Broken;

        /// <summary>这根长条发生过面身松开（用于结算连击 / 判定原料，不随续接清除）。</summary>
        public bool HadBodyBreak;

        /// <summary>面身松开瞬间已经记录过独立的连击清零事件，最终判定不再重复清零。</summary>
        public bool BodyBreakComboHandled;

        /// <summary>判定已完毕（米命中/漏接，或面尾已结算），按消失方式等待移除。</summary>
        public bool JudgeDone;
    }

    public void Setup(ChartInfo chart, Autoplay? autoplay = null, GameMods? mods = null,
        PracticeSettings? practice = null, ChartNote[]? presetNotes = null, int presetKeyCount = 0)
    {
        _chart = chart;

        // Mod 在解析音符后统一应用（镜像/随机只改列，不改时间；转谱 Mod 可改变键数）
        _mods = (mods ?? new GameMods()).Clone();
        _mods.FreezeRandomSeeds();
        _practice = (practice ?? new PracticeSettings()).Clone();

        if (presetNotes != null)
        {
            _notes = presetNotes;
            _keyCount = Mathf.Clamp(presetKeyCount > 0 ? presetKeyCount : chart.KeyCount, 1, 18);
        }
        else
        {
            _notes = _mods.Apply(chart, chart.Notes, out int moddedKeys);
            _keyCount = Mathf.Clamp(moddedKeys, 1, 18);
        }

        // 轨道按键来自设置页，可按键数自行绑定；每列支持多个键。
        _laneKeys = KeyBindings.GetLaneSlots(_keyCount);
        _keys = KeyBindings.GetLanes(_keyCount);

        // 从设置里取手感参数，进游戏时即生效
        _scrollMs = Settings.ScrollMs;
        _offsetMs = Settings.EffectiveOffset(chart.ChartPath);
        // 前摇至少留一点：即使设置里选了 0，也不能让跳段 / 练习直接落在音符脸上。
        _leadInMs = Math.Max(250.0, Settings.PreRollMs);

        // 练习模式只保留区间内的音符：区间外的音符不显示、不判定、也不计入准确率。
        if (_practice.Enabled) ApplyPracticeNoteFilter();

        // Constant Speed 等 Mod 可以忽略谱面的 BPM / SV 变速
        _constantSpeed = _mods.IgnoresScrollVelocity || _mods.IsActive("constant");
        _svTimeline = _constantSpeed ? SvTimeline.Flat : chart.ScrollTimeline;

        // 前摇固定 1x：谱面开头常见的 0.9x 等 SV 是给正式段落用的，
        // 不能让准备阶段慢一拍、到第一颗音符时又突然变快。
        _firstNoteTime = double.PositiveInfinity;
        foreach (var n in _notes) _firstNoteTime = Math.Min(_firstNoteTime, n.Time);
        if (double.IsInfinity(_firstNoteTime) || _firstNoteTime < 0) _firstNoteTime = 0;
        BuildPrefixMaxEnd();
        _skipKeyLabel = KeyBindings.GetCombo(BindAction.SkipRest).DisplayName();
        // 空格是大部分玩家的肌肉记忆；当前键数没有把空格占用为轨道键时，也允许用它跳过。
        if (ColumnOfKey(Key.Space) < 0
            && !_skipKeyLabel.Contains("Space", StringComparison.OrdinalIgnoreCase))
            _skipKeyLabel += " / " + Ui.T("play.spaceKey");

        // 判定集：按设置解析（跟随谱面 OD 或用户选定的规则集）
        _judgeSet = JudgeSets.Resolve(chart.OverallDifficulty);
        _autoplay = autoplay;
        if (SuppressAudio) (Game.Instance?.Music ?? MusicManager.Instance)?.SetAutoplayPreviewLoop(true);
        _hudConfig = HudConfig.ForCurrentSkin();
        _mechanics = _judgeSet.HoldMechanics.Clone();
        _judgeCounts = new int[_judgeSet.Windows.Count];
        _lastJudge = 0;

        // 预分配高频集合，避免游玩中途因扩容产生大对象与 GC 尖峰。
        _visual.Capacity = Math.Clamp(_notes.Length, 64, 512);
        _verdicts.Capacity = Math.Min(_notes.Length, 8192);
        _hitErrors.Capacity = 512;

        // 皮肤：按当前谱面键数解析，默认皮肤不加载任何贴图
        var skinInfo = Settings.ResolveSkin();
        _tuning = SkinTuning.Load(skinInfo);
        _vsrgConfig = VsrgConfig.Load(skinInfo);
        _laneUp = _vsrgConfig.GetLanes(_keyCount);
        _skin = skinInfo.IsDefault ? null : ManiaSkinAssets.Build(skinInfo, _keyCount);

        if (_notes.Length == 0)
            GD.PushWarning($"谱面没有音符：{chart.ChartPath}");
    }

    /// <summary>
    /// 练习模式过滤：按音符开始时间保留 [StartMs, EndMs] 内的音符。
    /// 跨越终点长条的尾巴裁到终点，保证播到终点就能结算；起点之前的音符彻底移除，
    /// 因此开局不会因为前面的音符被跳过而记一堆 MISS，准确率从 100% 起算。
    /// </summary>
    private void ApplyPracticeNoteFilter()
    {
        if (!_practice.Enabled || _notes.Length == 0) return;

        double start = Math.Max(0, _practice.StartMs);
        double end = _practice.EndMs;
        bool hasEnd = end > start + 0.5;
        var kept = new List<ChartNote>(_notes.Length);

        foreach (var note in _notes)
        {
            if (note.Time + 0.5 < start) continue;
            if (hasEnd && note.Time > end + 0.5) continue;

            var copy = note;
            if (hasEnd && copy.EndTime > end)
                copy.EndTime = Math.Max(copy.Time, end);
            kept.Add(copy);
        }

        kept.Sort((a, b) => a.Time.CompareTo(b.Time));
        _notes = kept.ToArray();
    }

    /// <summary>预计算每个前缀的最大长条结束时间，供跳段提示快速找空白段起点。</summary>
    private void BuildPrefixMaxEnd()
    {
        _prefixMaxEnd = new double[_notes.Length];
        double max = double.NegativeInfinity;
        for (int i = 0; i < _notes.Length; i++)
        {
            double end = _notes[i].IsHold ? _notes[i].EndTime : _notes[i].Time;
            if (end > max) max = end;
            _prefixMaxEnd[i] = max;
        }
    }

    /// <summary>
    /// 进入「重放玩家输入」模式：加载一份回放，按其中的输入时序在本屏重演判定。
    /// 音频、判定、连击、准确率都与原局一致，可拖动底部进度条跳转。
    /// </summary>
    public void SetupReplay(ChartInfo chart, ReplayData replay)
    {
        // 回放时按当时的 mod 还原列映射，否则镜像/随机局会完全对不上
        var mods = GameMods.FromStorage(replay.ModsLabel);
        mods.Autoplay = false;

        // 练习回放只包含练习区间内的输入；必须在 Setup 过滤音符前还原区间，
        // 否则整谱都会参与判定，练习段以外的音符会被当成大量 Miss。
        var practice = new PracticeSettings
        {
            Enabled = replay.Practice,
            StartMs = replay.PracticeStartMs,
            EndMs = replay.PracticeEndMs,
            // 观看回放只重演录下的最后一遍，不重新进入循环。
            Loop = false,
        };
        Setup(chart, null, mods, practice);
        _replay = replay;

        // 回放专用：忽略当前皮肤的上下隐，确保能看清整条轨道。
        if (Settings.ReplayClearCover)
        {
            _tuning.SuddenEnabled = false;
            _tuning.HiddenEnabled = false;
        }

        // 用回放里的落速/偏移/判定集还原当时的手感
        if (replay.ScrollMs > 1) _scrollMs = Math.Clamp(replay.ScrollMs, Settings.MinScrollMs, Settings.MaxScrollMs);
        _offsetMs = replay.OffsetMs;
        _judgeSet = JudgeSets.ResolveById(replay.JudgeSetId, chart.OverallDifficulty);
        _mechanics = _judgeSet.HoldMechanics.Clone();
        _judgeCounts = new int[_judgeSet.Windows.Count];

        // 起始时间在 Build() 里初始化：那时 _audio 才创建好，能正确读取输出延迟与偏移。
        // 旧回放 / 手工回放文件输入顺序可能不严格；按时间稳定排序后再重演。
        replay.Inputs.RemoveAll(input => !double.IsFinite(input.Time)
            || input.Column < 0 || input.Column >= _keyCount);
        replay.Inputs.Sort((a, b) => a.Time.CompareTo(b.Time));
        _replayCursor = 0;
    }

    /// <summary>
    /// 准备阶段的真实时长（毫秒）。这里的所有量都是玩家感知的实时时间：
    /// 落速 <see cref="_scrollMs"/>、目标前摇 <see cref="Settings.PreRollMs"/> 都不随 Rate 变化。
    /// 注意谱面里的 first note 时间是谱面时间，要先除以 Rate 才能和真实前摇比较。
    /// </summary>
    private double StartDelayRealMs()
    {
        double rate = Math.Max(0.001, AudioPlaybackRate);
        double firstNoteTime = double.IsFinite(_firstNoteTime) ? Math.Max(0, _firstNoteTime) : 0;
        double firstNoteRealMs = firstNoteTime / rate;
        double preRollExtra = Math.Max(0, Math.Max(0, Settings.PreRollMs) - firstNoteRealMs);
        return _scrollMs + preRollExtra;
    }

    /// <summary>准备阶段占用的谱面时间：真实前摇 × 播放速率，与游玩阶段的谱面时钟同尺度。</summary>
    private double StartDelayChartMs() => StartDelayRealMs() * AudioPlaybackRate;

    /// <summary>重放模式下，按时间轴喂入玩家的历史输入。</summary>
    private void AdvanceReplayInputs()
    {
        if (_replay == null) return;
        var inputs = _replay.Inputs;
        while (_replayCursor < inputs.Count && inputs[_replayCursor].Time <= _songTime)
        {
            var ev = inputs[_replayCursor++];
            ApplyReplayInput(ev);
        }
    }

    private void ApplyReplayInput(ReplayInput ev)
    {
        if (!double.IsFinite(ev.Time) || ev.Column < 0 || ev.Column >= _keyCount
            || ev.Column >= _keyHeld.Length) return;

        Key sourceKey = Enum.IsDefined(typeof(Key), ev.KeyCode) ? (Key)ev.KeyCode : Key.None;

        if (ev.Down)
        {
            if (sourceKey != Key.None) _downKeys.Add(sourceKey);
            _keyHeld[ev.Column] = true;
            TryTransferHoldOwner(ev.Column, sourceKey, ev.Time);
            TryHitColumn(ev.Column, sourceKey, ev.Time);
        }
        else
        {
            if (sourceKey != Key.None) _downKeys.Remove(sourceKey);
            _keyHeld[ev.Column] = sourceKey != Key.None
                ? IsAnyLaneKeyDown(ev.Column)
                : false;
            // 用事件原始时间处理松手，保持回放判定与录制时一致。
            HandleHoldRelease(ev.Column, sourceKey, ev.Time);
        }
    }

    protected override void Build()
    {
        // 鼠标自动隐藏需要持续接收鼠标移动事件；游玩按键则走 _UnhandledKeyInput。
        SetProcessInput(true);

        // 打击音走 HitSound 总线，按全局设置 + 单谱面打击音设置逐音符解析
        _sfx = new HitSfx(this, 24);
        _sfx.LoadForChart(_chart, _skin?.Skin);

        // 音乐走 Music 总线
        _audio = new AudioStreamPlayer { Bus = AudioBuses.Music };
        AddChild(_audio);

        _background = ChartLibrary.LoadTexture(_chart.BackgroundPath);
        if (_background != null)
        {
            var bg = new TextureRect
            {
                Texture = _background,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                Modulate = new Color(0.30f, 0.30f, 0.36f, 1f),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            Ui.Fill(bg);
            AddChild(bg);
        }

        // ---------- 刮风 / 折线波浪参数（两者都作用于轨道层，先读参数再建显示层）----------
        bool windBend = _mods.IsActive("wind") && _mods.GetBool("wind", "bendPlayfield", true);
        if (_mods.IsActive("wind"))
        {
            _windEnabled = true;
            string dir = _mods.GetText("wind", "direction", "right");
            _windSwing = dir.Equals("swing", StringComparison.OrdinalIgnoreCase);
            _windDir = dir.Equals("left", StringComparison.OrdinalIgnoreCase) ? -1f
                : dir.Equals("random", StringComparison.OrdinalIgnoreCase)
                    ? (GD.Randf() < 0.5f ? -1f : 1f)
                    : 1f;
            string curve = _mods.GetText("wind", "curve", "arc");
            _windCurveMode = curve.Equals("straight", StringComparison.OrdinalIgnoreCase) ? 0
                : curve.Equals("s", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            _windStrength = Mathf.Clamp(_mods.GetInt("wind", "strength", 35) / 100f, 0f, 1f);
            _windStrengthEff = _windStrength;
            _windBendField = windBend;
            _windCombo = _mods.GetBool("wind", "comboLink", false);
            _windComboFull = Mathf.Max(1, _mods.GetInt("wind", "comboFull", 150));
            _windGust = Mathf.Clamp(_mods.GetInt("wind", "gust", 35) / 100f, 0f, 1f);
            _windSpeed = Mathf.Clamp(_mods.GetInt("wind", "speed", 100) / 100f, 0.1f, 5f);
            _windLinesAmount = Mathf.Clamp(_mods.GetInt("wind", "lines", 35) / 100f, 0f, 1f);
            _windBendHud = _mods.GetBool("wind", "bendHud", true);
            _windSound = _mods.GetBool("wind", "sound", true);
            _windVolume = Mathf.Clamp(_mods.GetInt("wind", "soundVolume", 45) / 100f, 0f, 1f);
        }

        // 折线波浪：与 S 形扭曲同样的横向偏移，但波形是三角波（直线段 + 尖角）。
        if (_mods.IsActive("zigzag"))
        {
            _zigzagEnabled = true;
            _zigzagAmp = Mathf.Clamp(_mods.GetInt("zigzag", "amplitude", 40) / 100f, -1f, 1f);
            _zigzagWaves = Mathf.Clamp(_mods.GetInt("zigzag", "waves", 3), 1, 12);
            _zigzagSpeed = Mathf.Clamp(_mods.GetInt("zigzag", "speed", 0) / 100f, 0f, 5f);
            _zigzagDiagonal = _mods.GetText("zigzag", "direction", "horizontal")
                .Equals("diagonal", StringComparison.OrdinalIgnoreCase);
            _zigzagCrest = Mathf.Clamp(_mods.GetInt("zigzag", "crest", 0) / 100f, -1f, 1f);
        }

        // 方波：同一条轨道层偏移管线，波形换成方波（水平直条 + 竖直台阶）。
        if (_mods.IsActive("squarewave"))
        {
            _squareEnabled = true;
            _squareAmp = Mathf.Clamp(_mods.GetInt("squarewave", "amplitude", 40) / 100f, -1f, 1f);
            _squareWaves = Mathf.Clamp(_mods.GetInt("squarewave", "waves", 3), 1, 12);
            _squareDuty = Mathf.Clamp(_mods.GetInt("squarewave", "duty", 50) / 100f, 0.1f, 0.9f);
            _squareGap = Mathf.Clamp(_mods.GetInt("squarewave", "gap", 2) / 100f, 0f, 0.1f);
            _squareSpeed = Mathf.Clamp(_mods.GetInt("squarewave", "speed", 0) / 100f, 0f, 5f);
            _squareDiagonal = _mods.GetText("squarewave", "direction", "horizontal")
                .Equals("diagonal", StringComparison.OrdinalIgnoreCase);
            _squareCrest = Mathf.Clamp(_mods.GetInt("squarewave", "crest", 0) / 100f, -1f, 1f);
        }

        _slantSlope = Settings.Slant / 100f * 0.35f;
        _area = new PlayArea(this) { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(_area);

        // 刮风「游玩区域弯曲」/ 折线波浪：把整个轨道层（含 mania-stage 装饰条、轨道背景、
        // 音符、判定线）画进一个透明背景的 SubViewport，再由 PlayfieldWarpEffect 用 shader 变形显示。
        // 只有轨道层在离屏纹理里，变形后腾出的区域是透明的，直接露出背景图，
        // 因此不会出现「原位置残影」，也不会改变轨道层自身的透明度。
        bool warpPlayfield = windBend || _zigzagEnabled || _squareEnabled;
        if (warpPlayfield)
        {
            var vpSize = Size.X > 1f ? Size : GetViewportRect().Size;
            _playfieldViewport = new SubViewport
            {
                Size = new Vector2I(Mathf.Max(1, Mathf.RoundToInt(vpSize.X)),
                    Mathf.Max(1, Mathf.RoundToInt(vpSize.Y))),
                TransparentBg = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
                Disable3D = true,
                GuiDisableInput = true,
                HandleInputLocally = false,
            };
            AddChild(_playfieldViewport);

            var host = new Control { MouseFilter = MouseFilterEnum.Ignore, Theme = Theme };
            Ui.Fill(host);
            _playfieldViewport.AddChild(host);
            host.AddChild(_area);

            _playfieldWarp = new PlayfieldWarpEffect { Texture = _playfieldViewport.GetTexture() };
            Ui.Fill(_playfieldWarp);
            AddChild(_playfieldWarp);
            _playfieldWarp.Configure(windBend ? _windStrength : 0f, _windDir, _windGust,
                _area.JudgeLineY() / Mathf.Max(1f, Size.Y), _windCurveMode);
            if (_zigzagEnabled)
            {
                _playfieldWarp.ConfigureZigzag(_zigzagAmp, _zigzagWaves, _zigzagSpeed,
                    _zigzagDiagonal, _zigzagCrest);
            }
            if (_squareEnabled)
            {
                _playfieldWarp.ConfigureSquare(_squareAmp, _squareWaves, _squareDuty,
                    _squareSpeed, _squareDiagonal, _squareCrest, _squareGap);
            }
        }
        else
        {
            AddChild(_area);
        }

        // 轨宽缩放 Mod：读参数；实际横向缩放由 PlayArea.EnsureLayout 应用。
        if (_mods.IsActive("playfieldscale"))
        {
            _pfEnabled = true;
            _pfWiden = string.Equals(_mods.GetText("playfieldscale", "direction", "narrow"),
                "wide", StringComparison.OrdinalIgnoreCase);
            _pfStrength = Mathf.Clamp(_mods.GetInt("playfieldscale", "strength", 70) / 100f, 0f, 1f);
            _pfFullCombo = Mathf.Max(1, _mods.GetInt("playfieldscale", "fullCombo", 300));
        }

        // S 形扭曲 Mod：只轨道扭曲时插在 HUD 之前；整屏扭曲时等 HUD 建完再创建
        if (_mods.IsActive("swave"))
        {
            _swEnabled = true;
            _swAll = _mods.GetText("swave", "scope", "tracks")
                .Equals("all", StringComparison.OrdinalIgnoreCase);
            _swAmp = Mathf.Clamp(_mods.GetInt("swave", "amplitude", 40) / 100f, 0f, 1f);
            _swWaves = Mathf.Clamp(_mods.GetInt("swave", "waves", 3), 1, 12);
            _swSpeed = Mathf.Clamp(_mods.GetInt("swave", "speed", 0) / 100f, 0f, 5f);
            _swDiagonal = _mods.GetText("swave", "direction", "horizontal")
                .Equals("diagonal", StringComparison.OrdinalIgnoreCase);
            _swCrest = Mathf.Clamp(_mods.GetInt("swave", "crest", 0) / 100f, -1f, 1f);

            if (!_swAll) CreateSWave();
        }

        // 火焰 Mod：读参数；不扭曲 HUD 时放在 HUD 之前，否则等 HUD 建完再放
        if (_mods.IsActive("fire"))
        {
            _fireEnabled = true;
            _fireDistortHud = _mods.GetBool("fire", "distortHud", true);
            _fireStrength = Mathf.Clamp(_mods.GetInt("fire", "strength", 55) / 100f, 0f, 1f);
            _fireHeight = Mathf.Clamp(_mods.GetInt("fire", "height", 35) / 100f, 0f, 1f);
            _fireShimmer = Mathf.Clamp(_mods.GetInt("fire", "shimmer", 45) / 100f, 0f, 1f);
            _fireSpeed = Mathf.Clamp(_mods.GetInt("fire", "speed", 100) / 100f, 0.1f, 5f);
            _fireEmbers = Mathf.Clamp(_mods.GetInt("fire", "embers", 40) / 100f, 0f, 1f);
            _fireColor = ParseModColor(_mods.GetText("fire", "color", "#FF7A2F"));
            _fireCombo = _mods.GetBool("fire", "comboLink", false);
            _fireComboFull = Mathf.Max(1, _mods.GetInt("fire", "comboFull", 150));

            if (!_fireDistortHud) CreateFire();
        }

        // 画面撕裂 Mod：仅轨道模式放在 HUD 之前；整屏模式等 HUD 建完再放
        if (_mods.IsActive("tear"))
        {
            _tearEnabled = true;
            _tearAll = _mods.GetText("tear", "scope", "all")
                .Equals("all", StringComparison.OrdinalIgnoreCase);
            _tearAmount = Mathf.Clamp(_mods.GetInt("tear", "amount", 45) / 100f, 0f, 1f);
            _tearBands = Mathf.Clamp(_mods.GetInt("tear", "bands", 14), 2, 60);
            _tearChance = Mathf.Clamp(_mods.GetInt("tear", "chance", 55) / 100f, 0f, 1f);
            _tearInterval = Mathf.Clamp(_mods.GetInt("tear", "interval", 6), 1, 30);
            _tearDurationMs = Mathf.Clamp(_mods.GetInt("tear", "duration", 200), 30, 1000);
            _tearRefresh = Mathf.Clamp(_mods.GetInt("tear", "refresh", 100) / 100f, 0.2f, 3f);
            _tearChroma = _mods.GetBool("tear", "chroma", true)
                ? Mathf.Clamp(_mods.GetInt("tear", "chromaAmount", 45) / 100f, 0f, 1f)
                : 0f;

            if (!_tearAll) CreateTear();
        }

        // 故障 Mod：读参数，最上层创建（覆盖整屏）
        if (_mods.IsActive("glitch"))
        {
            _glitchEnabled = true;
            _glitchProb = Mathf.Clamp(_mods.GetInt("glitch", "probability", 30) / 100f, 0f, 1f);
            _glitchBlock = Mathf.Clamp(_mods.GetInt("glitch", "block", 48), 4, 200);
            _glitchSpeed = Mathf.Clamp(_mods.GetInt("glitch", "speed", 100) / 100f, 0.2f, 3f);
            _glitchShift = Mathf.Clamp(_mods.GetInt("glitch", "shift", 60) / 100f, 0f, 1f);
            _glitchChromaChance = Mathf.Clamp(_mods.GetInt("glitch", "chromaChance", 55) / 100f, 0f, 1f);
            _glitchChroma = Mathf.Clamp(_mods.GetInt("glitch", "chromaStrength", 45) / 100f, 0f, 1f);
            _glitchUseSnapshot = _mods.GetBool("glitch", "useSnapshot", true);
            _glitchScreenChance = Mathf.Clamp(_mods.GetInt("glitch", "screenChance", 50) / 100f, 0f, 1f);
        }

        // 震动 Mod：按 KPS 驱动屏幕震动（在 UpdateVibration 里改 CanvasTransform）
        if (_mods.IsActive("vibration"))
        {
            _vibEnabled = true;
            _vibStrength = Mathf.Clamp(_mods.GetInt("vibration", "strength", 45) / 100f, 0f, 1f);
            _vibKpsRef = Mathf.Max(1, _mods.GetInt("vibration", "kpsRef", 8));
            _vibFreq = Mathf.Clamp(_mods.GetInt("vibration", "frequency", 100) / 100f, 0.2f, 3f);
            _vibRotation = Mathf.Clamp(_mods.GetInt("vibration", "rotation", 35) / 100f, 0f, 1f);
            _vibResponse = Mathf.Clamp(_mods.GetInt("vibration", "response", 100) / 100f, 0.1f, 3f);
        }

        // 卡顿 Mod：音符视觉位置按低帧率更新（判定不受影响）
        if (_mods.IsActive("stutter"))
        {
            _stutterEnabled = true;
            _stutterRandom = _mods.GetText("stutter", "mode", "uniform")
                .Equals("random", StringComparison.OrdinalIgnoreCase);
            int fps = Mathf.Clamp(_mods.GetInt("stutter", "fps", 15), 3, 60);
            _stutterInterval = 1.0 / fps;
            _stutterDropChance = Mathf.Clamp(_mods.GetInt("stutter", "drop", 30) / 100f, 0f, 1f);
            _stutterRng = new Random();
        }

        // 水下 Mod：仅轨道模式放在 HUD 之前；整屏模式等 HUD 建完再放
        if (_mods.IsActive("underwater"))
        {
            _uwEnabled = true;
            _uwAll = _mods.GetText("underwater", "scope", "all")
                .Equals("all", StringComparison.OrdinalIgnoreCase);
            _uwCombo = _mods.GetBool("underwater", "comboLink", false);
            _uwComboFull = Mathf.Max(1, _mods.GetInt("underwater", "comboFull", 150));
            _uwBubbles = Mathf.Clamp(_mods.GetInt("underwater", "bubbles", 35) / 100f, 0f, 1f);
            if (!_uwAll) CreateUnderwater();
        }

        // 波光 Mod：仅轨道模式放在 HUD 之前；整屏模式等天气层一起放
        if (_mods.IsActive("rays"))
        {
            _raysEnabled = true;
            _raysAll = _mods.GetText("rays", "scope", "all")
                .Equals("all", StringComparison.OrdinalIgnoreCase);
            _raysCombo = _mods.GetBool("rays", "comboLink", false);
            _raysComboFull = Mathf.Max(1, _mods.GetInt("rays", "comboFull", 150));
            _raysStrength = Mathf.Clamp(_mods.GetInt("rays", "strength", 55) / 100f, 0f, 1f);
            _raysDensity = Mathf.Clamp(_mods.GetInt("rays", "density", 55) / 100f, 0.1f, 1f);
            if (!_raysAll) CreateRays();
        }

        // 变色 Mod：读取参数；整屏模式建立一个全屏染色层（放在独立 CanvasLayer，盖住 HUD）
        if (_mods.IsActive("colorfx"))
        {
            _cfxEnabled = true;
            _cfxRainbow = _mods.GetText("colorfx", "mode", "gradient")
                .Equals("rainbow", StringComparison.OrdinalIgnoreCase);
            _cfxScreen = _mods.GetText("colorfx", "scope", "notes")
                .Equals("screen", StringComparison.OrdinalIgnoreCase);
            _cfxColorA = ParseModColor(_mods.GetText("colorfx", "colorA", "#ff5fa2"));
            _cfxColorB = ParseModColor(_mods.GetText("colorfx", "colorB", "#ff9f1c"));
            _cfxFade = Math.Max(0, _mods.GetFloat("colorfx", "fade", 0.9));
            _cfxHold = Math.Max(0, _mods.GetFloat("colorfx", "hold", 1.1));
            _cfxSpeed = _mods.GetFloat("colorfx", "speed", 0.25);
            _cfxSat = Math.Clamp(_mods.GetInt("colorfx", "saturation", 85) / 100.0, 0, 1);
            _cfxVal = Math.Clamp(_mods.GetInt("colorfx", "value", 100) / 100.0, 0, 1);
            _cfxScreenAlpha = Mathf.Clamp(_mods.GetInt("colorfx", "screenAlpha", 22) / 100f, 0f, 1f);
            _cfxColumnWave = _mods.GetBool("colorfx", "columnWave", false);
            _cfxColumnSpread = Math.Max(0, _mods.GetFloat("colorfx", "columnSpread", 0.15));
            _cfxHoldGradient = _mods.GetBool("colorfx", "holdGradient", false);

            if (_cfxScreen)
            {
                var cfxLayer = new CanvasLayer { Layer = 5 };
                AddChild(cfxLayer);
                _cfxOverlay = new ColorRect
                {
                    MouseFilter = MouseFilterEnum.Ignore,
                    Color = new Color(1, 1, 1, 0),
                };
                Ui.Fill(_cfxOverlay);
                cfxLayer.AddChild(_cfxOverlay);
            }
        }

        // 热浪 Mod：「是否扭曲 HUD」决定后处理的插入层级：
        // - 关：加在 HUD 之前 → 只扭曲背景与音符，连击文字保持清晰
        // - 开：加在 HUD 之后 → 整个屏幕（含 HUD）一起扭曲
        bool heatDistortHud = _mods.GetBool("heatwave", "distortHud", true);
        if (_mods.IsActive("heatwave") && !heatDistortHud)
            CreateHeatWave();

        BuildHud();
        BuildPauseLayer();

        if (_mods.IsActive("heatwave") && heatDistortHud)
            CreateHeatWave();

        // 雨幕 / 风痕放在所有界面之上（暂停层仍在更上层）
        CreateWeatherOverlays();

        // KPS 组件（始终创建，显隐/位置由 HUD 配置与设置共同决定，便于 HUD 编辑器里编辑）
        _kps = new KpsOverlay();
        Ui.Fill(_kps);
        _hudStage.AddChild(_kps);
        _kps.Configure(_hudConfig, _keyCount);
        _kps.Visible = _hudConfig.ShowKps && Settings.KpsMode != Settings.KpsDisplayMode.Off;

        // HUD 文本 / 图片组件
        _hudText = new HudTextOverlay();
        Ui.Fill(_hudText);
        _hudStage.AddChild(_hudText);
        _hudText.Configure(_hudConfig);

        _hudImage = new HudImageOverlay();
        Ui.Fill(_hudImage);
        _hudStage.AddChild(_hudImage);
        _hudImage.Configure(_hudConfig);

        // 快/慢显示（Fast/Slow）
        _fastSlow = new FastSlowOverlay();
        _hudStage.AddChild(_fastSlow);
        ApplyFastSlowLayout(_hudConfig);

        // 整屏 S 形扭曲要放在所有 HUD / 覆盖层之上，才能真正连 HUD 一起扭曲
        if (_swEnabled && _swAll) CreateSWave();

        // 火焰若选择扭曲 HUD，同样放在最上层
        if (_fireEnabled && _fireDistortHud) CreateFire();

        // 整屏画面撕裂放在最上层
        if (_tearEnabled && _tearAll) CreateTear();

        // 故障 Mod 永远最上层（要能替换整屏方块）
        if (_glitchEnabled) CreateGlitch();

        // 水下整屏模式放在最后（含 HUD 一起变水下观感）
        if (_uwEnabled && _uwAll) CreateUnderwater();

        _toast = new Toast();
        AddChild(_toast);

        if (!SuppressAudio)
        {
            var stream = ChartLibrary.LoadAudio(_chart.AudioPath);
            if (stream == null) GD.PushWarning($"音频缺失，静音游玩：{_chart.AudioPath}");
            else
            {
                _audio.Stream = stream;
                // 速率 mod：默认音高与速度一起变（和 osu 的 DT/HT 一致）；
                // 关闭「变速变调」时用总线 PitchShift 反向补偿，保持原音高。
                ApplyAudioPitch(AudioPlaybackRate);
            }
        }

        // 自适应前摇：只有当谱面开头过于急促（第一颗音符来得比「目标准备时间」还早）时，
        // 才补足差值——给足「完整下落 + 空段落」的准备时间；本来就有长前奏的谱面不额外加空白。
        // 起始 songTime 从负值推进到 0 才播音频，所以音频与音符是同步延后的。
        _startDelay = StartDelayChartMs();
        // 倒计时至少要从音频时钟的起点之前开始，否则极短的准备时间 + 大偏移会在第一帧就向后校正。
        _songTime = Math.Min(-_startDelay, AudioStartSongTime());
        _started = false;

        // 练习模式：从「段落起点 - 前摇」开始。
        // 这一小段里先播歌曲、不结算任何音符；选段里的第一颗音符会正常从上方落下来。
        if (_practice.Enabled)
        {
            _startDelay = 0;
            SeekToPracticeLeadIn(playAudio: true);
        }

        // 视觉时间初始化：与歌曲时间一致（卡顿 Mod 下会离散更新）
        _visualSongTime = _songTime;
        _visualHoldUntil = _songTime + _stutterInterval;

        ComputeLastNoteTime();
        UpdateHud();
        _readyLabel.Text = Ui.T("play.ready");

        // 回放 / 练习不需要「准备…」：直接隐藏，避免底部出现多余的白字
        if (IsReplayMode || _practice.Enabled) _readyLabel.Visible = false;

        // 回放进度条：自动回放 / 变节拍回放都出现，放到最下方，可点击/拖动跳转
        // 普通游玩也会显示（只读），位置/尺寸由 HUD 配置控制
        BuildSeekBar();

        // 缓存按键名与皮肤尺寸，避免每帧计算
        _area.RefreshKeyLabels();
        _area.RefreshSkinMetrics();

        // 等布局稳定后再按 AccPosition / ComboPosition 定位 HUD 元素
        CallDeferred(nameof(RepositionHud));
    }

    /// <summary>按当前画布尺寸与皮肤参数重新摆正 HUD 元素。</summary>
    private void RepositionHud()
    {
        UpdateHudStageTransform();
        _area?.RefreshSkinMetrics();
        RepositionCombo();
        RepositionReadyLabel();
        RepositionJudgeLabel();
        ApplyHudConfig(_hudConfig);
        ApplySeekBarLayout(_hudConfig);
        _hud?.Configure(_judgeSet, _judgeCounts, _hudConfig);
    }

    /// <summary>
    /// 应用皮肤编辑器里的微调/轨道方向，供 HUD 编辑器的实时预览使用。
    /// 不重建皮肤贴图资产，只更新渲染参数，滑条拖动时不会卡顿。
    /// </summary>
    public void ApplySkinEditorSettings(SkinTuning tuning, VsrgConfig vsrgConfig)
    {
        _tuning = tuning;
        _vsrgConfig = vsrgConfig;
        _laneUp = vsrgConfig.GetLanes(_keyCount);
        _area?.RefreshSkinMetrics();
        _area?.QueueRedraw();
    }

    /// <summary>元素控制页改了某个元素的显示方式后，重建皮肤资产让预览立即生效。</summary>
    public void RefreshSkinFromElementSettings()
    {
        var skinInfo = Settings.ResolveSkin();
        _skin = skinInfo.IsDefault ? null : ManiaSkinAssets.Build(skinInfo, _keyCount);
        _area?.RefreshSkinMetrics();
        _area?.RefreshKeyLabels();
        _area?.QueueRedraw();
    }

    /// <summary>
    /// 应用 HUD 配置：显隐、位置、字号、透明度。
    /// 游玩时用存档值，HUD 编辑器里拖动滑条时实时调用。
    /// </summary>
    public void ApplyHudConfig(HudConfig config)
    {
        _hudConfig = config;

        _hud?.Configure(_judgeSet, _judgeCounts, config);

        // 判定文字
        _judgeLabel.Visible = config.ShowJudgeText && _judgeTimer > 0;
        _judgeLabel.AddThemeFontSizeOverride("font_size", config.JudgeTextSize);
        RepositionJudgeLabel();

        // 连击
        _comboLabel.Visible = config.ShowCombo;
        _comboLabel.AddThemeFontSizeOverride("font_size", config.ComboSize);
        RepositionCombo();

        // 准确率（右上）。标签在 HUD 逻辑画布内，偏移直接使用基准坐标。
        _accuracyLabel.Visible = config.ShowAccuracy;
        _accuracyLabel.Position = new Vector2(-config.AccRight - 320f, config.ScorePos);

        // 「准备…」（回放 / 练习模式永不显示）
        _readyLabel.Visible = config.ShowReady && _autoplay == null && !_practice.Enabled;

        // 底部歌曲进度条
        ApplySeekBarLayout(config);

        // KPS 组件（位置/缩放/拆分都由 HUD 配置驱动）
        if (_kps != null)
        {
            _kps.Configure(config, _keyCount);
            _kps.Visible = config.ShowKps && Settings.KpsMode != Settings.KpsDisplayMode.Off;
        }

        _hudText?.Configure(config);
        _hudImage?.Configure(config);
        ApplyFastSlowLayout(config);

        _hud?.QueueRedraw();
    }

    /// <summary>摆放快/慢显示（位置/尺寸/字体/颜色等由 HUD 配置驱动）。</summary>
    private void ApplyFastSlowLayout(HudConfig config)
    {
        if (_fastSlow == null) return;
        var hudViewport = _hudStage?.Size ?? HudDesignSize;
        var rect = HudLayout.GetRect(config, HudLayout.Element.FastSlow, hudViewport,
            HudJudgeLineY(), HudTrackCenterX(), _keyCount);
        _fastSlow.Position = rect.Position;
        _fastSlow.Size = rect.Size;
        _fastSlow.Configure(config, _keyCount, _judgeSet.Windows.Count);
        _fastSlow.Visible = config.ShowFastSlow;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
        {
            SyncPlayfieldViewport();
            UpdateHudStageTransform();
            CallDeferred(nameof(RepositionHud));
        }
    }

    /// <summary>
    /// 把 HUD 逻辑画布铺到当前 PlayScreen 的实际尺寸。
    /// 高度始终作为缩放基准（与 osu 的 480 高判定坐标系一致），宽度按屏幕比例扩展，
    /// 这样 16:10 下只增加横向安全区，不会把文字和图标纵向拉长。
    /// </summary>
    private void UpdateHudStageTransform()
    {
        if (_hudStage == null) return;

        var size = Size;
        if (size.X < 2f || size.Y < 2f) size = GetViewportRect().Size;
        float uniformScale = Mathf.Max(0.01f, size.Y / HudDesignSize.Y);
        _hudStage.Scale = new Vector2(uniformScale, uniformScale);
        _hudStage.Size = new Vector2(size.X / uniformScale, HudDesignSize.Y);
    }

    /// <summary>把轨道/判定线的局部坐标换算回 HUD 逻辑画布坐标。</summary>
    private float HudTrackCenterX()
    {
        float x = _area?.TrackCenterX() ?? Size.X * 0.5f;
        return x / Mathf.Max(0.01f, _hudStage?.Scale.X ?? 1f);
    }

    private float HudJudgeLineY()
    {
        float y = _area?.JudgeLineY() ?? Size.Y * 0.84f;
        return y / Mathf.Max(0.01f, _hudStage?.Scale.Y ?? 1f);
    }

    /// <summary>让离屏轨道画布跟随窗口尺寸（弯折不改变坐标，PlayArea 仍按整屏坐标绘制）。</summary>
    private void SyncPlayfieldViewport()
    {
        if (_playfieldViewport == null) return;
        var vp = Size.X > 1f ? Size : GetViewportRect().Size;
        var size = new Vector2I(Mathf.Max(1, Mathf.RoundToInt(vp.X)),
            Mathf.Max(1, Mathf.RoundToInt(vp.Y)));
        if (_playfieldViewport.Size != size) _playfieldViewport.Size = size;
    }

    private void BuildHud()
    {
        // HUD 先画在 900 高的逻辑画布上（宽度随屏幕比例扩展），再整体缩放到实际窗口尺寸。
        // 这样全屏游玩与编辑器里的小屏预览共用同一套坐标，不会出现部分控件只缩位置、不缩内容。
        _hudStage = new Control
        {
            Name = "HudStage",
            MouseFilter = MouseFilterEnum.Ignore,
            ClipContents = false,
        };
        _hudStage.SetAnchorsPreset(LayoutPreset.TopLeft);
        _hudStage.Position = Vector2.Zero;
        _hudStage.Size = HudDesignSize;
        _hudStage.PivotOffset = Vector2.Zero;
        AddChild(_hudStage);
        UpdateHudStageTransform();

        var hud = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(hud);
        _hudStage.AddChild(hud);
        _hudRoot = hud;

        var topLeft = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        topLeft.SetAnchorsPreset(LayoutPreset.TopLeft);
        topLeft.Position = new Vector2(40, 24);
        hud.AddChild(topLeft);

        var live = Ui.MakeKicker(_autoplay != null ? "AUTOPLAY / LIVE" : "PLAY / LIVE", Ui.Accent);
        topLeft.AddChild(live);
        var title = Ui.MakeDisplayLabel(_chart.DisplayLine, Ui.Fs(17), Ui.Text);
        title.AutowrapMode = TextServer.AutowrapMode.Off;
        topLeft.AddChild(title);
        string mapper = _chart.Creator.Trim();
        if (mapper.Length == 0) mapper = "—";
        var mapperLabel = Ui.MakeMonoLabel(Ui.T("chart.mapper", mapper), Ui.Fs(10), TextDim);
        mapperLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        mapperLabel.TooltipText = mapper == "—" ? "" : mapper;
        topLeft.AddChild(mapperLabel);
        topLeft.AddChild(Ui.MakeMonoLabel(_chart.DiffTag, Ui.Fs(10), TextDim));

        // Mod / 练习 / SV 标签：让玩家随时确认当前处于什么模式
        var tags = new List<string>(3);
        string modLabel = _mods.ShortLabel();
        if (modLabel.Length > 0) tags.Add(modLabel);
        string practiceLabel = _practice.ShortLabel();
        if (practiceLabel.Length > 0) tags.Add(practiceLabel);
        if (_chart.HasSv) tags.Add("SV");
        if (tags.Count > 0)
        {
            var tagLabel = Ui.MakeLabel(string.Join("   ", tags), 15, Ui.Pink);
            topLeft.AddChild(tagLabel);
        }

        // 实时 SV 指示：谱面有变速时显示当前倍率
        if (_chart.HasSv)
        {
            _svHudLabel = Ui.MakeLabel("SV 1.00x", 14, Ui.AccentDim);
            topLeft.AddChild(_svHudLabel);
        }

        var topRight = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        topRight.SetAnchorsPreset(LayoutPreset.TopRight);
        topRight.Position = new Vector2(-360, 24);
        topRight.CustomMinimumSize = new Vector2(320, 0);
        hud.AddChild(topRight);

        var accCap = Ui.MakeMonoLabel("ACCURACY", Ui.Fs(9), TextDim);
        accCap.HorizontalAlignment = HorizontalAlignment.Right;
        topRight.AddChild(accCap);
        _accuracyLabel = Ui.MakeMonoLabel("100.00%", Ui.Fs(30), Accent);
        _accuracyLabel.HorizontalAlignment = HorizontalAlignment.Right;
        topRight.AddChild(_accuracyLabel);

        var od = Ui.MakeMonoLabel(Ui.T("play.od", $"{_chart.OverallDifficulty:0.#}", _keyCount), Ui.Fs(11), TextDim);
        od.HorizontalAlignment = HorizontalAlignment.Right;
        topRight.AddChild(od);

        // 本谱最佳成绩：游玩中偷偷盯着自己最好的一局，有对比更有动力
        var best = ScoreStore.Best(_chart.ChartPath, _mods.Rate);
        _paceBest = best;
        _bestHudLabel = Ui.MakeLabel(
            best == null ? "" : Ui.T("play.bestScore", $"{best.Accuracy * 100:0.00}%"), 15,
            best == null ? TextDim : Accent);
        _bestHudLabel.HorizontalAlignment = HorizontalAlignment.Right;
        topRight.AddChild(_bestHudLabel);

        // Pacemaker：与最佳成绩的实时差值（按已判定音符比例折算），
        // 参考 Interlude 的 pacemaker，让「这局比上次好吗」一眼可见。
        if (best != null && Settings.PacemakerEnabled)
        {
            _paceLabel = Ui.MakeLabel("", 15, TextDim);
            _paceLabel.HorizontalAlignment = HorizontalAlignment.Right;
            topRight.AddChild(_paceLabel);
        }

        // 顶部中央：歌曲进度条已移除，统一使用底部可配置进度条（HUD 编辑器可调）

        // 中央连击与判定
        _comboLabel = Ui.MakeLabel("", 60, Colors.White);
        _comboLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _comboLabel.SetAnchorsPreset(LayoutPreset.TopLeft);
        _comboLabel.CustomMinimumSize = Vector2.Zero;
        hud.AddChild(_comboLabel);

        _judgeLabel = Ui.MakeLabel("", 30, Accent);
        _judgeLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _judgeLabel.SetAnchorsPreset(LayoutPreset.TopLeft);
        _judgeLabel.CustomMinimumSize = Vector2.Zero;
        _judgeLabel.MouseFilter = MouseFilterEnum.Ignore;
        hud.AddChild(_judgeLabel);

        _readyLabel = Ui.MakeLabel("", 34, Colors.White);
        _readyLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _readyLabel.SetAnchorsPreset(LayoutPreset.TopLeft);
        _readyLabel.CustomMinimumSize = Vector2.Zero;
        hud.AddChild(_readyLabel);

        // 休息段倒计时：参考 Ez2Lazer 的 BreakOverlay——中心显示剩余秒数 + 进度条。
        // 只在「上一颗音符结束 → 下一颗音符的前摇开始」之间出现；跳过后立刻清零并隐藏。
        var skipCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(skipCenter);
        hud.AddChild(skipCenter);

        _skipHintPanel = new PanelContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
            CustomMinimumSize = new Vector2(430, 0),
        };
        _skipHintPanel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.02f, 0.03f, 0.05f, 0.82f), Ui.Accent with { A = 0.42f }, 1, 16, 30, 20));

        var skipBox = new VBoxContainer();
        skipBox.AddThemeConstantOverride("separation", 6);
        _skipHintPanel.AddChild(skipBox);

        _skipHintTitle = Ui.MakeLabel("", 16, TextDim);
        _skipHintTitle.HorizontalAlignment = HorizontalAlignment.Center;
        skipBox.AddChild(_skipHintTitle);

        _skipHintSeconds = Ui.MakeLabel("0", 54, Colors.White);
        _skipHintSeconds.HorizontalAlignment = HorizontalAlignment.Center;
        skipBox.AddChild(_skipHintSeconds);

        _skipHintBar = new RestProgressBar
        {
            CustomMinimumSize = new Vector2(350, 9),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        skipBox.AddChild(_skipHintBar);

        _skipHintLabel = Ui.MakeLabel("", 15, Ui.Accent);
        _skipHintLabel.HorizontalAlignment = HorizontalAlignment.Center;
        skipBox.AddChild(_skipHintLabel);
        skipCenter.AddChild(_skipHintPanel);

        // 自动演示：把可暂停的键位直接写在 HUD 上，避免玩家以为不能暂停。
        if (_autoplay != null)
        {
            var autoHint = Ui.MakeLabel(Ui.T("play.autoplayHint", AutoplayPauseKeys(), PauseKeyName()), 14, Ui.Accent);
            autoHint.HorizontalAlignment = HorizontalAlignment.Right;
            topRight.AddChild(autoHint);
        }

        // 判定覆盖层放在 HUD 之上，判断信息不被遮挡
        _hud = new JudgeOverlay();
        Ui.Fill(_hud);
        _hudStage.AddChild(_hud);
        _hud.Configure(_judgeSet, _judgeCounts);
    }

    private void BuildPauseLayer()
    {
        _pauseLayer = new CanvasLayer { Visible = false };
        AddChild(_pauseLayer);
        _pauseRoot = new Control { MouseFilter = MouseFilterEnum.Stop };
        Ui.Fill(_pauseRoot);
        _pauseLayer.AddChild(_pauseRoot);

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.75f) };
        Ui.Fill(dim);
        _pauseRoot.AddChild(dim);

        var center = new CenterContainer();
        Ui.Fill(center);
        _pauseRoot.AddChild(center);

        var card = Ui.MakeCard(Ui.Panel, Ui.Accent with { A = 0.5f }, 32, 0);
        card.CustomMinimumSize = new Vector2(440, 0);
        center.AddChild(card);
        _pauseCard = card;

        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 12);
        card.AddChild(inner);

        inner.AddChild(Ui.MakeKicker("PAUSED / 游戏暂停", Ui.Accent));
        var label = Ui.MakeDisplayLabel(Ui.T("play.pause"), Ui.Fs(36), Colors.White);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(label);

        var resume = Ui.MakePrimaryButton(
            _autoplay != null ? Ui.T("play.resumeAutoplay", AutoplayPauseKeys()) : Ui.T("play.resume", PauseKeyName()),
            Resume, Ui.Fs(16));
        resume.CustomMinimumSize = new Vector2(0, Ui.Px(52));
        RegisterPauseNavButton(resume);
        inner.AddChild(resume);

        var retry = Ui.MakeGhostButton(Ui.T("play.retry", RetryKeyName()), RetryCurrentPlay, Ui.Fs(14));
        retry.CustomMinimumSize = new Vector2(0, Ui.Px(44));
        RegisterPauseNavButton(retry);
        inner.AddChild(retry);

        var backBtn = Ui.MakeGhostButton(Ui.T("play.backToSelect"), () => Game.Instance?.ShowSongSelect(), Ui.Fs(14));
        backBtn.CustomMinimumSize = new Vector2(0, Ui.Px(44));
        RegisterPauseNavButton(backBtn);
        inner.AddChild(backBtn);

        // 暂停时也能看到当前的落速与偏移，方便校准
        _pauseInfo = Ui.MakeMonoLabel("", Ui.Fs(10), TextDim);
        _pauseInfo.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_pauseInfo);

        // 鼠标微调：落速 / 偏移各配 −/+，不方便记快捷键时也能调
        var tuneRow = new HBoxContainer();
        tuneRow.AddThemeConstantOverride("separation", 8);
        tuneRow.Alignment = BoxContainer.AlignmentMode.Center;
        inner.AddChild(tuneRow);

        // 落速是「音符从出现到判定线所用时间」：数值越大越慢。所以「慢」加时长、「快」减时长。
        tuneRow.AddChild(RegisterPauseNavButton(Ui.MakeGhostButton(Ui.T("play.scrollSlow"), () => NudgeInPause(scroll: 10), Ui.Fs(12))));
        tuneRow.AddChild(RegisterPauseNavButton(Ui.MakeGhostButton(Ui.T("play.scrollFast"), () => NudgeInPause(scroll: -10), Ui.Fs(12))));
        tuneRow.AddChild(RegisterPauseNavButton(Ui.MakeGhostButton(Ui.T("play.offsetMinus"), () => NudgeInPause(offset: -1), Ui.Fs(12))));
        tuneRow.AddChild(RegisterPauseNavButton(Ui.MakeGhostButton(Ui.T("play.offsetPlus"), () => NudgeInPause(offset: 1), Ui.Fs(12))));

        // 次要操作：设置 / 打开文件夹
        var minorRow = new HBoxContainer();
        minorRow.AddThemeConstantOverride("separation", 10);
        minorRow.Alignment = BoxContainer.AlignmentMode.Center;
        inner.AddChild(minorRow);

        var settingsBtn = Ui.MakeGhostButton(Ui.T("common.settings"), () => Game.Instance?.ShowSettingsFromPause(this), Ui.Fs(13));
        settingsBtn.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        RegisterPauseNavButton(settingsBtn);
        minorRow.AddChild(settingsBtn);

        var skinBtn = Ui.MakeGhostButton(Ui.T("skin.editSkin"), () => Game.Instance?.ShowSkinEditorFromPause(this), Ui.Fs(13));
        skinBtn.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        RegisterPauseNavButton(skinBtn);
        minorRow.AddChild(skinBtn);

        var folderBtn = Ui.MakeGhostButton(Ui.T("common.openFolder"), () =>
        {
            AppPaths.EnsureDataDirectories();
            OS.ShellShowInFileManager(AppPaths.DataRoot);
        }, Ui.Fs(13));
        folderBtn.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        RegisterPauseNavButton(folderBtn);
        minorRow.AddChild(folderBtn);

        // 回放专用：调整观看速度（不改成绩，只是播放速率）
        if (IsReplayMode)
        {
            var speedRow = new HBoxContainer();
            speedRow.AddThemeConstantOverride("separation", 5);
            speedRow.Alignment = BoxContainer.AlignmentMode.Center;
            inner.AddChild(speedRow);

            speedRow.AddChild(Ui.MakeMonoLabel(Ui.T("replay.speed"), Ui.Fs(10), Ui.TextDim));

            foreach (double rate in new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 })
            {
                double r = rate;
                var b = Ui.MakeGhostButton($"{rate:0.##}x", () => SetReplayRate(r), Ui.Fs(11));
                b.CustomMinimumSize = new Vector2(0, Ui.Px(28));
                RegisterPauseNavButton(b);
                speedRow.AddChild(b);
            }
        }
    }

    /// <summary>回放观看速率：只改播放速度与音高，不影响成绩。</summary>
    private void SetReplayRate(double rate)
    {
        _mods.Rate = Math.Clamp(rate, GameMods.MinRate, GameMods.MaxRate);
        if (_audio.Stream != null)
        {
            ApplyAudioPitch(AudioPlaybackRate);
        }
        _toast?.Show($"{Ui.T("replay.speed")}  {_mods.Rate:0.##}x");
    }

    /// <summary>暂停界面里的鼠标微调：直接改落速 / 偏移并刷新底部信息。</summary>
    private void NudgeInPause(double scroll = 0, double offset = 0)
    {
        if (scroll != 0)
        {
            _scrollMs = Math.Clamp(_scrollMs + scroll, Settings.MinScrollMs, Settings.MaxScrollMs);
            Settings.SetScrollMs(_scrollMs);
        }
        if (offset != 0)
        {
            ChangeOffset(offset);
        }
        RefreshPauseInfo();
    }

    private Label _pauseInfo = null!;

    private Button RegisterPauseNavButton(Button button)
    {
        _pauseNavButtons.Add(button);
        button.FocusEntered += () =>
        {
            int index = _pauseNavButtons.IndexOf(button);
            if (index >= 0) _pauseNavIndex = index;
        };
        return button;
    }

    private void ResetPauseNavigation()
    {
        _pauseNavIndex = -1;
        if (!Settings.UiKeyboardNavigation) return;
        MovePauseSelection(1);
    }

    private void MovePauseSelection(int delta)
    {
        if (_pauseNavButtons.Count == 0) return;
        int start = _pauseNavIndex;
        if (start < 0) start = delta > 0 ? -1 : 0;
        int index = start;
        for (int i = 0; i < _pauseNavButtons.Count; i++)
        {
            index = (index + delta + _pauseNavButtons.Count) % _pauseNavButtons.Count;
            var button = _pauseNavButtons[index];
            if (!button.Visible || button.Disabled) continue;
            _pauseNavIndex = index;
            button.GrabFocus();
            return;
        }
    }

    private void ActivatePauseSelection()
    {
        if (_pauseNavButtons.Count == 0) return;
        if (_pauseNavIndex < 0 || _pauseNavIndex >= _pauseNavButtons.Count)
        {
            MovePauseSelection(1);
            return;
        }
        var button = _pauseNavButtons[_pauseNavIndex];
        if (button.Visible && !button.Disabled)
            button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private void RefreshPauseInfo()
    {
        if (_pauseInfo == null) return;
        _pauseInfo.Text =
            $"{Ui.T("toast.scroll")} {_scrollMs:0} ms   ·   " +
            $"{Ui.T("toast.offsetChart")} {Settings.GetChartOffset(_chart.ChartPath):+0;-0;0} ms   ·   " +
            $"{Ui.T("toast.offsetGlobal")} {Settings.GlobalOffsetMs:+0;-0;0} ms";
    }

    // ---------- 回放进度条 ----------

    /// <summary>在画面最下方创建一条可点击/拖动的回放进度条。</summary>
    private void BuildSeekBar()
    {
        _seekBar = new GameProgressBar
        {
            // 普通游玩时只读（不抢鼠标），回放时可拖动跳转；HUD 编辑器可在皮肤页临时开启。
            MouseFilter = IsReplayMode ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore,
        };
        _hudStage.AddChild(_seekBar);

        // 统一订阅；只有 MouseFilter 为 Stop 时才会真正收到点击。
        _seekBar.SeekRequested += OnSeekBarSeek;
        _seekBar.DragToggled += dragging => _seekDragging = dragging;

        double[] kps = Array.Empty<double>();
        try { (kps, _) = ChartDensity.Kps(_chart, _mods); } catch { }
        _seekBar.Configure(TotalSongMs(), kps);
        ApplySeekBarLayout(_hudConfig);
    }

    /// <summary>按 HUD 配置摆放底部进度条（居中、宽高、距底、透明度、显隐）。</summary>
    private void ApplySeekBarLayout(HudConfig config)
    {
        if (_seekBar == null) return;

        // _seekBar 已挂在 1600×900 的 HUD 逻辑画布下，这里直接使用基准尺寸；
        // 画布整体缩放会同时缩放进度条的宽高、圆角和文字。
        float w = Mathf.Max(100, config.ProgressBarWidth);
        float h = Mathf.Max(8, config.ProgressBarHeight);
        float bottom = Mathf.Max(0, config.ProgressBarBottom);

        _seekBar.AnchorLeft = 0.5f;
        _seekBar.AnchorRight = 0.5f;
        _seekBar.AnchorTop = 1f;
        _seekBar.AnchorBottom = 1f;
        _seekBar.OffsetLeft = -w * 0.5f;
        _seekBar.OffsetRight = w * 0.5f;
        _seekBar.OffsetTop = -(bottom + h);
        _seekBar.OffsetBottom = -bottom;

        _seekBar.Visible = config.ShowProgressBar;
        _seekBar.Style = config.ProgressBarStyle;
        _seekBar.Modulate = new Color(1, 1, 1, Mathf.Clamp(config.ProgressBarOpacity, 0f, 1f));
        _seekBar.QueueRedraw();
    }

    /// <summary>
    /// HUD 编辑器的皮肤编辑页需要直接点进度条跳转；普通游玩保持只读。
    /// </summary>
    public void SetSeekBarInteractive(bool enabled)
    {
        if (_seekBar == null) return;
        _seekBar.MouseFilter = enabled || IsReplayMode ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        if (!enabled) _seekDragging = false;
    }

    /// <summary>HUD 编辑器皮肤页：把全局点击坐标换算成进度条比例并跳转。</summary>
    public void SeekFromProgressBarGlobalPosition(Vector2 globalPosition)
    {
        if (_seekBar == null || !_seekBar.Visible) return;
        var rect = _seekBar.GetGlobalRect();
        if (!rect.HasPoint(globalPosition)) return;
        float x = globalPosition.X - rect.Position.X;
        float ratio = Mathf.Clamp((x - 6f) / Mathf.Max(1f, rect.Size.X - 12f), 0f, 1f);
        OnSeekBarSeek(ratio);
    }

    /// <summary>谱面总时长（毫秒），至少 1 毫秒避免除零。</summary>
    private double TotalSongMs() => _totalSongMs;

    /// <summary>进度条请求跳转到指定比例（0~1）。</summary>
    private void OnSeekBarSeek(double ratio)
    {
        double target = ratio * TotalSongMs();
        if (_autoplay != null)
        {
            SeekAutoplay(target);
            // HUD 编辑器的实时预览没有自己的 AudioStreamPlayer，同步 seek 外部正在播放的歌曲。
            if (SuppressAudio) Game.Instance?.Music?.Seek(target);
            return;
        }
        if (_replay != null) SeekReplay(target);
    }

    /// <summary>
    /// 变节拍回放跳转：重置到 0 再快速重演到目标时间，保证连击/判定一致。
    /// 重建可视音符 + 重新喂入历史输入。
    /// </summary>
    private void SeekReplay(double targetMs)
    {
        if (_replay == null) return;

        double total = TotalSongMs();
        targetMs = Math.Clamp(targetMs, 0, total);

        // 向前拖动时沿用已重演状态，倒退时才从头重建。
        if (targetMs < _songTime)
        {
            Array.Clear(_judgeCounts, 0, _judgeCounts.Length);
            _combo = 0;
            _maxCombo = 0;
            _accuracySum = 0;
            _accuracyCount = 0;
            Array.Clear(_hitHistogram, 0, _hitHistogram.Length);
            _hitErrors.Clear();
            _accSamples.Clear();
            _comboSamples.Clear();
            _curveSampleTimer = 0;
            _curveTotalMs = 0;
            _visual.Clear();
            _hitLights.Clear();
            _nextIndex = 0;
            Array.Clear(_keyHeld, 0, _keyHeld.Length);
            _downKeys.Clear();
            _mouseColumn = -1;
            _replayCursor = 0;
            _verdicts.Clear();

            double firstInputTime = _replay.Inputs.Count > 0 ? _replay.Inputs[0].Time : targetMs;
            _songTime = Math.Min(-_startDelay, Math.Min(0, firstInputTime));
            _started = true;
            _startDelay = 0;
            _goTimer = 0;
            _finished = false;
        }

        // 按播放时间顺序推进音符和输入，确保早期输入能在判定超时前命中。
        // 按时间事件推进，保持松键判定精确，拖动耗时也与时间跨度无关。
        _replaySeeking = true;
        try
        {
            _visualSongTime = _songTime;
            _visualHoldUntil = _songTime + _stutterInterval;
            while (_replayCursor < _replay.Inputs.Count
                   && _replay.Inputs[_replayCursor].Time <= targetMs)
            {
                double eventTime = Math.Max(_songTime, _replay.Inputs[_replayCursor].Time);
                _songTime = eventTime;
                _visualSongTime = _songTime;
                _visualHoldUntil = _songTime + _stutterInterval;
                UpdateNotes(0);
                while (_replayCursor < _replay.Inputs.Count
                       && _replay.Inputs[_replayCursor].Time <= eventTime)
                {
                    ApplyReplayInput(_replay.Inputs[_replayCursor++]);
                }
                UpdateNotes(0);
            }

            _songTime = targetMs;
            _visualSongTime = targetMs;
            _visualHoldUntil = targetMs + _stutterInterval;
            UpdateNotes(0);
        }
        finally
        {
            _replaySeeking = false;
        }

        // 音频跳到目标时间
        if (_audio.Stream != null)
        {
            float sec = (float)Math.Max(0,
                (targetMs + AudioClockOffsetMs) / 1000.0);
            double cur = _audio.GetPlaybackPosition();
            if (Math.Abs(cur - sec) > 0.05)
            {
                _audio.Seek(sec);
                if (!_audio.Playing) _audio.Play();
            }
        }

        // 回放拖动后必须处于「已开始」状态：否则下一帧会按倒计时逻辑把时间拉回 0，
        // 第一次拖动（尤其在准备阶段拖动）就会失效。
        _started = true;
        _startDelay = 0;
        _goTimer = 0;
        _finished = false;
        _audioClockValid = false;
        _smoothSongTime = targetMs;
        _songTimeStampUsec = Time.GetTicksUsec();
        UpdateHud();
        _area.QueueRedraw();
        _seekBar?.SetRatioSilent(total <= 0 ? 0 : targetMs / total);
    }

    /// <summary>
    /// 跳转自动回放到指定时间。会重建判定统计、重置可视音符列表，
    /// 处于中间的长条会被重建为「正在按住」，避免回滚断条。
    /// </summary>
    private void SeekAutoplay(double targetMs)
    {
        if (_autoplay == null) return;

        double total = TotalSongMs();
        targetMs = Math.Clamp(targetMs, 0, total);

        // Autoplay 内部会从头重放统计，保证连击/准确率/各档计数一致
        _autoplay.Seek(targetMs);
        _songTime = _autoplay.Time;
        _visualSongTime = _songTime;
        _visualHoldUntil = _songTime + _stutterInterval;

        // 重置可视音符列表：清空后按新时间重新填充窗口
        _visual.Clear();
        _hitLights.Clear();
        Array.Clear(_keyHeld, 0, _keyHeld.Length);
        _nextIndex = 0;
        UpdateAutoplayVisual();

        // 音频跳到目标时间（避免和旧位置错位）
        if (_audio.Stream != null)
        {
            float sec = (float)Math.Max(0,
                (targetMs + AudioClockOffsetMs) / 1000.0);
            if (Math.Abs(_audio.GetPlaybackPosition() - sec) > 0.05)
            {
                _audio.Seek(sec);
                if (!_audio.Playing) _audio.Play();
            }
        }

        // 允许从歌曲尾部往回跳后继续播放
        _finished = false;

        // 同步 HUD 状态
        _judgeCounts = _autoplay.JudgeCounts;
        _combo = _autoplay.Combo;
        _accuracySum = _autoplay.Accuracy;
        _accuracyCount = 1;

        UpdateHud();
        _area.QueueRedraw();
        _seekBar?.SetRatioSilent(total <= 0 ? 0 : targetMs / total);
    }

    // ---------- 生命周期 ----------

    /// <summary>应用音频播放速率；关闭「变速变调」时在 Music 总线做反向变调补偿。</summary>
    private void ApplyAudioPitch(double audioRate)
    {
        _audio.PitchScale = (float)audioRate;
        float compensation = Settings.PitchFollowsRate ? 1f : (float)(1.0 / Math.Max(0.001, audioRate));
        AudioBuses.SetMusicPitchCompensation(compensation);
    }

    public override void _ExitTree()
    {
        // 暂停→皮肤编辑会把本节点临时移进编辑器的预览容器（再移回 Game）。
        // 这时不能走清理：音频、天气、光标等都要原样保留，返回后才能接着玩。
        if (_overlaySuspended)
        {
            base._ExitTree();
            return;
        }

        // 结算页接管后，MusicManager 还要继续用当前总线的变速补偿；不能在这里提前复位。
        if (Game.Instance?.Music?.IsContinuationActive != true)
            AudioBuses.SetMusicPitchCompensation(1f);
        if (_autoplayFrozenExternalMusic)
        {
            _autoplayFrozenExternalMusic = false;
            var music = Game.Instance?.Music ?? MusicManager.Instance;
            if (music != null) music.ResumeAt(_autoplay?.Time ?? 0);
        }
        if (SuppressAudio) (Game.Instance?.Music ?? MusicManager.Instance)?.SetAutoplayPreviewLoop(false);
        ShowGameplayCursor();
        _audio?.Stop();
        _weatherAudio?.StopAll();
        ResetShake();
        base._ExitTree();
    }

    public override void _Process(double delta)
    {
        if (UpdateRetryHold(delta)) return;

        if (_autoplayFrozen)
        {
            ShowGameplayCursor();
            return;
        }

        if (_paused || _finished)
        {
            ShowGameplayCursor();
            return;
        }

        for (int i = _hitLights.Count - 1; i >= 0; i--)
        {
            double age = _songTime - _hitLights[i].StartTime;
            if (age < 0 || age > 200) _hitLights.RemoveAt(i);
        }

        UpdateGameplayCursor(delta);
        UpdateColorFx();

        if (_autoplay != null)
        {
            // 回放模式：时间由 Autoplay 驱动，判定由 Autoplay 按判定集计算
            if (!_seekDragging)
            {
                // 速率 mod 下回放时间也按 rate 推进
                _autoplay.Advance(delta * AudioPlaybackRate);
                _songTime = _autoplay.Time;
                UpdateStutter();
                SyncAudioToAutoplay();
                UpdateAutoplayVisual();
                _judgeCounts = _autoplay.JudgeCounts;
                _combo = _autoplay.Combo;
                _accuracySum = _autoplay.Accuracy;
                _accuracyCount = 1;
                _maxCombo = _autoplay.MaxCombo;

                UpdateJudgeLabel(delta);
                UpdateHud();
                _area.QueueRedraw();
                _seekBar?.SetRatioSilent(_songTime / TotalSongMs());
                UpdateSeekBar();
                UpdateHeatWave(delta);
                UpdatePlayfieldScale(delta);
                UpdateWeather(delta);
                UpdateSWave(delta);
                UpdateZigzag(delta);
                UpdateSquare(delta);
                UpdateFire(delta);
                UpdateTear(delta);
                UpdateGlitch(delta);
                UpdateUnderwater(delta);
                UpdateRays(delta);
                UpdateVibration(delta);
                UpdateKpsHud(delta);

                if (!_finished && _songTime > _lastNoteTime + 1600) Finish();
            }
            return;
        }

        UpdateTime(delta);
        // 回放先喂入本帧之前的输入，再跑 UpdateNotes：这样松手/按下都按历史时间轴生效，
        // 不会被上一帧的 _keyHeld 状态抢先判掉。
        if (_replay != null)
            AdvanceReplayInputs();
        UpdateStutter();
        UpdateNotes(delta);
        UpdateSkipHint();
        UpdateJudgeLabel(delta);
        UpdateHud();
        SampleCurves(delta);

        if (_replay != null)
        {
            _seekBar?.SetRatioSilent(_songTime / TotalSongMs());
        }

        _area.QueueRedraw();
        UpdateSeekBar();
        UpdateHeatWave(delta);
        UpdatePlayfieldScale(delta);
        UpdateWeather(delta);
        UpdateSWave(delta);
        UpdateZigzag(delta);
        UpdateSquare(delta);
        UpdateFire(delta);
        UpdateTear(delta);
        UpdateGlitch(delta);
        UpdateUnderwater(delta);
        UpdateRays(delta);
        UpdateVibration(delta);
        UpdateKpsHud(delta);

        // 练习模式：到达段落终点后循环或结算。
        // 不能只等固定 250ms：最后一根长条可能仍在判定中（尤其按住不松 / 面尾窗口较大时），
        // 必须等区间内的音符全部完成尾判后再收尾，否则会把还在按的长条直接截断。
        if (_practice.Enabled && _started && !_finished && _practice.EndMs > 0
            && _songTime >= _practice.EndMs && PracticeSegmentSettled())
        {
            if (_practice.Loop && _replay == null)
            {
                RestartPracticeSegment();
                return;
            }
            Finish();
            return;
        }

        // 垂直同步在某些机器上会掉到个位数帧率，检测到就自动降级并提示
        _vsyncCheckTimer += delta;
        if (_vsyncCheckTimer > 1.5)
        {
            _vsyncCheckTimer = 0;
            if (Settings.GuardVsyncHealth())
                _toast?.Show(Ui.T("toast.vsyncFallback"));
        }

        if (!_finished && _started && _songTime > _lastNoteTime + 1600)
            Finish();
    }

    private double _vsyncCheckTimer;

    /// <summary>最后一个音符的结束时间，进入界面时算一次即可。</summary>
    private double _lastNoteTime;

    /// <summary>谱面总时长（毫秒），进入界面时算一次；避免每帧遍历整张谱。</summary>
    private double _totalSongMs = 1;

    private void ComputeLastNoteTime()
    {
        double last = 0;
        foreach (var n in _notes) last = Math.Max(last, n.EndTime);
        _lastNoteTime = last;
        _totalSongMs = Math.Max(1, last);
    }

    /// <summary>
    /// 音符绘制用的滚动距离：第一颗音符之前固定 1x（前摇不被谱面开头 SV 拖慢/加速），
    /// 之后按谱面的 BPM / SV 时间轴计算。判定时间完全不受影响。
    /// </summary>
    private double VisualScrollDistance(double fromMs, double toMs)
        => _constantSpeed ? toMs - fromMs : _svTimeline.DistanceWithFlatLeadIn(fromMs, toMs, _firstNoteTime);

    /// <summary>当前实际用于画面/隐藏效果的 SV 倍率（前摇固定 1x）。</summary>
    private double VisualScrollMultiplier(double timeMs)
        => _constantSpeed || timeMs < _firstNoteTime ? 1.0 : _svTimeline.MultiplierAt(timeMs);

    /// <summary>音频播放位置为 0 时对应的歌曲时间（毫秒）。</summary>
    private double AudioStartSongTime()
        => _audio.Stream != null ? -AudioClockOffsetMs : 0.0;

    private void UpdateTime(double delta)
    {
        if (!_started)
        {
            // 准备阶段没有音频时钟可跟，但谱面时间必须和正式游玩一样按 Rate 推进。
            // 之前这里固定按 1x 走：EffectiveScrollMs 已经按 Rate 放大，结果就是
            // 高倍速下前摇里的音符反而落得更慢、低倍速下反而落得更快；音频一开始又突然恢复正常。
            _songTime += delta * 1000.0 * AudioPlaybackRate;

            // 音频开始播放的那一帧，音频时钟的「歌曲时间」并不是 0：
            // raw = 播放位置 - 输出延迟 - 偏移，播放位置为 0 时等于 -(输出延迟 + 偏移)。
            // 以前这里把 _songTime 硬置 0，下一帧切到音频时钟就会向后跳一截
            //（正偏移越大跳得越多），画面上表现为音符刚落下就往上瞬移。
            // 让倒计时停在音频时钟的起点，切换前后就是连续的。
            double startSongTime = AudioStartSongTime();
            if (_songTime >= startSongTime)
            {
                _started = true;
                if (_audio.Stream != null) _audio.Play();
                _songTime = startSongTime;
                _goTimer = 0.5;
            }
            else
            {
                // 只在文案变化时写 Label：Label.Text 每次赋值都会触发文本重排。
                string ready = _songTime > -300 ? "GO!" : Ui.T("play.ready");
                if (_readyLabel.Text != ready) _readyLabel.Text = ready;
            }
            _songTimeStampUsec = Time.GetTicksUsec();
            return;
        }

        if (_goTimer > 0)
        {
            _goTimer -= delta;
            string go = _goTimer > 0 ? "GO!" : "";
            if (_readyLabel.Text != go) _readyLabel.Text = go;
        }
        else if (_readyLabel.Text == "GO!")
        {
            // 跳段会把 _goTimer 直接归零；这里兜底清掉残留的 GO!。
            _readyLabel.Text = "";
        }
        if (_audio.Stream != null && _audio.Playing)
        {
            // 减去输出延迟/变调补偿/用户偏移，让判定对齐「听到的声音」而不是混音器进度。
            // AudioClockOffsetMs 已经把实时延迟按播放速率换算成谱面时间。
            double raw = _audio.GetPlaybackPosition() * 1000.0 - AudioClockOffsetMs;

            _songTime = SmoothAudioTime(raw, delta);
        }
        else
        {
            // 无音频/音频暂停时仍按游戏速率推进谱面时间。
            _songTime += delta * 1000.0 * AudioPlaybackRate;
            _audioClockValid = false;
        }

        _songTimeStampUsec = Time.GetTicksUsec();
    }

    /// <summary>
    /// 输入事件发生时的歌曲时间。_Process 每帧更新一次 _songTime，而按键事件
    /// 通常发生在两次 _Process 之间；这里用单调时钟把这段间隔补上，
    /// 避免输入被固定延迟半帧到一个帧间隔，造成整体偏早/偏晚。
    /// </summary>
    private double InputSongTime()
    {
        if (!_started || _paused || _finished || _songTimeStampUsec == 0) return _songTime;

        ulong now = Time.GetTicksUsec();
        if (now <= _songTimeStampUsec) return _songTime;

        double elapsed = Math.Min(0.05, (now - _songTimeStampUsec) / 1_000_000.0);
        return _songTime + elapsed * 1000.0 * AudioPlaybackRate;
    }

    /// <summary>回放模式：音频随回放时间播放（简单跟帧，回放不需要判定级同步）。</summary>
    private void SyncAudioToAutoplay()
    {
        if (_audio.Stream == null) return;

        // 与真实游玩共用同一套时间换算：音频位置 = 歌曲时间 + 输出延迟 + 偏移。
        double targetSec = Math.Max(0, (_autoplay!.Time
            + AudioClockOffsetMs) / 1000.0);
        // 音频落后或超前超过 0.15s 就 seek，否则微调播放速度即可忽略
        double current = _audio.GetPlaybackPosition();
        if (Math.Abs(current - targetSec) > 0.15)
        {
            _audio.Seek((float)targetSec);
            if (!_audio.Playing) _audio.Play();
        }
        else if (!_audio.Playing)
        {
            _audio.Play();
        }
    }

    /// <summary>
    /// 回放模式的纯视觉音符推进：只负责把音符放进可视区、过了判定线（或长条尾）就移走。
    /// 判定由 Autoplay 自己计算，这里不碰 Hit/Missed 等交互状态，避免和回放判定打架。
    /// </summary>
    private void UpdateAutoplayVisual()
    {
        // 按键模拟：让轨道光效等按键反馈跟着自动回放亮起。
        // 长条由 Autoplay 的按住计数维持在面头到面尾，米 note 由 TapPressMs 短按一下。
        for (int c = 0; c < _keyHeld.Length; c++)
        {
            bool pressed = c < _keyCount && _autoplay != null && _autoplay.IsPressed(c);
            if (pressed && !_keyHeld[c]) _hitLights.Add(new HitLightFx(c, _songTime));
            _keyHeld[c] = pressed;
        }

        // 进入可视区：时间差小于滚动时长的音符都放进来（可能跨帧一次进多个）
        while (_nextIndex < _notes.Length
               && VisualScrollDistance(_songTime, _notes[_nextIndex].Time) <= EffectiveScrollMs * 1.15)
        {
            _visual.Add(new RuntimeNote { Data = _notes[_nextIndex] });
            _nextIndex++;
        }

        foreach (var note in _visual)
        {
            if (!note.Data.IsHold) continue;
            if (_songTime >= note.Data.Time && _songTime < note.Data.EndTime)
            {
                note.Hit = true;
                note.Holding = true;
                note.HeadHitTime = note.Data.Time;
            }
            else if (_songTime >= note.Data.EndTime)
            {
                note.Holding = false;
            }
        }

        // 已越过判定线（长条则尾部也越过）的音符移出可视区
        for (int i = _visual.Count - 1; i >= 0; i--)
        {
            var note = _visual[i];
            double clearTime = note.Data.IsHold ? note.Data.EndTime : note.Data.Time;
            if (_songTime > clearTime + _judgeSet.MaxWindow + 120)
                _visual.RemoveAt(i);
        }
    }

    // ---------- 音频时钟平滑 ----------
    //
    // GetPlaybackPosition() 是按音频缓冲区粒度更新的（实测约 75% 的帧值完全不变，
    // 其余帧一下跳 8~12ms）。直接拿它算音符位置，画面就会一顿一顿地走。
    // 这里用系统高精度时钟把两次音频更新之间的时间补平，判定仍以音频为准。

    /// <summary>平滑后呈递给绘制的歌曲时间（毫秒）。</summary>
    private double _smoothSongTime;

    /// <summary>上一次校准用的音频原始时间。</summary>
    private double _audioClockRaw;

    /// <summary>上一次校准时刻（秒，单调时钟）。</summary>
    private double _audioClockStamp;

    /// <summary>是否已有有效的音频时钟基准。</summary>
    private bool _audioClockValid;


    /// <summary>限速：单帧最大推进倍率，避免追帧时视觉上突然加速。</summary>
    private const double MaxRate = 1.5;

    /// <summary>平滑追赶速率：每秒最多把误差修正多少（1/s）。</summary>
    private const double CorrectionRate = 4.0;

    /// <summary>
    /// 把「按缓冲区台阶跳变」的音频位置，平滑成逐帧均匀推进的歌曲时间。
    ///
    /// 核心思路：音频位置只用来**校准**，不用来直接驱动画面。
    /// 画面的时间轴由单调时钟匀速推进，再以有限速率向音频位置收敛。
    /// 早期版本在音频一变时就直接赋值 raw，导致每约 10ms 一次的突变，
    /// 音符每帧位移在 4px 与 23px 之间乱跳，观感就是一顿一顿。
    /// </summary>
    private double SmoothAudioTime(double raw, double delta)
    {
        double now = Time.GetTicksUsec() / 1_000_000.0;
        double frameMs = delta * 1000.0;

        if (!_audioClockValid)
        {
            _audioClockValid = true;
            _audioClockRaw = raw;
            _audioClockStamp = now;
            _smoothSongTime = raw;
            return raw;
        }

        _audioClockRaw = raw;

        // 时间轴自身匀速推进（这是画面的主要驱动，保证逐帧均匀）。
        // 速率 mod 下音频时间比真实时间快，这里按 rate 换算，避免持续追赶。
        double advance = frameMs * AudioPlaybackRate;

        // 与音频位置的偏差：正值表示画面落后了，需要多推进一点追上
        double error = raw - (_smoothSongTime + advance);

        // 偏差过大（换歌、暂停恢复、卡顿）时直接对齐，避免长时间追赶
        if (Math.Abs(error) > 250)
        {
            _smoothSongTime = raw;
            _audioClockStamp = now;
            return raw;
        }

        // 用有限速率修正误差：每秒最多修 CorrectionRate 倍的偏差，
        // 这样音频的台阶式跳变会被摊平到后续若干帧里。
        double correction = error * Math.Min(1.0, CorrectionRate * delta);

        // 再限制单帧总量，避免视觉上突然加速
        double maxStep = frameMs * MaxRate * AudioPlaybackRate;
        double step = advance + correction;
        if (step > maxStep) step = maxStep;
        if (step < 0) step = 0;

        _smoothSongTime += step;
        _audioClockStamp = now;
        return _smoothSongTime;
    }

    // ---------- 手感调整（快捷键） ----------

    /// <summary>自动演示的暂停键提示（支持自定义 / 禁用）。</summary>
    private static string AutoplayPauseKeys()
        => KeyBindings.IsEnabled(BindAction.AutoplayPause)
            ? KeyBindings.DisplayName(BindAction.AutoplayPause)
            : "—";

    private static string PauseKeyName()
        => KeyBindings.IsEnabled(BindAction.Pause) ? KeyBindings.DisplayName(BindAction.Pause) : "—";

    private static string RetryKeyName()
        => KeyBindings.IsEnabled(BindAction.Retry) ? KeyBindings.DisplayName(BindAction.Retry) : "—";

    /// <summary>调整滚动速度，并弹出提示。</summary>
    private void ChangeScroll(double deltaMs)
    {
        _scrollMs = Math.Clamp(_scrollMs + deltaMs, Settings.MinScrollMs, Settings.MaxScrollMs);
        Settings.SetScrollMs(_scrollMs);
        _toast.Show($"{Ui.T("toast.scroll")}  {_scrollMs:0} ms");
    }

    /// <summary>
    /// 跳段（前奏 / 休息段）：找出「下一个音符」并在它之前 <see cref="_leadInMs"/> 处落点。
    /// 落点统一使用设置里的「前摇 / 空段落」时间，保证跳过去后音符还有时间从上方落下来。
    /// 只在确实处于一段足够长的空白（前奏或休息段）里才允许跳。
    /// </summary>
    private bool FindSkipOpportunity(out bool isIntro, out double nextNoteMs, out double targetMs,
        out double gapStartMs)
    {
        isIntro = false;
        nextNoteMs = 0;
        targetMs = 0;
        gapStartMs = 0;
        if (_notes.Length == 0 || IsReplayMode || _finished) return false;
        if (!KeyBindings.IsEnabled(BindAction.SkipRest)) return false;

        // 正按着长条时不允许跳段，否则会把正在按的长条跳过去。
        foreach (var note in _visual)
        {
            if (note.Data.IsHold && _songTime >= note.Data.Time && _songTime <= note.Data.EndTime)
                return false;
        }

        int index = FirstNoteAtOrAfter(_songTime - 0.5);
        if (index >= _notes.Length) return false;

        nextNoteMs = _notes[index].Time;
        double prevEnd = index > 0 ? _prefixMaxEnd[index - 1] : double.NegativeInfinity;
        isIntro = index == 0 && double.IsNegativeInfinity(prevEnd);

        double gapStart = isIntro ? 0.0 : Math.Max(0, prevEnd);
        double gapLen = nextNoteMs - gapStart;
        if (!isIntro && gapLen < Settings.RestSkipThresholdSec * 1000.0) return false;

        // 落点 = 下一颗音符的 StartTime - 前摇对应的谱面时间（_leadInMs 是真实时间，要按 Rate 折算）。
        targetMs = nextNoteMs - _leadInMs * AudioPlaybackRate;
        if (targetMs < 0 || targetMs < gapStart + 1) return false;
        if (targetMs <= _songTime + 50) return false;
        gapStartMs = gapStart;
        return true;
    }

    /// <summary>第一个开始时间 &gt;= timeMs 的音符下标（音符已按时间排序）。</summary>
    private int FirstNoteAtOrAfter(double timeMs)
    {
        int lo = 0, hi = _notes.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (_notes[mid].Time < timeMs) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static string TimeLabelMs(double ms)
    {
        int total = Math.Max(0, (int)Math.Round(ms));
        return $"{total / 60000}:{total / 1000 % 60:00}";
    }

    private void TrySkip()
    {
        if (!FindSkipOpportunity(out bool isIntro, out _, out double target, out _)) return;

        SkipTo(target);
        // 跳段后倒计时立即清零并撤掉 UI，而不是等下一帧。
        HideSkipHint();
        int ts = (int)Math.Round(target / 1000.0);
        string what = Ui.T(isIntro ? "play.skipIntroName" : "play.skipRestName");
        _toast?.Show(Ui.T("toast.skipped"), $"{what} · {ts / 60}:{ts % 60:00}");
    }

    /// <summary>每帧刷新「可跳过」提示：只在当前处于足够长的前奏 / 休息段时出现。</summary>
    private void UpdateSkipHint()
    {
        if (_skipHintPanel == null) return;

        if (_paused || _finished || IsReplayMode
            || !FindSkipOpportunity(out bool isIntro, out double nextNote, out double target, out double gapStart))
        {
            HideSkipHint();
            return;
        }

        // 从休息段开始到「下一音符 - 前摇」这段时间显示倒计时；跨过落点后立刻消失。
        if (_songTime >= target)
        {
            HideSkipHint();
            return;
        }

        double remainMs = Math.Max(0, target - _songTime);
        int seconds = (int)Math.Ceiling(remainMs / 1000.0);
        double progress = target > gapStart
            ? Math.Clamp((_songTime - gapStart) / (target - gapStart), 0, 1)
            : 0;

        // 文本只在秒数 / 段落 / 下一颗音符变化时重建；以前每帧都在拼格式化字符串。
        if (seconds != _lastSkipSeconds || isIntro != _lastSkipIntro
            || Math.Abs(nextNote - _lastSkipNextNote) > 0.5)
        {
            _lastSkipSeconds = seconds;
            _lastSkipIntro = isIntro;
            _lastSkipNextNote = nextNote;
            string what = Ui.T(isIntro ? "play.skipIntroName" : "play.skipRestName");
            string title = Ui.T("play.restHintTitle", what, TimeLabelMs(nextNote));
            string keyHint = Ui.T("play.skipHint", _skipKeyLabel, $"{_leadInMs / 1000.0:0.##}");
            _skipHintTitle.Text = title;
            _skipHintSeconds.Text = seconds.ToString();
            _skipHintLabel.Text = keyHint;
        }
        _skipHintBar.SetProgress((float)progress);
        _skipHintPanel.Visible = true;
    }

    private void HideSkipHint()
    {
        if (_skipHintPanel == null) return;
        if (_skipHintPanel.Visible) _skipHintPanel.Visible = false;
        if (_skipHintSeconds.Text != "0") _skipHintSeconds.Text = "0";
        _skipHintBar.SetProgress(0);
        _lastSkipSeconds = -1;
        _lastSkipIntro = false;
        _lastSkipNextNote = -1;
    }

    /// <summary>
    /// 把歌曲时间跳到指定毫秒：seek 音频、清掉空白段里本不该被判定为 MISS 的音符，
    /// 重建可视区。只用于「跳段」，不影响已结算的判定。
    /// </summary>
    private void SkipTo(double targetMs)
    {
        targetMs = Math.Max(0, targetMs);

        // 目标之前（含）的音符直接丢弃，不让它们因为时间跳跃被判 MISS：
        // 把 _nextIndex 推进到第一个 Time >= targetMs 的音符，
        // 并清空当前可视列表（其中大多落在空白段里）。
        _visual.Clear();
        _hitLights.Clear();
        int idx = 0;
        while (idx < _notes.Length && _notes[idx].Time < targetMs) idx++;
        _nextIndex = idx;

        _songTime = targetMs;
        _visualSongTime = targetMs;
        _visualHoldUntil = targetMs + _stutterInterval;

        // 音频跳转（扣掉输出延迟与偏移，让落地时间与判定一致）
        if (_audio.Stream != null)
        {
            SeekAudioToSongTime(targetMs, forcePlay: true);

            // 关键：前奏阶段（还没开始播放）跳过时也要正式进入游玩状态，
            // 否则 UpdateTime 会把 _songTime 重新从 0 开始，看起来就像“跳过没生效”。
            if (!_started)
            {
                _started = true;
                _startDelay = 0;
                _readyLabel.Text = "";
            }
        }
        else
        {
            // 无音频时也直接进入游玩状态
            _started = true;
            _startDelay = 0;
            _readyLabel.Text = "";
        }

        // 跳段后 GO! 可能正好还在显示；这里无条件清掉。
        // 只依赖 _goTimer 的话，目标时间已经跳远，计时器归零的那一帧不会进入
        // “GO 消失”分支，文字会一直留在屏幕上。
        _readyLabel.Text = "";
        _goTimer = 0;

        // 重置平滑时钟，避免跳转后被「追赶」逻辑慢慢拉回去
        _audioClockValid = false;
        _smoothSongTime = targetMs;
    }

    /// <summary>
    /// 调整偏移。默认只改当前谱面；若设置里勾了「同时调整全局偏移」，两处一起改。
    /// 返回新的生效偏移。
    /// </summary>
    private void ChangeOffset(double deltaMs)
    {
        var chart = _chart;
        bool alsoGlobal = Settings.OffsetAffectsGlobal;

        // 全局与谱面偏移是相加关系：同时调全局时只能改全局，否则一次按键会变成双倍偏移。
        if (alsoGlobal)
        {
            Settings.SetGlobalOffsetMs(Settings.GlobalOffsetMs + deltaMs);
        }
        else
        {
            Settings.SetChartOffset(chart.ChartPath, Settings.GetChartOffset(chart.ChartPath) + deltaMs);
        }

        _offsetMs = Settings.EffectiveOffset(chart.ChartPath);

        string title = alsoGlobal ? Ui.T("toast.offsetGlobal") : Ui.T("toast.offsetChart");
        string value = alsoGlobal
            ? $"{Settings.GlobalOffsetMs:+0;-0;0} ms"
            : $"{Settings.GetChartOffset(chart.ChartPath):+0;-0;0} ms";
        _toast.Show($"{title}  {value}",
            $"{Ui.T("toast.offsetGlobal")}  {Settings.GlobalOffsetMs:+0;-0;0} ms   ·   {Ui.T("toast.offsetChart")}  {Settings.GetChartOffset(chart.ChartPath):+0;-0;0} ms   ·   {Ui.T("toast.offsetTotal")} {_offsetMs:+0;-0;0} ms");
    }

    // ---------- 音符处理 ----------

    private bool IsColumnHeld(int column)
        => _keyHeld[column] || _mouseColumn == column;

    /// <summary>长条是否仍被“命中它的那个键”按住。其它同列按键不影响该长条。</summary>
    private bool IsNoteHeld(RuntimeNote note)
    {
        if (note.OwnerKey != Key.None) return _downKeys.Contains(note.OwnerKey);
        return IsColumnHeld(note.Data.Column);
    }

    private bool IsAnyLaneKeyDown(int column)
    {
        var lane = column >= 0 && column < _laneKeys.Length ? _laneKeys[column] : Array.Empty<Key>();
        foreach (var key in lane)
            if (key != Key.None && _downKeys.Contains(key)) return true;
        return false;
    }

    // ---------- 长条判定（参考 YAVSRG 的 osu!mania LN 机制） ----------

    /// <summary>
    /// 长条最终判定：头与尾分开记录误差，再合成一个档位。
    ///
    /// 与 <see cref="ScoreRecalc.JudgeHold"/> 共用同一套算法，保证游玩与判定换算一致：
    /// - 正常按到底：取 |头误差| 与「尾误差 ÷ 面尾乘数」的平均值，从最好档往差档扫，
    ///   「头误差」和「均值」**同时**落在某档窗口内才算该档
    /// - 提前松手（断）：按松手时机判，太早直接最差档
    /// - 按过头：不惩罚最重，按中等档位处理（osu 的 overhold 行为）
    /// </summary>
    /// <param name="headDelta">头的偏移（ms，正 = 晚按）</param>
    /// <param name="releaseDelta">尾的偏移（ms，正 = 晚松）</param>
    /// <param name="dropped">是否中途松手</param>
    /// <param name="overheld">是否按过头</param>
    private int JudgeHold(JudgeSet js, double headDelta, double releaseDelta, bool dropped, bool overheld)
    {
        int judge = ScoreRecalc.ApplyRangeToHoldJudge(js, headDelta, releaseDelta,
            ScoreRecalc.JudgeHold(js, headDelta, releaseDelta, dropped, overheld, _mechanics));
        judge = js.TailRange.ApplyToOffset(js, releaseDelta, judge, _mechanics.TailWindowMultiplier);
        return judge;
    }

    /// <summary>
    /// 面尾的最大有效窗口（最差非 Miss 档 × 乘数）。
    /// 只要松手点落在该范围内，就按正常尾判处理；超出才算「断面身」。
    /// 头尾分开 / 断面身 / 头尾结合三种机制共用这个阈值。
    /// </summary>
    private double MaxTailWindow(JudgeSet js)
    {
        double mult = Math.Max(0.01, _mechanics.TailWindowMultiplier);
        double max = 0;
        for (int i = 0; i < js.Windows.Count - 1; i++)
        {
            var w = js.Windows[i];
            max = Math.Max(max, Math.Max(Math.Abs(w.Early), w.Late) * mult);
        }

        return Math.Max(1.0, max);
    }

    /// <summary>V2 面尾判定：按乘数扩窗后的窗口判档（不含 Miss）。</summary>
    private int JudgeTailV2(JudgeSet js, double releaseDelta)
    {
        double abs = Math.Abs(releaseDelta);

        // 从最好档往差档找第一个「窗口×乘数」能覆盖的（早松看早窗口，晚松看晚窗口）
        for (int i = 0; i < js.Windows.Count - 1; i++)
        {
            var w = js.Windows[i];
            double scaled = (releaseDelta < 0 ? Math.Abs(w.Early) : w.Late) * _mechanics.TailWindowMultiplier;
            if (abs <= scaled) return i;
        }

        return js.WorstIndex;
    }

    /// <summary>
    /// 面尾统一结算：按乘数扩窗判档；断手续接过（capped）时按
    /// 「面尾续接上限」降级——松手再精确也只能拿到该档，不够精确则更低。
    /// </summary>
    private int TailJudge(JudgeSet js, double releaseDelta, bool capped)
    {
        int judge = JudgeTailV2(js, releaseDelta);
        judge = js.TailRange.ApplyToOffset(js, releaseDelta, judge, _mechanics.TailWindowMultiplier);
        if (capped)
            judge = Math.Max(judge, Math.Clamp(_mechanics.ReboundMaxTier, 0, js.WorstIndex));
        return judge;
    }

    /// <summary>按住不松时的判定上限：-1 = 直接 Miss（最差档），0~N = 最高该档。</summary>
    private int OverholdJudgeOf(JudgeSet js)
        => _mechanics.OverholdJudge < 0
            ? js.WorstIndex
            : Math.Clamp(_mechanics.OverholdJudge, 0, js.WorstIndex);

    /// <summary>按住不松阈值：优先使用用户选择的判定档位晚窗口，否则用手动 ms。</summary>
    private double OverholdThresholdMs(JudgeSet js) => _mechanics.EffectiveOverholdMs(js);

    /// <summary>
    /// 已判定音符是否到了按消失方式移除的时刻。
    /// 0 = 滚出屏幕才消失（留出判定线以下的出口区余量），1 = 判定瞬间，2 = 过判定线。
    /// </summary>
    private bool PastDisappearTime(RuntimeNote note)
    {
        int mode = note.Data.IsHold ? _tuning.HoldTailDisappear : _tuning.TapDisappear;
        double baseTime = note.Data.IsHold ? note.Data.EndTime : note.Data.Time;
        return mode switch
        {
            0 => _songTime >= baseTime + EffectiveScrollMs * 0.3,
            2 => _songTime >= baseTime,
            _ => true,
        };
    }

    /// <summary>是否属于「只判面头」一类的机制（面身 / 面尾不参与准确率）。</summary>
    private static bool IsHeadOnlyFamily(HoldMechanicKind kind)
        => kind is HoldMechanicKind.NoTailCombo or HoldMechanicKind.BodyNoCombo or HoldMechanicKind.HeadOnly;

    /// <summary>判定「中途松手」的容差：松手点距长条末端在此范围内视为按完（面尾窗口乘数生效）。</summary>
    private double HoldReleaseTolerance(JudgeSet js)
        => js.Windows.Count > 0
            ? Math.Max(20.0, js.Windows[0].Late * Math.Max(0.01, _mechanics.TailWindowMultiplier))
            : 30.0;

    /// <summary>某时间点所在红线区间的 BPM（无红线时 120）。</summary>
    private double BpmAt(double timeMs)
    {
        double bl = _chart.Timing.BeatLengthAt(timeMs);
        return bl > 0 ? 60000.0 / bl : 120.0;
    }

    /// <summary>取某音符实际使用的判定集：BPM 关联时按该音符所在红线的 BPM 解析（带缓存），绝对判定直接返回。</summary>
    private JudgeSet ResolveForNote(double timeMs)
    {
        if (!_judgeSet.BpmLinked) return _judgeSet;
        double bpm = _judgeSet.ClampBpm(BpmAt(timeMs));
        if (_bpmResolveCache.TryGetValue(bpm, out var cached)) return cached;
        var js = _judgeSet.ResolveForBpm(bpm);
        _bpmResolveCache[bpm] = js;
        return js;
    }

    /// <summary>按住超过长条末端仍在按住时，标记为按过头。</summary>
    private void UpdateNotes(double delta)
    {
        // 进入可视区：按「SV 加权后的滚动距离」判断，SV 变速时才不会提前/延后出现
        while (_nextIndex < _notes.Length
               && ((_replaySeeking && _notes[_nextIndex].Time <= _songTime)
                   || VisualScrollDistance(_songTime, _notes[_nextIndex].Time) <= EffectiveScrollMs * 1.15))
        {
            _visual.Add(new RuntimeNote { Data = _notes[_nextIndex] });
            _nextIndex++;
        }

        for (int i = _visual.Count - 1; i >= 0; i--)
        {
            var note = _visual[i];

            // 已判定音符：按消失方式等待移除（米 / 面尾分别设置），不再参与判定逻辑
            if (note.JudgeDone)
            {
                if (PastDisappearTime(note)) _visual.RemoveAt(i);
                continue;
            }

            bool held = note.Data.IsHold ? IsNoteHeld(note) : IsColumnHeld(note.Data.Column);
            var js = ResolveForNote(note.Data.Time); // BPM 关联判定：按该音符红线 BPM 解析窗口

            // 已按住的长条
            if (note.Hit && note.Holding && !note.HoldDone)
            {
                // ---- 只判面头类机制：面身 / 面尾不参与准确率，只有「中途松手」才断连 ----
                if (IsHeadOnlyFamily(_mechanics.Kind))
                {
                    double tol = HoldReleaseTolerance(js);
                    bool resolved = false;

                    if (_songTime > note.Data.EndTime)
                    {
                        // 已到 / 过尾部：视为按完（松手更晚也无所谓）
                        note.ReleaseDelta = _songTime - note.Data.EndTime;
                        resolved = true;
                    }
                    else if (!held && _songTime < note.Data.EndTime - tol)
                    {
                        // 明显提前松手：中途断开
                        note.Dropped = true;
                        note.ReleaseDelta = _songTime - note.Data.EndTime;
                        resolved = true;
                    }
                    else if (!held)
                    {
                        // 在末端容差内松手：视为按完
                        note.ReleaseDelta = _songTime - note.Data.EndTime;
                        resolved = true;
                    }

                    if (resolved)
                    {
                        note.HoldDone = true;
                        // 准确率只取面头档位（PendingJudge）；连击按机制在 AddJudgement 里处理
                        AddJudgement(note.PendingJudge, note);
                        note.JudgeDone = true;
                        continue;
                    }
                }
                else if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
                {
                    bool breakBody = _mechanics.Kind == HoldMechanicKind.BreakBody;
                    double tailDelta = _songTime - note.Data.EndTime;

                    // 到尾 / 过尾：松手就直接判尾，没松手就等松手（或按住超时）
                    if (tailDelta >= 0)
                    {
                        if (!held)
                        {
                            note.ReleaseDelta = tailDelta;
                            note.HoldDone = true;
                            note.ReleaseJudged = true;
                            AddJudgement(TailJudge(js, tailDelta, note.Rebounded && _mechanics.ReboundCapsTail), note);
                            note.JudgeDone = true;
                            continue;
                        }

                        note.HoldDone = true;
                        continue;
                    }

                    // 还没到尾：松手 = 断手
                    if (!held)
                    {
                        // 头尾分开：松手点已落在面尾窗口内 → 直接按尾判结算（保留原行为）
                        // 断面身机制同样如此（「断面身」指面尾窗口打开之前的松手）
                        if (Math.Abs(tailDelta) <= MaxTailWindow(js))
                        {
                            note.ReleaseDelta = tailDelta;
                            note.HoldDone = true;
                            note.ReleaseJudged = true;
                            note.Holding = false;
                            AddJudgement(TailJudge(js, tailDelta, note.Rebounded && _mechanics.ReboundCapsTail), note);
                            note.JudgeDone = true;
                            continue;
                        }

                        // 断手：进入等待续接状态（不产生判定，面尾时刻未接上直接 Miss）
                        note.Holding = false;
                        note.ReleaseDelta = tailDelta;
                        note.Broken = true;
                        note.HadBodyBreak = true;
                        // 新的一次断手：只有这次断手之后又接上，才算「续接过」。
                        note.Rebounded = false;

                        // 面身松开断连（与「断面身影响尾判上限」分开设置）：
                        // 断手瞬间立即清零连击，即使之后续接成功也不再恢复。
                        ApplyBodyBreakComboReset(note);

                        if (breakBody && _mechanics.BreakForceMiss)
                        {
                            // 断面身强制 Miss：当作提前尾判，整根立刻结算完毕
                            //（不整根消失，按「面尾消失方式」保留滚动）
                            note.HoldDone = true;
                            note.ReleaseJudged = true;
                            note.Dropped = true;
                            AddJudgement(js.WorstIndex, note);
                            note.JudgeDone = true;
                            continue;
                        }

                        note.AwaitingRebound = true;
                        note.ReboundAt = _songTime;
                        continue;
                    }
                }
                else if (_mechanics.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined)
                {
                    // ---- 按过头：只有按住时间超过用户选定的判定窗口才自动结算 ----
                    double overholdAfter = OverholdThresholdMs(js);
                    if (held && _songTime > note.Data.EndTime + overholdAfter)
                    {
                        note.Overheld = true;
                        note.ReleaseDelta = _songTime - note.Data.EndTime;
                        note.HoldDone = true;
                        note.ReleaseJudged = true;
                        // 超过阈值后直接按「按住不松判定」结算，不再参与尾判上限计算。
                        AddJudgement(OverholdJudgeOf(js), note);
                        note.JudgeDone = true;
                        continue;
                    }

                    // ---- 中途松手（或在阈值内正常松手）----
                    if (!held)
                    {
                        double tailDelta = _songTime - note.Data.EndTime;

                        // 面尾窗口打开前松手 = 断面身：
                        // 不立刻判死，允许在面尾绝对时刻前接上；接上后按续接上限结算。
                        // 到面尾时刻仍未接上则由下面的「等待续接」分支判 Miss。
                        if (_songTime < note.Data.EndTime && Math.Abs(tailDelta) > MaxTailWindow(js))
                        {
                            note.Holding = false;
                            note.ReleaseDelta = tailDelta;
                            note.Broken = true;
                            note.HadBodyBreak = true;
                            // 新的一次断手：只有这次断手之后又接上，才算「续接过」。
                            note.Rebounded = false;
                            note.AwaitingRebound = true;
                            note.ReboundAt = _songTime;

                            // 面身松开断连（与「断面身影响尾判上限」分开设置）：
                            // 断手瞬间立即清零连击，即使之后续接成功也不再恢复。
                            ApplyBodyBreakComboReset(note);
                            continue;
                        }

                        bool early = _songTime < note.Data.EndTime;
                        note.HoldDone = true;
                        // 断过身也算中途松过手：换算到「无尾判 / 面身不计连击」时仍能断连。
                        note.Dropped = early || note.HadBodyBreak;
                        note.ReleaseDelta = tailDelta;
                        // 面尾窗口内的提前松手也走「头尾加权均值」，
                        // 这样面尾偏 40ms（无论偏早还是偏晚）都能落在同一档。
                        int judge = JudgeHold(js, note.HeadDelta, tailDelta, false, false);
                        // 断手续接过：按「面尾续接上限」限制最终判定档位。
                        if (note.Rebounded)
                            judge = _mechanics.CapRejoinedJudge(judge, js.WorstIndex);
                        AddJudgement(judge, note);
                        note.JudgeDone = true;
                        continue;
                    }
                }
            }

            // ---- 头尾分开 / 断面身：到尾之后等松手的已结算长条 ----
            if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                && note.HoldDone && note.Hit
                && !note.ReleaseJudged && _songTime >= note.Data.EndTime)
            {
                double releaseDelta = _songTime - note.Data.EndTime;
                bool stillHeld = IsNoteHeld(note);

                if (!stillHeld)
                {
                    // 松手了：按乘数扩窗后的尾巴窗口判（断手续接过则按上限降级）
                    note.ReleaseDelta = releaseDelta;
                    note.ReleaseJudged = true;
                    AddJudgement(TailJudge(js, releaseDelta, note.Rebounded && _mechanics.ReboundCapsTail), note);
                    note.JudgeDone = true;
                    continue;
                }

                // 按住不松：超过设定阈值按「按住不松判定上限」结算（默认 = 最差档，即 Miss）
                double overholdAfter = OverholdThresholdMs(js);
                if (overholdAfter > 0 && releaseDelta > overholdAfter)
                {
                    note.ReleaseDelta = releaseDelta;
                    note.ReleaseJudged = true;
                    note.Overheld = true;
                    // 超过阈值后直接按「按住不松判定」结算，不再与尾判取更差档。
                    AddJudgement(OverholdJudgeOf(js), note);
                    note.JudgeDone = true;
                    continue;
                }
            }

            // ---- 断手等待续接：到面尾绝对时刻（0ms 误差）仍未接上 → 立刻判 Miss ----
            // 不拖到最晚时刻才结算，避免长尾 Miss 卡住下一颗音符的头判定造成连崩
            if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                    or HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
                && note.AwaitingRebound && _songTime >= note.Data.EndTime)
            {
                note.AwaitingRebound = false;
                note.Broken = false;
                note.HoldDone = true;
                note.ReleaseJudged = true;
                note.Dropped = true;
                AddJudgement(js.WorstIndex, note);
                // 不整根突然消失：按「面尾消失方式」保留滚动
                note.JudgeDone = true;
                continue;
            }

            // 漏掉的头判：到达「可判定范围」的偏晚截止点（未设置时 = 完整最大窗口）仍未按下
            if (!note.Hit && !note.Missed && _songTime > note.Data.Time + js.Range.LateMissAt(js))
            {
                note.Missed = true;
                bool rangeLate = js.Range.LateEnabled && js.Range.LateCutoffTier < js.WorstIndex;
                int missJudge = rangeLate ? js.Range.LateFallbackIndex(js.WorstIndex) : js.WorstIndex;
                AddJudgement(missJudge, note);

                if (!note.Data.IsHold)
                {
                    // 米漏接：整颗判定完毕
                    note.JudgeDone = true;
                }
                else if (rangeLate
                         && (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
                         && !IsColumnHeld(note.Data.Column))
                {
                    // 偏晚强制落判时玩家没有按住面身：不要整根直接关闭，
                    // 按断面处理，允许在面尾前续接，续接后仍受「面尾续接上限」限制。
                    note.AwaitingRebound = true;
                    note.Broken = true;
                    note.HadBodyBreak = true;
                    note.Holding = false;
                    note.ReboundAt = _songTime;
                    if (_mechanics.BodyBreakBreaksCombo) note.BodyBreakComboHandled = true;
                }
                else if (rangeLate)
                {
                    // 可判定范围已关闭：整根长条直接按偏晚落判结算，不再允许接面身。
                    note.JudgeDone = true;
                }
                else if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
                {
                    // 头尾分开 / 断面身：面头 Miss 后长条保留，面身期间接上按断面身处理
                    //（面尾按续接上限结算），面尾时刻仍未接上 → 面尾 Miss
                    note.AwaitingRebound = true;
                    note.Broken = true;
                    note.HadBodyBreak = true;
                    // 面头 Miss 本身已经清过一次连击，后续面尾记录不再重复清。
                    if (_mechanics.BodyBreakBreaksCombo) note.BodyBreakComboHandled = true;
                }
                else
                {
                    // 头尾结合 / 只判面头类：整根已判 Miss
                    note.JudgeDone = true;
                }
            }

            // 结束的清理
            if (note.Data.IsHold)
            {
                if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
                {
                    // 给松手 / 按过头留足时间，避免在正常松手之前就把长条清掉
                    double grace = Math.Max(MaxTailWindow(js), OverholdThresholdMs(js));
                    if (_songTime > note.Data.EndTime + grace + 100)
                    {
                        // 兜底：命中但一直未结算（如不松阈值=0 且始终按住）时补一条面尾 Miss，
                        // 头尾分开下面头/面尾各有一条记录，不会漏判
                        if (note.Hit && !note.ReleaseJudged)
                        {
                            note.ReleaseJudged = true;
                            note.Overheld = true;
                            AddJudgement(js.WorstIndex, note);
                        }
                        note.JudgeDone = true;
                    }
                }
                else
                {
                    // 头尾结合也要等按住不松阈值过后再清理；否则阈值设得比 300ms 长时，
                    // 音符会先被清掉，永远等不到自动结算。
                    double grace = _mechanics.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
                        ? Math.Max(300.0, OverholdThresholdMs(js) + 100.0)
                        : 300.0;
                    if (_songTime > note.Data.EndTime + grace)
                    {
                        // 兜底：只判面头机制补一条面头判定；头尾结合补一条按上限的结算。
                        if (note.Hit && !note.ReleaseJudged)
                        {
                            if (_mechanics.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined)
                            {
                                note.Overheld = true;
                                note.ReleaseJudged = true;
                                AddJudgement(OverholdJudgeOf(js), note);
                            }
                            else if (IsHeadOnlyFamily(_mechanics.Kind) && !note.HoldDone)
                            {
                                AddJudgement(note.PendingJudge, note);
                            }
                        }
                        note.JudgeDone = true;
                    }
                }
            }
            else if (note.Hit || note.Missed)
            {
                note.JudgeDone = true;
            }
        }
    }

    /// <summary>同一列多个键时，取配置里最靠左且当前按住的键作为长条所有者；否则用触发键。</summary>
    private Key ChooseOwnerKey(int column, Key sourceKey = Key.None)
    {
        if (column >= 0 && column < _laneKeys.Length)
        {
            foreach (var key in _laneKeys[column])
            {
                if (key != Key.None && _downKeys.Contains(key)) return key;
            }
        }
        return sourceKey;
    }

    /// <summary>
    /// 按键松手时立即用精确事件时间处理长条：
    /// - 还没进入面尾窗口：立即进入断面状态（不能等下一帧，否则快速重按会被当成没松过）；
    /// - 已进入面尾窗口 / 已过尾：立即按实际 ReleaseDelta 结算尾判并标记完成，之后同一 note 不再判定。
    /// </summary>
    private void HandleHoldRelease(int column, Key releasedKey, double releaseTime)
    {
        if (_finished || _paused || _autoplay != null) return;
        if (column < 0 || column >= _keyCount) return;

        foreach (var note in _visual)
        {
            if (!note.Data.IsHold || !note.Hit || !note.Holding) continue;
            if (note.Data.Column != column || note.AwaitingRebound) continue;
            if (note.OwnerKey != releasedKey) continue;
            // 头尾分开机制在过尾时会先标记 HoldDone、等待松手；
            // 这种状态仍然必须用精确松手时间结算，不能因为 HoldDone 就跳过。
            if (note.HoldDone && note.ReleaseJudged) continue;
            if (_mechanics.Kind is not (HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                or HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined)) continue;

            var js = ResolveForNote(note.Data.Time);
            double tailDelta = releaseTime - note.Data.EndTime;

            // 面尾窗口还没打开：断面，等待续接。
            if (releaseTime < note.Data.EndTime - MaxTailWindow(js))
            {
                note.Holding = false;
                note.ReleaseDelta = tailDelta;
                note.Broken = true;
                note.HadBodyBreak = true;
                note.Rebounded = false;
                note.AwaitingRebound = true;
                note.ReboundAt = releaseTime;
                ApplyBodyBreakComboReset(note);
                continue;
            }

            // 已进入面尾窗口或已经过尾：按精确松手时间立即结算。
            note.Holding = false;
            note.ReleaseDelta = tailDelta;
            note.HoldDone = true;
            note.ReleaseJudged = true;

            int judge;
            double overholdAfter = OverholdThresholdMs(js);
            if (overholdAfter > 0 && tailDelta > overholdAfter)
            {
                note.Overheld = true;
                judge = OverholdJudgeOf(js);
            }
            else if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
            {
                judge = TailJudge(js, tailDelta, note.Rebounded && _mechanics.ReboundCapsTail);
            }
            else
            {
                judge = JudgeHold(js, note.HeadDelta, tailDelta, false, false);
                if (note.Rebounded)
                    judge = _mechanics.CapRejoinedJudge(judge, js.WorstIndex);
            }

            AddJudgement(judge, note);
            note.JudgeDone = true;
        }
    }

    /// <summary>同时按下同一列的多个键时，让配置里更靠左的键接管刚命中的长条。</summary>
    private void TryTransferHoldOwner(int column, Key newKey, double time = double.NaN)
    {
        int newPriority = KeyPriority(column, newKey);
        if (newPriority < 0) return;
        if (double.IsNaN(time)) time = _songTime;

        foreach (var note in _visual)
        {
            if (!note.Data.IsHold || !note.Holding || note.HoldDone) continue;
            if (note.Data.Column != column || time - note.HeadHitTime > 0.035) continue;
            int oldPriority = KeyPriority(column, note.OwnerKey);
            if (oldPriority < 0 || newPriority < oldPriority) note.OwnerKey = newKey;
        }
    }

    private int KeyPriority(int column, Key key)
    {
        if (column < 0 || column >= _laneKeys.Length || key == Key.None) return -1;
        var lane = _laneKeys[column];
        for (int i = 0; i < lane.Length; i++)
            if (lane[i] == key) return i;
        return -1;
    }

    /// <summary>
    /// LR2 / combo 优先：按 Ez2Lazer 的 SelectFold 思路选择候选。
    /// 候选先按 note 时间排序；只有当前候选满足 combo 保护窗口时才考虑替换，
    /// 替换时优先选择判定档更好的一条，同档取离按键更近的一条。
    /// </summary>
    private RuntimeNote? SelectComboTarget(List<RuntimeNote> candidates, double pressTime)
    {
        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];

        candidates.Sort((a, b) => a.Data.Time.CompareTo(b.Data.Time));
        RuntimeNote? chosen = null;

        foreach (var candidate in candidates)
        {
            var js = ResolveForNote(candidate.Data.Time);
            int goodTier = Math.Min(2, Math.Max(0, js.WorstIndex - 1));
            var goodWindow = js.Windows[goodTier];
            double comboEarly = Math.Abs(goodWindow.Early);
            double comboLate = goodWindow.Late;

            if (chosen != null
                && !(chosen.Data.Time < pressTime - comboEarly
                     && candidate.Data.Time <= pressTime + comboLate))
                continue;

            double candidateOffset = pressTime - candidate.Data.Time;
            int candidateRank = js.JudgeWithRange(candidateOffset);

            if (chosen == null)
            {
                chosen = candidate;
                continue;
            }

            var chosenJs = ResolveForNote(chosen.Data.Time);
            int chosenRank = chosenJs.JudgeWithRange(pressTime - chosen.Data.Time);
            double candidateAbs = Math.Abs(candidateOffset);
            double chosenAbs = Math.Abs(pressTime - chosen.Data.Time);

            if (candidateRank < chosenRank
                || (candidateRank == chosenRank && candidateAbs < chosenAbs))
                chosen = candidate;
        }

        return chosen ?? candidates[0];
    }

    private void TryHitColumn(int column, Key sourceKey = Key.None, double pressTime = double.NaN)
    {
        if (_finished || _autoplay != null) return;
        if (column < 0 || column >= _keyCount) return;
        if (double.IsNaN(pressTime)) pressTime = _songTime;

        // ---- 先收集当前按键真正能命中的候选 note ----
        var candidates = new List<RuntimeNote>();
        foreach (var note in _visual)
        {
            if (note.Hit || note.Missed) continue;
            if (note.Data.Column != column) continue;
            var noteJudgeSet = ResolveForNote(note.Data.Time);
            if (!noteJudgeSet.InJudgeWindow(pressTime - note.Data.Time)) continue;
            candidates.Add(note);
        }

        // ---- 头尾分开 / 断面身 / 头尾结合：按判定集设置决定续接与同列新 note 的先后 ----
        // NoteFirst（默认）：有新 note 先打新 note，避免长条尾判窗口覆盖下一颗造成连崩。
        // TailFirst：先续接旧长条，复刻旧时代 Score v2 的连崩风格。
        bool tailFirst = _mechanics.TailPriority == HoldTailPriority.TailFirst;
        if ((tailFirst || candidates.Count == 0)
            && (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
                or HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined))
        {
            foreach (var note in _visual)
            {
                if (!note.AwaitingRebound || note.Data.Column != column) continue;
                // 面尾绝对时刻之后不能再续接（否则会凭空绕过后半段）
                if (pressTime >= note.Data.EndTime) continue;

                // 续接：恢复按住状态，不产生额外判定。
                // 面尾判定推迟到松手 / 面尾时刻结算，并按「面尾续接上限」降级。
                // 面头 Miss 后的面身接上同样走这里（Hit/Missed 转为断面身状态）。
                note.AwaitingRebound = false;
                note.Holding = true;
                // 断面视觉保持到长条结束：断过就是断过，不因快速续接而恢复成完好颜色。
                note.Rebounded = true;
                note.Hit = true;
                note.Missed = false;
                note.OwnerKey = sourceKey != Key.None ? sourceKey : ChooseOwnerKey(column);
                note.HeadHitTime = pressTime;
                if (!_replaySeeking) _sfx.PlayNote(note.Data, 1f + column * 0.03f);
                return;
            }
        }

        RuntimeNote? target;
        if (_judgeSet.Priority == NotePriority.Combo)
        {
            target = SelectComboTarget(candidates, pressTime);
        }
        else
        {
            target = null;
            double bestAbs = double.PositiveInfinity;
            foreach (var note in candidates)
            {
                if (_judgeSet.Priority == NotePriority.Duration)
                {
                    double dt = Math.Abs(note.Data.Time - pressTime);
                    if (target == null || dt < bestAbs
                        || (Math.Abs(dt - bestAbs) < 0.0001 && note.Data.Time < target.Data.Time))
                    {
                        target = note;
                        bestAbs = dt;
                    }
                }
                else if (target == null || note.Data.Time < target.Data.Time)
                {
                    // 最早 note 优先（osu 风格）。
                    target = note;
                }
            }
        }

        if (target == null) return;

        // 正值 = 偏晚，负值 = 偏早；与长条 ReleaseDelta、误差散点条的方向一致。
        double rawOffset = pressTime - target.Data.Time;
        double offset = Math.Abs(rawOffset);
        _lastOffset = rawOffset;
        var judge = JudgeOf(ResolveForNote(target.Data.Time), rawOffset);
        target.Hit = true;
        target.HeadDelta = rawOffset;

        if (target.Data.IsHold)
        {
            target.Holding = true;
            target.OwnerKey = ChooseOwnerKey(column, sourceKey);
            target.HeadHitTime = pressTime;

            if (_mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
            {
                // 头尾分开 / 断面身：面头立即记一条判定，面尾松手时再单独记一条
                //（一根长条 = 两条判定记录，头尾分开机制的计数方式）。
                AddJudgement(judge, target, separateHead: true);
            }
            else
            {
                // 其它机制：头命中只做即时文字反馈（不计数），
                // 尾巴结算时再一次性记录最终判定，保证一根长条只产生一条记录。
                target.PendingJudge = judge;
                ShowJudgeText(judge);
            }

            if (!_replaySeeking) _sfx.PlayNote(target.Data, 1f + column * 0.03f);
            return;
        }

        AddJudgement(judge, target);
        target.JudgeDone = true;   // 米判定完毕：按「米消失方式」决定何时移除
        if (!_replaySeeking) _sfx.PlayNote(target.Data, 1f + column * 0.03f);
    }

    /// <summary>只更新判定文字显示，不改变统计（长条头命中预览用）。</summary>
    private void ShowJudgeText(int judge)
    {
        _lastJudge = judge;
        _judgeTimer = 0.45;
        _judgeHold = 0;

        _judgeLabel.Text = _judgeSet.NameOf(judge);
        _judgeLabel.AddThemeColorOverride("font_color", _judgeSet.ColorOf(judge));
        _judgeLabel.Modulate = Colors.White;
        _judgeLabel.Visible = true;
    }

    /// <summary>按（可能已按 BPM 解析的）判定集把时间偏移折算成档位索引（含可判定范围）。</summary>
    private int JudgeOf(JudgeSet js, double offset) => js.JudgeWithRange(offset);

    /// <summary>
    /// 面身松开瞬间的连击清零：同时写一条只影响连击的事件记录，
    /// 让结算/换算时的最大连击与实时 HUD 保持一致。
    /// </summary>
    private void ApplyBodyBreakComboReset(RuntimeNote note)
    {
        if (!_mechanics.BodyBreakBreaksCombo) return;

        _combo = 0;
        note.BodyBreakComboHandled = true;
        _verdicts.Add(new NoteVerdict
        {
            ComboReset = true,
            Judge = -1,
            Bpm = BpmAt(note.Data.Time),
        });
    }

    private void AddJudgement(int judge) => AddJudgement(judge, null);

    /// <summary>
    /// 记录一次判定。source 为该音符（用于采集逐音符判定原料）。
    ///
    /// 单点与头尾结合 / 只判面头的长条：一个音符一条记录。
    /// 头尾分开机制：面头命中时记一条（separateHead），面尾松手时再记一条，
    /// 一根长条产出两条判定记录（头尾分开机制的计数方式）。
    /// </summary>
    private void AddJudgement(int judge, RuntimeNote? source, bool separateHead = false)
    {
        if (_judgeCounts.Length == 0) return;

        judge = Mathf.Clamp(judge, 0, _judgeCounts.Length - 1);

        // 命中（非 Miss 档）就播 LightingN 打击光（osu 的 LegacyHitExplosion）。
        if (source != null && judge < _judgeSet.WorstIndex && !_replaySeeking)
            _hitLights.Add(new HitLightFx(source.Data.Column, _songTime));

        _judgeCounts[judge]++;

        // 计数条直接共享 _judgeCounts，但只有命中时 Push() 会触发重绘；
        // Miss 没有误差散点，必须在这里主动刷新，否则要等下一次命中才更新。
        _hud?.QueueRedraw();

        var window = _judgeSet.Windows[judge];

        // 连击与准确率解耦：不同长条机制对连击的贡献不同（如面身不计连击 / 只断连）
        var verdict = source != null ? MakeVerdict(source, judge, separateHead) : null;
        int comboDelta = verdict != null
            ? ScoreRecalc.ComboDelta(_judgeSet, verdict, judge)
            : (_judgeSet.BreaksCombo(judge) ? ScoreRecalc.ComboBreak : ScoreRecalc.ComboIncrement);
        if (comboDelta < 0) _combo = 0;
        else if (comboDelta > 0) _combo++;
        // comboDelta == 0：连击保持不变（面身不计连击）

        _accuracySum += window.Weight;
        _accuracyCount++;

        _maxCombo = Math.Max(_maxCombo, _combo);
        _lastJudge = judge;
        _lastJudgeIndex = judge;
        _judgeTimer = 0.45;
        _judgeHold = 0;

        _judgeLabel.Text = _judgeSet.NameOf(judge);
        _judgeLabel.AddThemeColorOverride("font_color", _judgeSet.ColorOf(judge));
        _judgeLabel.Modulate = Colors.White;

        // 判定反馈一律用文字（不再依赖皮肤里的判定图）
        _judgeLabel.Visible = true;

        // 命中误差用于散点条 / 直方图：头尾分开的面尾记录取松手偏移，其余取面头偏移
        if (source == null || source.Hit)
        {
            double off = source != null && source.Data.IsHold && source.ReleaseJudged
                ? source.ReleaseDelta
                : source?.HeadDelta ?? _lastOffset;
            _hud?.Push(off, judge);
            RecordHitError(off, judge);
            if (source != null)
                _fastSlow?.Report(off < 0, off, source.Data.Column, _keyCount, source.Hit, judge, source.Data.IsHold);
        }
        else if (_fastSlow != null && _hudConfig.FastSlowShowMiss)
        {
            _fastSlow.Report(false, 0, source?.Data.Column ?? -1, _keyCount, false, judge, source?.Data.IsHold ?? false);
        }

        if (verdict != null) _verdicts.Add(verdict);
    }

    /// <summary>由运行时音符 + 最终档位构造一条逐音符判定原料。</summary>
    private NoteVerdict MakeVerdict(RuntimeNote note, int judge, bool separateHead = false) => new()
    {
        Hold = note.Data.IsHold,
        Hit = note.Hit,
        Head = note.HeadDelta,
        Tail = note.ReleaseDelta,
        Dropped = note.Dropped,
        Overheld = note.Overheld,
        SeparateHead = separateHead,
        SeparateTail = note.Data.IsHold
            && _mechanics.Kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody
            && note.ReleaseJudged,
        Rebounded = note.Rebounded,
        BodyBroken = note.HadBodyBreak || note.Broken,
        BodyBreakComboHandled = note.BodyBreakComboHandled,
        CombinedMean = note.Data.IsHold && (_mechanics.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined),
        Judge = judge,
        Bpm = BpmAt(note.Data.Time),
    };

    /// <summary>记录一次命中的时间误差，供覆盖层的散点条使用。</summary>
    private void RecordHitError(double offset, int judge)
    {
        _hitErrors.Add((offset, judge));
        if (_hitErrors.Count > 512) _hitErrors.RemoveAt(0);

        // 直方图：-200 ~ +200ms，每桶 10ms，共 41 桶
        int bucket = (int)Math.Round((offset + 200.0) / 10.0);
        bucket = Math.Clamp(bucket, 0, _hitHistogram.Length - 1);
        _hitHistogram[bucket]++;
    }

    /// <summary>按固定间隔采样准确率/连击，供结算页画曲线。</summary>
    private void SampleCurves(double delta)
    {
        if (!_started || _finished) return;

        _curveSampleTimer += delta;
        if (_curveSampleTimer < 0.4) return;
        _curveSampleTimer = 0;

        if (_accSamples.Count > 900) return;
        _accSamples.Add(_accuracyCount == 0 ? 1.0 : _accuracySum / _accuracyCount);
        _comboSamples.Add(_combo);
        _curveTotalMs = Math.Max(_curveTotalMs, _songTime);
    }

    private void UpdateJudgeLabel(double delta)
    {
        if (_judgeTimer <= 0) return;

        _judgeTimer -= delta;
        _judgeHold += delta;

        // 淡出：最后一段线性收尾，不闪烁
        float alpha = Mathf.Clamp((float)(_judgeTimer / JudgeFadeSeconds), 0, 1);
        _judgeLabel.Modulate = new Color(1, 1, 1, alpha);

        // Pop：命中瞬间从 PopScale 平滑回落到 1.0（缓出），
        // 原来是「前 0.08 秒固定 1.15 再硬切回 1.0」，视觉上就是突然变大又突然变小。
        float scale = 1f;
        if (JudgePopupEnabled && _judgeHold < JudgePopSeconds)
        {
            float t = (float)(_judgeHold / JudgePopSeconds);   // 0 -> 1
            float eased = 1f - (1f - t) * (1f - t);            // ease-out quad
            scale = Mathf.Lerp(JudgePopScale, 1f, eased);
        }

        _judgeLabel.Scale = Vector2.One * scale;
    }

    /// <summary>是否启用判定文字 pop 动画（可在设置里关掉）。</summary>
    private bool JudgePopupEnabled => Settings.JudgePopupEnabled;

    /// <summary>pop 起始放大倍数。</summary>
    private const float JudgePopScale = 1.6f;

    /// <summary>pop 回落时长（秒）。</summary>
    private const double JudgePopSeconds = 0.18;

    /// <summary>判定文字淡出时长（秒）。</summary>
    private const double JudgeFadeSeconds = 0.45;

    private void UpdateHud()
    {
        // 只在数值真的变化时才写 Label，避免每帧触发文本重排与主题查找
        if (_shownCombo != _combo)
        {
            _shownCombo = _combo;
            _comboLabel.Text = _combo >= 2 ? _combo.ToString() : "";

            bool accent = _combo >= 50;
            if (accent != _comboAccent)
            {
                _comboAccent = accent;
                _comboLabel.AddThemeColorOverride("font_color", accent ? Accent : Colors.White);
            }

            RepositionCombo();
        }

        // 准确率显示到小数点后两位，同一数值不重复赋值
        double acc = _accuracyCount == 0 ? 1.0 : _accuracySum / _accuracyCount;
        int accKey = (int)Math.Round(acc * 10000);
        if (accKey != _shownAccuracy)
        {
            _shownAccuracy = accKey;
            _accuracyLabel.Text = $"{acc * 100:0.00}%";
        }

        UpdatePacemaker();
        UpdateSvHud();
    }

    /// <summary>创建热浪后处理节点，按 Mod 参数配置全部视觉参数。</summary>
    private void CreateHeatWave()
    {
        _heatFullCombo = _mods.GetInt("heatwave", "fullCombo", 150);
        _heatWave = new HeatWaveEffect();
        Ui.Fill(_heatWave);
        AddChild(_heatWave);
        _heatWave.Configure(
            _mods.GetInt("heatwave", "strength", 65),
            _mods.GetInt("heatwave", "amplitude", 100),
            _mods.GetInt("heatwave", "frequency", 100),
            _mods.GetInt("heatwave", "speed", 100),
            _mods.GetInt("heatwave", "glow", 35),
            _mods.GetInt("heatwave", "softness", 22),
            _mods.GetInt("heatwave", "vertical", 40),
            _mods.GetInt("heatwave", "blur", 15),
            ParseModColor(_mods.GetText("heatwave", "tint", "#FFD9A8")),
            _mods.GetInt("heatwave", "tintStrength", 100),
            _mods.GetInt("heatwave", "temperature", 50),
            _mods.GetInt("heatwave", "ease", 100));
    }

    /// <summary>把 Mod 里存的 #rrggbb 文本解析成颜色，失败时用默认暖白。</summary>
    private static Color ParseModColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new Color(1f, 0.85f, 0.66f);
        string s = text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        try { return Color.FromHtml(s); }
        catch { return new Color(1f, 0.85f, 0.66f); }
    }

    /// <summary>变色 Mod 是否正在给「音符/长条」上色（scope = notes）。</summary>
    public bool ColorFxNotesActive => _cfxEnabled && !_cfxScreen;

    /// <summary>长条是否头尾不同色（高级选项）。</summary>
    public bool ColorFxHoldGradient => _cfxEnabled && _cfxHoldGradient;

    /// <summary>变色 Mod 在当前歌曲时间、指定列应使用的颜色（含每列相位）。</summary>
    public Color ColorFxColor() => ColorFxColorAt(_songTime, 0);

    /// <summary>指定时间（毫秒）与列的颜色：columnWave 开启时每列加一点相位差，形成沿轨道波浪。</summary>
    public Color ColorFxColorAt(double timeMs, int column)
    {
        double t = timeMs / 1000.0;
        if (_cfxColumnWave && column > 0 && _cfxColumnSpread > 0)
            t += column * _cfxColumnSpread;
        return ColorFx.Compute(t, _cfxRainbow, _cfxColorA, _cfxColorB,
            _cfxFade, _cfxHold, _cfxSpeed, _cfxSat, _cfxVal);
    }

    /// <summary>每帧刷新整屏染色层的颜色（仅 scope = screen 时）。</summary>
    private void UpdateColorFx()
    {
        if (_cfxOverlay == null) return;
        var c = ColorFxColor();
        _cfxOverlay.Color = new Color(c.R, c.G, c.B, _cfxScreenAlpha);
    }

    /// <summary>按当前连击推进热浪覆盖高度（连击 / 满屏连击；满屏连击 = 0 时恒为整屏）。</summary>
    private void UpdateHeatWave(double delta)
    {
        if (_heatWave == null) return;
        float level = _heatFullCombo <= 0
            ? 1f
            : Mathf.Clamp((float)_combo / _heatFullCombo, 0f, 1f);
        _heatWave.Tick(delta, level);
    }

    /// <summary>
    /// 按连击推进轨宽缩放：ratio = 连击 / 满变化连击；
    /// 变窄时从 1 收到 1 - 0.7*strength（最低 0.3），变宽时从 1 扩到 1 + strength（最高 2.0）。
    /// 用指数平滑过渡，避免轨宽突变。
    /// </summary>
    private void UpdatePlayfieldScale(double delta)
    {
        if (!_pfEnabled) return;

        float ratio = Mathf.Clamp((float)_combo / _pfFullCombo, 0f, 1f);
        float target = 1f;
        if (ratio > 0f)
        {
            if (_pfWiden)
            {
                float maxScale = 1f + _pfStrength;              // 最多 2.0x
                target = Mathf.Lerp(1f, maxScale, ratio);
            }
            else
            {
                float minScale = 1f - 0.7f * _pfStrength;       // 最低 0.3x
                target = Mathf.Lerp(1f, minScale, ratio);
            }
        }

        float t = 1f - Mathf.Exp(-6f * (float)delta);
        _playfieldScale = Mathf.Lerp(_playfieldScale, target, t);

        if (Mathf.Abs(target - 1f) < 0.0005f && Mathf.Abs(_playfieldScale - 1f) < 0.0005f)
            _playfieldScale = 1f;
    }

    // ---------- 下雨 / 刮风 ----------

    /// <summary>创建雨幕与风痕覆盖层（放在 HUD 之上，暂停层之下）。</summary>
    private void CreateWeatherOverlays()
    {
        if (_mods.IsActive("rain"))
        {
            _rain = new RainOverlay();
            Ui.Fill(_rain);
            AddChild(_rain);
            _rain.Configure(
                _mods.GetInt("rain", "amount", 50),
                _mods.GetInt("rain", "speed", 100),
                _mods.GetInt("rain", "opacity", 60),
                _mods.GetInt("rain", "length", 100),
                _mods.GetInt("rain", "angle", 12),
                ParseModColor(_mods.GetText("rain", "color", "#BCD6FF")));

            _rainThunder = _mods.GetBool("rain", "thunder", false);
            _flashBlackNotes = _mods.GetBool("rain", "flashBlackNotes", true);
            _rainSound = _mods.GetBool("rain", "sound", true);
            _thunderSound = _mods.GetBool("rain", "soundThunder", true);
            _rainVolume = Mathf.Clamp(_mods.GetInt("rain", "soundVolume", 55) / 100f, 0f, 1f);
            _rainAmount01 = Mathf.Clamp(_mods.GetInt("rain", "amount", 50) / 100f, 0f, 1f);
            _rainAmountBase = _rainAmount01;
            _rainComboRain = _mods.GetBool("rain", "comboRain", false);
            _rainComboThunder = _mods.GetBool("rain", "comboThunder", false);
            _rainComboFull = Mathf.Max(1, _mods.GetInt("rain", "comboFull", 150));
            _flashMs = Mathf.Clamp(_mods.GetInt("rain", "flashMs", 140), 40, 400);
            _thunderMinMs = Mathf.Clamp(_mods.GetInt("rain", "thunderMin", 15), 3, 120) * 1000;
            _thunderMaxMs = Mathf.Clamp(_mods.GetInt("rain", "thunderMax", 35), 3, 180) * 1000;
            if (_thunderMaxMs < _thunderMinMs) (_thunderMinMs, _thunderMaxMs) = (_thunderMaxMs, _thunderMinMs);
            // 第一道闪电别让玩家等太久，最多 6 秒
            _thunderTimer = Math.Min(NextThunderDelay(), 6.0);
        }

        if (_windEnabled && _windLinesAmount > 0.001f)
        {
            _windLines = new WindLinesOverlay();
            Ui.Fill(_windLines);
            AddChild(_windLines);
        }

        // 波光整屏模式与雨幕 / 风痕同层（HUD 之上、暂停层之下）
        if (_raysEnabled && _raysAll) CreateRays();

        // 下雪：与雨幕同层的纯视觉覆盖
        if (_mods.IsActive("snow"))
        {
            _snow = new SnowOverlay();
            Ui.Fill(_snow);
            AddChild(_snow);
            _snowAmount = Mathf.Clamp(_mods.GetInt("snow", "amount", 50) / 100f, 0f, 1f);
            _snow.Configure(
                _mods.GetInt("snow", "amount", 50),
                _mods.GetInt("snow", "speed", 70),
                _mods.GetInt("snow", "size", 100),
                _mods.GetInt("snow", "sway", 60),
                _mods.GetInt("snow", "angle", 10),
                _mods.GetInt("snow", "opacity", 90),
                ParseModColor(_mods.GetText("snow", "color", "#FFFFFF")));
            _snowCombo = _mods.GetBool("snow", "comboLink", false);
            _snowComboFull = Mathf.Max(1, _mods.GetInt("snow", "comboFull", 150));
        }

        // 沙尘暴：与雨幕同层的纯视觉覆盖（风声复用天气音效）
        if (_mods.IsActive("sandstorm"))
        {
            _sandstorm = new SandstormOverlay();
            Ui.Fill(_sandstorm);
            AddChild(_sandstorm);
            _sandStrength = Mathf.Clamp(_mods.GetInt("sandstorm", "strength", 55) / 100f, 0f, 1f);
            _sandStrengthEff = _sandStrength;
            _sandstorm.Configure(
                _mods.GetInt("sandstorm", "strength", 55),
                _mods.GetInt("sandstorm", "particles", 60),
                _mods.GetInt("sandstorm", "haze", 45),
                _mods.GetInt("sandstorm", "gust", 45),
                _mods.GetInt("sandstorm", "speed", 120),
                _mods.GetText("sandstorm", "direction", "right")
                    .Equals("left", StringComparison.OrdinalIgnoreCase) ? -1f : 1f,
                ParseModColor(_mods.GetText("sandstorm", "color", "#C89B5E")));
            _sandCombo = _mods.GetBool("sandstorm", "comboLink", false);
            _sandComboFull = Mathf.Max(1, _mods.GetInt("sandstorm", "comboFull", 150));
            _sandstormSound = _mods.GetBool("sandstorm", "sound", true);
            _sandstormVolume = Mathf.Clamp(_mods.GetInt("sandstorm", "soundVolume", 45) / 100f, 0f, 1f);
        }

        // 天气音效（代码合成）：有雨或风或沙尘暴就创建，开关/音量由各 Mod 参数控制
        if (_rain != null || _windEnabled || _sandstorm != null)
            _weatherAudio = new WeatherAudio(this);
    }

    /// <summary>推进下雨 / 闪电 / 刮风 / 下雪 / 沙尘暴。暂停时不会被调用，动画自然冻结。</summary>
    private void UpdateWeather(double delta)
    {
        if (_rain != null)
        {
            // 连击联动：雨量变大 / 雷暴变频繁（两个开关独立，共用满连击数）
            float comboLevel = ComboLevel(delta, ref _comboLevelRain,
                _rainComboRain || _rainComboThunder, _rainComboFull);
            if (_rainComboRain)
            {
                _rainAmount01 = Mathf.Lerp(_rainAmountBase, 1f, comboLevel);
                _rain.SetAmount(_rainAmount01);
            }
            _thunderComboScale = _rainComboThunder ? Mathf.Lerp(1f, 0.30f, comboLevel) : 1f;

            if (_rainThunder && _flashRemaining <= 0)
            {
                _thunderTimer -= delta;
                if (_thunderTimer <= 0) TriggerLightning();
            }

            if (_flashRemaining > 0)
            {
                _flashRemaining -= delta;
                float k = (float)Math.Clamp(_flashRemaining / Math.Max(0.001, _flashMs / 1000.0), 0, 1);
                _lightningFlash = Mathf.Pow(k, 0.55f); // 先亮后快速衰减
            }
            else
            {
                _lightningFlash = 0f;
            }

            _rain.Tick(delta, _lightningFlash);
        }
        else
        {
            _lightningFlash = 0f;
        }

        if (_windEnabled) UpdateWind(delta);

        if (_snow != null)
        {
            // 连击联动：连击越高雪越大
            float level = ComboLevel(delta, ref _comboLevelSnow, _snowCombo, _snowComboFull);
            if (_snowCombo) _snow.SetAmount(Mathf.Lerp(_snowAmount, 1f, level));
            _snow.Tick(delta);
        }

        if (_sandstorm != null)
        {
            // 连击联动：连击越高沙暴越猛（沙雾 / 飞沙 / 尘带全部跟着增强）
            float level = ComboLevel(delta, ref _comboLevelSand, _sandCombo, _sandComboFull);
            _sandStrengthEff = _sandCombo ? Mathf.Lerp(_sandStrength, 1f, level) : _sandStrength;
            _sandstorm.SetStrength(_sandStrengthEff);
            _sandstorm.Tick(delta);
        }

        // 天气音效音量跟随雨量 / 风力 / 沙暴
        if (_weatherAudio != null)
        {
            float rainLevel = _rainSound && _rain != null
                ? _rainVolume * (0.25f + 0.75f * _rainAmount01)
                : 0f;
            _weatherAudio.SetRainLevel(rainLevel);

            float windLevel = _windSound && _windEnabled
                ? _windVolume * (0.30f + 0.70f * _windStrengthEff)
                : 0f;
            if (_sandstorm != null && _sandstormSound)
                windLevel = MathF.Max(windLevel, _sandstormVolume * (0.35f + 0.65f * _sandStrengthEff));
            _weatherAudio.SetWindLevel(windLevel,
                Mathf.Max(_windEnabled ? _windStrengthEff : 0f, _sandStrengthEff));
        }
    }

    /// <summary>
    /// 天气系连击联动：level = 连击 / 满连击数（0..1），指数平滑避免跳变。
    /// 未启用或满连击数非法时恒为 0（保持基础强度）。
    /// </summary>
    private float ComboLevel(double delta, ref float level, bool enabled, int fullCombo)
    {
        if (!enabled || fullCombo <= 0)
        {
            level = 0f;
            return 0f;
        }
        float target = Mathf.Clamp((float)_combo / fullCombo, 0f, 1f);
        level = Mathf.Lerp(level, target, 1f - Mathf.Exp(-5f * (float)delta));
        return level;
    }

    private void TriggerLightning()
    {
        _flashRemaining = _flashMs / 1000.0;
        _thunderTimer = NextThunderDelay();
        _weatherAudio?.PlayThunder(_thunderSound ? _rainVolume : 0f);
    }

    private double NextThunderDelay()
    {
        int lo = Math.Min(_thunderMinMs, _thunderMaxMs);
        int hi = Math.Max(_thunderMinMs, _thunderMaxMs);
        if (hi <= lo) return lo / 1000.0 * _thunderComboScale;
        return (lo + Random.Shared.NextDouble() * (hi - lo)) / 1000.0 * _thunderComboScale;
    }

    /// <summary>闪电高亮时是否把音符画成纯黑（黑白对比便于读谱）。</summary>
    private bool NoteFlashBlackActive => _flashBlackNotes && _lightningFlash > 0.25f;

    /// <summary>推进刮风：游玩区域弯曲 + HUD 倾斜 + 风痕（连击联动时风越打越大）。</summary>
    private void UpdateWind(double delta)
    {
        if (!_windEnabled) return;

        _windTime += (float)delta * _windSpeed;

        // 连击联动：连击越高风越大（弯曲、HUD 倾斜、风痕、风声全部跟随）
        float level = ComboLevel(delta, ref _comboLevelWind, _windCombo, _windComboFull);
        _windStrengthEff = _windCombo ? Mathf.Lerp(_windStrength, 1f, level) : _windStrength;

        // 来回变：方向用连续正弦（会平滑地从左到右再到左），其余模式是固定 ±1
        float dirSigned = _windSwing ? Mathf.Sin(_windTime * 1.6f) : _windDir;

        if (_playfieldWarp != null)
        {
            float baseY = _area.JudgeLineY() / Mathf.Max(1f, Size.Y);
            _playfieldWarp.SetBaseY(baseY);
            _playfieldWarp.SetDirection(dirSigned);
            if (_windBendField) _playfieldWarp.SetStrength(_windStrengthEff);
            _playfieldWarp.Tick(delta, _windSpeed, _windGust);
        }

        if (_windBendHud && _hudRoot != null)
        {
            float sway = 1f + _windGust * (0.35f * Mathf.Sin(_windTime * 2.1f) + 0.15f * Mathf.Sin(_windTime * 5.3f + 1.7f));
            // 以底部为基准轻微倾斜 HUD，像被风吹弯
            float k = dirSigned * _windStrengthEff * 0.05f * sway;
            float angle = Mathf.Atan(k);
            var pivot = new Vector2(Size.X * 0.5f, Size.Y);
            _hudRoot.PivotOffset = pivot;
            _hudRoot.Rotation = angle;
            _hud.PivotOffset = pivot;
            _hud.Rotation = angle;
        }

        if (_windLines != null)
            _windLines.Tick(delta, dirSigned, _windStrengthEff, _windSpeed,
                _windCombo ? Mathf.Lerp(_windLinesAmount, 1f, level) : _windLinesAmount, _windGust);
    }

    /// <summary>创建 S 形扭曲后处理层。</summary>
    private void CreateSWave()
    {
        _swField = new SWaveEffect();
        Ui.Fill(_swField);
        AddChild(_swField);
        _swField.Configure(_swAmp, _swWaves, _swSpeed, _swAll, _swDiagonal, _swCrest);
    }

    /// <summary>推进折线波浪（轨道层纹理由 PlayfieldWarpEffect 的三角波偏移完成）。</summary>
    private void UpdateZigzag(double delta)
    {
        if (!_zigzagEnabled || _playfieldWarp == null) return;
        _playfieldWarp.TickZigzag(delta);
    }

    /// <summary>推进方波（轨道层纹理由 PlayfieldWarpEffect 的方波偏移完成）。</summary>
    private void UpdateSquare(double delta)
    {
        if (!_squareEnabled || _playfieldWarp == null) return;
        _playfieldWarp.TickSquare(delta);
    }

    /// <summary>推进 S 形扭曲；只轨道模式时每帧更新轨道遮罩范围。</summary>
    private void UpdateSWave(double delta)
    {
        if (!_swEnabled || _swField == null) return;

        if (!_swAll)
        {
            var r = _area.TracksRect();
            float invW = 1f / Mathf.Max(1f, Size.X);
            _swField.SetRect(r.Position.X * invW, (r.Position.X + r.Size.X) * invW);
        }
        _swField.Tick(delta);
    }

    /// <summary>创建火焰 / 烤火覆盖层。</summary>
    private void CreateFire()
    {
        _fire = new FireEffect();
        Ui.Fill(_fire);
        AddChild(_fire);
        _fire.Configure(_fireStrength, _fireHeight, _fireShimmer, _fireSpeed, _fireEmbers, _fireColor);
    }

    /// <summary>推进火焰动画与热扰动（连击联动时火越烧越旺）。</summary>
    private void UpdateFire(double delta)
    {
        if (!_fireEnabled || _fire == null) return;

        float level = ComboLevel(delta, ref _comboLevelFire, _fireCombo, _fireComboFull);
        if (_fireCombo) _fire.SetStrength(Mathf.Lerp(_fireStrength, 1f, level));
        _fire.Tick(delta);
    }

    /// <summary>
    /// 卡顿 Mod：把音符用的「视觉时间」按低帧率离散更新，让 note 一顿一顿地下落。
    /// 判定与音频完全不受影响；倒退 / 跳转会立即同步，避免卡在旧画面。
    /// </summary>
    private void UpdateStutter()
    {
        if (!_stutterEnabled)
        {
            _visualSongTime = _songTime;
            return;
        }

        // 倒退 / 大幅跳转 / 冻结计时异常：直接同步到当前时间
        if (_songTime < _visualSongTime
            || _songTime - _visualSongTime > 0.6
            || _visualHoldUntil > _songTime + _stutterInterval * 4)
        {
            _visualSongTime = _songTime;
            _visualHoldUntil = _songTime + _stutterInterval;
            return;
        }

        // 视觉冻结中：位置保持不动
        if (_songTime < _visualHoldUntil) return;

        if (_stutterRandom && _stutterRng.NextDouble() < _stutterDropChance)
        {
            // 随机掉帧：冻结 1~3 个视觉帧间隔
            int frames = 1 + _stutterRng.Next(3);
            _visualHoldUntil = _songTime + frames * _stutterInterval;
            return;
        }

        _visualSongTime = _songTime;
        _visualHoldUntil = _songTime + _stutterInterval;
    }

    /// <summary>创建画面撕裂层。</summary>
    private void CreateTear()
    {
        _tear = new TearEffect();
        Ui.Fill(_tear);
        AddChild(_tear);
        _tear.Configure(_tearAmount, _tearBands, _tearChance, _tearInterval,
            _tearDurationMs, _tearRefresh, _tearAll, _tearChroma);
    }

    /// <summary>推进画面撕裂（间歇触发）；仅轨道模式时更新遮罩范围。</summary>
    private void UpdateTear(double delta)
    {
        if (!_tearEnabled || _tear == null) return;

        if (!_tearAll)
        {
            var r = _area.TracksRect();
            float invW = 1f / Mathf.Max(1f, Size.X);
            _tear.SetRect(r.Position.X * invW, (r.Position.X + r.Size.X) * invW);
        }
        _tear.Tick(delta);
    }

    /// <summary>创建故障层（可带上一界面截图作为方块素材）。</summary>
    private void CreateGlitch()
    {
        _glitch = new GlitchEffect();
        Ui.Fill(_glitch);
        AddChild(_glitch);
        Texture2D? other = _glitchUseSnapshot ? GlitchSnapshot.PreviousScreen : null;
        _glitch.Configure(_glitchProb, _glitchBlock, _glitchSpeed, _glitchShift,
            _glitchChromaChance, _glitchChroma, _glitchScreenChance, other);
    }

    /// <summary>推进故障效果。</summary>
    private void UpdateGlitch(double delta)
    {
        if (_glitchEnabled) _glitch?.Tick(delta);
    }

    /// <summary>创建水下效果层。</summary>
    private void CreateUnderwater()
    {
        _underwater = new UnderwaterEffect();
        Ui.Fill(_underwater);
        AddChild(_underwater);
        _underwater.Configure(
            _mods.GetInt("underwater", "strength", 60) / 100f,
            _mods.GetInt("underwater", "caustics", 45) / 100f,
            _mods.GetInt("underwater", "causticsScale", 100) / 100f,
            _mods.GetInt("underwater", "blur", 25) / 100f,
            ParseModColor(_mods.GetText("underwater", "tint", "#59B8EB")),
            _mods.GetInt("underwater", "tintStrength", 35) / 100f,
            _mods.GetInt("underwater", "depth", 40) / 100f,
            _mods.GetInt("underwater", "bubbles", 35) / 100f,
            _mods.GetInt("underwater", "wobble", 35) / 100f,
            _mods.GetInt("underwater", "speed", 100) / 100f,
            _uwAll);
    }

    /// <summary>推进水下效果；仅轨道模式时更新遮罩范围（连击联动时气泡变多）。</summary>
    private void UpdateUnderwater(double delta)
    {
        if (!_uwEnabled || _underwater == null) return;

        float level = ComboLevel(delta, ref _comboLevelUw, _uwCombo, _uwComboFull);
        _underwater.SetBubbles(_uwCombo ? Mathf.Lerp(_uwBubbles, 1f, level) : _uwBubbles);

        if (!_uwAll)
        {
            var r = _area.TracksRect();
            float invW = 1f / Mathf.Max(1f, Size.X);
            _underwater.SetRect(r.Position.X * invW, (r.Position.X + r.Size.X) * invW);
        }
        _underwater.Tick(delta);
    }

    /// <summary>创建波光效果层。</summary>
    private void CreateRays()
    {
        _rays = new RaysOverlay();
        Ui.Fill(_rays);
        AddChild(_rays);
        _rays.Configure(
            _mods.GetInt("rays", "strength", 55),
            _mods.GetInt("rays", "density", 55),
            _mods.GetInt("rays", "depth", 65),
            _mods.GetInt("rays", "spread", 35),
            _mods.GetInt("rays", "width", 100),
            _mods.GetInt("rays", "angle", 0),
            _mods.GetInt("rays", "sway", 35),
            _mods.GetInt("rays", "flicker", 45),
            _mods.GetInt("rays", "topGlow", 40),
            ParseModColor(_mods.GetText("rays", "color", "#A8D8F0")),
            _mods.GetInt("rays", "speed", 100),
            _raysAll);
    }

    /// <summary>推进波光效果；仅轨道模式时更新遮罩范围（连击联动时光更强更亮更密）。</summary>
    private void UpdateRays(double delta)
    {
        if (!_raysEnabled || _rays == null) return;

        float level = ComboLevel(delta, ref _comboLevelRays, _raysCombo, _raysComboFull);
        if (_raysCombo)
            _rays.SetIntensity(Mathf.Lerp(_raysStrength, 1f, level), Mathf.Lerp(_raysDensity, 1f, level));

        if (!_raysAll)
        {
            var r = _area.TracksRect();
            float invW = 1f / Mathf.Max(1f, Size.X);
            _rays.SetRect(r.Position.X * invW, (r.Position.X + r.Size.X) * invW);
        }
        _rays.Tick(delta);
    }

    /// <summary>
    /// 震动 Mod：统计最近 1 秒的 KPS，按 KPS 决定震动强度与频率，
    /// 直接改写 viewport 的 CanvasTransform（等价于抖动整块画布）。
    /// </summary>
    private void UpdateVibration(double delta)
    {
        if (!_vibEnabled) return;

        const double window = 1.0;
        while (_pressTimes.Count > 0 && _songTime - _pressTimes[0] > window)
            _pressTimes.RemoveAt(0);
        float kps = (float)(_pressTimes.Count / window);

        float target = Mathf.Clamp(kps / Mathf.Max(1f, _vibKpsRef), 0f, 1f);

        // 平滑：按下密集时快速起震，停手后较快回稳
        float respRate = (target > _vibIntensity ? 6f : 9f) * _vibResponse;
        _vibIntensity = Mathf.Lerp(_vibIntensity, target, 1f - Mathf.Exp(-respRate * (float)delta));

        if (_vibIntensity <= 0.001f)
        {
            _vibIntensity = 0f;
            ResetShake();
            return;
        }

        // KPS 越高，频率越快
        float hz = (2.5f + 9f * target) * _vibFreq;
        _vibPhase += (float)delta * hz;
        if (_vibPhase > 1000f) _vibPhase = Mathf.PosMod(_vibPhase, Mathf.Tau);

        float amp = _vibStrength * 46f * _vibIntensity;
        float ox = (Mathf.Sin(_vibPhase * 2.3f) + 0.45f * Mathf.Sin(_vibPhase * 5.1f + 1.3f)) * 0.62f * amp;
        float oy = (Mathf.Cos(_vibPhase * 2.9f) + 0.45f * Mathf.Cos(_vibPhase * 6.3f + 0.7f)) * 0.62f * amp;
        float rot = Mathf.DegToRad(Mathf.Sin(_vibPhase * 1.7f) * _vibRotation * 1.4f * _vibIntensity);

        // 以屏幕中心为旋转中心：p' = center + R*(p-center) + offset
        var center = Size * 0.5f;
        var rotOnly = new Transform2D(rot, Vector2.Zero);
        var origin = center - rotOnly * center + new Vector2(ox, oy);
        GetViewport().CanvasTransform = new Transform2D(rotOnly.X, rotOnly.Y, origin);
    }

    /// <summary>把整块画布恢复到不震动的状态。</summary>
    private void ResetShake()
    {
        if (!_vibEnabled) return;
        var vp = GetViewport();
        if (vp != null) vp.CanvasTransform = Transform2D.Identity;
    }

    /// <summary>更新 KPS 组件显示（总 KPS / 分键 KPS）。最多 10Hz 刷新，数组全部复用。</summary>
    private void UpdateKpsHud(double delta)
    {
        if (_kps == null) return;

        int mode = (int)Settings.KpsMode;
        bool show = mode > 0 && _hudConfig.ShowKps;
        if (!show)
        {
            if (_kps.Visible) _kps.Visible = false;
            return;
        }

        _kpsRefreshTimer += delta;
        if (_kpsRefreshTimer < 0.1 && mode == _kpsShownMode) return;
        _kpsRefreshTimer = 0;
        _kpsShownMode = mode;

        const double window = 1.0;
        while (_pressTimes.Count > 0 && _songTime - _pressTimes[0] > window)
            _pressTimes.RemoveAt(0);
        float total = (float)(_pressTimes.Count / window);

        int n = _keyCount;
        if (_kpsLaneValues.Length != n)
        {
            _kpsLaneValues = new float[n];
            _kpsLaneLabels = new string[n];
            var lanes = KeyBindings.GetLanes(n);
            for (int i = 0; i < n; i++)
                _kpsLaneLabels[i] = i < lanes.Length ? KeyBindings.KeyName(lanes[i]) : (i + 1).ToString();
        }

        for (int i = 0; i < n; i++)
        {
            var list = _lanePressTimes[i];
            if (list == null)
            {
                _kpsLaneValues[i] = 0;
                continue;
            }

            while (list.Count > 0 && _songTime - list[0] > window)
                list.RemoveAt(0);
            _kpsLaneValues[i] = list.Count;
        }

        _kps.SetData(mode, total, _songPressCount, _kpsLaneValues, _kpsLaneLabels);
    }

    /// <summary>刷新实时 SV 指示（每 0.1% 变化才写 Label）。</summary>
    private void UpdateSvHud()
    {
        if (_svHudLabel == null) return;

        int permille = (int)Math.Round(VisualScrollMultiplier(_songTime) * 1000);
        if (permille == _shownSvPermille) return;
        _shownSvPermille = permille;
        _svHudLabel.Text = $"SV {permille / 1000.0:0.00}x";
        bool accent = Math.Abs(permille - 1000) <= 1;
        if (accent != _svHudAccent)
        {
            _svHudAccent = accent;
            _svHudLabel.AddThemeColorOverride("font_color", accent ? Ui.AccentDim : Ui.Pink);
        }
    }

    /// <summary>刷新 Pacemaker 差值（当前准确率与最佳成绩的差，只在数值变化时写 Label）。</summary>
    private void UpdatePacemaker()
    {
        if (_paceLabel == null || _paceBest == null) return;

        if (_accuracyCount == 0)
        {
            if (_shownPace != int.MinValue)
            {
                _shownPace = int.MinValue;
                _paceLabel.Text = "";
            }
            return;
        }

        double acc = _accuracySum / _accuracyCount;
        int pace = (int)Math.Round((acc - _paceBest.Accuracy) * 10000); // 0.01% 步进
        if (pace == _shownPace) return;
        _shownPace = pace;

        double pct = pace / 100.0;
        _paceLabel.Text = $"{pct:+0.00;-0.00;0.00}%";
        _paceLabel.AddThemeColorOverride("font_color", pace >= 0 ? Ui.Accent : Ui.Danger);
    }

    /// <summary>
    /// 「准备…」/「GO!」提示的位置：放在判定线上方一点，不跟 ComboPosition / AccPosition 打架。
    /// </summary>
    private void RepositionReadyLabel()
    {
        if (_readyLabel == null) return;

        float centerX = HudTrackCenterX();
        float judgeY = HudJudgeLineY();

        const float anchorWidth = 400f;
        _readyLabel.Position = new Vector2(centerX - anchorWidth * 0.5f, judgeY - 130f);
        _readyLabel.CustomMinimumSize = new Vector2(anchorWidth, 0);
    }

    /// <summary>判定文字放在轨道中心偏下，避开音符与连击数。</summary>
    private void RepositionJudgeLabel()
    {
        if (_judgeLabel == null) return;

        float centerX = HudTrackCenterX();
        float judgeY = HudJudgeLineY();

        const float anchorWidth = 400f;
        // 标签在 HUD 逻辑画布内，偏移量也用基准坐标；画布缩放会统一处理。
        float offset = _hudConfig.JudgeTextOffset;
        _judgeLabel.Position = new Vector2(centerX - anchorWidth * 0.5f, judgeY - offset);
        _judgeLabel.CustomMinimumSize = new Vector2(anchorWidth, 0);

        // 缩放必须绕中心，否则 pop 时会把文字往右下推（这就是之前 MISS 偏右的原因）
        _judgeLabel.PivotOffset = new Vector2(anchorWidth * 0.5f, _judgeLabel.Size.Y * 0.5f);
    }

    /// <summary>
    /// 连击数位置：有皮肤的 ComboPosition 就按它定位（480 坐标系距顶部），
    /// 否则用内置的居中偏上位置。
    /// </summary>
    private void RepositionCombo()
    {
        if (_comboLabel == null) return;

        float centerX = HudTrackCenterX();

        float hudHeight = _hudStage?.Size.Y ?? HudDesignSize.Y;
        float y;
        if (_skin is { HasKeyModeConfig: true })
        {
            float scale = hudHeight / ManiaSkinAssets.LogicalHeight;
            y = Mathf.Clamp(_skin.Config.ComboPosition, 0f, ManiaSkinAssets.LogicalHeight) * scale;
        }
        else
        {
            y = hudHeight * 0.22f;
        }

        // Label 的宽度随文字变化，用固定的居中锚点
        const float anchorWidth = 400f;
        _comboLabel.Position = new Vector2(centerX - anchorWidth * 0.5f, y - 40f);
        _comboLabel.CustomMinimumSize = new Vector2(anchorWidth, 0);
    }

    private int _shownCombo = -1;
    private bool _comboAccent;
    private int _shownAccuracy = -1;

    // ---------- 重试键按住延迟 ----------

    /// <summary>重试键已按下、正在计时中（仅「重试延迟」开启时使用）。</summary>
    private bool _retryHoldActive;
    private double _retryHoldElapsed;
    private Key _retryHoldKey = Key.None;
    private KeyModifierMask _retryHoldModifiers;

    private void BeginRetryHold(InputEventKey evt)
    {
        _retryHoldActive = true;
        _retryHoldElapsed = 0;
        _retryHoldKey = evt.Keycode;
        _retryHoldModifiers = evt.GetModifiersMask();
    }

    private void CancelRetryHold()
    {
        _retryHoldActive = false;
        _retryHoldElapsed = 0;
    }

    /// <summary>重试延迟计时：按住重试键达到设定时长才真正重试，松手则取消。</summary>
    private bool UpdateRetryHold(double delta)
    {
        if (!_retryHoldActive) return false;
        if (!Settings.RetryDelayEnabled)
        {
            CancelRetryHold();
            return false;
        }

        _retryHoldElapsed += delta;
        if (_retryHoldElapsed < Settings.RetryDelayMs / 1000.0) return false;

        CancelRetryHold();
        RetryCurrentPlay();
        return true;
    }

    /// <summary>这次松键是否结束了当前按住的重试组合键。</summary>
    private bool IsRetryHoldRelease(InputEventKey evt)
    {
        if (!_retryHoldActive) return false;
        if (evt.Keycode == _retryHoldKey) return true;
        KeyModifierMask mod = KeyCombo.ModifiersOf(evt.Keycode);
        return mod != 0 && (_retryHoldModifiers & mod) != 0;
    }

    // ---------- 输入 ----------

    /// <summary>鼠标移动/点击时恢复光标并重新开始静止计时。</summary>
    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseMotion or InputEventMouseButton)
            ShowGameplayCursor();

        // 暂停时左键点暂停弹层外的区域：淡出暂停层，露出静止的谱面；淡出后再点任意位置恢复。
        if (_paused && @event is InputEventMouseButton mb
            && mb.ButtonIndex == MouseButton.Left && mb.Pressed)
        {
            if (_pausePeek)
            {
                SetPausePeek(false);
                GetViewport().SetInputAsHandled();
                return;
            }
            if (_pauseCard == null || !_pauseCard.GetGlobalRect().HasPoint(mb.Position))
            {
                SetPausePeek(true);
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        // 暂停菜单的固定界面按键：↑/↓ 选按钮，Enter 确认；不占用快捷键绑定。
        if (_paused && !_pausePeek && Settings.UiKeyboardNavigation
            && @event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (key.Keycode == Key.Up)
            {
                MovePauseSelection(-1);
                GetViewport().SetInputAsHandled();
            }
            else if (key.Keycode == Key.Down)
            {
                MovePauseSelection(1);
                GetViewport().SetInputAsHandled();
            }
            else if (key.Keycode is Key.Enter or Key.KpEnter)
            {
                ActivatePauseSelection();
                GetViewport().SetInputAsHandled();
            }
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key) return;

        if (key.Echo) { HandleKeyHeld(key); return; }

        if (key.Pressed)
        {
            // 快捷键优先处理：即使暂停中也能调落速 / 偏移
            if (HandleBinding(key))
            {
                AcceptEvent();
                return;
            }

            if (_finished || _paused) return;

            ulong columns = ColumnsOfKeyMask(_laneKeys, key.Keycode);
            if (columns != 0)
            {
                HideGameplayCursor();
                double pressTime = InputSongTime();
                _downKeys.Add(key.Keycode);
                for (int column = 0; column < _laneKeys.Length; column++)
                {
                    if ((columns & (1UL << column)) == 0) continue;
                    _keyHeld[column] = true;
                    TryTransferHoldOwner(column, key.Keycode, pressTime);
                    RecordInput(column, true, key.Keycode, pressTime);
                    TryHitColumn(column, key.Keycode, pressTime);
                }
                AcceptEvent();
            }
        }
        else
        {
            if (IsRetryHoldRelease(key))
            {
                CancelRetryHold();
                AcceptEvent();
                return;
            }

            ulong columns = ColumnsOfKeyMask(_laneKeys, key.Keycode);
            if (columns != 0)
            {
                _downKeys.Remove(key.Keycode);
                double releaseTime = InputSongTime();
                for (int column = 0; column < _laneKeys.Length; column++)
                {
                    if ((columns & (1UL << column)) == 0) continue;
                    _keyHeld[column] = IsAnyLaneKeyDown(column);
                    HandleHoldRelease(column, key.Keycode, releaseTime);
                    RecordInput(column, false, key.Keycode, releaseTime);
                }
                AcceptEvent();
            }
        }
    }

    // ---------- 回放录制 ----------

    /// <summary>本局的所有输入事件（用于保存回放）。</summary>
    private readonly List<ReplayInput> _replayInputs = new();

    /// <summary>记录一次输入事件（时间取当前歌曲时间；传入 pressTime 时使用输入事件补间后的时间）。</summary>
    private void RecordInput(int column, bool down, Key sourceKey = Key.None, double pressTime = double.NaN)
    {
        // 自动回放 / 变节拍回放都不录（没有真实输入），且只在开始后记录
        if (IsReplayMode || _finished) return;
        if (double.IsNaN(pressTime)) pressTime = _songTime;
        _replayInputs.Add(new ReplayInput(pressTime, column, down, (int)sourceKey));

        // 按键统计：供 KPS 组件、震动 Mod、全局按键统计共用
        if (down)
        {
            _songPressCount++;
            _pressTimes.Add(pressTime);
            if (_pressTimes.Count > 1024) _pressTimes.RemoveRange(0, _pressTimes.Count - 1024);

            if (column >= 0 && column < _lanePressTimes.Length)
            {
                var lane = _lanePressTimes[column] ??= new List<double>();
                lane.Add(pressTime);
            }

            StatsStore.RecordPress(sourceKey != Key.None
                ? KeyBindings.KeyName(sourceKey)
                : KeyBindings.LaneName(_keyCount, column), _keyCount, column);
        }
    }

    /// <summary>处理可自定义的快捷键，命中返回 true。</summary>
    private bool HandleBinding(InputEventKey evt)
    {
        Key keycode = evt.Keycode;

        // 自动演示：暂停 / 继续（默认空格，可在设置里改或单独禁用）。
        if (_autoplay != null && KeyBindings.Matches(evt, BindAction.AutoplayPause))
        {
            ToggleAutoplayFreeze();
            return true;
        }

        // 组合键优先匹配：Ctrl+Alt+Shift+S 这类必须先比对修饰键，
        // 否则按 S 会被当成单键处理。
        if (MatchesCombo(evt, BindAction.ReloadSkin))
        {
            ReloadSkin();
            return true;
        }

        // 绑了修饰键的动作，必须修饰键也在按下状态才算命中
        if (MatchesCombo(evt, BindAction.ScrollSlower)) { ChangeScroll(Settings.ScrollStep); return true; }
        if (MatchesCombo(evt, BindAction.ScrollFaster)) { ChangeScroll(-Settings.ScrollStep); return true; }
        if (MatchesCombo(evt, BindAction.OffsetDecrease)) { ChangeOffset(-Settings.OffsetStep); return true; }
        if (MatchesCombo(evt, BindAction.OffsetIncrease)) { ChangeOffset(Settings.OffsetStep); return true; }

        if (MatchesCombo(evt, BindAction.Retry))
        {
            if (Settings.RetryDelayEnabled)
            {
                if (!_retryHoldActive) BeginRetryHold(evt);
            }
            else
            {
                CancelRetryHold();
                RetryCurrentPlay();
            }
            return true;
        }

        if (MatchesCombo(evt, BindAction.Pause))
        {
            if (_autoplay != null)
            {
                Game.Instance?.ShowSongSelect();
                return true;
            }
            if (_finished) Game.Instance?.ShowSongSelect();
            else TogglePause();
            return true;
        }

        if (MatchesCombo(evt, BindAction.SkipRest)
            || (KeyBindings.IsEnabled(BindAction.SkipRest) && keycode == Key.Space
                && ColumnOfKey(Key.Space) < 0))
        {
            if (!_finished && !_paused && !IsReplayMode) TrySkip();
            return true;
        }

        return false;
    }

    private void RetryCurrentPlay()
    {
        if (_autoplay != null)
        {
            Game.Instance?.StartAutoplay(_chart, 0, _mods.Clone());
            return;
        }

        // 回放中的重试是“重新看一遍回放”，不能把回放变成真实对局。
        if (_replay != null)
        {
            Game.Instance?.ShowReplay(_chart, _replay);
            return;
        }

        Game.Instance?.StartPlay(_chart, _mods.Clone(), _practice.Clone());
    }

    /// <summary>这个按键事件是否命中某个动作的绑定（主键相同且修饰键完全一致）。</summary>
    private static bool MatchesCombo(InputEventKey evt, BindAction action)
        => KeyBindings.Matches(evt, action);

    /// <summary>
    /// 重新加载皮肤：清纹理缓存后按当前设置重建资产，并提示结果。
    /// 与 osu 的 Ctrl+Alt+Shift+S 行为对应，方便调皮肤时边改边看。
    /// </summary>
    private void ReloadSkin()
    {
        SkinLibrary.ClearCaches();

        var skinInfo = Settings.ResolveSkin();
        _skin = skinInfo.IsDefault ? null : ManiaSkinAssets.Build(skinInfo, _keyCount);

        _sfx.LoadForChart(_chart, _skin?.Skin);
        _area.RefreshSkinMetrics();
        _area.RefreshKeyLabels();
        RepositionHud();

        _toast?.Show(Ui.T("toast.skinReloaded"), skinInfo.DisplayName);
    }

    private void HandleKeyHeld(InputEventKey key)
    {
        if (_paused || _finished) return;
        ulong columns = ColumnsOfKeyMask(_laneKeys, key.Keycode);
        if (columns == 0) return;
        _downKeys.Add(key.Keycode);
        for (int column = 0; column < _laneKeys.Length; column++)
        {
            if ((columns & (1UL << column)) != 0)
                _keyHeld[column] = true;
        }
    }

    /// <summary>该物理键绑定了哪些列（位掩码，bit i = 第 i 列）；同一个键可绑多列。</summary>
    private static ulong ColumnsOfKeyMask(Key[][] laneKeys, Key keycode)
    {
        ulong mask = 0;
        for (int i = 0; i < laneKeys.Length && i < 64; i++)
        {
            foreach (var key in laneKeys[i])
            {
                if (key != keycode) continue;
                mask |= 1UL << i;
                break;
            }
        }
        return mask;
    }

    private int ColumnOfKey(Key keycode)
    {
        for (int i = 0; i < _laneKeys.Length; i++)
        {
            foreach (var key in _laneKeys[i])
                if (key == keycode) return i;
        }
        return -1;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_paused || _finished) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex != MouseButton.Left) return;
            int column = _area.ColumnAt(mb.Position);

            if (mb.Pressed)
            {
                if (column < 0) return;
                _mouseColumn = column;
                double pressTime = InputSongTime();
                RecordInput(column, true, Key.None, pressTime);
                TryHitColumn(column, Key.None, pressTime);
            }
            else if (_mouseColumn >= 0)
            {
                int releasedColumn = _mouseColumn;
                _mouseColumn = -1;
                double releaseTime = InputSongTime();
                HandleHoldRelease(releasedColumn, Key.None, releaseTime);
                RecordInput(releasedColumn, false, Key.None, releaseTime);
            }

            AcceptEvent();
            return;
        }
    }

    // ---------- 暂停 / 结算 ----------

    private void UpdateGameplayCursor(double delta)
    {
        _mouseIdleTimer += delta;
        if (_mouseIdleTimer >= MouseHideDelaySec)
            HideGameplayCursor();
    }

    private void ShowGameplayCursor()
    {
        _mouseIdleTimer = 0;
        if (!_gameplayCursorHidden) return;
        _gameplayCursorHidden = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private void HideGameplayCursor()
    {
        if (EmbeddedPreview || _paused || _finished || _gameplayCursorHidden) return;
        _gameplayCursorHidden = true;
        Input.MouseMode = Input.MouseModeEnum.Hidden;
    }

    private void TogglePause()
    {
        if (_paused) Resume();
        else Pause();
    }

    /// <summary>自动演示的定格开关：只停止音乐与谱面，不显示任何暂停弹层。</summary>
    private void ToggleAutoplayFreeze()
    {
        if (_autoplay == null) return;
        _autoplayFrozen = !_autoplayFrozen;
        _autoplay.Playing = !_autoplayFrozen;
        if (_autoplayFrozen)
        {
            ShowGameplayCursor();
            HideSkipHint();
            _audio.StreamPaused = true;
            if (SuppressAudio)
            {
                var music = Game.Instance?.Music ?? MusicManager.Instance;
                if (music != null && music.IsPlaying)
                {
                    music.PauseImmediate();
                    _autoplayFrozenExternalMusic = true;
                }
            }
            _heatWave?.Freeze();
            ResetShake();
            _weatherAudio?.SetPaused(true);
            if (_cfxOverlay != null) _cfxOverlay.Visible = false;
        }
        else
        {
            _audio.StreamPaused = false;
            if (_autoplayFrozenExternalMusic)
            {
                var music = Game.Instance?.Music ?? MusicManager.Instance;
                if (music != null) music.ResumeAt(_autoplay?.Time ?? 0);
                _autoplayFrozenExternalMusic = false;
            }
            _weatherAudio?.SetPaused(false);
            if (_cfxOverlay != null) _cfxOverlay.Visible = true;
        }
    }

    /// <summary>取消暂停弹层淡出查看状态，恢复暂停层的正常透明度。</summary>
    private void ResetPausePeek()
    {
        _pausePeek = false;
        if (_pauseFadeTween != null && GodotObject.IsInstanceValid(_pauseFadeTween)) _pauseFadeTween.Kill();
        _pauseFadeTween = null;
        _pauseRoot.Modulate = Colors.White;
    }

    /// <summary>暂停时把整层暂停 UI 淡出，露出后面的静止谱面；再点一下任意位置淡回来。</summary>
    private void SetPausePeek(bool peek)
    {
        if (_pausePeek == peek) return;
        _pausePeek = peek;
        if (_pauseFadeTween != null && GodotObject.IsInstanceValid(_pauseFadeTween)) _pauseFadeTween.Kill();
        _pauseFadeTween = null;

        if (peek)
        {
            var tween = CreateTween();
            _pauseFadeTween = tween;
            tween.TweenProperty(_pauseRoot, "modulate:a", 0.0f, 0.16f)
                .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            tween.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(this) && _pausePeek) _pauseLayer.Visible = false;
            }));
            if (_cfxOverlay != null) _cfxOverlay.Visible = true;
        }
        else
        {
            _pauseLayer.Visible = true;
            _pauseRoot.Modulate = new Color(1f, 1f, 1f, 0f);
            var tween = CreateTween();
            _pauseFadeTween = tween;
            tween.TweenProperty(_pauseRoot, "modulate:a", 1.0f, 0.16f)
                .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            if (_cfxOverlay != null) _cfxOverlay.Visible = false;
        }
    }

    private void Pause()
    {
        _paused = true;
        ResetPausePeek();
        ShowGameplayCursor();
        HideSkipHint();
        _pauseLayer.Visible = true;
        _audio.StreamPaused = true;
        _heatWave?.Freeze();
        ResetShake();
        _weatherAudio?.SetPaused(true);
        if (_cfxOverlay != null) _cfxOverlay.Visible = false; // 整屏染色别盖住暂停菜单
        RefreshPauseInfo();
        ResetPauseNavigation();
    }

    private void Resume()
    {
        ResetPausePeek();
        _paused = false;
        ShowGameplayCursor();
        _pauseLayer.Visible = false;
        _weatherAudio?.SetPaused(false);
        // 自动演示的时间由 Autoplay 驱动，_started 可能一直为 false，也要恢复音频流。
        if (_audio.Stream != null && (_started || _autoplay != null)) _audio.StreamPaused = false;
        if (_cfxOverlay != null) _cfxOverlay.Visible = true;
    }

    // ---------- 暂停 → 设置 / 皮肤编辑（保留暂停状态） ----------

    /// <summary>挂起期间保留的音频位置（皮肤编辑把本界面移进预览容器会经过一次离树/入树）。</summary>
    private bool _overlaySuspended;
    private double _overlayAudioPosSec;
    private bool _overlayAudioWasPlaying;

    /// <summary>
    /// 从暂停菜单进入设置或皮肤编辑器前调用：冻结本界面但保留同一个 PlayScreen 实例和全部状态。
    /// 不释放节点、不重置任何计时/判定，返回后仍是原来的暂停画面。
    /// </summary>
    public void SuspendForOverlay()
    {
        if (_overlaySuspended) return;
        _overlaySuspended = true;
        _overlayAudioPosSec = _audio != null ? _audio.GetPlaybackPosition() : 0;
        // Pause() 会把 StreamPaused 置 true（此时 Playing 读出来是 false），所以两者取或：
        // 只要音频流处于「已开始/已暂停在播放中」的状态，回来时就要把它摆回同一个位置。
        _overlayAudioWasPlaying = _audio != null && _audio.Stream != null && (_audio.Playing || _audio.StreamPaused);
        if (_pauseLayer != null) _pauseLayer.Visible = false;
        ProcessMode = ProcessModeEnum.Disabled;
    }

    /// <summary>
    /// 从设置或皮肤编辑返回后调用：解除冻结，原样回到暂停界面（仍处于暂停，按继续才走时间）。
    /// </summary>
    public void ResumeFromOverlay()
    {
        if (!_overlaySuspended) return;
        _overlaySuspended = false;
        Visible = true;
        ProcessMode = ProcessModeEnum.Inherit;
        if (_paused && _pauseLayer != null) _pauseLayer.Visible = !_pausePeek;

        // 皮肤编辑预览会把本节点移出场景树再放回来（AudioStreamPlayer 会停）。
        // 用挂起前记下的位置重新摆好并仍然置成暂停，返回后可以无缝接着打。
        if (_audio != null && _audio.Stream != null && _overlayAudioWasPlaying)
        {
            _audio.Play((float)_overlayAudioPosSec);
            _audio.StreamPaused = true;
        }
        RefreshPauseInfo();
    }

    /// <summary>
    /// 从设置/皮肤编辑返回后，重新读取期间改过的设置并立即作用到当前这一局（不重开）。
    /// </summary>
    public void RefreshSettingsAfterOverlay()
    {
        if (!IsReplayMode)
        {
            _scrollMs = Settings.ScrollMs;
            _offsetMs = Settings.EffectiveOffset(_chart.ChartPath);
        }
        _leadInMs = Math.Max(250.0, Settings.PreRollMs);
        ApplyAudioPitch(AudioPlaybackRate);

        // 皮肤 / HUD 配置（皮肤编辑器里改过的内容也已写回磁盘）
        var skinInfo = Settings.ResolveSkin();
        _tuning = SkinTuning.Load(skinInfo);
        _vsrgConfig = VsrgConfig.Load(skinInfo);
        _laneUp = _vsrgConfig.GetLanes(_keyCount);
        _skin = skinInfo.IsDefault ? null : ManiaSkinAssets.Build(skinInfo, _keyCount);
        _sfx?.LoadForChart(_chart, _skin?.Skin);
        _area?.RefreshSkinMetrics();
        _area?.RefreshKeyLabels();
        _hudConfig = HudConfig.ForCurrentSkin();
        ApplyHudConfig(_hudConfig);
        RepositionHud();
        _area?.QueueRedraw();

        // 快捷键绑定也可能在设置里改过
        _laneKeys = KeyBindings.GetLaneSlots(_keyCount);
        _keys = KeyBindings.GetLanes(_keyCount);
        _skipKeyLabel = KeyBindings.GetCombo(BindAction.SkipRest).DisplayName();
        if (ColumnOfKey(Key.Space) < 0
            && !_skipKeyLabel.Contains("Space", StringComparison.OrdinalIgnoreCase))
            _skipKeyLabel += " / " + Ui.T("play.spaceKey");

        RefreshPauseInfo();
    }

    /// <summary>
    /// 练习起点的「歌曲时钟」：段首减去前摇对应的谱面时间。
    /// 前摇是真实手感时间，Rate 越高，同样的真实前摇在谱面时间轴上越长。
    /// </summary>
    private double PracticeLeadInStartMs()
        => _practice.StartMs - _leadInMs * AudioPlaybackRate;

    /// <summary>
    /// 把歌曲时间移动到练习前摇起点。目标可能是负数（选段离歌曲开头太近），
    /// 此时先走倒计时，到 0 再开始播音频，确保仍然有完整的前摇。
    /// </summary>
    private void SeekToPracticeLeadIn(bool playAudio)
    {
        _songTime = PracticeLeadInStartMs();
        _smoothSongTime = _songTime;
        _visualSongTime = _songTime;
        _visualHoldUntil = _songTime + _stutterInterval;
        _audioClockValid = false;
        _finished = false;

        if (_songTime >= 0)
        {
            _started = true;
            if (playAudio) SeekAudioToSongTime(_songTime, forcePlay: true);
        }
        else
        {
            _started = false;
            _audio?.Stop();
        }
    }

    /// <summary>把音频 seek 到指定「歌曲时间」。补偿输出延迟与谱面偏移，避免跳转后音画错位。</summary>
    private void SeekAudioToSongTime(double targetMs, bool forcePlay)
    {
        if (_audio.Stream == null) return;

        float sec = (float)((targetMs + AudioClockOffsetMs) / 1000.0);
        sec = Mathf.Max(0, sec);
        _audio.Seek(sec);
        if (forcePlay && !_audio.Playing) _audio.Play();
    }

    /// <summary>
    /// 练习区间是否已全部落判：所有已进入画面区的音符都完成了头判 / 尾判 / Miss。
    /// 练习终点不再用固定延时强行结算，避免截断仍在进行的长条。
    /// </summary>
    private bool PracticeSegmentSettled()
    {
        foreach (var note in _visual)
            if (!note.JudgeDone) return false;

        // 终点前（含边界）的音符此时必然都已进入 _visual；仍有未生成的说明还没到判定时机。
        for (int i = _nextIndex; i < _notes.Length; i++)
            if (_notes[i].Time <= _practice.EndMs + 0.5) return false;

        return true;
    }

    /// <summary>练习循环：回到「段落起点 - 前摇」并清空本段成绩状态。</summary>
    private void RestartPracticeSegment()
    {
        Array.Clear(_judgeCounts, 0, _judgeCounts.Length);
        Array.Clear(_hitHistogram, 0, _hitHistogram.Length);
        _hitErrors.Clear();
        _combo = 0;
        _maxCombo = 0;
        _accuracySum = 0;
        _accuracyCount = 0;
        _visual.Clear();
        _hitLights.Clear();
        _nextIndex = 0;
        Array.Clear(_keyHeld, 0, _keyHeld.Length);
        _downKeys.Clear();
        _accSamples.Clear();
        _comboSamples.Clear();
        _curveSampleTimer = 0;
        _curveTotalMs = 0;
        _judgeTimer = 0;
        _lastJudgeIndex = -1;
        _verdicts.Clear();
        _replayInputs.Clear();

        SeekToPracticeLeadIn(playAudio: true);
        UpdateNotes(0);
        _toast?.Show(Ui.T("practice.looped"));
    }

    /// <summary>自动演示播完后从头继续，不进入结算页。</summary>
    private void RestartAutoplayFromStart()
    {
        _autoplayFrozen = false;
        SeekAutoplay(0);
        if (_autoplay != null) _autoplay.Playing = true;
        if (SuppressAudio)
        {
            var music = Game.Instance?.Music ?? MusicManager.Instance;
            if (music?.CurrentSong != null)
            {
                music.Stop();
                music.PlayFromStart(music.CurrentSong, _chart);
            }
        }
        _judgeTimer = 0;
        _lastJudge = 0;
        _lastJudgeIndex = -1;
        _maxCombo = 0;
        ShowGameplayCursor();
    }

    private void Finish()
    {
        // 自动演示播完不结算，直接从头循环播放。
        if (_autoplay != null)
        {
            RestartAutoplayFromStart();
            return;
        }

        _finished = true;
        ShowGameplayCursor();
        HideSkipHint();
        ResetShake();
        if (_autoplay == null && _replay == null)
        {
            StatsStore.RecordPlay();
            // 记录最近游玩时间（磁盘持久化）：主菜单「继续游玩」、选歌界面恢复选中、按最近游玩排序都依赖它
            LibraryMeta.MarkPlayed(System.IO.Path.GetDirectoryName(_chart.ChartPath) ?? "");
        }
        _readyLabel.Text = "";

        // 变节拍回放只是观看，不产生新成绩，直接回选歌
        if (_replay != null)
        {
            Game.Instance?.ShowSongSelect();
            return;
        }

        // 练习区间内一颗都没判过（例如很短的空白段）时按 100% 计；正常游玩空谱仍为 0。
        double acc = _accuracyCount == 0
            ? (_practice.Enabled ? 1.0 : 0.0)
            : _accuracySum / _accuracyCount;
        int finalCombo = _maxCombo;
        int[] finalCounts = (int[])_judgeCounts.Clone();

        // 用逐音符判定原料重算一遍作为权威存档值：
        // 修复长条计数后与实时一致；同时保证结算页/全局切换换算能与存档完全对齐。
        if (_verdicts.Count > 0)
        {
            var rr = ScoreRecalc.Aggregate(_verdicts, _judgeSet, sameSet: true);
            if (rr.Valid)
            {
                acc = rr.Accuracy;
                finalCombo = rr.MaxCombo;
                finalCounts = rr.Counts;
            }
        }

        // 谱面评级（等级）随成绩记录，供统计与展示
        var finishStar = ChartDifficulty.For(_chart, _mods);

        // 成绩存档：回放不计入最佳，但仍记录历史（便于复盘）
        var record = new ScoreRecord
        {
            At = DateTime.UtcNow.ToString("O"),
            Accuracy = acc,
            MaxCombo = finalCombo,
            Autoplay = _autoplay != null,
            JudgeSetId = _judgeSet.Id,
            JudgeCounts = finalCounts,
            Rate = _mods.Rate,
            Mirrored = _mods.Mirror,
            Randomized = _mods.Random,
            Practice = _practice.Enabled,
            BrokeCombo = ScoreRecalc.BrokeCombo(_verdicts, _judgeSet, sameSet: true),
            ScrollMs = _scrollMs,
            OffsetMs = _offsetMs,
            GlobalOffsetMs = Settings.GlobalOffsetMs,
            ChartOffsetMs = Settings.GetChartOffset(_chart.ChartPath),
            RetryParametersVersion = 1,
            PracticeStartMs = _practice.StartMs,
            PracticeEndMs = _practice.EndMs,
            PracticeLoop = _practice.Loop,
            ChartLevel = Math.Round(finishStar.Osu),
            ChartOd = _chart.OverallDifficulty,
            NoteCount = _notes.Length,
            NoteVerdicts = new List<NoteVerdict>(_verdicts),
            ModsText = _mods.ShortLabel(),
            ModsStorage = _mods.StorageLabel(),
            HitHistogram = (int[])_hitHistogram.Clone(),
            AccCurve = _accSamples.ToArray(),
            ComboCurve = _comboSamples.ToArray(),
            CurveTotalMs = _curveTotalMs,
        };

        // 保存回放：真实游玩一律存；自动回放本身没有输入，不单独存回放
        if (_autoplay == null && _replayInputs.Count > 0)
        {
            var replay = new ReplayData
            {
                ChartPath = _chart.ChartPath,
                JudgeSetId = _judgeSet.Id,
                ScrollMs = _scrollMs,
                OffsetMs = _offsetMs,
                Autoplay = false,
                ModsLabel = _mods.StorageLabel(),
                Practice = _practice.Enabled,
                PracticeStartMs = _practice.StartMs,
                PracticeEndMs = _practice.EndMs,
                PracticeLoop = _practice.Loop,
                Inputs = new List<ReplayInput>(_replayInputs),
            };
            record.ReplayId = ReplayStore.Save(replay);
        }

        var previousBest = ScoreStore.Best(_chart.ChartPath, _mods.Rate);
        bool improved = ScoreStore.Submit(_chart.ChartPath, record);

        // 结算页继续听完当前歌曲；交接必须在旧 PlayScreen 被销毁前完成。
        BeginResultAudioContinuation();

        // 练习模式不进入结算页的「新最佳」流程，但仍展示本段统计
        Game.Instance?.ShowResult(_chart, record, previousBest, improved);
    }

    /// <summary>
    /// 把游玩中的音频位置交给常驻 MusicManager。结算页播放到本曲结束即停，
    /// 不按全局切歌模式自动播下一首；回选歌后由选歌预览重新接管。
    /// </summary>
    private void BeginResultAudioContinuation()
    {
        if (_audio.Stream == null || !_audio.Playing) return;

        double durationMs = _audio.Stream.GetLength() * 1000.0;
        double positionMs = _audio.GetPlaybackPosition() * 1000.0;
        if (!double.IsFinite(positionMs) || durationMs <= 0 || positionMs >= durationMs - 50)
            return;

        var song = FindSongForContinuation();
        if (song == null) return;

        double audioRate = AudioPlaybackRate;

        // 先停掉游玩音频，再由常驻播放器从同一位置接管，避免两路声音短暂重叠。
        _audio.Stop();
        Game.Instance?.Music?.ContinueFromGameplay(song, _chart, positionMs, audioRate);
    }

    private SongSet? FindSongForContinuation()
    {
        var current = Game.Instance?.Music?.CurrentSong;
        if (current != null && SongContainsChart(current)) return current;

        var snapshot = SongLibraryCache.TryGetSnapshot();
        if (snapshot != null)
        {
            foreach (var song in snapshot)
                if (SongContainsChart(song)) return song;
        }

        return null;
    }

    private bool SongContainsChart(SongSet song)
    {
        foreach (var chart in song.Charts)
        {
            if (string.Equals(chart.ChartPath, _chart.ChartPath, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ---------- 绘制区 ----------

    /// <summary>休息段倒计时进度条：纯 DrawRect 自绘，避免每帧创建 StyleBox。</summary>
    private sealed partial class RestProgressBar : Control
    {
        private float _progress;

        public void SetProgress(float value)
        {
            value = Mathf.Clamp(value, 0f, 1f);
            if (Mathf.Abs(value - _progress) < 0.0005f) return;
            _progress = value;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            if (size.X < 2 || size.Y < 2) return;

            DrawRect(new Rect2(Vector2.Zero, size), new Color(1, 1, 1, 0.12f));
            float w = size.X * _progress;
            if (w <= 0) return;
            DrawRect(new Rect2(0, 0, w, size.Y), Ui.Accent);
            // 末端亮一点，让进度推进更明显。
            DrawRect(new Rect2(Mathf.Max(0, w - 3), 0, Mathf.Min(3, w), size.Y), Colors.White);
        }
    }

    /// <summary>轨道与音符的绘制。直接读 PlayScreen 的状态。</summary>
    private sealed partial class PlayArea : Control
    {
        private readonly PlayScreen _game;
        private readonly ShaderMaterial? _slantMat;

        public PlayArea(PlayScreen game)
        {
            _game = game;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Ignore;

            // 斜轨：用顶点错切材质把整个游玩区域做成伪 3D 斜轨（由设置控制斜率）。
            // 斜率为 0 时完全不创建 shader，省掉首次编译和每帧参数上传。
            if (Mathf.Abs(game._slantSlope) > 0.00001f)
            {
                _slantMat = SlantMaterial.Create();
                Material = _slantMat;
            }
        }

        public override void _Ready()
        {
            // HUD 编辑器里 PlayScreen 是嵌在面板中的，首次 Build 时 Size 可能还没稳定；
            // 尺寸变化后必须重算音符高度参考，否则 note / 面尾会被压扁。
            Resized += RefreshSkinMetrics;
        }

        /// <summary>
        /// 判定线 Y。有 osu 皮肤时按 HitPosition 换算（480 高度内，480 = 最下方），
        /// 没有皮肤时用内置比例。
        /// </summary>
        private float JudgeY
        {
            get
            {
                var skin = _game._skin;
                if (skin is { HasKeyModeConfig: true })
                {
                    // HitPosition 是 480 坐标系里距顶部的 Y；按整块画布高度换算（与 lazer 的
                    // LegacyManiaSkinDecoder 一样先裁到 240..480）。它只移动判定线，不参与缩放。
                    float scale = Size.Y / ManiaSkinAssets.LogicalHeight;
                    return skin.HitPositionFromTop() * scale;
                }

                return Size.Y * Mathf.Clamp(_game._tuning.JudgeLineRatio, 0.5f, 0.98f);
            }
        }

        private float PlayWidth => Math.Min(Size.X * 0.52f, 760f);
        private float PlayLeft => (Size.X - PlayWidth) * 0.5f;

        /// <summary>本列是否向上滚动（false = 默认下落式）。</summary>
        private bool IsUp(int column)
            => _game._laneUp != null && column >= 0 && column < _game._laneUp.Length && _game._laneUp[column];

        /// <summary>本列的判定线 Y。向上滚动的列把判定线镜像到上方。</summary>
        private float JudgeYFor(int column)
        {
            float baseY = JudgeY;
            if (!IsUp(column)) return baseY;
            return Mathf.Clamp(Size.Y - baseY, Size.Y * 0.02f, Size.Y * 0.65f);
        }

        /// <summary>本列从判定线到屏幕边缘的滚动距离。</summary>
        private float ScrollDistanceFor(int column)
            => IsUp(column) ? Mathf.Max(1, Size.Y - JudgeYFor(column)) : Mathf.Max(1, JudgeYFor(column));

        private float PixelsPerMsFor(int column)
            => ScrollDistanceFor(column) / Mathf.Max(1f, (float)_game.EffectiveScrollMs);

        /// <summary>
        /// 缓存的每列几何：左边界与宽度。列布局只依赖画布尺寸、键数与皮肤，
        /// 不需要每帧重算（原来每次调用都会分配数组并多次求和）。
        /// </summary>
        private float[] _colLeft = Array.Empty<float>();
        private float[] _colWidth = Array.Empty<float>();
        private Vector2 _layoutCacheSize = Vector2.Zero;
        private int _layoutCacheKeys = -1;
        private ulong _layoutCacheSkin;
        /// <summary>缓存时使用的轨宽缩放（轨宽 Mod 会逐帧改变它）。</summary>
        private float _layoutCacheScale = 1f;

        // 每帧绘制参数缓存：判定线 Y、每毫秒像素、上/下隐高度、滚动方向、列色。
        // 之前每个音符都会重复算一遍 JudgeYFor / PixelsPerMsFor / CurrentSvMultiplier。
        private float[] _drawJudgeY = Array.Empty<float>();
        private float[] _drawPxPerMs = Array.Empty<float>();
        private float[] _drawCoverDist = Array.Empty<float>();
        private float[] _drawHideTop = Array.Empty<float>();
        private float[] _drawHideBottom = Array.Empty<float>();
        private bool[] _drawUp = Array.Empty<bool>();
        private Color[] _drawColumnColors = Array.Empty<Color>();
        private float _drawModScroll = 1f;
        private string _laneLightColorHex = "";
        private Color _laneLightColor = Colors.White;

        /// <summary>轨道区（所有列）的左边界与总宽度。</summary>
        private float _tracksLeft;
        private float _tracksWidth;

        private void EnsureLayout()
        {
            ulong skinId = _game._skin == null ? 0UL : (ulong)_game._skin.Skin.Id.GetHashCode();

            if (_colLeft.Length == _game._keyCount
                && _layoutCacheSize == Size
                && _layoutCacheKeys == _game._keyCount
                && _layoutCacheSkin == skinId
                && Mathf.IsEqualApprox(_layoutCacheScale, _game._playfieldScale))
            {
                return;
            }

            _layoutCacheSize = Size;
            _layoutCacheKeys = _game._keyCount;
            _layoutCacheSkin = skinId;
            _layoutCacheScale = _game._playfieldScale;

            int keys = _game._keyCount;
            _colLeft = new float[keys];
            _colWidth = new float[keys];

            var skin = _game._skin;
            bool useOsuLayout = skin is { HasKeyModeConfig: true };

            if (!useOsuLayout)
            {
                // 无皮肤：等分轨道区
                float lane = PlayWidth / keys;
                for (int i = 0; i < keys; i++)
                {
                    _colLeft[i] = PlayLeft + i * lane;
                    _colWidth[i] = lane;
                }
                _tracksLeft = PlayLeft;
                _tracksWidth = PlayWidth;
                ApplyPlayfieldScale(_game._playfieldScale);
                return;
            }

            // osu 布局：列宽来自皮肤，按 480 高度坐标系等比缩放到画布。
            // 缩放必须用整块画布高度（固定），不能用 JudgeY——HitPosition 只决定判定线在哪，
            // 不会改变轨道宽度/音符大小（lazer 的 HitPosition 是 HitPositionPaddedContainer 的 padding）。
            float scale = SkinScale();

            // osu 的 playfield 是 640x480，ColumnStart 是 480 高坐标系里的 X，
            // 直接按 scale 放大即可；轨道总宽同样放大。
            float startLogical = skin!.Config.ColumnStart > 0
                ? skin.Config.ColumnStart
                : (640f - skin.TotalColumnWidth()) * 0.5f;

            _tracksLeft = startLogical * scale;
            _tracksWidth = skin.TotalColumnWidth() * scale;

            float cursor = _tracksLeft;
            for (int i = 0; i < keys; i++)
            {
                _colLeft[i] = cursor;
                _colWidth[i] = skin.ColumnWidth(i) * scale * _game._tuning.ColumnWidthScale;
                cursor += _colWidth[i] + skin.ColumnSpacing(i) * scale * _game._tuning.ColumnSpacingScale;
            }

            // 轨道整体在画面里居中（osu 的 ColumnStart 是相对 playfield 的位置，
            // 这里不照搬绝对坐标，只保留相对布局，避免不同分辨率下偏移）
            float offset = (Size.X - _tracksWidth) * 0.5f - _tracksLeft;
            _tracksLeft += offset;
            for (int i = 0; i < keys; i++) _colLeft[i] += offset;

            ApplyPlayfieldScale(_game._playfieldScale);
        }

        /// <summary>
        /// 以轨道区中心为原点，把每列的左右边界与宽度按 <paramref name="scale"/> 横向缩放。
        /// scale = 1 时无变化；&lt;1 变窄，&gt;1 变宽。列中心同步向中心收拢/外扩。
        /// </summary>
        private void ApplyPlayfieldScale(float scale)
        {
            if (Mathf.Abs(scale - 1f) < 0.0005f) return;

            float cx = _tracksLeft + _tracksWidth * 0.5f;
            for (int i = 0; i < _colLeft.Length; i++)
            {
                _colLeft[i] = cx + (_colLeft[i] - cx) * scale;
                _colWidth[i] *= scale;
            }
            _tracksWidth *= scale;
            _tracksLeft = cx - _tracksWidth * 0.5f;
        }

        /// <summary>第 c 列的左边界（相对画布）。</summary>
        private float ColumnLeft(int column)
        {
            EnsureLayout();
            return column >= 0 && column < _colLeft.Length ? _colLeft[column] : PlayLeft;
        }

        /// <summary>第 c 列的宽度。</summary>
        private float ColumnWidth(int column)
        {
            EnsureLayout();
            return column >= 0 && column < _colWidth.Length
                ? _colWidth[column]
                : PlayWidth / Math.Max(1, _game._keyCount);
        }

        /// <summary>轨道区水平中心（画布坐标），判定图与组合数用它对齐。</summary>
        public float TrackCenterX()
        {
            EnsureLayout();
            return _tracksLeft + _tracksWidth * 0.5f;
        }

        /// <summary>判定线的 Y 坐标（画布坐标）。</summary>
        public float JudgeLineY() => JudgeY;

        /// <summary>轨道区矩形（画布坐标，含轨宽 Mod 缩放后的实际宽度）。</summary>
        public Rect2 TracksRect()
        {
            EnsureLayout();
            return new Rect2(_tracksLeft, 0f, _tracksWidth, Size.Y);
        }

        /// <summary>皮肤逻辑尺寸到实际像素的缩放。osu 的数值基于 480 高的 playfield，
        /// 按画布高度 / 480 整体等比缩放；与 HitPosition 无关（判定线位置不缩放任何皮肤元素）。
        /// </summary>
        private float SkinScale() => Size.Y / ManiaSkinAssets.LogicalHeight;

        public int ColumnAt(Vector2 position)
        {
            EnsureLayout();
            // 斜轨是渲染期的顶点错切；点击命中要用逆变换换算回未倾斜坐标
            float sx = position.X - _game._slantSlope * (position.Y - Size.Y * 0.5f);
            // 用实际轨道区范围（轨宽 Mod 后与原始 PlayWidth 可能不同）
            if (sx < _tracksLeft || sx >= _tracksLeft + _tracksWidth) return -1;

            for (int c = 0; c < _colLeft.Length; c++)
            {
                if (sx >= _colLeft[c] && sx < _colLeft[c] + _colWidth[c]) return c;
            }

            return _game._keyCount - 1;
        }

        private float NoteY(double time, int column)
        {
            // 视觉 Mod 的滚动倍率、判定线 Y、每毫秒像素都由 _Draw 每帧缓存一次
            float judge = _drawJudgeY[column];
            float delta = (float)(_game.VisualScrollDistance(_game._visualSongTime, time))
                          * _drawPxPerMs[column] * _drawModScroll;
            return _drawUp[column] ? judge + delta : judge - delta;
        }

        // ---------- 上隐 / 下隐（视觉设置，属于皮肤微调） ----------

        /// <summary>渐变带高度占黑块高度的比例（约 45%，贴着黑块边缘往可见区延伸）。</summary>
        private const float CoverFadeRatio = 0.45f;

        /// <summary>遮挡块颜色（接近纯黑）。</summary>
        private static readonly Color CoverColor = new(0.02f, 0.03f, 0.05f, 0.94f);

        /// <summary>当前 SV 倍率（用于「跟随 SV」的隐藏高度）。</summary>
        private float CurrentSvMultiplier()
            => (float)Math.Clamp(_game.VisualScrollMultiplier(_game._visualSongTime), 0.05, 20.0);

        /// <summary>
        /// 上隐（进入侧）黑块高度：下滚挡住屏幕顶部，上滚挡住屏幕底部。
        /// </summary>
        private float HideTopPx(float travel) => HideTopPx(travel, CurrentSvMultiplier());

        private float HideTopPx(float travel, float svMultiplier)
        {
            var tuning = _game._tuning;
            if (!tuning.SuddenEnabled) return 0;

            travel = Math.Max(1f, travel);
            float ratio = Math.Clamp(tuning.SuddenHeight, 0f, 0.95f);
            float height = travel * ratio;
            if (tuning.SuddenFollowSv) height *= svMultiplier;
            return Math.Clamp(height, 0, travel * 0.95f);
        }

        /// <summary>
        /// 下隐（出口端）黑块高度：与上隐镜像——上隐顶边贴屏幕顶往下盖，
        /// 下隐底边贴屏幕底往上盖（下滚），会盖过判定线附近的区域。
        /// </summary>
        private float HideBottomPx() => HideBottomPx(CurrentSvMultiplier());

        private float HideBottomPx(float svMultiplier)
        {
            var tuning = _game._tuning;
            if (!tuning.HiddenEnabled) return 0;

            float ratio = Math.Clamp(tuning.HiddenHeight, 0f, 0.95f);
            float height = Size.Y * ratio;
            if (tuning.HiddenFollowSv) height *= svMultiplier;
            return height;
        }

        /// <summary>
        /// 绘制单条轨道的遮挡区域：
        /// - 黑块始终是纯色实体：上隐顶边贴屏幕顶往下盖（进入侧），
        ///   下隐底边贴屏幕底往上盖（出口端，会盖过判定线附近）；
        /// - 渐变形式：在黑块靠可见区的一侧再画一条渐变带（高度 = 黑块 × 45%），
        ///   音符经过渐变带时被逐渐盖暗，没入黑块后完全消失。
        /// </summary>
        private void DrawCover(int column, float x, float w, float judgeY, float hideTop, float hideBottom, bool up)
        {
            if (hideTop <= 0.5f && hideBottom <= 0.5f) return;

            var tuning = _game._tuning;
            float left = x - 4;
            float width = w + 8;

            // 上隐：进入侧。下滚黑块在屏幕顶部，上滚在屏幕底部。
            if (hideTop > 0.5f)
            {
                float blockTop = up ? Size.Y - hideTop : 0;
                DrawRect(new Rect2(left, blockTop, width, hideTop), CoverColor);

                if (tuning.SuddenGradient)
                {
                    // 渐变带贴在黑块靠屏幕中心的一侧（音符来的方向）
                    float fade = hideTop * CoverFadeRatio;
                    float bandTop = up ? blockTop - fade : hideTop;
                    DrawFadeBand(left, width, bandTop, fade, solidAtTop: !up);
                }
                else
                {
                    float edgeY = up ? blockTop : hideTop - 2;
                    DrawRect(new Rect2(left, edgeY, width, 2), new Color(1, 1, 1, 0.10f));
                }
            }

            // 下隐：出口端。下滚黑块贴屏幕底往上盖，上滚贴屏幕顶往下盖。
            if (hideBottom > 0.5f)
            {
                float blockTop = up ? 0 : Size.Y - hideBottom;
                DrawRect(new Rect2(left, blockTop, width, hideBottom), CoverColor);

                if (tuning.HiddenGradient)
                {
                    // 渐变带贴在黑块靠屏幕中心的一侧（判定线附近）
                    float fade = hideBottom * CoverFadeRatio;
                    float bandTop = up ? hideBottom : blockTop - fade;
                    DrawFadeBand(left, width, bandTop, fade, solidAtTop: up);
                }
                else
                {
                    float edgeY = up ? hideBottom - 2 : blockTop;
                    DrawRect(new Rect2(left, edgeY, width, 2), new Color(1, 1, 1, 0.10f));
                }
            }
        }

        /// <summary>画一条渐变带：贴黑块的一端最暗（0.94），往另一端平方衰减到全透明。</summary>
        private void DrawFadeBand(float left, float width, float top, float height, bool solidAtTop)
        {
            if (height <= 0.5f) return;

            const int bands = 24;
            float bandH = height / bands;
            for (int i = 0; i < bands; i++)
            {
                float t = (i + 0.5f) / bands;    // 0 = 带顶，1 = 带底
                float a = 0.94f * (solidAtTop ? 1f - t : t);
                a *= a;                          // 平方曲线：贴黑块处变化更陡，接近图示效果
                DrawRect(new Rect2(left, top + i * bandH, width, bandH + 0.6f),
                    CoverColor with { A = a });
            }
        }

        /// <summary>列颜色：优先用玩家自定义配色（ColumnColors），否则内置调色板。</summary>
        private Color ColumnColor(int column)
        {
            if (_drawColumnColors.Length != _game._keyCount) RefreshColumnColors();
            return column >= 0 && column < _drawColumnColors.Length
                ? _drawColumnColors[column]
                : ColumnColors.Get(_game._keyCount, column);
        }

        private void RefreshColumnColors()
        {
            int n = _game._keyCount;
            _drawColumnColors = new Color[n];
            for (int i = 0; i < n; i++) _drawColumnColors[i] = ColumnColors.Get(n, i);
        }

        public override void _Draw()
        {
            // 整条绘制路径都不创建 StyleBox：new StyleBoxFlat 实测约 3µs/个，
            // 每帧几十个就吃掉毫秒级预算，用 DrawRect 拼出同样的观感更快。
            EnsureLayout();

            // 斜轨：更新顶点错切参数（以屏幕中心为错切中心）
            if (_slantMat != null)
            {
                _slantMat.SetShaderParameter("u_slant", _game._slantSlope);
                _slantMat.SetShaderParameter("u_pivot_y", Size.Y * 0.5f);
            }

            int keys = _game._keyCount;
            var skin = _game._skin;

            // 每帧只算一次所有列的几何/遮罩参数，音符循环里直接查表。
            if (_drawJudgeY.Length != keys)
            {
                _drawJudgeY = new float[keys];
                _drawPxPerMs = new float[keys];
                _drawCoverDist = new float[keys];
                _drawHideTop = new float[keys];
                _drawHideBottom = new float[keys];
                _drawUp = new bool[keys];
            }
            if (_drawColumnColors.Length != keys) RefreshColumnColors();

            _drawModScroll = _game._constantSpeed
                ? 1f
                : (float)_game._mods.ScrollSpeedMultiplier(_game._visualSongTime);
            if (_drawModScroll <= 0.001f) _drawModScroll = 1f;
            float svMultiplier = CurrentSvMultiplier();
            for (int c = 0; c < keys; c++)
            {
                bool up = IsUp(c);
                float laneJudge = JudgeYFor(c);
                float coverDist = up ? Mathf.Max(1f, Size.Y - laneJudge) : Mathf.Max(1f, laneJudge);
                _drawUp[c] = up;
                _drawJudgeY[c] = laneJudge;
                _drawCoverDist[c] = coverDist;
                _drawPxPerMs[c] = coverDist / Mathf.Max(1f, (float)_game.EffectiveScrollMs);
                _drawHideTop[c] = HideTopPx(coverDist, svMultiplier);
                _drawHideBottom[c] = HideBottomPx(svMultiplier);
            }

            // 有 osu 皮肤时的极简布局：不放额外背板（stage 条在轨道之后画，避免被列底色盖住）
            if (skin is not { HasKeyModeConfig: true })
            {
                // 背板跟随实际轨道区（轨宽 Mod 缩放后同步变宽/变窄）
                float playLeft = _tracksLeft;
                float playWidth = _tracksWidth;
                DrawRect(new Rect2(playLeft - 8, 0, playWidth + 16, Size.Y),
                    new Color(0.02f, 0.03f, 0.05f, 0.78f));
            }

            for (int c = 0; c < keys; c++)
            {
                float x = _colLeft[c];
                float w = _colWidth[c];
                bool held = _game.IsColumnHeld(c);
                bool up = _drawUp[c];
                float laneJudge = _drawJudgeY[c];

                DrawLane(c, x, w, laneJudge, up, held);
                DrawKeyArea(c, x, w, laneJudge, up, held);
            }

            if (skin is { HasKeyModeConfig: true })
                DrawSkinStages(skin);

            // 判定线：逐轨绘制，向上滚动的轨道判定线在上方。
            bool drawJudgeLine = skin is not { HasKeyModeConfig: true } || skin.Config.JudgementLine
                                 || (skin is { HasKeyModeConfig: true }
                                     && skin.GetElementUse("mania-stage-hint") == SkinElementUse.GameDefault);
            if (drawJudgeLine)
            {
                for (int c = 0; c < keys; c++)
                {
                    float laneJudge = _drawJudgeY[c];
                    DrawRect(new Rect2(_colLeft[c], laneJudge - 2, _colWidth[c], 4), new Color(1, 1, 1, 0.85f));
                    DrawRect(new Rect2(_colLeft[c], laneJudge - 8, _colWidth[c], 16), new Color(1, 1, 1, 0.06f));
                }
            }

            // mania-stage-light：按下键时该列亮起的光（画在判定线之上、音符之下）
            if (skin is { HasKeyModeConfig: true })
                DrawColumnLights(skin);

            // 闪电白闪：先盖住轨道区，再把音符画成纯黑，形成高对比便于读谱
            float flash = _game._lightningFlash;
            if (flash > 0.001f)
                DrawRect(new Rect2(Vector2.Zero, Size),
                    new Color(1f, 1f, 1f, Mathf.Clamp(flash, 0f, 1f) * 0.95f));

            // 音符
            var tuning = _game._tuning;
            var visual = _game._visual;
            for (int i = 0; i < visual.Count; i++)
            {
                var note = visual[i];
                int c = Mathf.Clamp(note.Data.Column, 0, keys - 1);
                if (skin is { HasKeyModeConfig: true }
                    && skin.IsElementOff($"mania-note{ManiaSkinConfig.DefaultColumnIndex(keys, c)}"))
                    continue;
                float x = _colLeft[c];
                float w = _colWidth[c];
                bool up = _drawUp[c];
                float laneJudge = _drawJudgeY[c];
                float coverDist = _drawCoverDist[c];

                float hideTop = _drawHideTop[c];
                float hideBottom = _drawHideBottom[c];

                // 音符裁到黑块边缘：黑块区域内的部分直接裁掉（防残影），
                // 渐变带内的部分保持原样，交给画在音符之后的遮罩带盖出渐隐效果
                float clipTop;
                float clipBottom;
                if (up)
                {
                    // 上滚：下隐黑块贴屏幕顶 [0, hideBottom]，上隐黑块贴屏幕底
                    clipTop = hideBottom > 0.5f ? hideBottom : -10000f;
                    clipBottom = hideTop > 0.5f ? Size.Y - hideTop : Size.Y + 10000f;
                }
                else
                {
                    // 下滚：上隐黑块贴屏幕顶 [0, hideTop]，下隐黑块贴屏幕底往上盖
                    clipTop = hideTop > 0.5f ? hideTop : -10000f;
                    clipBottom = hideBottom > 0.5f ? Size.Y - hideBottom : Size.Y + 10000f;
                }

                float y = NoteY(note.Data.Time, c);

                if (note.Data.IsHold)
                {
                    float tailY = NoteY(note.Data.EndTime, c);

                    // 皮肤微调：把尾巴往回缩（单位是列宽比例），负值则加长
                    float trim = w * _game._tuning.HoldTrim;
                    tailY += up ? -trim : trim;

                    // 断面身状态：整根长条按皮肤里的「断身变色程度」变暗（0 = 不变色）
                    float baseAlpha = note.Missed ? 0.35f : 1f;
                    if (note.Broken)
                        baseAlpha *= 1f - Mathf.Clamp(_game._tuning.BrokenBodyFade, 0f, 1f);
                    float headAlpha = baseAlpha;
                    float bodyAlpha = baseAlpha;

                    // 高级：长条头尾不同色（面头=头时刻颜色，面尾=尾时刻颜色，面身渐变）
                    bool holdGrad = _game.ColorFxHoldGradient && !NoteBlack;
                    Color headTint = default, tailTint = default;
                    if (holdGrad)
                    {
                        headTint = _game.ColorFxColorAt(note.Data.Time, c);
                        tailTint = _game.ColorFxColorAt(note.Data.EndTime, c);
                    }

                    // 缩尾 / 极短面条：面尾越过面头贴图的边缘（面条缩得比一颗音符还短）。
                    // 默认关闭时仍绘制面身与面尾，由后绘制的面头盖住重叠部分，只露出一小截面尾；
                    // 开启「短面自动消除面尾」后才不绘制面身与面尾，只保留面头。
                    // 短面判断用实际绘制出来的面头高度，而不是谱面时值比例。
                    var headTexture = skin?.NoteHead[c] ?? skin?.Note[c];
                    float headHeight = _noteHeightRef;
                    if (headTexture is { DisplayWidth: > 0.001f })
                        headHeight = headTexture.DisplayHeight * _noteHeightRef / headTexture.DisplayWidth;

                    // 极端缩尾会让面尾越过面头到另一侧：正常面条的面身/面尾不应该出现在
                    // 面头外侧，直接不绘制这部分，只保留面头（超短面常见）。
                    bool tailCrossedHead = up ? tailY <= y : tailY >= y;
                    bool tailSwallowed = tailCrossedHead
                        || (_game._tuning.HideShortHoldTail
                            && (up
                                ? tailY <= y + headHeight * 0.5f
                                : tailY >= y - headHeight * 0.5f));

                    if (!tailSwallowed)
                    {
                        float bodyTop = Math.Min(y, tailY);
                        float bodyBottom = Math.Max(y, tailY);
                        // 按住中：面身画到判定线为止（按压的部分沉入判定线）；
                        // 结算完毕后整根保留，按消失方式滚动离场
                        if (note.Hit && note.Holding && !note.JudgeDone)
                        {
                            if (up) bodyTop = Math.Max(bodyTop, laneJudge);
                            else bodyBottom = Math.Min(bodyBottom, laneJudge);
                        }

                        float drawTop = Math.Max(bodyTop, clipTop);
                        float drawBottom = Math.Min(bodyBottom, clipBottom);

                        if (drawBottom > drawTop && bodyAlpha > 0.01f)
                        {
                            if (holdGrad)
                            {
                                const int bands = 24;
                                float span = tailY - y;
                                float bandH = (drawBottom - drawTop) / bands;
                                for (int bi = 0; bi < bands; bi++)
                                {
                                    float y0 = drawTop + bi * bandH;
                                    float tp = Math.Abs(span) < 0.001f ? 0f : Mathf.Clamp((y0 - y) / span, 0f, 1f);
                                    var col = headTint.Lerp(tailTint, tp) with { A = bodyAlpha };
                                    DrawRect(new Rect2(x + w * 0.18f, y0, w * 0.64f, bandH + 0.6f), col);
                                }
                            }
                            else
                            {
                                var body = skin?.NoteBody[c] ?? skin?.Note[c];
                                if (body != null)
                                {
                                    // 平铺型皮肤（NoteBodyStyle 2/3/4，或版本 ≥2.5）走「面尾缩短」路径。
                                    // EZ2La NZ LN 这类皮肤用透明面尾 + 超长圆头面身图模拟削面效果：
                                    // 面尾透明时，长条体本身要替代面尾渲染，并在长度不够时用底部单行补面身。
                                    bool shrink = skin?.BodyShouldRepeat ?? false;
                                    bool transparentTail = skin?.NoteTail[c] is { IsFullyTransparent: true };
                                    DrawSkinBody(body, new Rect2(x, drawTop, w, drawBottom - drawTop),
                                        bodyAlpha, shrink, transparentTail);
                                }
                                else
                                {
                                    DrawRect(new Rect2(x + w * 0.18f, drawTop, w * 0.64f, drawBottom - drawTop),
                                        NoteColor(c, bodyAlpha));
                                }
                            }
                        }

                        if (tailY >= clipTop && tailY <= clipBottom)
                        {
                            float tailAlpha = baseAlpha;
                            if (tailAlpha > 0.01f)
                            {
                                var tail = skin?.NoteTail[c];
                                if (tail != null)
                                    DrawSkinTail(tail, c, x, w, tailY, tailAlpha, holdGrad ? tailTint : (Color?)null);
                                else
                                    DrawRect(new Rect2(x, tailY - 4, w, 8),
                                        holdGrad ? tailTint with { A = tailAlpha } : NoteColor(c, tailAlpha));
                            }
                        }
                    }

                    if (!note.Hit && !note.Missed && y >= clipTop && y <= clipBottom && headAlpha > 0.01f)
                    {
                        if (headTexture != null) DrawSkinNote(headTexture, c, x, w, y, headAlpha, holdGrad ? headTint : (Color?)null);
                        else DrawFallbackNote(c, x, w, y, headAlpha, holdGrad ? headTint : (Color?)null);
                    }
                }
                else if (!note.Missed && y >= clipTop && y <= clipBottom)
                {
                    var tex = skin?.Note[c];
                    if (tex != null) DrawSkinNote(tex, c, x, w, y, 1f);
                    else DrawFallbackNote(c, x, w, y, 1f);
                }
            }

            // 皮肤打击光：LightingL（长条按住光）与 LightingN（命中光）
            if (skin is { HasKeyModeConfig: true })
            {
                DrawHoldNoteLights(skin);
                DrawHitLights(skin);
            }

            // 上隐 / 下隐遮挡：画在音符之后，保证偶发穿帮的音符也被盖住
            // （闪电白闪时跳过，否则暗色遮挡会破坏整屏白与黑音符的对比）
            if (_game._lightningFlash <= 0.001f)
            {
                for (int c = 0; c < keys; c++)
                {
                    DrawCover(c, _colLeft[c], _colWidth[c], _drawJudgeY[c],
                        _drawHideTop[c], _drawHideBottom[c], _drawUp[c]);
                }
            }

            // 按键提示文字（缓存字符串，避免每帧调用 OS.GetKeycodeString）
            var font = GetThemeDefaultFont();
            if (font != null && _keyLabels != null)
            {
                for (int c = 0; c < keys && c < _keyLabels.Length; c++)
                {
                    string text = _keyLabels[c];
                    if (text.Length == 0) continue;
                    float laneJudge = _drawUp[c]
                        ? Mathf.Max(18, _drawJudgeY[c] - 96)
                        : _drawJudgeY[c] + 96;
                    DrawString(font, new Vector2(_colLeft[c], laneJudge), text,
                        HorizontalAlignment.Center, _colWidth[c], 16, new Color(1, 1, 1, 0.75f));
                }
            }
        }

        /// <summary>按键名缓存，键位改动时重建。</summary>
        private string[]? _keyLabels;
        private ulong _keyLabelsStamp;

        /// <summary>由 PlayScreen 在键位变化后调用。</summary>
        public void RefreshKeyLabels()
        {
            _keyLabels = new string[_game._keys.Length];
            for (int i = 0; i < _game._keys.Length; i++)
                _keyLabels[i] = OS.GetKeycodeString(_game._keys[i]);
            _keyLabelsStamp++;
            QueueRedraw();
        }

        /// <summary>
        /// 轨道底色。有 osu 皮肤时按 skin.ini 的 ColourN 填纯色（保留其中的透明度），
        /// 玩家没放轨道背景图就是这个效果；按下时叠一层 ColourLightN 的微光。
        /// </summary>
        private void DrawLane(int column, float x, float w, float judgeY, bool up, bool held)
        {
            var skin = _game._skin;
            float laneTop = up ? judgeY - 40 : 0;
            float laneHeight = up ? Size.Y - laneTop : judgeY + 40;

            if (skin is { HasKeyModeConfig: true })
            {
                // ColourN 自带 alpha，直接照搬，不再自己编透明度
                var bg = skin.ColumnBackground(column);
                DrawRect(new Rect2(x, laneTop, w, laneHeight), bg);

                DrawLaneGlow(column, x, w, judgeY, up, held);

                return;
            }

            var baseColor = ColumnColor(column);
            // 轨道底色保持稳定，不再随按键整条变亮（按键反馈交给下方渐变光效）
            var fill = baseColor with { A = 0.07f };
            var edge = baseColor with { A = held ? 0.85f : 0.3f };

            DrawRect(new Rect2(x + 1, laneTop, w - 2, laneHeight), fill);
            DrawRect(new Rect2(x + 1, laneTop, 1, laneHeight), edge);
            DrawRect(new Rect2(x + w - 2, laneTop, 1, laneHeight), edge);

            DrawLaneGlow(column, x, w, judgeY, up, held);
        }

        /// <summary>
        /// 按下时的轨道光效：从判定线向接近侧渐隐的一段渐变，而不是整条轨道一起闪。
        /// 高度 / 透明度 / 颜色都可以在皮肤编辑器里调。
        /// </summary>
        private void DrawLaneGlow(int column, float x, float w, float judgeY, bool up, bool held)
        {
            if (!held) return;
            if (_game._skin is { HasKeyModeConfig: true } glowSkin && glowSkin.IsElementOff("mania-stage-light"))
                return;

            var tuning = _game._tuning;
            var lightSource = tuning.EffectiveLaneLightColorSource;
            if (lightSource == LaneLightColorSource.Off) return;
            float distance = up ? Mathf.Max(1, Size.Y - judgeY) : judgeY;
            float height = distance * Mathf.Clamp(tuning.LaneLightHeight, 0.02f, 0.8f);
            if (height < 1) return;

            float alpha = Mathf.Clamp(tuning.LaneLightOpacity, 0f, 1f);
            if (alpha <= 0.001f) return;

            Color color;
            if (lightSource == LaneLightColorSource.Custom && tuning.LaneLightColor.Length >= 6)
            {
                if (!string.Equals(_laneLightColorHex, tuning.LaneLightColor, StringComparison.Ordinal))
                {
                    _laneLightColorHex = tuning.LaneLightColor;
                    _laneLightColor = new Color(tuning.LaneLightColor);
                }
                color = _laneLightColor;
            }
            else
            {
                var skin = _game._skin;
                color = skin is { HasKeyModeConfig: true } ? skin.ColumnLight(column) : ColumnColor(column);
            }

            // 用若干横条拼出渐隐的渐变，避免每帧创建 StyleBox
            const int bands = 14;
            float bandH = height / bands;
            for (int i = 0; i < bands; i++)
            {
                float t = i / (float)bands;          // 0 = 靠近判定线
                float a = alpha * (1f - t) * (1f - t);
                float y = up ? judgeY + bandH * i : judgeY - bandH * (i + 1);
                DrawRect(new Rect2(x, y, w, bandH + 0.6f), color with { A = a });
            }

            // 判定线处一条更亮的窄边，强调按键位置
            DrawRect(new Rect2(x, judgeY - 2, w, 2), color with { A = alpha * 0.85f });
        }

        /// <summary>
        /// 左右两条 mania-stage 装饰条。osu 里这两张图是纵向拉伸到整个 stage 高度、
        /// 横向保持原始像素宽度的，不能等比放大，否则会把轨道挤走。
        /// </summary>
        private void DrawSkinStages(ManiaSkinAssets skin)
        {
            float judgeY = JudgeY;
            float height = Size.Y;

            if (skin.StageLeft != null && skin.UsesSkinElement("mania-stage-left"))
            {
                float w = skin.StageLeft.DisplayWidth;
                DrawTextureRect(skin.StageLeft.Texture,
                    new Rect2(_tracksLeft - w, 0, w, height), false);
            }

            if (skin.StageRight != null && skin.UsesSkinElement("mania-stage-right"))
            {
                float w = skin.StageRight.DisplayWidth;
                DrawTextureRect(skin.StageRight.Texture,
                    new Rect2(_tracksLeft + _tracksWidth, 0, w, height), false);
            }

            // stage-hint：判定线上那条横条，宽度铺满轨道
            if (skin.StageHint != null && skin.UsesSkinElement("mania-stage-hint"))
            {
                // 横向铺满轨道（键数不同只横向拉伸）；高度要乘皮肤缩放，否则会被压成细线
                float h = skin.StageHint.DisplayHeight * SkinScale();
                DrawTextureRect(skin.StageHint.Texture,
                    new Rect2(_tracksLeft, judgeY - h * 0.5f, _tracksWidth, h), false);
            }
        }

        // ---------- 皮肤光效 ----------

        // mania-stage-light 按列的淡入/淡出状态（osu: 按下即亮，松手 250ms 淡出并纵向压到 0）。
        private float[] _columnLightAlpha = Array.Empty<float>();
        private float[] _columnLightScale = Array.Empty<float>();
        private double[] _columnLightReleaseAt = Array.Empty<double>();
        private bool[] _columnLightWasHeld = Array.Empty<bool>();

        /// <summary>mania-stage-light：按下键时该列亮起的光（底边在 LightPosition，宽度铺满列）。</summary>
        private void DrawColumnLights(ManiaSkinAssets skin)
        {
            if (!skin.UsesSkinElement("mania-stage-light")) return;
            var animation = skin.StageLight;
            if (animation == null) return;

            int keys = _game._keyCount;
            if (_columnLightAlpha.Length != keys)
            {
                _columnLightAlpha = new float[keys];
                _columnLightScale = new float[keys];
                _columnLightReleaseAt = new double[keys];
                _columnLightWasHeld = new bool[keys];
                for (int i = 0; i < keys; i++) _columnLightReleaseAt[i] = -1;
            }

            double now = _game._songTime;
            float scale = SkinScale();
            float bottom = skin.Config.LightPosition * Size.Y / ManiaSkinAssets.LogicalHeight;

            for (int c = 0; c < keys; c++)
            {
                bool held = _game.IsColumnHeld(c);
                if (held)
                {
                    _columnLightAlpha[c] = 1f;
                    _columnLightScale[c] = 1f;
                    _columnLightReleaseAt[c] = -1;
                }
                else if (_columnLightWasHeld[c])
                {
                    _columnLightReleaseAt[c] = now;
                }
                _columnLightWasHeld[c] = held;

                if (!held && _columnLightReleaseAt[c] >= 0)
                {
                    double t = (now - _columnLightReleaseAt[c]) / 250.0;
                    if (t >= 1)
                    {
                        _columnLightAlpha[c] = 0;
                        _columnLightScale[c] = 0;
                        _columnLightReleaseAt[c] = -1;
                    }
                    else
                    {
                        _columnLightAlpha[c] = (float)(1 - t);
                        _columnLightScale[c] = (float)(1 - t);
                    }
                }

                if (_columnLightAlpha[c] <= 0.001f) continue;

                var frame = animation.FrameAt(now);
                float w = _colWidth[c];
                float h = frame.DisplayHeight * scale * _columnLightScale[c];
                var color = skin.ColumnLight(c);
                if (color.A <= 0.001f) color = color with { A = 1f };
                color = color with { A = color.A * _columnLightAlpha[c] };
                DrawTextureRect(frame.Texture, new Rect2(_colLeft[c], bottom - h, w, h), false, color);
            }
        }

        /// <summary>LightingL：长条按住时出现在判定线中心的长条光（osu LegacyBodyPiece）。</summary>
        private void DrawHoldNoteLights(ManiaSkinAssets skin)
        {
            if (!skin.UsesSkinElement("lightingL")) return;
            var animation = skin.HoldNoteLightImage;
            if (animation == null) return;

            float scale = SkinScale();
            foreach (var note in _game._visual)
            {
                if (!note.Holding || note.JudgeDone) continue;
                int c = note.Data.Column;
                if (c < 0 || c >= _game._keyCount) continue;

                double age = _game._songTime - note.HeadHitTime;
                if (age < 0) age = 0;
                float alpha = Mathf.Clamp((float)(age / 80.0), 0f, 1f);
                if (alpha <= 0.001f) continue;

                var frame = animation.FrameAt(age);
                float s = scale * skin.HoldNoteLightScale(c);
                float dw = frame.DisplayWidth * s;
                float dh = frame.DisplayHeight * s;
                float cx = _colLeft[c] + _colWidth[c] * 0.5f;
                float cy = _drawJudgeY[c];
                DrawTextureRect(frame.Texture,
                    new Rect2(cx - dw * 0.5f, cy - dh * 0.5f, dw, dh), false, new Color(1f, 1f, 1f, alpha));
            }
        }

        /// <summary>LightingN：命中时在判定线中心爆开的打击光（osu LegacyHitExplosion，80ms 淡入 + 120ms 淡出）。</summary>
        private void DrawHitLights(ManiaSkinAssets skin)
        {
            if (!skin.UsesSkinElement("lightingN")) return;
            var animation = skin.ExplosionImage;
            if (animation == null || _game._hitLights.Count == 0) return;

            float scale = SkinScale();
            foreach (var fx in _game._hitLights)
            {
                double age = _game._songTime - fx.StartTime;
                if (age < 0 || age >= 200) continue;

                float alpha = age < 80
                    ? (float)(age / 80.0)
                    : (float)(1.0 - (age - 80.0) / 120.0);
                if (alpha <= 0.001f) continue;

                int c = fx.Column;
                if (c < 0 || c >= _game._keyCount) continue;

                var frame = animation.FrameAt(age);
                float s = scale * skin.ExplosionScale(c);
                float dw = frame.DisplayWidth * s;
                float dh = frame.DisplayHeight * s;
                float cx = _colLeft[c] + _colWidth[c] * 0.5f;
                float cy = _drawJudgeY[c];
                DrawTextureRect(frame.Texture,
                    new Rect2(cx - dw * 0.5f, cy - dh * 0.5f, dw, dh), false, new Color(1f, 1f, 1f, alpha));
            }
        }

        /// <summary>闪电白闪时音符是否画成纯黑（高对比便于读谱）。</summary>
        private bool NoteBlack => _game.NoteFlashBlackActive;

        /// <summary>音符基础颜色：变色 Mod（仅 note 范围）启用时用当前变色，否则用列色。</summary>
        private Color BaseNoteColor(int column)
            => _game.ColorFxNotesActive ? _game.ColorFxColorAt(_game._songTime, column) : ColumnColor(column);

        /// <summary>音符填充色：平时是列色/变色，白闪时可切换成纯黑。</summary>
        private Color NoteColor(int column, float alpha)
            => NoteBlack ? new Color(0f, 0f, 0f, Mathf.Clamp(alpha, 0f, 1f))
                         : BaseNoteColor(column) with { A = Mathf.Clamp(alpha, 0f, 1f) };

        /// <summary>皮肤音符贴图的调制色：平时白色（原色）/变色，白闪时黑色（剪影）。</summary>
        private Color NoteTint(float alpha)
        {
            if (NoteBlack) return new Color(0f, 0f, 0f, Mathf.Clamp(alpha, 0f, 1f));
            var tint = _game.ColorFxNotesActive ? _game.ColorFxColor() : Colors.White;
            return tint with { A = Mathf.Clamp(alpha, 0f, 1f) };
        }

        /// <summary>内置音符样式（无皮肤时）：实心块 + 顶部高光。</summary>
        private void DrawFallbackNote(int column, float x, float w, float y, float alpha = 1f, Color? tint = null)
        {
            alpha = Mathf.Clamp(alpha, 0f, 1f);
            var color = tint.HasValue ? tint.Value with { A = alpha } : NoteColor(column, alpha);
            DrawRect(new Rect2(x, y - 8, w, 16), color);
            if (!NoteBlack)
            {
                DrawRect(new Rect2(x, y - 8, w, 3), new Color(1, 1, 1, 0.5f * alpha));
                DrawRect(new Rect2(x, y + 5, w, 3), BaseNoteColor(column) with { A = 0.55f * alpha });
            }
        }

        /// <summary>按键区：有皮肤贴图就画贴图（只横向拉伸，高度保持皮肤比例），否则画内置方块。</summary>
        private void DrawKeyArea(int column, float x, float w, float judgeY, bool up, bool held)
        {
            var skin = _game._skin;
            if (skin is { HasKeyModeConfig: true }
                && skin.IsElementOff($"mania-key{ManiaSkinConfig.DefaultColumnIndex(_game._keyCount, column)}"))
                return;

            var texture = held ? _game._skin?.KeyDown[column] : _game._skin?.KeyUp[column];
            if (texture != null)
            {
                float height = texture.DisplayHeight * SkinScale();
                // mania-key 紧贴判定线（mania-stage-hint 的中心在判定线上，所以从它的下沿起）
                float hintHalf = (_game._skin?.StageHint?.DisplayHeight ?? 0f) * SkinScale() * 0.5f;
                float y = up ? Mathf.Max(2, judgeY - hintHalf - height) : judgeY + hintHalf;
                DrawTextureRect(texture.Texture, new Rect2(x, y, w, height), false);
                return;
            }

            var color = ColumnColor(column);
            float boxY = up ? Mathf.Max(2, judgeY - 52 - 34) : judgeY + 52;
            var box = new Rect2(x + 1, boxY, w - 2, 34);
            DrawRect(box, color with { A = held ? 0.45f : 0.12f });
            // 边框用四条细矩形拼，避免新建 StyleBox
            var edge = color with { A = held ? 1f : 0.4f };
            DrawRect(new Rect2(box.Position, new Vector2(box.Size.X, 1)), edge);
            DrawRect(new Rect2(box.Position + new Vector2(0, box.Size.Y - 1), new Vector2(box.Size.X, 1)), edge);
            DrawRect(new Rect2(box.Position, new Vector2(1, box.Size.Y)), edge);
            DrawRect(new Rect2(box.Position + new Vector2(box.Size.X - 1, 0), new Vector2(1, box.Size.Y)), edge);
        }

        /// <summary>
        /// 画一张皮肤音符：横向铺满列宽，高度 = 纹理高 × (WidthForNoteHeightScale / 纹理宽) × 皮肤缩放。
        /// 与 osu 一致：改列宽只改宽度，改 WidthForNoteHeightScale 才改高度。
        /// </summary>
        private void DrawSkinNote(SkinTexture texture, int column, float x, float w, float centerY, float alpha = 1f, Color? tint = null)
        {
            var skin = _game._skin!;
            // NoteHeightReference() 与 SkinScale() 每帧都会用到，缓存成字段避免重复计算
            float reference = _noteHeightRef;
            float height = texture.DisplayWidth <= 0.001f
                ? reference
                : texture.DisplayHeight * reference / texture.DisplayWidth;

            if (height <= 0.5f) height = 8f;

            var rect = new Rect2(x, centerY - height * 0.5f, w, height);
            var mod = tint.HasValue
                ? tint.Value with { A = Mathf.Clamp(alpha, 0f, 1f) }
                : NoteTint(alpha);
            DrawTextureRect(texture.Texture, rect, false, mod);
        }

        /// <summary>皮肤音符高度参考值，进入界面时算一次。</summary>
        private float _noteHeightRef = 30f;

        /// <summary>
        /// 按皮肤设置的面尾渲染方式绘制面尾。
        /// - 拼接自动对齐（本游戏扩展，非 osu 原生）：自动检测贴图不透明区域，
        ///   把内容底边对齐到尾巴末端，因此皮肤不需要额外添加透明留白；
        /// - osu 原生：整张贴图以尾巴位置为中心绘制，保留贴图自身的透明留白。
        /// </summary>
        private void DrawSkinTail(SkinTexture texture, int column, float x, float w,
            float tailY, float alpha, Color? tint = null)
        {
            float reference = _noteHeightRef;
            float height = texture.DisplayWidth <= 0.001f
                ? reference
                : texture.DisplayHeight * reference / texture.DisplayWidth;

            if (height <= 0.5f) height = 8f;

            float drawTop;
            float drawHeight = height;

            switch (_game._tuning.EffectiveTailRenderMode)
            {
                case HoldTailRenderMode.StitchAuto:
                {
                    // 把纹理里的不透明内容缩放到绘制高度，再按内容边界对齐
                    float opaqueRatio = texture.DisplayHeight <= 0.001f
                        ? 1f
                        : texture.OpaqueHeight / texture.DisplayHeight;
                    if (opaqueRatio <= 0.001f) opaqueRatio = 1f;

                    float opaqueHeight = height * opaqueRatio;
                    float bottomGap = height * (texture.OpaqueBottom / Math.Max(0.001f, texture.DisplayHeight));

                    // 内容底部对齐到尾巴末端（正 offset 让尾巴往外伸）
                    drawTop = tailY - opaqueHeight - bottomGap
                              + _game._tuning.HoldTailOffset;
                    drawHeight = height;
                    break;
                }

                case HoldTailRenderMode.OsuNative:
                default:
                    // osu 原生行为：整张贴图以尾巴位置为中心
                    drawTop = tailY - height * 0.5f;
                    break;
            }

            var rect = new Rect2(x, drawTop, w, drawHeight);
            var mod = tint.HasValue
                ? tint.Value with { A = Mathf.Clamp(alpha, 0f, 1f) }
                : NoteTint(alpha);
            DrawTextureRect(texture.Texture, rect, false, mod);
        }

        /// <summary>由 PlayScreen 在皮肤/布局变化后刷新。</summary>
        public void RefreshSkinMetrics()
        {
            _noteHeightRef = (_game._skin == null ? 30f : _game._skin.NoteHeightReference() * SkinScale())
                            * _game._tuning.NoteHeightScale;
            // 列宽/列距/判定线比例等微调不改变画布尺寸和皮肤 Id，
            // 必须主动让布局缓存失效，否则 HUD/皮肤编辑器里拖动滑条预览不会变。
            _layoutCacheKeys = -1;
            _layoutCacheSize = Vector2.Zero;
            QueueRedraw();
        }

        /// <summary>长条体/尾巴这类需要拉伸的贴图。</summary>
        private void DrawSkinStretched(SkinTexture texture, Rect2 rect, float alpha)
        {
            DrawTextureRect(texture.Texture, rect, false, NoteTint(alpha));
        }

        /// <summary>
        /// 按 osu 的「面尾缩短 / 削面」机制画长条体。
        ///
        /// osu 皮肤用超长图（如 128x40000）实现这个效果：贴图顶部是圆头/锥形收窄段，
        /// 下面是极长的均匀部分。这里按长条实际长度，从源图最顶端（包括透明留白）
        /// 向下取样；源图高度使用裁剪前的原始尺寸，避免超长图裁到 GPU 上限后圆头被放大。
        ///
        /// 若皮肤的面尾本身是透明图（EZ2La NZ LN Hide Score 这类纯削面皮肤），
        /// 长条体图片需要兼任面尾：当所需长度超过已裁切纹理时，顶部保留圆头纹理，
        /// 剩余部分用裁切纹理最底部的单行像素重复铺成「假面身」，避免整张图纵向拉伸。
        /// </summary>
        private void DrawSkinBody(SkinTexture texture, Rect2 rect, float alpha, bool shrinkTail,
            bool transparentTail)
        {
            float texH = texture.PixelHeight;
            float texW = texture.PixelWidth;
            if (texH <= 0.01f || texW <= 0.01f)
            {
                DrawTextureRect(texture.Texture, rect, false, NoteTint(alpha));
                return;
            }

            // 小尺寸图（如 128x8 的纯色面身）直接拉伸铺满，避免取样偏移导致颜色不均
            if (!shrinkTail || texH <= 32f)
            {
                DrawTextureRect(texture.Texture, rect, false, NoteTint(alpha));
                return;
            }

            // 与 osu 的「削面」皮肤机制一致：长条体按参考高度换算，
            // 从源图最顶端的透明像素开始向下取样（长度按实际长条高度占比）。
            // 顶部的透明留白是皮肤设计的一部分，不能跳过；方向本身保持不变。
            // 注意：源图高度使用裁剪前的原始高度，否则超长图裁到 8192 后会把圆头放大。
            float sourceH = Mathf.Max(1f, texture.SourcePixelHeight);
            float ratio = Mathf.Clamp(rect.Size.Y / ManiaSkinAssets.HoldBodyReferenceHeight, 0f, 1f);
            float wantedSourceH = Mathf.Max(1f, sourceH * ratio);

            if (transparentTail && wantedSourceH > texH)
            {
                // 超长面条把裁切后的圆头部分用完后，不能整张图纵向拉伸：
                // 顶部保留原始裁切图（含圆头和透明留白），剩余长度用裁切图最底部
                // 的单行像素重复铺上去，作为「假面身」。
                float topHeight = rect.Size.Y * (texH / wantedSourceH);
                topHeight = Mathf.Clamp(topHeight, 0f, rect.Size.Y);
                if (topHeight > 0.01f)
                {
                    DrawTextureRectRegion(texture.Texture,
                        new Rect2(rect.Position, new Vector2(rect.Size.X, topHeight)),
                        new Rect2(0, 0, texW, texH), NoteTint(alpha));
                }

                float fakeHeight = rect.Size.Y - topHeight;
                if (fakeHeight > 0.01f)
                {
                    DrawTextureRectRegion(texture.Texture,
                        new Rect2(rect.Position.X, rect.Position.Y + topHeight, rect.Size.X, fakeHeight),
                        new Rect2(0, texH - 1f, texW, 1f), NoteTint(alpha));
                }
                return;
            }

            var src = new Rect2(0, 0, texW, Mathf.Min(wantedSourceH, texH));
            DrawTextureRectRegion(texture.Texture, rect, src, NoteTint(alpha));
        }
    }

    /// <summary>同步底部歌曲进度条（普通游玩只读，回放可拖动）。</summary>
    private void UpdateSeekBar()
    {
        if (_seekBar == null) return;
        double total = TotalSongMs();
        double pos = Math.Max(0, _songTime);
        _seekBar.SetRatioSilent(total <= 0 ? 0 : pos / total);
    }

}
