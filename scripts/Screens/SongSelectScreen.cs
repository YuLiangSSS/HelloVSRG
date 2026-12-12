using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;
/// <summary>选歌界面：左边曲目列表，右边歌曲信息 + 难度列表。</summary>
public sealed partial class SongSelectScreen : Screen
{
    /// <summary>完整曲库（扫描结果，不受筛选影响）。</summary>
    private readonly List<SongSet> _songs = new();

    /// <summary>当前筛选/排序结果里可见的歌（列表按这个显示）。</summary>
    private readonly List<SongSet> _visible = new();

    /// <summary>分组标题折叠状态（按分组 header 名称保存；跨界面切换保留）。</summary>
    private static readonly HashSet<string> _collapsedGroups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>切换分组方式后，下一次视图应用时自动收起其它分组。</summary>
    private bool _autoCollapseGroupPending;

    /// <summary>最近一次应用的筛选视图，用于折叠/展开分组时重建列表。</summary>
    private LibraryView? _currentView;

    /// <summary>列表行的轻量索引：只在绘制可见行时才生成歌词/星级字符串。</summary>
    private readonly List<SongRowEntry> _rowEntries = new();
    private readonly List<int> _visibleRowIndex = new();

    private sealed class SongRowEntry
    {
        public string Header = "";
        public int HeaderCount;
        public SongSet? Song;
        public int VisibleIndex;
    }

    /// <summary>筛选引擎（后台计算，避免大数据量卡 UI）。</summary>
    private SongFilterEngine? _filter;
    private bool _libraryLoading;
    private int _lazerVersionSeen;
    private int _currentViewLibraryVersion = -1;
    private string _currentViewFilterKey = "";

    /// <summary>搜索/筛选参数。用 static 记住上次选择，跨界面返回时不丢。</summary>
    private static string _query = "";
    private static int _keyFilter;
    private static double _starMinimum;
    private static double _starMaximum = 20;
    private static bool _difficultyRangeExpanded;
    private static SongSort _sort = SongSort.Title;
    private static SongGroup _group;

    /// <summary>固定界面按键导航当前作用的列表（歌曲列表 / 难度列表）。</summary>
    private enum KeyboardNavTarget
    {
        Songs,
        Charts,
    }

    private KeyboardNavTarget _keyboardNavTarget = KeyboardNavTarget.Songs;

    /// <summary>右侧难度列表排序（跨实例记忆，回到选歌界面时不丢）。</summary>
    private static ChartSortMode _chartSort = ChartSortMode.Default;

    private enum ChartSortMode
    {
        /// <summary>默认：键数升序 → 难度名自然序。</summary>
        Default = 0,
        /// <summary>按难度名自然序。</summary>
        Name = 1,
        /// <summary>按键数升序。</summary>
        Keys = 2,
        /// <summary>按星级（从难到易，Sunny 优先、无 Sunny 用 osu 星）。</summary>
        Stars = 3,
    }

    /// <summary>搜索延迟计时（0 = 立即）。</summary>
    private double _searchDelayTimer;
    private bool _searchPending;
    private double _starFilterDebounceTimer;
    private bool _starFilterPending;
    private string _requestedViewKey = "";

    private LineEdit _searchBox = null!;
    private DifficultyRangeSlider _difficultyRangeSlider = null!;
    private Button _difficultyRangeToggle = null!;
    private Label _difficultyRangeSummary = null!;
    private Label _loadingLabel = null!;
    private Label _countLabel = null!;

    private SongListView _songList = null!;
    private ItemList _chartList = null!;
    private TextureRect _jacket = null!;
    private Control _jacketHolder = null!;
    private Control _chartSection = null!;
    private PanelContainer _chartPanel = null!;
    private PanelContainer _vizPanel = null!;
    private KpsGraph _kpsGraph = null!;
    private RiceNoodleBar _riceNoodle = null!;
    private Label _rnValue = null!;
    private HBoxContainer _laneRow = null!;
    private HBoxContainer _radarRow = null!;
    private RadarChart _radarRc = null!;
    private RadarChart _radarLn = null!;
    private HBoxContainer _danRow = null!;
    private PanelContainer _judgePanel = null!;
    private OptionButton _judgePicker = null!;
    private VBoxContainer _judgePreview = null!;
    private ValueSlider _chartOffsetBar = null!;
    private ValueSlider _previewBar = null!;
    private Label _previewTime = null!;
    private double _previewDuration;
    private Label _chartOffsetValue = null!;
    private Label _title = null!;
    private Label _artist = null!;
    private Label _mapper = null!;
    private Label _meta = null!;
    private Label _bestLabel = null!;
    private HBoxContainer _statsRow = null!;
    private Label _empty = null!;
    private Button _playButton = null!;

    /// <summary>推荐用的歌曲难度缓存：key = 歌曲文件夹路径。</summary>
    private readonly Dictionary<string, double> _songLevelCache = new(StringComparer.OrdinalIgnoreCase);
    private int _songLevelCacheDataRevision = -1;
    private int _songLevelCacheLibraryVersion = -1;

    // 顶栏全局播放控制（上一首 / 播放暂停 / 下一首）与「当听歌界面」开关
    private TransportButton _ppPlay = null!;
    private CheckBox _listenToggle = null!;

    /// <summary>临时把选歌界面当听歌界面（播完按全局切歌方式、从头播放）。</summary>
    private static bool _listenAsPlayer;

    private SongSet? _song;

    /// <summary>正在填充难度列表时不要触发预览切换。</summary>
    private bool _updatingChartList;

    private double _previewTimer;

    /// <summary>当前 Mod（速率/镜像/随机），与设置同步。</summary>
    private GameMods _mods = new();

    /// <summary>读取其它歌曲缓存时始终用无 Mod 版本。</summary>
    private static readonly GameMods NoMods = new();

    /// <summary>难度缓存/预计算的 UI 刷新版本。</summary>
    private int _lastDiffRevision = -1;
    private int _lastDataRevision = -1;

    private bool UsesDifficultyDataForView =>
        _starMinimum > 0 || _starMaximum < 20 || _sort is SongSort.Rating or SongSort.Level;

    /// <summary>只看收藏。</summary>
    private static bool _favoritesOnly;

    /// <summary>歌单筛选：0=全部，1=收藏，2+=对应歌单（按名字排序后的下标+2）。</summary>
    private static int _collectionMode;

    private OptionButton _collectionFilter = null!;

    /// <summary>UI：Mod 面板控件。</summary>
    private ValueSlider _rateBar = null!;
    private Label _rateValue = null!;
    private Label _modsChip = null!;

    /// <summary>落速快捷滑条（与设置同步）。</summary>
    private ValueSlider _scrollBar = null!;
    private Label _scrollValue = null!;

    /// <summary>Mod 覆盖层。</summary>
    private ModOverlay _modOverlay = null!;

    /// <summary>UI：收藏按钮与星级胶囊。</summary>
    private Button _favButton = null!;
    private HBoxContainer _starChips = null!;

    // 星级重算防抖（拖动速率时避免每帧重算 Sunny 造成卡顿）
    private bool _starDirty;
    private double _starDebounceTimer;

    // 数据库增量更新后，按星级排序的结果延迟重排
    private double _resortTimer;

    // 选中歌曲/难度后，耗时统计与概览延后一帧刷新，保证列表先响应切歌
    private SongSet? _detailsPendingSong;
    private string _detailsPendingChartPath = "";
    private int _detailsRequestVersion;
    private bool _detailsRefreshQueued;

    /// <summary>谱面详情的只读计算结果：全部在后台线程算完，再回主线程建控件。</summary>
    private sealed class ChartDetailsData
    {
        public int NoteCount;
        public int LongNoteCount;
        public bool HasSv;
        public int SvCount;
        public double Rate = 1.0;
        public double Od;
        public double Hp;
        public bool IsOsu;
        public ChartBpmInfo Bpm = new();
        public double[] Kps = Array.Empty<double>();
        public double KpsLength;
        public int[] Rice = Array.Empty<int>();
        public int[] Noodle = Array.Empty<int>();
        public int VizKeys;
        public ChartSkillset.Result? Skills;
        public bool ShowBars;
        public bool ShowKps;
        public bool ShowRadar;
        public bool ShowDan;
    }

    /// <summary>练习设置对话框（懒创建）。</summary>
    private ConfirmationDialog? _practiceDialog;
    private ValueSlider? _practiceStartBar;
    private ValueSlider? _practiceEndBar;
    private LineEdit? _practiceStartInput;
    private LineEdit? _practiceEndInput;
    private Label? _practiceStartValue;
    private Label? _practiceEndValue;
    private CheckBox? _practiceLoopToggle;
    private bool _syncingPracticeInputs;

    /// <summary>歌单管理对话框（懒创建）。</summary>
    private ConfirmationDialog? _playlistDialog;
    private ItemList? _playlistList;
    private LineEdit? _playlistName;
    private Label? _playlistStatus;

    // ---------- 曲目列表右键菜单（删除歌曲 / 谱面） ----------
    private PopupMenu? _songContextMenu;
    private PopupMenu? _chartSubMenu;
    private PopupMenu? _chartContextMenu;
    private ConfirmationDialog? _deleteDialog;
    private Label? _deleteMessage;
    private Action? _pendingDelete;
    private SongSet? _contextSong;
    private ChartInfo? _contextChart;

    /// <summary>右键菜单项 id：1 = 删除歌曲，2 = 删除谱面，3 = 隐藏歌曲，4 = 隐藏谱面。</summary>
    private const int SongMenuDeleteSong = 1;
    private const int SongMenuDeleteChart = 2;
    private const int SongMenuHideSong = 3;
    private const int SongMenuHideChart = 4;

    // ---------- 右侧「历史成绩」滑出抽屉 ----------
    private Control? _historyRoot;
    private PanelContainer? _historyPanel;
    private VBoxContainer? _historyRows;
    private Label? _historyTitle;
    private OptionButton? _historySortPrimaryOption;
    private OptionButton? _historySortPrimaryOrderOption;
    private OptionButton? _historySortSecondaryOption;
    private OptionButton? _historySortSecondaryOrderOption;
    private float _historyOpenT; // 0 = 收起，1 = 展开
    private bool _historyOpenTarget;

    /// <summary>历史成绩排序方式。</summary>
    private enum HistorySortMode
    {
        PlayTime = 0,
        Accuracy = 1,
        MaxCombo = 2,
        Grade = 3,
        TopJudge = 4,
        BottomJudge = 5,
        // 追加在末尾，保证旧存档里的数字仍指向原来的字段。
        Rate = 6,
    }

    /// <summary>下拉框里的字段顺序（与枚举值解耦，倍速放在时间后面便于选）。</summary>
    private static readonly HistorySortMode[] HistorySortChoices =
    {
        HistorySortMode.PlayTime,
        HistorySortMode.Rate,
        HistorySortMode.Accuracy,
        HistorySortMode.MaxCombo,
        HistorySortMode.Grade,
        HistorySortMode.TopJudge,
        HistorySortMode.BottomJudge,
    };

    private static HistorySortMode _historySortPrimary = HistorySortMode.PlayTime;
    private static bool _historySortPrimaryAscending = true;
    private static HistorySortMode _historySortSecondary = HistorySortMode.Accuracy;
    private static bool _historySortSecondaryAscending = false;

    /// <summary>上次在选歌界面选中的歌曲文件夹（跨实例记忆，回到选歌界面时恢复选中）。</summary>
    private static string _lastSelectedFolder = "";

    /// <summary>上次在选歌界面选中的谱面（难度）下标（跨实例记忆，回到选歌界面时恢复）。</summary>
    private static int _lastSelectedChartIndex = 0;

    /// <summary>上一次的筛选结果（跨实例缓存）。返回选歌界面时如果搜索/排序条件没变，
    /// 直接复用这份结果先把列表画出来，不用再等后台筛选一遍。</summary>
    private static LibraryView? _cachedView;
    private static string _cachedViewKey = "";
    private static int _cachedViewVersion = -1;
    private static int _cachedViewStarRevision = -1;

    /// <summary>最近一次跟随过的「正在播放的歌」。选中与音频不强关联：
    /// 手动选中没音频的歌时音乐还停在上一首，只有播放的歌真的切了才跟随。</summary>
    private string _followedSongFolder = "";

    /// <summary>本次运行是否已经从本地读取过选歌条件（只读一次，之后以 static 字段为准）。</summary>
    private static bool _stateLoadedFromDisk;

    private static readonly Vector2 JacketSize = new(150, 150);

    /// <summary>从本地恢复上次退出游戏时的选歌条件（只在本次运行第一次打开选歌界面时读一次）。</summary>
    private static void EnsureSessionStateLoaded()
    {
        if (_stateLoadedFromDisk) return;
        _stateLoadedFromDisk = true;
        if (!Settings.RememberSongSelectFilters) return;

        var state = SongSelectStateStore.Load();
        if (state == null) return;

        _query = state.Query ?? "";
        _keyFilter = Math.Max(0, state.KeyFilter);
        _starMinimum = double.IsFinite(state.StarMinimum)
            ? Math.Clamp(state.StarMinimum, 0, 19.9)
            : 0;
        _starMaximum = double.IsFinite(state.StarMaximum)
            ? Math.Clamp(state.StarMaximum, _starMinimum + 0.1, 20)
            : 20;
        _sort = (SongSort)Math.Clamp(state.Sort, 0, (int)SongSort.Rating);
        _group = (SongGroup)Math.Clamp(state.Group, 0, (int)SongGroup.KeyMode);
        _chartSort = (ChartSortMode)Math.Clamp(state.ChartSort, 0, (int)ChartSortMode.Stars);
        _collectionMode = Math.Max(0, state.CollectionMode);
        _favoritesOnly = state.FavoritesOnly;
        _listenAsPlayer = state.ListenAsPlayer;
        _historySortPrimary = (HistorySortMode)Math.Clamp(state.HistorySort, 0, (int)HistorySortMode.Rate);
        _historySortPrimaryAscending = state.HistorySortAscending;
        if (state.HistorySortSecondary >= 0)
        {
            _historySortSecondary = (HistorySortMode)Math.Clamp(
                state.HistorySortSecondary, 0, (int)HistorySortMode.Rate);
            _historySortSecondaryAscending = state.HistorySortSecondaryAscending;
        }
        else
        {
            // 旧存档只有单排序：还原以前「主字段 → 准确率 → 时间」的实际效果。
            // 主字段本来就是准确率时，次排序用游玩时间，避免两行都显示准确率。
            _historySortSecondary = _historySortPrimary == HistorySortMode.Accuracy
                ? HistorySortMode.PlayTime
                : HistorySortMode.Accuracy;
            _historySortSecondaryAscending = _historySortPrimaryAscending;
        }

        _collapsedGroups.Clear();
        if (state.CollapsedGroups != null)
        {
            foreach (string header in state.CollapsedGroups)
                if (!string.IsNullOrEmpty(header)) _collapsedGroups.Add(header);
        }
    }

    private static SongSelectStateData CaptureSessionState() => new()
    {
        Query = _query,
        KeyFilter = _keyFilter,
        StarMinimum = _starMinimum,
        StarMaximum = _starMaximum,
        Sort = (int)_sort,
        Group = (int)_group,
        ChartSort = (int)_chartSort,
        CollectionMode = _collectionMode,
        FavoritesOnly = _favoritesOnly,
        ListenAsPlayer = _listenAsPlayer,
        HistorySort = (int)_historySortPrimary,
        HistorySortAscending = _historySortPrimaryAscending,
        HistorySortSecondary = (int)_historySortSecondary,
        HistorySortSecondaryAscending = _historySortSecondaryAscending,
        CollapsedGroups = new List<string>(_collapsedGroups),
    };

    private static void SaveSessionStateIfEnabled()
    {
        if (!Settings.RememberSongSelectFilters) return;
        SongSelectStateStore.Save(CaptureSessionState());
    }

    /// <summary>退出游戏时由 Game 调用，补一次同步保存，避免最后几次修改没落盘。</summary>
    public static void PersistSessionStateOnExit() => SaveSessionStateIfEnabled();

    protected override void Build()
    {
        EnsureSessionStateLoaded();

        // 分组自动收起只在用户本次主动切换分组时触发；重新进入界面保留之前的展开状态。
        _autoCollapseGroupPending = false;
        _mods = Settings.CurrentMods();
        BuildLayout();
        _empty.Visible = false;
        _chartSection.Visible = false;

        // Mod 覆盖层
        _modOverlay = new ModOverlay();
        _modOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_modOverlay);
        _modOverlay.Changed += m =>
        {
            _mods = m;
            Settings.SetActiveMods(_mods);
            RefreshModsPanel();
        };

        // 筛选引擎：后台计算，结果回主线程刷新列表
        _filter = new SongFilterEngine();
        _filter.Completed += OnFilterCompleted;

        LoadLibraryAsync();

        // 判定集下拉与预览与歌曲无关，末了统一刷一次
        RefreshJudgePicker();

        // 成绩变化（游玩归来）时刷新最佳成绩显示
        ScoreStore.Changed += OnScoresChanged;
        Collections.Changed += OnCollectionsChanged;

        // 导入完成后（设置开启时）立即重扫曲库，新歌不用回主页再进就能看到
        ChartLibrary.Imported += OnLibraryImported;
        SongLibraryCache.Changed += OnLibraryCacheChanged;

        _lastDiffRevision = ChartDifficulty.Revision;
        _lastDataRevision = ChartDifficulty.DataRevision;

        // 右侧「历史成绩」滑出抽屉（难度区的「历史」按钮开合）
        BuildHistoryDrawer();
        Settings.SongSelectDifficultyMetricChanged += OnSongSelectDifficultyMetricChanged;
    }

    private void OnSongSelectDifficultyMetricChanged()
    {
        if (!IsInstanceValid(this)) return;
        _cachedView = null;
        RequestFilter();
    }

    private void OnCollectionsChanged()
    {
        if (!IsInstanceValid(this)) return;
        if (_collectionFilter != null) BuildCollectionOptions();
        if (_favoritesOnly || _collectionMode >= 2) RequestFilter();
        RefreshFavoriteButton();
    }

    /// <summary>导入完成（且设置开启）→ 用失效后的曲库快照刷新列表。</summary>
    private void OnLibraryImported()
    {
        if (!IsInstanceValid(this)) return;
        LoadLibraryAsync();
    }

    /// <summary>曲库快照元数据更新（例如刚打完一局，最近游玩时间变了）。</summary>
    private void OnLibraryCacheChanged()
    {
        if (!IsInstanceValid(this)) return;
        _cachedView = null;
        if (_sort == SongSort.RecentlyPlayed)
            RequestFilter();
        else
            RefreshSongItemTexts();
    }

    /// <summary>重建「全部 / 收藏 / 各歌单」下拉。</summary>
    private void BuildCollectionOptions()
    {
        if (_collectionFilter == null) return;

        _collectionFilter.Clear();
        _collectionFilter.AddItem(Ui.T("collections.all"));
        _collectionFilter.AddItem(Ui.T("collections.favorites"));
        _collectionFilter.AddItem(Ui.T("collections.unplayed"));
        foreach (var name in Collections.PlaylistNames) _collectionFilter.AddItem($"♪ {name}");
        _collectionFilter.AddItem(Ui.T("collections.manage"));

        // 选中项不能落到最后的「管理收藏夹…」；歌单被删后同时清掉收藏过滤标记。
        if (_collectionMode >= _collectionFilter.ItemCount - 1)
        {
            _collectionMode = 0;
            _favoritesOnly = false;
        }
        _collectionFilter.Selected = _collectionMode;
    }

    private void OnScoresChanged()
    {
        if (!IsInstanceValid(this) || _song == null) return;
        RefreshBestScore();
        RefreshChartListScores();
        RefreshRatingLabel();
        RebuildHistoryRows();
        if (_sort == SongSort.RecentlyPlayed)
        {
            _cachedView = null;
            RequestFilter();
        }
    }

    /// <summary>把难度列表里的「★ 分数」后缀刷成最新成绩。</summary>
    private void RefreshChartListScores()
    {
        if (_song == null || _chartList == null) return;
        int selected = SelectedChartIndex();
        _updatingChartList = true;
        try
        {
            for (int i = 0; i < _song.Charts.Count && i < _chartList.ItemCount; i++)
            {
                var chart = _song.Charts[i];
                var rec = ScoreStore.Best(chart.ChartPath, _mods.Rate);
                if (rec != null) rec = ScoreRecalc.ConvertToGlobal(rec); // 历史成绩按全局判定换算显示
                string suffix = rec != null ? "   " + ScoreSuffix(rec) : "";
                _chartList.SetItemText(i, ChartLineWithStars(chart) + suffix);
            }
            if (_chartList.ItemCount > 0) _chartList.Select(Math.Clamp(selected, 0, _chartList.ItemCount - 1));
        }
        finally
        {
            _updatingChartList = false;
        }
    }

    /// <summary>最佳成绩后缀：显示准确率。</summary>
    private static string ScoreSuffix(ScoreRecord rec)
        => $"{rec.Accuracy * 100:0.00}%";

    /// <summary>
    /// 取曲库快照并刷新列表。
    ///
    /// 曲库由 SongLibraryCache 在游戏启动时后台预热：这里通常拿到的是已完成的结果，
    /// 不会重新扫盘、也不会再次预加载难度 SQLite。切界面再回来只复用快照与上次的筛选结果。
    /// </summary>
    private async void LoadLibraryAsync()
    {
        if (_libraryLoading) return;
        _libraryLoading = true;

        // 已有快照时不闪「加载中」；真正第一次启动时才显示加载提示。
        // 关闭曲库缓存时不用 SongLibraryCache 的快照，每次进入选歌都重新扫描。
        bool useProcessCache = Settings.SongLibraryCacheMode != Settings.LibraryCacheMode.Off;
        bool hasSnapshot = useProcessCache && SongLibraryCache.IsReady;
        _loadingLabel.Visible = !hasSnapshot;
        _loadingLabel.Text = Ui.T("select.loadingLibrary");

        try
        {
            var songs = useProcessCache
                ? await SongLibraryCache.GetAsync()
                : await ChartLibrary.ScanAsync();
            if (!IsInstanceValid(this)) return;

            _songs.Clear();
            _songs.AddRange(LibraryVisibility.FilterForSelection(songs));
            _lazerVersionSeen = LazerLibrary.Version;

            _loadingLabel.Visible = false;
            if (_songs.Count == 0)
            {
                ShowEmptyState();
                return;
            }

            // 条件没变就复用上次筛选结果，列表当帧出现；否则才走后台筛选。
            // 关闭缓存时筛选视图也不复用，保证按这次扫描结果重算。
            if (!useProcessCache || !TryApplyCachedView()) RequestFilter();
        }
        catch (Exception e)
        {
            if (!IsInstanceValid(this)) return;
            _loadingLabel.Visible = false;
            Game.Instance?.Notify(Ui.T("select.libraryLoadFailed", e.Message), "error");
            ShowEmptyState();
        }
        finally
        {
            _libraryLoading = false;
        }
    }

    private void BuildLayout()
    {
        var viewportSize = GetViewportRect().Size;
        bool stackedColumns = viewportSize.X < 1260 && viewportSize.Y >= 760;
        var margin = stackedColumns
            ? Ui.MakeScreenMargin(24, 12)
            : Ui.MakeScreenMargin(Ui.ScreenMarginX, Ui.ScreenMarginY);
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", Ui.Px(8));
        margin.AddChild(column);

        // 顶部导航轨：只放页面级动作，播放器和皮肤/ HUD 放在下一行，避免一条横栏拥挤。
        var header = Ui.MakeNavBar(Ui.T("select.title"), () => Game.Instance?.GoBack(),
            out var actions, "HELLOVSRG / SONG SELECT", 30);
        column.AddChild(header);

        actions.AddChild(Ui.MakeGhostButton(Ui.T("menu.library"), () => Game.Instance?.ShowLibrary(), Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("scores.titleShort"), ToggleHistoryDrawer, Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("skin.editSkin"), OnEditSkinPressed, Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("common.openFolder"), OnOpenFolderPressed, Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("select.playlists"), OnPlaylistsPressed, Ui.Fs(12)));

        // 工具栏：皮肤 / HUD 预设 / 右侧试听控制。
        var toolRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(44)) };
        toolRow.AddThemeConstantOverride("separation", Ui.Px(8));
        column.AddChild(toolRow);

        toolRow.AddChild(Ui.MakeMonoLabel(Ui.T("select.skin"), Ui.Fs(10), TextDim));
        toolRow.AddChild(MakeSkinPicker());

        toolRow.AddChild(Ui.MakeMonoLabel(Ui.T("select.hudPreset"), Ui.Fs(10), TextDim));
        toolRow.AddChild(MakeHudPresetPicker());
        toolRow.AddChild(BuildPlayerControls());

        // 快捷键提示单独占一行：Ctrl 组合键比原来的单键长不少，
        // 挤在工具栏右侧会被裁掉后半段。
        var hint = Ui.MakeMonoLabel(Ui.T("select.hint",
            KeyBindings.DisplayName(BindAction.SelectPlay),
            KeyBindings.DisplayName(BindAction.SelectFavorite),
            KeyBindings.DisplayName(BindAction.SelectPractice),
            KeyBindings.DisplayName(BindAction.SelectAutoplay),
            KeyBindings.DisplayName(BindAction.SelectFullPreview),
            KeyBindings.DisplayName(BindAction.SelectRateDown),
            KeyBindings.DisplayName(BindAction.SelectRateUp)), Ui.Fs(9), TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.ClipText = true;
        hint.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(hint);

        // 主体：左 = 曲目索引，右 = 当前曲目工作台。
        Control body;
        BoxContainer bodyContent;
        if (stackedColumns)
        {
            var bodyScroll = new ScrollContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            };
            bodyContent = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            body = bodyScroll;
            bodyScroll.AddChild(bodyContent);
        }
        else
        {
            bodyContent = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            body = bodyContent;
        }
        bodyContent.AddThemeConstantOverride("separation", Ui.Px(stackedColumns ? 10 : 16));
        column.AddChild(body);

        var leftCard = Ui.MakePanel(Ui.Presets.CardBg, 18);
        leftCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        leftCard.SizeFlagsStretchRatio = stackedColumns ? 0.76f : 1.0f;
        if (stackedColumns) leftCard.CustomMinimumSize = new Vector2(0, Ui.Px(250));
        bodyContent.AddChild(leftCard);

        var leftColumn = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftColumn.AddThemeConstantOverride("separation", Ui.Px(8));
        leftCard.AddChild(leftColumn);

        BuildToolbar(leftColumn);

        var listHolder = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftColumn.AddChild(listHolder);

        _songList = new SongListView
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _songList.RowSelected += OnSongRowSelected;
        _songList.RowActivated += OnSongRowActivated;
        _songList.RowRightClicked += OnSongRowRightClicked;
        Ui.Fill(_songList);
        listHolder.AddChild(_songList);
        ApplyListRowHeight();

        _loadingLabel = Ui.MakeLabel(Ui.T("select.loading"), 18, Ui.Accent);
        _loadingLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _loadingLabel.VerticalAlignment = VerticalAlignment.Center;
        Ui.Fill(_loadingLabel);
        _loadingLabel.Visible = false;
        _loadingLabel.MouseFilter = MouseFilterEnum.Ignore;
        listHolder.AddChild(_loadingLabel);

        var rightCard = Ui.MakePanel(Ui.Presets.CardBgHi, 18);
        rightCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightCard.SizeFlagsStretchRatio = stackedColumns ? 1.24f : 1.12f;
        if (stackedColumns) rightCard.CustomMinimumSize = new Vector2(0, Ui.Px(340));
        bodyContent.AddChild(rightCard);

        var rightRoot = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightRoot.AddThemeConstantOverride("separation", Ui.Px(10));
        rightCard.AddChild(rightRoot);

        var infoScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rightRoot.AddChild(infoScroll);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        info.AddThemeConstantOverride("separation", Ui.Px(10));
        infoScroll.AddChild(info);

        _empty = Ui.MakeLabel(Ui.T("select.empty"), 22, TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _empty.SizeFlagsVertical = SizeFlags.ExpandFill;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        info.AddChild(_empty);

        // 曲目主信息：封面（可隐藏）+ 标题 / 作者 / 成绩 / 收藏。
        var heroRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        heroRow.AddThemeConstantOverride("separation", Ui.Px(14));
        info.AddChild(heroRow);

        var jacketCard = Ui.MakeCard(new Color(0, 0, 0, 0), new Color("5a4c3b"), 0, 0);
        jacketCard.CustomMinimumSize = new Vector2(Ui.Px(152), Ui.Px(152));
        jacketCard.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        jacketCard.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _jacketHolder = jacketCard;
        heroRow.AddChild(jacketCard);

        _jacket = new TextureRect
        {
            CustomMinimumSize = new Vector2(Ui.Px(152), Ui.Px(152)),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ClipContents = true,
        };
        jacketCard.AddChild(_jacket);

        var titleBlock = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        titleBlock.AddThemeConstantOverride("separation", Ui.Px(5));
        heroRow.AddChild(titleBlock);

        _title = Ui.MakeDisplayLabel("", Ui.Fs(30), Colors.White);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        titleBlock.AddChild(_title);

        _artist = Ui.MakeLabel("", Ui.Fs(15), Accent);
        titleBlock.AddChild(_artist);

        _mapper = Ui.MakeMonoLabel("", Ui.Fs(12), TextDim);
        _mapper.AutowrapMode = TextServer.AutowrapMode.Off;
        _mapper.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _mapper.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleBlock.AddChild(_mapper);

        var metaRow = new HBoxContainer();
        metaRow.AddThemeConstantOverride("separation", Ui.Px(8));
        titleBlock.AddChild(metaRow);

        _meta = Ui.MakeMonoLabel("", 11, TextDim);
        _meta.VerticalAlignment = VerticalAlignment.Center;
        metaRow.AddChild(_meta);

        _starChips = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _starChips.AddThemeConstantOverride("separation", Ui.Px(5));
        metaRow.AddChild(_starChips);

        _bestLabel = Ui.MakeMonoLabel("", 11, Accent);
        _bestLabel.VerticalAlignment = VerticalAlignment.Center;
        metaRow.AddChild(_bestLabel);

        _favButton = Ui.MakeGhostButton("☆", OnToggleFavorite, 18);
        _favButton.CustomMinimumSize = new Vector2(Ui.Px(38), Ui.Px(30));
        _favButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _favButton.TooltipText = Ui.T("fav.title");
        metaRow.AddChild(_favButton);

        _statsRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(24)) };
        _statsRow.AddThemeConstantOverride("separation", Ui.Px(7));
        titleBlock.AddChild(_statsRow);

        info.AddChild(Ui.MakeDivider());

        // 难度区。
        _chartSection = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _chartSection.AddThemeConstantOverride("separation", Ui.Px(5));
        info.AddChild(_chartSection);

        var chartHead = new HBoxContainer();
        chartHead.AddThemeConstantOverride("separation", Ui.Px(8));
        chartHead.AddChild(Ui.MakeSectionTitle(Ui.T("select.difficulties"), 15));
        chartHead.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var historyBtn = Ui.MakeGhostButton(Ui.T("scores.titleShort"), ToggleHistoryDrawer, Ui.Fs(13));
        historyBtn.CustomMinimumSize = new Vector2(0, Ui.Px(34));
        historyBtn.TooltipText = Ui.T("scores.openResult");
        chartHead.AddChild(historyBtn);

        var chartSortOption = Ui.MakeOption(12);
        chartSortOption.CustomMinimumSize = new Vector2(Ui.Px(176), Ui.Px(30));
        Ui.FillOption(chartSortOption,
            Ui.T("chartsort.default"), Ui.T("chartsort.name"), Ui.T("chartsort.keys"), Ui.T("chartsort.stars"));
        chartSortOption.Selected = (int)_chartSort;
        chartSortOption.ItemSelected += index =>
        {
            _chartSort = (ChartSortMode)Mathf.Clamp((int)index, 0, (int)ChartSortMode.Stars);
            ApplyChartSort();
        };
        chartHead.AddChild(chartSortOption);
        _chartSection.AddChild(chartHead);

        _chartList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, Ui.Px(176)),
            AutoHeight = false,
        };
        _chartList.ItemSelected += idx =>
        {
            _lastSelectedChartIndex = (int)idx;
            if (!_updatingChartList) _keyboardNavTarget = KeyboardNavTarget.Charts;
            OnChartSelectionChanged();
        };
        _chartList.ItemActivated += _ => StartSelected();
        _chartList.ItemClicked += (index, at, button) =>
        {
            if (button == (long)MouseButton.Left && !_updatingChartList)
                _keyboardNavTarget = KeyboardNavTarget.Charts;
            OnChartItemRightClicked(index, at, button);
        };
        _chartSection.AddChild(ListFactory.Wrap(_chartList, 10));

        // 试听进度独立一行，预览相关操作放在下一行，避免右侧工作台把按钮挤成小字。
        var previewRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        previewRow.AddThemeConstantOverride("separation", Ui.Px(10));
        info.AddChild(previewRow);

        var previewLabel = Ui.MakeMonoLabel(Ui.T("select.preview"), Ui.Fs(10), TextDim);
        previewLabel.CustomMinimumSize = new Vector2(Ui.Px(48), 0);
        previewLabel.VerticalAlignment = VerticalAlignment.Center;
        previewRow.AddChild(previewLabel);

        _previewBar = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 100,
            Step = 0.1,
            CustomMinimumSize = new Vector2(Ui.Px(140), Ui.Px(24)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        previewRow.AddChild(_previewBar);

        _previewTime = Ui.MakeMonoLabel("0:00", Ui.Fs(10), TextDim);
        _previewTime.CustomMinimumSize = new Vector2(Ui.Px(52), 0);
        _previewTime.VerticalAlignment = VerticalAlignment.Center;
        previewRow.AddChild(_previewTime);

        var previewActions = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(44)) };
        previewActions.AddThemeConstantOverride("separation", Ui.Px(8));
        info.AddChild(previewActions);

        var previewBtn = Ui.MakeGhostButton(Ui.T("preview.open"), OnOpenPreviewPressed, Ui.Fs(15));
        previewBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        previewBtn.CustomMinimumSize = new Vector2(0, Ui.Px(42));
        previewActions.AddChild(previewBtn);

        var autoplayBtn = Ui.MakeGhostButton(Ui.T("select.autoplay"), OnAutoplayPressed, Ui.Fs(15));
        autoplayBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        autoplayBtn.CustomMinimumSize = new Vector2(0, Ui.Px(42));
        previewActions.AddChild(autoplayBtn);

        var previewHistoryBtn = Ui.MakeGhostButton(Ui.T("scores.titleShort"), ToggleHistoryDrawer, Ui.Fs(15));
        previewHistoryBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        previewHistoryBtn.CustomMinimumSize = new Vector2(0, Ui.Px(42));
        previewHistoryBtn.TooltipText = Ui.T("scores.openResult");
        previewActions.AddChild(previewHistoryBtn);

        var analysisBtn = Ui.MakeGhostButton(Ui.T("analysis.open"), OnAnalysisPressed, Ui.Fs(15));
        analysisBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        analysisBtn.CustomMinimumSize = new Vector2(0, Ui.Px(42));
        analysisBtn.Visible = Settings.ShowAnalysis;
        previewActions.AddChild(analysisBtn);

        // 谱面设置与 Mod 面板。
        _chartPanel = Ui.MakePanel(null, 16);
        _chartPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(_chartPanel);

        var panelBox = new VBoxContainer();
        panelBox.AddThemeConstantOverride("separation", Ui.Px(4));
        _chartPanel.AddChild(panelBox);

        panelBox.AddChild(Ui.MakeSectionTitle(Ui.T("select.chartSettings"), 14));

        var offsetRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        offsetRow.AddThemeConstantOverride("separation", Ui.Px(9));
        panelBox.AddChild(offsetRow);

        var offsetLabel = Ui.MakeMonoLabel(Ui.T("select.chartOffset"), Ui.Fs(10), Ui.Text);
        offsetLabel.CustomMinimumSize = new Vector2(Ui.Px(76), 0);
        offsetLabel.VerticalAlignment = VerticalAlignment.Center;
        offsetRow.AddChild(offsetLabel);

        _chartOffsetBar = new ValueSlider
        {
            MinValue = Settings.MinOffsetMs,
            MaxValue = Settings.MaxOffsetMs,
            Step = Settings.OffsetStep,
            CustomMinimumSize = new Vector2(Ui.Px(150), Ui.Px(24)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _chartOffsetBar.ValueChanged += OnChartOffsetChanged;
        offsetRow.AddChild(_chartOffsetBar);

        _chartOffsetValue = Ui.MakeMonoLabel("+0 ms", Ui.Fs(10), Accent);
        _chartOffsetValue.CustomMinimumSize = new Vector2(Ui.Px(70), 0);
        _chartOffsetValue.VerticalAlignment = VerticalAlignment.Center;
        offsetRow.AddChild(_chartOffsetValue);

        var resetOffset = Ui.MakeGhostButton(Ui.T("select.reset"), () =>
        {
            Settings.ClearChartOffset(CurrentChartPath());
            RefreshChartPanel();
        }, Ui.Fs(11));
        resetOffset.CustomMinimumSize = new Vector2(0, Ui.Px(28));
        offsetRow.AddChild(resetOffset);

        panelBox.AddChild(BuildModsPanel());

        // 判定集：放在底部工具区，不抢占曲目主信息。
        _judgePanel = MakeJudgePanel();
        _judgePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _judgePanel.CustomMinimumSize = new Vector2(0, 0);
        info.AddChild(_judgePanel);

        // 谱面概览（密度 / 雷达）：信息型区域，仍在同一滚动列内。
        _vizPanel = Ui.MakePanel(null, 16);
        _vizPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(_vizPanel);

        var vizBox = new VBoxContainer();
        vizBox.AddThemeConstantOverride("separation", Ui.Px(4));
        _vizPanel.AddChild(vizBox);

        var vizHead = new HBoxContainer();
        vizHead.AddThemeConstantOverride("separation", Ui.Px(8));
        vizBox.AddChild(vizHead);
        vizHead.AddChild(Ui.MakeSectionTitle(Ui.T("viz.title"), 14));
        vizHead.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _rnValue = Ui.MakeMonoLabel("", Ui.Fs(10), TextDim);
        _rnValue.VerticalAlignment = VerticalAlignment.Center;
        vizHead.AddChild(_rnValue);

        var laneRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(48)) };
        laneRow.AddThemeConstantOverride("separation", Ui.Px(8));
        vizBox.AddChild(laneRow);
        _laneRow = laneRow;

        var rnLabel = Ui.MakeMonoLabel(Ui.T("viz.riceNoodle"), Ui.Fs(10), TextDim);
        rnLabel.VerticalAlignment = VerticalAlignment.Center;
        rnLabel.CustomMinimumSize = new Vector2(Ui.Px(34), 0);
        laneRow.AddChild(rnLabel);

        _riceNoodle = new RiceNoodleBar
        {
            CustomMinimumSize = new Vector2(0, Ui.Px(42)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        laneRow.AddChild(_riceNoodle);

        _kpsGraph = new KpsGraph { CustomMinimumSize = new Vector2(0, Ui.Px(54)), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vizBox.AddChild(_kpsGraph);

        _radarRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _radarRow.AddThemeConstantOverride("separation", Ui.Px(8));
        vizBox.AddChild(_radarRow);

        _radarRc = new RadarChart { CustomMinimumSize = new Vector2(0, Ui.Px(300)), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _radarLn = new RadarChart { CustomMinimumSize = new Vector2(0, Ui.Px(300)), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _radarRow.AddChild(MakeRadarBox("viz.rc", _radarLn, new Color("ff9f1c")));
        _radarRow.AddChild(MakeRadarBox("viz.ln", _radarRc, new Color("c9ef5a")));

        _danRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, Ui.Px(58)) };
        _danRow.AddThemeConstantOverride("separation", Ui.Px(10));
        vizBox.AddChild(_danRow);

        // 底部主操作条永远固定可见，不随详情滚动。
        var actionBar = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(54)) };
        actionBar.AddThemeConstantOverride("separation", Ui.Px(8));
        rightRoot.AddChild(actionBar);

        _playButton = Ui.MakePrimaryButton(Ui.T("select.play"), StartSelected, Ui.Fs(18));
        _playButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _playButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        _playButton.SizeFlagsStretchRatio = 2.4f;
        actionBar.AddChild(_playButton);

        var settings = Ui.MakeGhostButton(Ui.T("common.settings"), OnSettingsPressed, Ui.Fs(13));
        settings.CustomMinimumSize = new Vector2(Ui.Px(110), 0);
        settings.SizeFlagsVertical = SizeFlags.ExpandFill;
        actionBar.AddChild(settings);

        var back = Ui.MakeGhostButton(Ui.T("common.back"), () => Game.Instance?.GoBack(), Ui.Fs(13));
        back.CustomMinimumSize = new Vector2(Ui.Px(110), 0);
        back.SizeFlagsVertical = SizeFlags.ExpandFill;
        actionBar.AddChild(back);
    }

    /// <summary>Mod 面板：速率/落速/Mod 菜单紧凑排布，尽量少占纵向空间。</summary>
    private Control BuildModsPanel()
    {
        // 步长可能被设置改过：先把当前速率吸附到新的步长网格上
        SnapRateToStep();

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);

        // 第一行：Mod 标题 + 当前 Mod 胶囊 + Mod 菜单按钮 + 重置
        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34) };
        head.AddThemeConstantOverride("separation", 8);
        head.AddChild(Ui.MakeLabel(Ui.T("mods.title"), 16, Accent));

        _modsChip = Ui.MakeLabel("", 13, Ui.Pink);
        _modsChip.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(_modsChip);

        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var modBtn = Ui.MakeButton(Ui.T("mods.menuOpen"), OpenModsMenu, 13);
        modBtn.CustomMinimumSize = new Vector2(0, 30);
        head.AddChild(modBtn);

        var reset = Ui.MakeButton(Ui.T("mods.reset"), () =>
        {
            _mods = new GameMods();
            Settings.SetActiveMods(_mods);
            RefreshModsPanel();
        }, 13);
        reset.CustomMinimumSize = new Vector2(0, 30);
        head.AddChild(reset);
        box.AddChild(head);

        // 第二行：速率滑条 + 数值 ｜ 常用速率一键切换（同一行排开）
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 32) };
        row.AddThemeConstantOverride("separation", 8);

        var rateLabel = Ui.MakeLabel(Ui.T("mods.rate"), 14, Ui.Text);
        rateLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(rateLabel);

        _rateBar = new ValueSlider
        {
            MinValue = GameMods.MinRate,
            MaxValue = GameMods.MaxRate,
            Step = GameMods.RateStep,
            CustomMinimumSize = new Vector2(140, 26),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.1f,
            NudgeStep = GameMods.RateStep,
        };
        _rateBar.ValueChanged += OnRateChanged;
        row.AddChild(_rateBar);

        _rateValue = Ui.MakeLabel("1.00x", 14, Accent);
        _rateValue.CustomMinimumSize = new Vector2(52, 0);
        _rateValue.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(_rateValue);

        var quickLabel = Ui.MakeLabel(Ui.T("mods.quickRate"), 13, TextDim);
        quickLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(quickLabel);

        foreach (double rate in new[] { 0.75, 0.9, 1.0, 1.1, 1.25, 1.5 })
        {
            double r = rate;
            var b = Ui.MakeButton($"{rate:0.##}x", () =>
            {
                _mods.Rate = r;
                Settings.SetActiveMods(_mods);
                RefreshModsPanel();
            }, 12);
            b.CustomMinimumSize = new Vector2(0, 26);
            row.AddChild(b);
        }
        box.AddChild(row);

        // 速率旁：变速是否变调（和设置页共用同一个 Settings 开关）
        var pitchRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 26) };
        pitchRow.AddThemeConstantOverride("separation", 8);
        var pitchToggle = new CheckBox
        {
            Text = Ui.T("mods.pitchFollowsRate"),
            ButtonPressed = Settings.PitchFollowsRate,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = Ui.T("mods.pitchFollowsRateNote"),
        };
        pitchToggle.Toggled += on => Settings.SetPitchFollowsRate(on);
        pitchRow.AddChild(pitchToggle);
        pitchRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(pitchRow);

        // 第三行：落速快捷调整（选歌时就能调手感，不用进设置页）
        var scrollRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 30) };
        scrollRow.AddThemeConstantOverride("separation", 8);

        var scrollLabel = Ui.MakeLabel(Ui.T("settings.scroll"), 14, Ui.Text);
        scrollLabel.VerticalAlignment = VerticalAlignment.Center;
        scrollRow.AddChild(scrollLabel);

        _scrollBar = new ValueSlider
        {
            MinValue = Settings.MinScrollMs,
            MaxValue = Settings.MaxScrollMs,
            Step = 1,
            CustomMinimumSize = new Vector2(200, 26),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            NudgeStep = 5,
        };
        _scrollBar.ValueChanged += v =>
        {
            Settings.SetScrollMs(v);
            _scrollValue.Text = $"{Settings.ScrollMs:0} ms";
        };
        scrollRow.AddChild(_scrollBar);

        _scrollValue = Ui.MakeLabel($"{Settings.ScrollMs:0} ms", 14, Accent);
        _scrollValue.CustomMinimumSize = new Vector2(70, 0);
        _scrollValue.VerticalAlignment = VerticalAlignment.Center;
        scrollRow.AddChild(_scrollValue);
        box.AddChild(scrollRow);

        // 第四行：练习模式（手动填写坐标 / 从全谱预览拖动选段）
        var practiceRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 32) };
        practiceRow.AddThemeConstantOverride("separation", 8);

        var practiceLabel = Ui.MakeLabel(Ui.T("practice.title"), 14, Ui.Text);
        practiceLabel.VerticalAlignment = VerticalAlignment.Center;
        practiceRow.AddChild(practiceLabel);
        practiceRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var practiceBtn = Ui.MakeButton(Ui.T("practice.open"), OnPracticePressed, 13);
        practiceBtn.CustomMinimumSize = new Vector2(0, 30);
        practiceRow.AddChild(practiceBtn);

        var previewSelectBtn = Ui.MakeButton(Ui.T("practice.previewSelect"), OnOpenPracticePreviewPressed, 13);
        previewSelectBtn.CustomMinimumSize = new Vector2(0, 30);
        practiceRow.AddChild(previewSelectBtn);
        box.AddChild(practiceRow);

        return box;
    }

    private void OnRateChanged(double value)
    {
        _mods.Rate = Math.Clamp(value, GameMods.MinRate, GameMods.MaxRate);
        Settings.SetActiveMods(_mods);
        RefreshModsPanel();
    }

    /// <summary>把当前速率吸附到设置里的步长网格（切换步长后保持显示一致）。</summary>
    private void SnapRateToStep()
    {
        double step = GameMods.RateStep;
        if (step <= 0) return;

        double snapped = Math.Round(_mods.Rate / step) * step;
        snapped = Math.Clamp(snapped, GameMods.MinRate, GameMods.MaxRate);
        if (Math.Abs(snapped - _mods.Rate) < 0.000001) return;

        _mods.Rate = snapped;
        Settings.SetActiveMods(_mods);
    }

    /// <summary>同步 Mod 面板显示与最佳成绩（最佳按速率区分）。</summary>
    private void RefreshModsPanel()
    {
        if (_rateBar == null) return;

        _rateBar.SetValueSilent(_mods.Rate);
        _rateValue.Text = $"{_mods.Rate:0.###}x";

        string label = _mods.ShortLabel();
        _modsChip.Text = label.Length == 0 ? Ui.T("mods.chipNone") : label;
        _modsChip.AddThemeColorOverride("font_color", label.Length == 0 ? TextDim : Ui.Pink);

        if (_scrollBar != null)
        {
            _scrollBar.SetValueSilent(Settings.ScrollMs);
            _scrollValue.Text = $"{Settings.ScrollMs:0} ms";
        }

        RefreshBestScore();
        // 最佳成绩按速率区分：切换速率后难度列表里的成绩后缀也要跟着刷新。
        RefreshChartListScores();
        // BPM 和难度列表里的时长都按当前速率实时预览；统计与概览放到后台计算。
        QueueChartDetailsRefresh();
        _starDirty = true;
        _starDebounceTimer = 0.15;
    }

    /// <summary>
    /// 选中歌曲后按设置重算当前谱包后台任务。
    /// 无 Mod 时结果写 SQLite；有 Mod 时只临时进内存，绝不落库。
    /// </summary>
    private void StartStarPrefill()
    {
        if (_songs.Count == 0) return;

        if (_song != null && Settings.DifficultyRealtimeRecalc)
            DifficultyPrefillService.RecalculateSelectedSong(_song, _mods, force: false);
    }

    /// <summary>把左侧列表每一项的文字按当前缓存重刷（预计算完成后调用）。</summary>
    private void RefreshSongItemTexts()
    {
        // 列表是懒加载的：只需要让可见行重绘，不能遍历整库重新拼字符串。
        _songList?.RefreshRows();
    }

    private void OnEditSkinPressed()
    {
        StopPreview();
        Game.Instance?.ShowSkinEditor();
    }

    /// <summary>打开独立的 Mod 菜单覆盖层。</summary>
    private void OpenModsMenu()
    {
        StopPreview();
        _modOverlay.Load(_mods);
        _modOverlay.Open();
    }

    private void OnAnalysisPressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        Game.Instance?.ShowChartAnalysis(_song.Charts[index], _mods);
    }

    /// <summary>打开当前难度的全谱预览覆盖页；在预览里拖选时间段即可直接开始练习。</summary>
    private void OnOpenPreviewPressed() => OpenChartPreview(openPracticeMode: false);

    /// <summary>打开全谱预览并直接进入练习选段模式（从 Mod 面板 / 练习对话框进入）。</summary>
    private void OnOpenPracticePreviewPressed() => OpenChartPreview(openPracticeMode: true);

    private void OpenChartPreview(bool openPracticeMode)
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        var chart = _song.Charts[index];
        var mods = _mods.Clone();

        // 预览页继承选歌界面的试听语境：默认循环当前预览，勾了「当听歌界面」才按全局切歌。
        if (Game.Instance?.Music is { } music)
            music.PreviewMode = !_listenAsPlayer;

        Game.Instance?.ShowChartPreview(chart,
            (start, end, loop, previewMods) => StartPractice(chart, previewMods, start, end, loop),
            openPracticeMode: openPracticeMode,
            mods: mods);
    }

    /// <summary>
    /// 进入自动回放：从选歌界面当前预览到的进度开始，
    /// 让玩家直接从想看的段落看谱面。
    /// </summary>
    private void OnAutoplayPressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);

        // 先记下当前预览进度，再停预览——Stop 之后播放位置会归零，必须提前取
        double previewMs = PreviewTimeMs;
        StopPreview();

        // 依设置决定回放起点：接着选歌界面的预览进度，或从头开始
        double startMs = Settings.AutoplayFromPreview ? previewMs : 0;
        Game.Instance?.StartAutoplay(_song.Charts[index], startMs);
    }

    /// <summary>当前预览播放到的位置（毫秒），供自动回放接续。</summary>
    private double PreviewTimeMs => Game.Instance?.Music?.PositionMs ?? 0;

    /// <summary>打开游戏所在文件夹，方便玩家查看 Mapset 与 Skin。</summary>
    private void OnOpenFolderPressed()
    {
        // 先确保目录存在，否则文件管理器可能定位不到
        AppPaths.EnsureDataDirectories();

        // 用数据根目录（导出后是 exe 同级），玩家在这里能直接看到 Mapset 与 Skin
        string dataRoot = AppPaths.DataRoot;
        var err = OS.ShellShowInFileManager(dataRoot);
        if (err != Error.Ok)
        {
            err = OS.ShellOpen(dataRoot);
            if (err != Error.Ok)
                Game.Instance?.Notify(Ui.T("notify.openFolderFailed", dataRoot), "error");
        }
    }

    /// <summary>
    /// 判定面板：下拉选判定集、一键复制成自定义、进入编辑器，
    /// 下方用色条形式预览各档窗口宽度。
    /// </summary>
    private PanelContainer MakeJudgePanel()
    {
        var panel = Ui.MakePanel();
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 10);
        box.AddChild(head);

        head.AddChild(Ui.MakeLabel(Ui.T("judge.title"), 16, Accent));

        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var edit = Ui.MakeButton(Ui.T("judge.edit"), OnEditJudgePressed, 14);
        edit.CustomMinimumSize = new Vector2(0, 30);
        head.AddChild(edit);

        var duplicate = Ui.MakeButton(Ui.T("judge.duplicate"), OnDuplicateJudgePressed, 14);
        duplicate.CustomMinimumSize = new Vector2(0, 30);
        head.AddChild(duplicate);

        _judgePicker = Ui.MakeOption(16);
        _judgePicker.CustomMinimumSize = new Vector2(0, 36);
        _judgePicker.ItemSelected += OnJudgeSelected;
        box.AddChild(_judgePicker);

        _judgePreview = new VBoxContainer();
        _judgePreview.AddThemeConstantOverride("separation", 3);
        box.AddChild(_judgePreview);

        return panel;
    }

    /// <summary>重建判定集下拉列表并选中当前项。</summary>
    private void RefreshJudgePicker()
    {
        if (_judgePicker == null) return;

        var sets = JudgeSets.All();
        _judgePicker.Clear();
        foreach (var set in sets)
            _judgePicker.AddItem(set.Id.Length == 0
                ? $"{set.Name}{(CurrentChartOd() > 0 ? $" (OD {CurrentChartOd():0.0})" : "")}"
                : set.Name);

        int index = sets.FindIndex(s => s.Id == Settings.JudgeSetId);
        if (sets.Count > 0) _judgePicker.Selected = index >= 0 ? index : 0;

        RefreshJudgePreview();
    }

    private double CurrentChartOd()
    {
        if (_song == null || _song.Charts.Count == 0) return 0;
        int i = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        return _song.Charts[i].OverallDifficulty;
    }

    /// <summary>预览：每档一行，显示名字与窗口范围，颜色条宽度反映窗口大小。</summary>
    private void RefreshJudgePreview()
    {
        if (_judgePreview == null) return;

        foreach (var child in _judgePreview.GetChildren())
        {
            _judgePreview.RemoveChild(child);
            child.QueueFree();
        }

        var set = JudgeSets.Resolve(CurrentChartOd());

        var summary = Ui.MakeLabel(
            Ui.T("judge.summary", set.Windows.Count, $"{set.MaxWindow:0.#}"), 13, TextDim);
        _judgePreview.AddChild(summary);

        // 档位多时只画前若干档，避免面板过高；两列网格让 6 档只占 3 行
        int shown = Math.Min(set.Windows.Count, 8);
        float maxSpan = (float)Math.Max(1, set.MaxWindow);

        // 两列判定组，每组三个 Grid 列：名称 / 条 / 区间。
        // 名称列会按所有判定名里最长的那个自动撑开，因此 MARVELOUS 之类不会把矩形挤歪；
        // 两组的条都从各自名称列结束后的同一左基线开始。
        var grid = new GridContainer { Columns = 6, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", Ui.Px(12));
        grid.AddThemeConstantOverride("v_separation", Ui.Px(4));
        _judgePreview.AddChild(grid);

        // 名称列统一按最长判定名撑开：两组矩形都从同一个相对左基线开始。
        var font = Ui.BodyFont ?? GetThemeDefaultFont();
        float maxNameWidth = 0;
        int nameFontSize = Ui.Fs(13);
        for (int i = 0; i < shown; i++)
        {
            if (font != null)
                maxNameWidth = Mathf.Max(maxNameWidth,
                    font.GetStringSize(set.NameOf(i), HorizontalAlignment.Left, -1, nameFontSize).X);
        }
        maxNameWidth += Ui.Px(10);

        for (int i = 0; i < shown; i++)
        {
            var w = set.Windows[i];
            var name = Ui.MakeLabel(set.NameOf(i), nameFontSize, set.ColorOf(i));
            name.VerticalAlignment = VerticalAlignment.Center;
            name.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            name.CustomMinimumSize = new Vector2(maxNameWidth, 0);
            grid.AddChild(name);

            // GridContainer 会把同一列的控件拉成列宽，所以这里用一个固定宽度的槽，
            // 槽内的色条再按判定窗口比例决定实际长度。
            var barHost = new Control
            {
                CustomMinimumSize = new Vector2(Ui.Px(120), Ui.Px(14)),
                SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            float barWidth = Mathf.Max(Ui.Px(3), Ui.Px(120) * (float)(w.Span / maxSpan));
            var bar = new ColorRect
            {
                Color = set.ColorOf(i) with { A = 0.75f },
                Position = new Vector2(0, Ui.Px(1)),
                Size = new Vector2(barWidth, Ui.Px(12)),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            barHost.AddChild(bar);
            grid.AddChild(barHost);

            var range = Ui.MakeMonoLabel(
                $"{w.Early:+0.#;-0.#;0} / {w.Late:+0.#;-0.#;0}", Ui.Fs(11), TextDim);
            range.VerticalAlignment = VerticalAlignment.Center;
            grid.AddChild(range);
        }

        if (set.Windows.Count > shown)
            _judgePreview.AddChild(Ui.MakeLabel(
                Ui.T("judge.more", set.Windows.Count - shown), 12, TextDim));
    }

    private void OnJudgeSelected(long index)
    {
        var sets = JudgeSets.All();
        if (index < 0 || index >= sets.Count) return;

        Settings.SetJudgeSetId(sets[(int)index].Id);
        RefreshJudgePreview();
        // 全局判定变了，历史成绩的换算显示要立即刷新
        RefreshChartListScores();
        RefreshBestScore();
    }

    private void OnDuplicateJudgePressed()
    {
        var current = JudgeSets.Resolve(CurrentChartOd());
        var copy = JudgeSets.Duplicate(current);
        Settings.SetJudgeSetId(copy.Id);
        RefreshJudgePicker();
        Game.Instance?.Notify(Ui.T("judge.duplicated", copy.Name), "success");
    }

    private void OnEditJudgePressed()
    {
        ChartInfo? chart = null;
        if (_song != null && _song.Charts.Count > 0)
            chart = _song.Charts[Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1)];
        Game.Instance?.ShowJudgeEditor(chart: chart);
    }

    /// <summary>当前选中的谱面路径；没有选中时返回空串。</summary>
    private string CurrentChartPath()
    {
        if (_song == null || _song.Charts.Count == 0) return "";
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        return _song.Charts[index].ChartPath;
    }

    private void OnChartOffsetChanged(double value)
    {
        string path = CurrentChartPath();
        if (path.Length == 0) return;

        Settings.SetChartOffset(path, value);
        _chartOffsetValue.Text = $"{value:+0;-0;0} ms";
    }

    /// <summary>把谱面设置区同步到当前选中的谱面。</summary>
    private void RefreshChartPanel()
    {
        string path = CurrentChartPath();
        bool has = path.Length > 0;

        _chartPanel.Visible = has;
        if (!has) return;

        double offset = Settings.GetChartOffset(path);
        _chartOffsetBar.SetValueSilent(offset);
        _chartOffsetValue.Text = $"{offset:+0;-0;0} ms";
    }

    private static string SongLine(SongSet song) => song.DisplayName;

    /// <summary>按设置拼出一条列表项文字：星级区间 / 键数 / 曲名 / 艺术家 / 时长。</summary>
    private string BuildSongLine(SongSet song)
    {
        var parts = new List<string>(5);

        // 双算法星级区间（☀️ min~max  🌙 min~max；仅显示已缓存的，未算完不阻塞列表）
        string stars = BuildSongStarRange(song);
        if (stars.Length > 0) parts.Add(stars);

        // 已游玩标记：一眼区分新谱与老谱
        if (song.Charts.Exists(c => ScoreStore.HasPlayed(c.ChartPath))) parts.Add("✓");

        if (Settings.ListShowKeys)
        {
            string keys = KeyTagText(song);
            if (keys.Length > 0) parts.Add(keys);
        }

        // 曲名始终显示
        parts.Add(song.DisplayTitle);

        if (Settings.ListShowArtist && !string.IsNullOrEmpty(song.DisplayArtist))
            parts.Add(song.DisplayArtist);

        if (Settings.ListShowDuration)
        {
            double len = SongDurationSec(song);
            if (len > 0) parts.Add(TimeText(len));
        }

        return string.Join("  ·  ", parts);
    }

    /// <summary>一首歌里各难度的星级区间：☀️ min~max（仅 ≤10K）与 🌙 min~max。</summary>
    private string BuildSongStarRange(SongSet song)
    {
        double osuMin = double.MaxValue, osuMax = double.MinValue;
        double sunMin = double.MaxValue, sunMax = double.MinValue;
        bool hasOsu = false, hasSunny = false;
        var mods = DisplayModsFor(song);

        foreach (var c in song.Charts)
        {
            var st = ChartDifficulty.TryPeek(c, mods);
            if (st == null) continue;

            if (Settings.ShowOsuStar)
            {
                osuMin = Math.Min(osuMin, st.Osu);
                osuMax = Math.Max(osuMax, st.Osu);
                hasOsu = true;
            }
            if (st.HasSunny && Settings.ShowSunnyStar)
            {
                sunMin = Math.Min(sunMin, st.Sunny);
                sunMax = Math.Max(sunMax, st.Sunny);
                hasSunny = true;
            }
        }

        var parts = new List<string>(2);
        if (hasSunny)
            parts.Add(Math.Abs(sunMax - sunMin) < 0.005
                ? $"☀️{sunMax:0.00}"
                : $"☀️{sunMin:0.00}~{sunMax:0.00}");
        if (hasOsu)
            parts.Add(Math.Abs(osuMax - osuMin) < 0.005
                ? $"🌙{osuMax:0.00}"
                : $"🌙{osuMin:0.00}~{osuMax:0.00}");
        return string.Join("  ", parts);
    }

    /// <summary>星级区间原始数值（供自绘行分色）。</summary>
    private (double sunMin, double sunMax, bool hasSun, double osuMin, double osuMax, bool hasOsu) SongStarRange(SongSet song)
    {
        double osuMin = double.MaxValue, osuMax = double.MinValue;
        double sunMin = double.MaxValue, sunMax = double.MinValue;
        bool hasOsu = false, hasSunny = false;
        var mods = DisplayModsFor(song);

        foreach (var c in song.Charts)
        {
            var st = ChartDifficulty.TryPeek(c, mods);
            if (st == null) continue;
            if (Settings.ShowOsuStar)
            {
                osuMin = Math.Min(osuMin, st.Osu);
                osuMax = Math.Max(osuMax, st.Osu);
                hasOsu = true;
            }
            if (st.HasSunny && Settings.ShowSunnyStar)
            {
                sunMin = Math.Min(sunMin, st.Sunny);
                sunMax = Math.Max(sunMax, st.Sunny);
                hasSunny = true;
            }
        }
        return (sunMin, sunMax, hasSunny, osuMin, osuMax, hasOsu);
    }

    /// <summary>除星级外的其余文字（已游玩 / 键数 / 曲名 / 艺术家 / 时长）。</summary>
    private string BuildSongRestText(SongSet song)
    {
        var parts = new List<string>(4);
        if (song.Charts.Exists(c => ScoreStore.HasPlayed(c.ChartPath))) parts.Add("✓");
        if (Settings.ListShowKeys)
        {
            string keys = KeyTagText(song);
            if (keys.Length > 0) parts.Add(keys);
        }
        parts.Add(song.DisplayTitle);
        if (Settings.ListShowArtist && !string.IsNullOrEmpty(song.DisplayArtist)) parts.Add(song.DisplayArtist);
        if (Settings.ListShowDuration)
        {
            double len = SongDurationSec(song);
            if (len > 0) parts.Add(TimeText(len));
        }
        return string.Join("  ·  ", parts);
    }

    private SongListRow BuildRowAt(int index)
    {
        var entry = _rowEntries[index];
        if (entry.Song == null)
        {
            bool collapsed = _collapsedGroups.Contains(entry.Header);
            return new SongListRow
            {
                IsHeader = true,
                HeaderKey = entry.Header,
                HeaderCollapsed = collapsed,
                RawText = $"{(collapsed ? "▶" : "▼")} {entry.Header}  ({entry.HeaderCount})",
            };
        }
        return BuildSongRow(entry.Song, entry.VisibleIndex);
    }

    /// <summary>构建自绘列表的一行：星级数字按算法分色，其余默认色。</summary>
    private SongListRow BuildSongRow(SongSet song, int visibleIndex)
    {
        var row = new SongListRow { VisibleIndex = visibleIndex };
        var r = SongStarRange(song);
        var parts = new List<string>(6);

        if (r.hasSun && Settings.ShowSunnyStar)
        {
            string t = Math.Abs(r.sunMax - r.sunMin) < 0.005
                ? $"{r.sunMax:0.00}☀️"
                : $"{r.sunMin:0.00}~{r.sunMax:0.00}☀️";
            row.Segments.Add((t, StarChips.SunnyColor));
            row.Segments.Add(("  ", Ui.TextDim));
            parts.Add(t);
        }

        if (r.hasOsu && Settings.ShowOsuStar)
        {
            string t = Math.Abs(r.osuMax - r.osuMin) < 0.005
                ? $"{r.osuMax:0.00}🌙"
                : $"{r.osuMin:0.00}~{r.osuMax:0.00}🌙";
            row.Segments.Add((t, StarChips.OsuColor));
            row.Segments.Add(("  ·  ", Ui.TextDim));
            parts.Add(t);
        }

        // PP（各难度取最大满 PP，优先使用预计算结果）
        if (Settings.ShowPp)
        {
            double maxPp = 0;
            var mods = DisplayModsFor(song);
            foreach (var c in song.Charts)
            {
                var st = ChartDifficulty.TryPeek(c, mods);
                if (st == null) continue;
                maxPp = Math.Max(maxPp, st.FullPp > 0
                    ? st.FullPp
                    : ManiaPerformance.Pp(st.Osu, st.NoteCount > 0 ? st.NoteCount : c.Notes.Length, 1.0));
            }
            if (maxPp > 0)
            {
                row.Segments.Add(($"⚡{maxPp:0}", new Color("ffe066")));
                row.Segments.Add(("  ·  ", Ui.TextDim));
                parts.Add($"⚡{maxPp:0}");
            }
        }

        string rest = BuildSongRestText(song);
        if (rest.Length > 0)
        {
            row.Segments.Add((rest, Ui.Text));
            parts.Add(rest);
        }

        row.RawText = string.Join("  ·  ", parts);
        return row;
    }

    /// <summary>列表显示用 Mods：只有当前选中谱包可以显示临时 Mod 结果，其它歌始终显示无 Mod 缓存。</summary>
    private GameMods DisplayModsFor(SongSet song)
        => !_mods.IsVanilla && ReferenceEquals(song, _song) ? _mods : NoMods;

    /// <summary>键数标签：单个 "[4K]"，多个 "[5K, 8K]"；无难度返回空串。</summary>
    private static string KeyTagText(SongSet song)
    {
        if (song.Charts.Count == 0) return "";
        var modes = new SortedSet<int>();
        foreach (var c in song.Charts) modes.Add(c.KeyCount);
        if (modes.Count == 0) return "";
        var list = new List<string>(modes.Count);
        foreach (var k in modes) list.Add($"{k}K");
        return list.Count == 1 ? $"[{list[0]}]" : $"[{string.Join(", ", list)}]";
    }

    /// <summary>取歌曲时长（秒），未知返回 0。</summary>
    private static double SongDurationSec(SongSet song)
    {
        foreach (var c in song.Charts) if (c.AudioLength > 0) return c.AudioLength;
        return 0;
    }

    private static string TimeText(double seconds)
    {
        int s = (int)Math.Round(seconds);
        return $"{s / 60}:{s % 60:00}";
    }

    /// <summary>
    /// 右侧当前谱包用的星级读取：自定义/判定 OD 时只认当前设置下的实时结果，
    /// 没算完就显示“计算中”，不拿谱面 OD 的旧缓存冒充。使用谱面 OD 时直接读缓存。
    /// </summary>
    private ChartStar? PeekChartStar(ChartInfo chart)
    {
        bool realtimeOd = Settings.DifficultyRealtimeRecalc
                          && Settings.DifficultyOdSource != Settings.DiffOdSource.Chart;
        return realtimeOd
            ? ChartDifficulty.TryPeekCurrent(chart, _mods)
            : ChartDifficulty.TryPeek(chart, _mods);
    }

    /// <summary>难度行文字：键数 + 难度名 + OD + 双算法星级 +（有时长时）时长。</summary>
    private string ChartLineWithStars(ChartInfo chart)
    {
        string text = $"{chart.DiffTag}   OD {chart.OverallDifficulty:0.#}";
        var star = PeekChartStar(chart);
        if (star == null)
        {
            text += $"   {Ui.T("select.calculatingShort")}";
        }
        else
        {
            string stars = ChartDifficulty.FormatStars(star);
            if (stars.Length > 0) text += $"   {stars}";
            if (Settings.ShowPp)
            {
                int hits = star.NoteCount > 0 ? star.NoteCount : chart.Notes.Length;
                text += $"   ⚡{(int)Math.Round(ManiaPerformance.Pp(star.Osu, hits, 1.0))}";
            }
        }
        if (chart.AudioLength > 0)
            text += $"   {TimeText(chart.AudioLength / Math.Max(0.01, _mods.Rate))}";
        return text;
    }

    /// <summary>把列表的行高/字号按设置档位应用。</summary>
    private void ApplyListRowHeight()
    {
        if (_songList == null) return;
        _songList.RowHeight = Settings.ListRowHeight switch
        {
            Settings.SongRowHeight.Narrow => 30,
            Settings.SongRowHeight.Wide => 58,
            _ => 42,
        };
        _songList.RowFontSize = Settings.ListRowHeight switch
        {
            Settings.SongRowHeight.Narrow => 15,
            Settings.SongRowHeight.Wide => 21,
            _ => 18,
        };
        _songList.QueueRedraw();
    }

    /// <summary>标题栏里的皮肤下拉框：列出默认皮肤与 Skin 下所有 osk 皮肤。</summary>
    private Control MakeSkinPicker()
    {
        var option = Ui.MakeOption(17);
        option.CustomMinimumSize = new Vector2(240, 48);

        _skinPickerOption = option;
        _skinPickerSkins = new List<SkinInfo>
        {
            new() { Id = SkinLibrary.DefaultId, IsDefault = true, Name = Ui.T("skin.default") },
        };
        RefreshSkinPicker();

        option.ItemSelected += index =>
        {
            if (_syncingSkinPicker) return;
            int i = Mathf.Clamp((int)index, 0, _skinPickerSkins.Count - 1);
            Settings.SetSkinId(_skinPickerSkins[i].Id);
        };

        // 皮肤目录可能有很多贴图；扫描放后台，下拉框先显示默认项，扫完自动补全。
        _ = LoadSkinPickerAsync();
        return option;
    }

    private OptionButton? _skinPickerOption;
    private List<SkinInfo> _skinPickerSkins = new();
    private bool _syncingSkinPicker;

    private async Task LoadSkinPickerAsync()
    {
        List<SkinInfo> skins;
        try
        {
            skins = await Task.Run(SkinLibrary.Scan);
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤列表读取失败：{e.Message}");
            return;
        }

        if (!IsInstanceValid(this) || _skinPickerOption == null) return;
        _skinPickerSkins = skins;
        RefreshSkinPicker();
    }

    private void RefreshSkinPicker()
    {
        var option = _skinPickerOption;
        if (option == null) return;

        _syncingSkinPicker = true;
        try
        {
            option.Clear();
            foreach (var skin in _skinPickerSkins) option.AddItem(skin.DisplayName);

            int selected = _skinPickerSkins.FindIndex(s => s.Id == Settings.SkinId);
            option.Selected = selected >= 0 ? selected : 0;
            option.FitToLongestItem = true;
        }
        finally
        {
            _syncingSkinPicker = false;
        }
    }

    /// <summary>标题栏里的 HUD 预设下拉框：选一个预设即套用到当前皮肤。</summary>
    private Control MakeHudPresetPicker()
    {
        var option = Ui.MakeOption(17);
        option.CustomMinimumSize = new Vector2(220, 48);

        HudPresetStore.EnsureLoaded();
        option.Clear();
        option.AddItem(Ui.T("select.hudPresetCurrent"));
        foreach (var preset in HudPresetStore.Items) option.AddItem(preset.Name);
        option.Selected = 0;

        option.ItemSelected += index =>
        {
            int i = (int)index - 1;
            if (i < 0) return;

            var cfg = HudPresetStore.Get(i);
            if (cfg == null) return;

            HudConfig.Save(Settings.ResolveSkin(), cfg);
            Game.Instance?.Notify(Ui.T("select.hudPresetApplied", HudPresetStore.Items[i].Name), "success");
        };

        option.FitToLongestItem = true;
        return option;
    }

    private void ShowEmptyState()
    {
        _empty.Visible = true;
        _jacketHolder.Visible = false;
        _title.Text = "";
        _artist.Text = "";
        _mapper.Text = "";
        _mapper.Visible = false;
        _meta.Text = "";
        if (_statsRow != null) _statsRow.Visible = false;
        _chartSection.Visible = false;
        _chartPanel.Visible = false;
        if (_vizPanel != null) _vizPanel.Visible = false;
        if (_judgePanel != null) _judgePanel.Visible = false;
        _playButton.Disabled = true;
    }

    private void OnSongRowSelected(int rowIndex)
    {
        _keyboardNavTarget = KeyboardNavTarget.Songs;
        if (IsHeaderRow(rowIndex))
        {
            ToggleGroup(rowIndex);
            return;
        }
        int visibleIndex = ItemToVisibleIndex(rowIndex);
        if (visibleIndex < 0) return;   // 点到分组标题
        if (visibleIndex >= _visible.Count) return;
        if (_songList.SelectedIndex != rowIndex) _songList.SelectRow(rowIndex, false);
        SelectSong(visibleIndex);
    }

    /// <summary>点击分组标题：切换该组的折叠/展开状态。</summary>
    private void ToggleGroup(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _rowEntries.Count) return;
        var entry = _rowEntries[rowIndex];
        if (entry.Song != null || string.IsNullOrEmpty(entry.Header)) return;

        if (!_collapsedGroups.Add(entry.Header))
            _collapsedGroups.Remove(entry.Header);

        var view = _currentView ?? _cachedView;
        if (view != null) ApplyView(view);
    }

    private void OnSongRowActivated(int rowIndex)
    {
        int visibleIndex = ItemToVisibleIndex(rowIndex);
        if (visibleIndex < 0) return;
        SelectSong(visibleIndex);
        StartSelected();
    }

    // ---------- 曲目列表右键菜单（删除歌曲 / 谱面） ----------

    private void OnSongRowRightClicked(int rowIndex)
    {
        int visibleIndex = ItemToVisibleIndex(rowIndex);
        if (visibleIndex < 0 || visibleIndex >= _visible.Count) return;   // 分组标题没有菜单

        var song = _visible[visibleIndex];

        _songContextMenu ??= BuildSongContextMenu();
        if (_songContextMenu.GetParent() == null) AddChild(_songContextMenu);
        FillSongContextMenu(_songContextMenu, song);

        // 弹在鼠标位置（Screen 根在画布原点，画布坐标即弹出窗口坐标）
        var mouse = GetGlobalMousePosition();
        _songContextMenu.Position = new Vector2I((int)mouse.X, (int)mouse.Y);
        _songContextMenu.Popup();
    }

    private PopupMenu BuildSongContextMenu()
    {
        var menu = new PopupMenu();
        menu.IdPressed += OnSongMenuPressed;

        // 谱面子菜单：每行一个难度，点谁删谁
        _chartSubMenu = new PopupMenu { Name = "ChartSubMenu" };
        _chartSubMenu.IdPressed += OnChartMenuPressed;
        menu.AddChild(_chartSubMenu);

        return menu;
    }

    private void FillSongContextMenu(PopupMenu menu, SongSet song)
    {
        _contextSong = song;
        menu.Clear();

        // 隐藏不触碰磁盘，因此 lazer 虚拟歌也可以直接隐藏。
        menu.AddItem(Ui.T("songmenu.hideSong"), SongMenuHideSong);

        // 只做零 I/O 的虚拟路径判断；真正的磁盘可删除性由后台 DeleteSongAsync 再校验一次。
        if (song.FolderPath.Contains("::", StringComparison.Ordinal))
        {
            // lazer 虚拟歌的文件在 lazer 的 files 哈希库里，游戏侧删文件会弄坏它的数据库
            menu.AddSeparator();
            menu.AddItem(Ui.T("songmenu.lazerHint"));
            menu.SetItemDisabled(menu.ItemCount - 1, true);
            return;
        }

        menu.AddItem(Ui.T("songmenu.deleteSong"), SongMenuDeleteSong);
        menu.AddSeparator();

        if (_chartSubMenu == null) return;
        _chartSubMenu.Clear();
        for (int i = 0; i < song.Charts.Count; i++)
            _chartSubMenu.AddItem(song.Charts[i].DiffTag, i);
        menu.AddSubmenuNodeItem(Ui.T("songmenu.deleteCharts"), _chartSubMenu);
    }

    private void OnSongMenuPressed(long id)
    {
        if (_contextSong == null) return;
        if (id == SongMenuDeleteSong) ConfirmDeleteSong(_contextSong);
        else if (id == SongMenuHideSong) HideSongFromSelection(_contextSong);
    }

    private void OnChartMenuPressed(long id)
    {
        var song = _contextSong;
        if (song == null || id < 0 || id >= song.Charts.Count) return;
        ConfirmDeleteChart(song, song.Charts[(int)id]);
    }

    // ---------- 右侧难度列表右键菜单（删除谱面 / 删除歌曲） ----------

    private void OnChartItemRightClicked(long index, Vector2 at, long button)
    {
        if (button != (long)MouseButton.Right) return;
        if (_song == null || index < 0 || index >= _song.Charts.Count) return;

        var song = _song;
        var chart = song.Charts[(int)index];

        _chartContextMenu ??= BuildChartContextMenu();
        if (_chartContextMenu.GetParent() == null) AddChild(_chartContextMenu);
        FillChartContextMenu(_chartContextMenu, song, chart);

        // ItemClicked 的坐标是 ItemList 局部坐标，换算成画布坐标再弹
        var pos = _chartList.GetGlobalTransform() * at;
        _chartContextMenu.Position = new Vector2I((int)pos.X, (int)pos.Y);
        _chartContextMenu.Popup();
    }

    private PopupMenu BuildChartContextMenu()
    {
        var menu = new PopupMenu();
        menu.IdPressed += OnChartContextMenuPressed;
        return menu;
    }

    private void FillChartContextMenu(PopupMenu menu, SongSet song, ChartInfo chart)
    {
        _contextSong = song;
        _contextChart = chart;
        menu.Clear();

        // 隐藏不触碰磁盘，因此 lazer 虚拟歌也可以直接隐藏。
        menu.AddItem(Ui.T("songmenu.hideChart"), SongMenuHideChart);

        // 只做零 I/O 的虚拟路径判断；真正的磁盘可删除性由后台删除流程再校验一次。
        if (song.FolderPath.Contains("::", StringComparison.Ordinal))
        {
            // lazer 虚拟歌的文件在 lazer 的 files 哈希库里，游戏侧删文件会弄坏它的数据库
            menu.AddSeparator();
            menu.AddItem(Ui.T("songmenu.lazerHint"));
            menu.SetItemDisabled(menu.ItemCount - 1, true);
            return;
        }

        menu.AddItem(Ui.T("songmenu.deleteChart"), SongMenuDeleteChart);
        menu.AddSeparator();
        menu.AddItem(Ui.T("songmenu.deleteSong"), SongMenuDeleteSong);
    }

    private void OnChartContextMenuPressed(long id)
    {
        var song = _contextSong;
        var chart = _contextChart;
        if (song == null || chart == null) return;

        if (id == SongMenuDeleteChart) ConfirmDeleteChart(song, chart);
        else if (id == SongMenuDeleteSong) ConfirmDeleteSong(song);
        else if (id == SongMenuHideChart) HideChartFromSelection(song, chart);
    }

    private void HideSongFromSelection(SongSet song)
    {
        if (!LibraryVisibility.HideSong(song)) return;
        Game.Instance?.Notify(Ui.T("songmenu.hiddenSong", song.DisplayName), "success", 2.5);
        _cachedView = null;
        if (_song == song) _song = null;
        LoadLibraryAsync();
    }

    private void HideChartFromSelection(SongSet song, ChartInfo chart)
    {
        if (!LibraryVisibility.HideChart(chart)) return;
        Game.Instance?.Notify(Ui.T("songmenu.hiddenChart", chart.DiffTag), "success", 2.5);
        _cachedView = null;
        if (_song != null && string.Equals(_song.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase))
            _song = null;
        LoadLibraryAsync();
    }

    private void ConfirmDeleteSong(SongSet song)
    {
        _deleteDialog ??= BuildDeleteDialog();
        if (_deleteDialog.GetParent() == null) AddChild(_deleteDialog);

        _pendingDelete = () => ExecuteDeleteSong(song);
        _deleteDialog.Title = Ui.T("songmenu.deleteSong");
        if (_deleteMessage != null)
            _deleteMessage.Text = Ui.T("songmenu.deleteSongConfirm", song.DisplayName, song.Charts.Count);
        _deleteDialog.PopupCentered(new Vector2I(620, 240));
    }

    private void ConfirmDeleteChart(SongSet song, ChartInfo chart)
    {
        _deleteDialog ??= BuildDeleteDialog();
        if (_deleteDialog.GetParent() == null) AddChild(_deleteDialog);

        _pendingDelete = () => ExecuteDeleteChart(song, chart);
        _deleteDialog.Title = Ui.T("songmenu.deleteCharts");
        if (_deleteMessage != null)
            _deleteMessage.Text = Ui.T("songmenu.deleteChartConfirm", chart.DiffTag);
        _deleteDialog.PopupCentered(new Vector2I(620, 240));
    }

    private ConfirmationDialog BuildDeleteDialog()
    {
        var dialog = new ConfirmationDialog
        {
            OkButtonText = Ui.T("songmenu.confirmDelete"),
            CancelButtonText = Ui.T("folders.cancel"),
            Exclusive = true,
        };

        _deleteMessage = Ui.MakeLabel("", 15, Ui.Text);
        _deleteMessage.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _deleteMessage.CustomMinimumSize = new Vector2(560, 90);
        dialog.AddChild(_deleteMessage);

        dialog.Confirmed += () =>
        {
            var action = _pendingDelete;
            _pendingDelete = null;
            action?.Invoke();
        };
        return dialog;
    }

    /// <summary>删除整首歌：停掉正在播的预览 → 删文件夹 → 清成绩/收藏/歌单引用 → 刷新列表。</summary>
    private async void ExecuteDeleteSong(SongSet song)
    {
        var music = Game.Instance?.Music;
        if (music?.CurrentSong != null
            && string.Equals(music.CurrentSong.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            music.Stop();   // 先停，避免音频/谱面文件被占用
            if (_song == song) _previewDuration = 0;
        }

        // 大文件夹递归删除放后台，避免右键删除后整个界面卡住。
        var (ok, error) = await ChartLibrary.DeleteSongAsync(song);
        if (!ok)
        {
            Game.Instance?.Notify(Ui.T("songmenu.deleteFailed", error), "error");
            return;
        }

        ScoreStore.RemoveCharts(song.Charts.Select(c => c.ChartPath));
        Collections.ForgetCharts(song.Charts.Select(c => c.ChartPath));
        LibraryVisibility.UnhideSongAndCharts(song);
        SongLibraryCache.RemoveSong(song);

        if (!IsInstanceValid(this)) return;
        Game.Instance?.Notify(Ui.T("songmenu.deleted", song.DisplayName), "success", 2.5);

        // 本地列表同步移除（筛选基于内存列表，立即少一行，不用整库重扫）
        _songs.RemoveAll(s => s == song
            || string.Equals(s.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase));
        _cachedView = null;
        if (_song == song) _song = null;
        RequestFilter();
    }

    /// <summary>删除单个谱面：删 .osu 文件 → 清成绩/收藏引用 → 同步界面；删到最后一个难度则整首歌消失。</summary>
    private async void ExecuteDeleteChart(SongSet song, ChartInfo chart)
    {
        var (ok, error) = await ChartLibrary.DeleteChartAsync(chart);
        if (!ok)
        {
            Game.Instance?.Notify(Ui.T("songmenu.deleteFailed", error), "error");
            return;
        }

        ScoreStore.RemoveCharts(new[] { chart.ChartPath });
        Collections.ForgetCharts(new[] { chart.ChartPath });
        LibraryVisibility.UnhideChart(chart.ChartPath);
        if (!IsInstanceValid(this)) return;

        Game.Instance?.Notify(Ui.T("songmenu.chartDeleted", chart.DiffTag), "success", 2.5);

        // 删除前记住当前选中的谱面，删除后按路径找回（避免下标漂移选错难度）
        string selectedPath = _song == song ? CurrentChartPath() : "";

        song.Charts.Remove(chart);
        SongLibraryCache.MarkSongsChanged();
        _cachedView = null;

        // 没有谱面了 → 这首歌从曲库消失（只剩音频的文件夹扫描不再收录）
        if (song.Charts.Count == 0)
        {
            var music = Game.Instance?.Music;
            if (music?.CurrentSong != null
                && string.Equals(music.CurrentSong.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase))
                music.Stop();

            _songs.RemoveAll(s => s == song
                || string.Equals(s.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase));
            SongLibraryCache.RemoveSong(song);
            if (_song == song) _song = null;
            RequestFilter();
            return;
        }

        // 删的是当前选中的歌 → 重建难度列表与右侧信息
        if (_song == song)
        {
            int found = selectedPath.Length > 0
                ? song.Charts.FindIndex(c => string.Equals(c.ChartPath, selectedPath, StringComparison.OrdinalIgnoreCase))
                : -1;
            // 删的就是选中的那条 → 顺延到相邻难度
            _lastSelectedChartIndex = found >= 0
                ? found
                : Math.Clamp(_lastSelectedChartIndex, 0, song.Charts.Count - 1);
            int visible = _visible.IndexOf(song);
            if (visible >= 0) SelectSong(visible);
            else RequestFilter();
        }
        else
        {
            // 行文字里带键数等信息，让可见行重绘一下
            _songList.RefreshRows();
        }
    }

    // ---------- 搜索 / 筛选 / 排序 / 分组 ----------

    private void BuildToolbar(VBoxContainer parent)
    {
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(24)) };
        header.AddThemeConstantOverride("separation", Ui.Px(8));
        header.AddChild(Ui.MakeKicker("TRACK INDEX / 曲目索引", TextDim));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _countLabel = Ui.MakeMonoLabel("", Ui.Fs(9), TextDim);
        _countLabel.VerticalAlignment = VerticalAlignment.Center;
        _countLabel.HorizontalAlignment = HorizontalAlignment.Right;
        header.AddChild(_countLabel);
        parent.AddChild(header);

        var row1 = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(38)) };
        row1.AddThemeConstantOverride("separation", Ui.Px(8));
        parent.AddChild(row1);

        _searchBox = new LineEdit
        {
            PlaceholderText = Ui.T("select.searchPlaceholder"),
            CustomMinimumSize = new Vector2(0, Ui.Px(36)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
            Text = _query,
        };
        _searchBox.TextChanged += OnSearchTextChanged;
        row1.AddChild(_searchBox);

        _collectionFilter = Ui.MakeOption(12);
        _collectionFilter.CustomMinimumSize = new Vector2(Ui.Px(176), Ui.Px(36));
        BuildCollectionOptions();
        _collectionFilter.ItemSelected += index =>
        {
            if ((int)index == _collectionFilter.ItemCount - 1)
            {
                _collectionFilter.Selected = _collectionMode;
                OnPlaylistsPressed();
                return;
            }

            _collectionMode = Mathf.Clamp((int)index, 0, 999);
            _favoritesOnly = _collectionMode == 1;
            _collapsedGroups.Clear();
            RequestFilter();
        };
        row1.AddChild(_collectionFilter);

        var row2 = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        row2.AddThemeConstantOverride("separation", Ui.Px(7));
        parent.AddChild(row2);

        var keyOption = Ui.MakeOption(12);
        keyOption.CustomMinimumSize = new Vector2(Ui.Px(104), Ui.Px(32));
        var keyLabels = new List<string> { Ui.T("select.allKeyModes") };
        foreach (int k in KeyBindings.KeyModes) keyLabels.Add($"{k}K");
        Ui.FillOption(keyOption, keyLabels.ToArray());
        keyOption.Selected = _keyFilter <= 0
            ? 0
            : Mathf.Max(0, Array.IndexOf(KeyBindings.KeyModes, _keyFilter) + 1);
        keyOption.ItemSelected += index =>
        {
            _keyFilter = index <= 0
                ? 0
                : KeyBindings.KeyModes[Mathf.Clamp((int)index - 1, 0, KeyBindings.KeyModes.Length - 1)];
            _collapsedGroups.Clear();
            RequestFilter();
        };
        row2.AddChild(keyOption);

        var sortOption = Ui.MakeOption(12);
        sortOption.CustomMinimumSize = new Vector2(Ui.Px(142), Ui.Px(32));
        Ui.FillOption(sortOption,
            Ui.T("sort.title"), Ui.T("sort.artist"), Ui.T("sort.recentPlayed"),
            Ui.T("sort.recentAdded"), Ui.T("sort.keyMode"), Ui.T("sort.duration"),
            Ui.T("rating.sortBy"));
        sortOption.Selected = (int)_sort;
        sortOption.ItemSelected += index =>
        {
            _sort = (SongSort)Mathf.Clamp((int)index, 0, (int)SongSort.Rating);
            RequestFilter();
        };
        row2.AddChild(sortOption);

        var groupOption = Ui.MakeOption(12);
        groupOption.CustomMinimumSize = new Vector2(Ui.Px(120), Ui.Px(32));
        Ui.FillOption(groupOption,
            Ui.T("group.none"), Ui.T("group.folder"), Ui.T("group.initial"),
            Ui.T("group.artistInitial"), Ui.T("group.keyMode"));
        groupOption.Selected = (int)_group;
        groupOption.ItemSelected += index =>
        {
            _group = (SongGroup)Mathf.Clamp((int)index, 0, (int)SongGroup.KeyMode);
            _collapsedGroups.Clear();
            _autoCollapseGroupPending = _group != SongGroup.None;
            RequestFilter();
        };
        row2.AddChild(groupOption);

        var randomBtn = Ui.MakeGhostButton(Ui.T("select.random"), OnRandomPressed, Ui.Fs(11));
        randomBtn.CustomMinimumSize = new Vector2(0, Ui.Px(32));
        row2.AddChild(randomBtn);

        var suggestBtn = Ui.MakeGhostButton(Ui.T("select.suggest"), OnSuggestPressed, Ui.Fs(11));
        suggestBtn.CustomMinimumSize = new Vector2(0, Ui.Px(32));
        suggestBtn.TooltipText = Ui.T("select.suggestNote");
        row2.AddChild(suggestBtn);

        var difficultyRangeSection = new VBoxContainer();
        difficultyRangeSection.AddThemeConstantOverride("separation", Ui.Px(2));
        parent.AddChild(difficultyRangeSection);

        var rangeHeader = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(32)) };
        rangeHeader.AddThemeConstantOverride("separation", Ui.Px(8));
        difficultyRangeSection.AddChild(rangeHeader);

        var rangeTitle = Ui.MakeLabel(Ui.T("select.difficultyRange"), Ui.Fs(12), Ui.Text);
        rangeTitle.VerticalAlignment = VerticalAlignment.Center;
        rangeHeader.AddChild(rangeTitle);

        _difficultyRangeSummary = Ui.MakeMonoLabel("", Ui.Fs(11), Ui.Accent);
        _difficultyRangeSummary.VerticalAlignment = VerticalAlignment.Center;
        rangeHeader.AddChild(_difficultyRangeSummary);
        rangeHeader.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _difficultyRangeToggle = Ui.MakeIconButton("⌄", ToggleDifficultyRange,
            Ui.T("select.difficultyRangeExpand"), size: 30, fontSize: 16);
        _difficultyRangeToggle.CustomMinimumSize = new Vector2(Ui.Px(30), Ui.Px(28));
        _difficultyRangeToggle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        rangeHeader.AddChild(_difficultyRangeToggle);

        _difficultyRangeSlider = new DifficultyRangeSlider
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = Ui.T("select.difficultyRangeNote"),
        };
        _difficultyRangeSlider.SetRange(_starMinimum, _starMaximum);
        _difficultyRangeSlider.RangeChanged += OnStarRangeChanged;
        difficultyRangeSection.AddChild(_difficultyRangeSlider);
        UpdateDifficultyRangeSection();
    }

    private void ToggleDifficultyRange()
    {
        _difficultyRangeExpanded = !_difficultyRangeExpanded;
        UpdateDifficultyRangeSection();
    }

    private void UpdateDifficultyRangeSection()
    {
        if (_difficultyRangeToggle == null || _difficultyRangeSummary == null || _difficultyRangeSlider == null)
            return;

        _difficultyRangeSlider.Visible = _difficultyRangeExpanded;
        _difficultyRangeToggle.Text = _difficultyRangeExpanded ? "⌃" : "⌄";
        _difficultyRangeToggle.TooltipText = Ui.T(_difficultyRangeExpanded
            ? "select.difficultyRangeCollapse"
            : "select.difficultyRangeExpand");
        string maximum = _starMaximum >= 20
            ? "∞"
            : _starMaximum.ToString("0.0", CultureInfo.InvariantCulture);
        string metricIcon = Settings.SongSelectDifficultyMetric == Settings.DifficultyFilterMetric.Sunny
            ? "☀"
            : "🌙";
        _difficultyRangeSummary.Text = $"{metricIcon} {_starMinimum.ToString("0.0", CultureInfo.InvariantCulture)} – {maximum}";
    }

    private void OnStarRangeChanged(double minimum, double maximum)
    {
        _starMinimum = minimum;
        _starMaximum = maximum;
        UpdateDifficultyRangeSection();
        _cachedView = null;
        _starFilterPending = true;
        _starFilterDebounceTimer = 0.35;
    }

    /// <summary>推荐一首：优先挑难度接近当前曲目的（±2 级），没有就退回全随机。</summary>
    private void OnSuggestPressed()
    {
        var candidatesInView = _currentView?.AllSongs;
        if (candidatesInView == null || candidatesInView.Count == 0) return;

        double currentLevel = SongLevel(_song);
        if (currentLevel <= 0.001)
        {
            // 当前曲目还没有任何难度缓存，推荐没有可靠基准，直接随机。
            OnRandomPressed();
            return;
        }

        // 蓄水池抽样：只扫一遍，不额外创建候选列表。
        SongSet? picked = null;
        int matches = 0;
        foreach (var song in candidatesInView)
        {
            if (ReferenceEquals(song, _song)) continue;
            double level = SongLevel(song);
            if (level <= 0 || Math.Abs(level - currentLevel) > 2.0) continue;
            matches++;
            if (Random.Shared.Next(matches) == 0) picked = song;
        }

        if (picked == null)
        {
            OnRandomPressed();
            return;
        }

        SelectFilteredSong(picked);
        Game.Instance?.Notify(Ui.T("select.suggestPicked", picked.DisplayName), "info", 2.5);
    }

    private double SongLevel(SongSet? song)
    {
        if (song == null) return 0;

        if (_songLevelCacheDataRevision != ChartDifficulty.DataRevision
            || _songLevelCacheLibraryVersion != SongLibraryCache.Version)
        {
            _songLevelCache.Clear();
            _songLevelCacheDataRevision = ChartDifficulty.DataRevision;
            _songLevelCacheLibraryVersion = SongLibraryCache.Version;
        }

        if (_songLevelCache.TryGetValue(song.FolderPath, out double cachedLevel))
            return cachedLevel;

        double level = 0;
        foreach (var c in song.Charts)
        {
            // 优先读内存里的难度缓存，没有再回退到持久化库。
            var cached = ChartDifficulty.TryPeek(c, NoMods);
            if (cached != null) level = Math.Max(level, cached.Osu);
        }
        _songLevelCache[song.FolderPath] = level;
        return level;
    }

    /// <summary>在当前筛选结果里随机选一首歌。</summary>
    private void OnRandomPressed()
    {
        var songs = _currentView?.AllSongs;
        if (songs == null || songs.Count == 0) return;

        int index = (int)(GD.Randi() % (uint)songs.Count);
        var picked = songs[index];
        // 尽量不重复选中当前歌；只有一首时保持原样。
        if (songs.Count > 1 && ReferenceEquals(picked, _song))
            picked = songs[(index + 1) % songs.Count];

        SelectFilteredSong(picked);
    }

    private void SelectFilteredSong(SongSet song)
    {
        if (_currentView == null) return;

        int visibleIndex = _visible.IndexOf(song);
        if (visibleIndex < 0)
        {
            int groupIndex = _currentView.Groups.FindIndex(item => item.Songs.Contains(song));
            if (groupIndex < 0) return;
            string header = _currentView.Groups[groupIndex].Header;
            if (header.Length == 0) return;

            _collapsedGroups.Remove(header);
            _song = song;
            ApplyView(_currentView);
            visibleIndex = _visible.IndexOf(song);
        }

        if (visibleIndex >= 0 && _song != song) SelectSong(visibleIndex);
    }

    /// <summary>搜索框输入：按设置延迟触发刷新，避免大数据量下每字符都重算。</summary>
    private void OnSearchTextChanged(string text)
    {
        _query = text;
        // 搜索时重新展示匹配结果，不沿用上一次搜索/分组留下的折叠状态。
        if (_group != SongGroup.None) _collapsedGroups.Clear();

        if (!Settings.SearchDelayEnabled || Settings.SearchDelaySeconds <= 0.001)
        {
            RequestFilter();
            return;
        }

        _searchDelayTimer = Settings.SearchDelaySeconds;
        _searchPending = true;
    }

    /// <summary>发起后台筛选。</summary>
    private void RequestFilter()
    {
        _searchPending = false;
        _searchDelayTimer = 0;

        if (_filter == null) return;

        // 星级排序使用后台预计算/磁盘缓存的结果，不在主线程遍历整库。
        // 带 Mod 时只重算当前谱包，其它歌没有 Mod 缓存，排序仍按无 Mod 难度库。
        ChartDifficulty.SortMods = _mods.IsVanilla ? _mods : NoMods;

        _filter.Request(_songs, _query, _keyFilter, _sort, _group, _favoritesOnly,
            Collections.FavoritesSnapshot(), BuildPlaylistFilter(), _starMinimum, _starMaximum,
            Settings.SongSelectDifficultyMetric);
        _requestedViewKey = BuildViewKey();
        _loadingLabel.Visible = _currentView == null
                                || _currentViewLibraryVersion != SongLibraryCache.Version
                                || !string.Equals(_currentViewFilterKey, BuildViewKey(includeStarDataRevision: false),
                                    StringComparison.Ordinal);
    }

    /// <summary>
    /// 恢复选中时的候选歌曲文件夹，按优先级排列：
    /// 本会话上次选中 → 最近游玩过的歌 → 持久化的「上次在听」。
    /// 这样关掉游戏重开也能回到上次那首，而不是回到第一首。
    /// </summary>
    private IEnumerable<string> RestoreFolderCandidates()
    {
        // 0) 全局正在播放的那首歌：进选歌界面时优先对齐它，避免切界面就换歌/重启
        var playingFolder = Game.Instance?.Music?.CurrentSong?.FolderPath;
        if (!string.IsNullOrEmpty(playingFolder))
            yield return playingFolder!;

        // 1) 本会话内上次选中
        if (_lastSelectedFolder.Length > 0)
            yield return _lastSelectedFolder;

        // 2) 最近游玩过的歌曲文件夹（与主菜单「继续游玩」一致）
        string? recentFolder = null;
        DateTime recentTime = DateTime.MinValue;
        foreach (var s in _songs)
        {
            if (s.LastPlayedUtc > recentTime)
            {
                recentTime = s.LastPlayedUtc;
                recentFolder = s.FolderPath;
            }
        }
        if (recentFolder != null && recentFolder.Length > 0)
            yield return recentFolder;

        // 3) 持久化的「上次在听」（音乐管理器续播用的同一份数据）
        if (!string.IsNullOrEmpty(Settings.LastSongFolder))
            yield return Settings.LastSongFolder;
    }

    /// <summary>筛选结果回到主线程后刷新列表，并缓存这次结果供下次进入复用。</summary>
    private void OnFilterCompleted(LibraryView view)
    {
        if (!string.Equals(_requestedViewKey, BuildViewKey(), StringComparison.Ordinal))
        {
            _starFilterPending = true;
            _starFilterDebounceTimer = Math.Min(_starFilterDebounceTimer, 0.15);
            return;
        }

        _cachedView = view;
        _cachedViewKey = BuildViewKey();
        _cachedViewVersion = SongLibraryCache.Version;
        _cachedViewStarRevision = ChartDifficulty.DataRevision;
        ApplyView(view);
    }

    /// <summary>
    /// 把一份筛选结果铺到列表上。首次计算与复用缓存走同一条路径，
    /// 保证恢复选中、计数、分组的行为一致。
    /// </summary>
    private void ApplyView(LibraryView view)
    {
        _loadingLabel.Visible = false;
        _currentView = view;
        _currentViewLibraryVersion = SongLibraryCache.Version;
        _currentViewFilterKey = BuildViewKey(includeStarDataRevision: false);
        ApplyAutoCollapseIfPending(view);

        var previous = _song;

        _visible.Clear();
        _rowEntries.Clear();
        _visibleRowIndex.Clear();
        _songList.Clear();

        foreach (var (header, list) in view.Groups)
        {
            bool collapsed = false;
            if (header.Length > 0)
            {
                collapsed = _collapsedGroups.Contains(header);
                _rowEntries.Add(new SongRowEntry
                {
                    Header = header,
                    HeaderCount = list.Count,
                });
            }
            if (collapsed) continue;

            foreach (var song in list)
            {
                _visibleRowIndex.Add(_rowEntries.Count);
                _rowEntries.Add(new SongRowEntry
                {
                    Song = song,
                    VisibleIndex = _visible.Count,
                });
                _visible.Add(song);
            }
        }

        // 30k 首歌曲时不再一次性 BuildSongRow；列表绘制到哪一行才计算哪一行。
        _songList.SetProvider(_rowEntries.Count, BuildRowAt);

        _countLabel.Text = Ui.T("select.countShort", view.TotalSongs, view.TotalCharts);

        if (_rowEntries.Count == 0)
        {
            // 开启“保留当前选曲”时，搜索无结果不要把右侧当前曲目清空。
            if (Settings.KeepSelectionOnFilter && _song != null)
            {
                _empty.Visible = false;
                return;
            }
            ShowEmptyState();
            return;
        }

        // 全部分组都折叠时，列表仍保留分组行，右侧暂时保留上次选中的曲目。
        if (_visible.Count == 0)
        {
            _empty.Visible = false;
            return;
        }

        // 恢复选中（与主菜单「继续游玩」保持同一优先级）：
        // 1) 保持当前 _song；2) 本会话上次选中的文件夹；
        // 3) 最近游玩过的歌；4) 持久化的「上次在听」(Settings.LastSongFolder，重开游戏后仍在)；
        // 5) 第一首。这样关掉游戏重开也能回到上次那首，而不是永远回到第一首。
        int index = previous != null ? _visible.IndexOf(previous) : -1;
        if (index < 0 && Settings.KeepSelectionOnFilter && previous != null)
        {
            // 当前歌曲不在筛选/分组结果中：保留右侧信息与当前选曲，不强制切歌。
            _songList.SelectRow(-1, false);
            return;
        }
        if (index < 0)
        {
            foreach (var folder in RestoreFolderCandidates())
            {
                if (folder.Length == 0) continue;
                index = _visible.FindIndex(s =>
                    string.Equals(s.FolderPath, folder, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) break;
            }
        }
        if (index < 0) index = 0;
        SelectSong(index);
    }

    /// <summary>切换分组方式后的首次应用：保留当前选曲所在分组，其它分组自动收起。</summary>
    private void ApplyAutoCollapseIfPending(LibraryView view)
    {
        if (!_autoCollapseGroupPending) return;
        _autoCollapseGroupPending = false;

        if (_group == SongGroup.None || view.Groups.Count == 0)
        {
            _collapsedGroups.Clear();
            return;
        }

        string keepHeader = "";
        if (_song != null)
            keepHeader = SongFilterEngine.GroupHeaderFor(_song, _group, _keyFilter);
        bool keepHeaderExists = view.Groups.Any(g =>
            string.Equals(g.Header, keepHeader, StringComparison.OrdinalIgnoreCase));
        if (!keepHeaderExists)
            keepHeader = view.Groups[0].Header;

        _collapsedGroups.Clear();
        foreach (var (header, _) in view.Groups)
        {
            if (header.Length > 0 && !string.Equals(header, keepHeader, StringComparison.OrdinalIgnoreCase))
                _collapsedGroups.Add(header);
        }
    }

    /// <summary>当前筛选条件的缓存键；任一条件或曲库版本变化都不能复用旧视图。</summary>
    private string BuildViewKey(bool includeStarDataRevision = true)
    {
        // 歌单内容没有版本号，用「名字 + 数量」作为轻量指纹；未游玩筛选每次直接重算。
        string collectionStamp = "";
        if (_collectionMode >= 3)
        {
            var names = Collections.PlaylistNames;
            int playlistIndex = _collectionMode - 3;
            if (playlistIndex >= 0 && playlistIndex < names.Count)
                collectionStamp = $"{names[playlistIndex]}:{Collections.PlaylistCount(names[playlistIndex])}";
        }
        else if (_collectionMode == 1)
        {
            collectionStamp = $"fav:{Collections.FavoriteCount}";
        }

        int starDataRevision = includeStarDataRevision && UsesDifficultyDataForView
            ? ChartDifficulty.DataRevision
            : 0;
        return $"{_query.Trim()}|{_keyFilter}|{_starMinimum:0.0}|{_starMaximum:0.0}|{(int)Settings.SongSelectDifficultyMetric}|{starDataRevision}|{(int)_sort}|{(int)_group}|{_favoritesOnly}|{_collectionMode}|{collectionStamp}|hidden:{LibraryVisibility.Version}";
    }

    /// <summary>
    /// 条件与上次一致时直接复用筛选结果；默认视图（启动预热）也走这里。
    /// 返回 false 表示需要重新后台筛选。
    /// </summary>
    private bool TryApplyCachedView()
    {
        int version = SongLibraryCache.Version;

        if (_cachedView != null && _cachedViewVersion == version
            && (!UsesDifficultyDataForView || _cachedViewStarRevision == ChartDifficulty.DataRevision)
            && string.Equals(_cachedViewKey, BuildViewKey(), StringComparison.Ordinal))
        {
            ApplyView(_cachedView);
            return true;
        }

        // 启动预热算好的默认视图：仅当当前条件就是默认条件时可用。
        // 有隐藏内容时不能用它，因为预热视图基于未过滤的原始快照。
        bool isDefaultState = _query.Length == 0 && _keyFilter == 0
            && _starMinimum == 0 && _starMaximum == 20
            && _sort == SongSort.Title && _group == SongGroup.None
            && !_favoritesOnly && _collectionMode == 0;
        if (!isDefaultState || LibraryVisibility.AnyHidden) return false;

        var defaultView = SongLibraryCache.TryGetDefaultView();
        if (defaultView == null) return false;

        ApplyView(defaultView);
        return true;
    }

    /// <summary>当前歌单筛选对应的谱面集合；未选歌单时返回 null。</summary>
    private HashSet<string>? BuildPlaylistFilter()
    {
        // 未游玩：把所有还没成绩的谱面路径收集起来
        if (_collectionMode == 2)
        {
            var unplayed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in _songs)
                foreach (var chart in song.Charts)
                    if (!ScoreStore.HasPlayed(chart.ChartPath))
                        unplayed.Add(chart.ChartPath);
            return unplayed;
        }

        if (_collectionMode < 3) return null;

        var names = Collections.PlaylistNames;
        int index = _collectionMode - 3;
        if (index < 0 || index >= names.Count)
        {
            _collectionMode = 0;
            if (_collectionFilter != null) _collectionFilter.Selected = 0;
            return null;
        }
        return Collections.PlaylistSnapshot(names[index]);
    }

    /// <summary>把 _visible 下标映射到列表行号（跳过分组标题行）。</summary>
    private int VisibleToItemIndex(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= _visibleRowIndex.Count) return -1;
        return _visibleRowIndex[visibleIndex];
    }

    /// <summary>把列表行号映射回 _visible 下标（分组标题返回 -1）。</summary>
    private int ItemToVisibleIndex(int itemIndex)
    {
        if (itemIndex < 0 || itemIndex >= _rowEntries.Count) return -1;
        var entry = _rowEntries[itemIndex];
        return entry.Song == null ? -1 : entry.VisibleIndex;
    }

    private bool IsHeaderRow(int itemIndex)
        => itemIndex >= 0 && itemIndex < _rowEntries.Count && _rowEntries[itemIndex].Song == null;

    // ---------- 难度列表排序 ----------

    /// <summary>按当前下拉选择重排当前歌曲的难度（就地排序 + 按路径找回选中）。</summary>
    private void ApplyChartSort()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        string keep = CurrentChartPath();
        SortChartsInPlace(_song.Charts);

        // 重排后下标会变：按路径找回原来选中的难度
        int found = keep.Length > 0
            ? _song.Charts.FindIndex(c => string.Equals(c.ChartPath, keep, StringComparison.OrdinalIgnoreCase))
            : -1;
        _lastSelectedChartIndex = found >= 0 ? found : 0;

        int visible = _visible.IndexOf(_song);
        if (visible >= 0) SelectSong(visible);
    }

    /// <summary>难度排序：默认/键数 = 键数升序 → 难度名自然序；名称 = 难度名自然序；星级 = 从难到易。</summary>
    private void SortChartsInPlace(List<ChartInfo> charts)
    {
        switch (_chartSort)
        {
            case ChartSortMode.Name:
                charts.Sort((a, b) => NaturalSort.Compare(a.Version, b.Version));
                break;

            case ChartSortMode.Stars:
                charts.Sort((a, b) =>
                {
                    int c = StarOf(b).CompareTo(StarOf(a));
                    return c != 0 ? c : NaturalSort.Compare(a.Version, b.Version);
                });
                break;

            default:
                charts.Sort((a, b) =>
                {
                    int k = a.KeyCount.CompareTo(b.KeyCount);
                    return k != 0 ? k : NaturalSort.Compare(a.Version, b.Version);
                });
                break;
        }
    }

    /// <summary>排序用的星级：Sunny 优先，没有（或不适用）用 osu 星。</summary>
    private double StarOf(ChartInfo chart)
    {
        var star = ChartDifficulty.TryPeek(chart, _mods);
        return star == null ? 0 : star.HasSunny && star.Sunny > 0 ? star.Sunny : star.Osu;
    }

    private void SelectSong(int index, bool autoPreview = true)
    {
        if (index < 0 || index >= _visible.Count) return;

        string folderBefore = _lastSelectedFolder;
        _song = _visible[index];
        _lastSelectedFolder = _song.FolderPath;

        // 按当前下拉选择排序难度（换歌也保持所选的排序方式）
        SortChartsInPlace(_song.Charts);

        int itemIndex = VisibleToItemIndex(index);
        if (itemIndex >= 0)
        {
            _songList.SelectRow(itemIndex, true);
        }

        UiSounds.Switch();
        _empty.Visible = false;
        _chartSection.Visible = true;
        if (_judgePanel != null) _judgePanel.Visible = true;

        _title.Text = _song.DisplayTitle;
        _artist.Text = _song.DisplayArtist;
        _meta.Text = _song.Charts.Count == 1
            ? Ui.T("select.chartCountOne", _song.Charts.Count)
            : Ui.T("select.chartCount", _song.Charts.Count);

        var texture = ChartLibrary.LoadTexture(_song.BackgroundPath);
        _jacketHolder.Visible = texture != null;
        _jacket.Texture = texture;

        _updatingChartList = true;
        try
        {
            _chartList.Clear();
            // 难度列表按数量自适应高度：至少能完整看到约 5 行，多难度歌曲最多约 10 行
            _chartList.CustomMinimumSize = new Vector2(0,
                Mathf.Clamp(80 + _song.Charts.Count * 30, 160, 340));
            foreach (var chart in _song.Charts)
            {
                var rec = ScoreStore.Best(chart.ChartPath, _mods.Rate);
                if (rec != null) rec = ScoreRecalc.ConvertToGlobal(rec); // 历史成绩按全局判定换算显示
                string suffix = rec != null ? "   " + ScoreSuffix(rec) : "";
                _chartList.AddItem(ChartLineWithStars(chart) + suffix);
            }
            if (_song.Charts.Count > 0)
            {
                // 回到同一首歌时恢复上次选中的难度；换歌则回到第一难度
                int chartRestore = _song.FolderPath == folderBefore
                    ? Math.Clamp(_lastSelectedChartIndex, 0, _song.Charts.Count - 1)
                    : 0;
                _chartList.Select(chartRestore);
                _lastSelectedChartIndex = chartRestore;
            }
        }
        finally
        {
            _updatingChartList = false;
        }

        RefreshBestScore();
        RefreshRatingLabel();
        RefreshMapperLabel();
        QueueChartDetailsRefresh();
        RefreshStartButton();
        RefreshChartPanel();
        RefreshModsPanel();

        // 选中动作先完成；星级重算立刻丢到后台线程，不等它算完再让用户切歌。
        _starDirty = false;
        _starDebounceTimer = 0;
        StartStarPrefill();

        if (autoPreview) StartPreview();
        else if (Game.Instance?.Music is { } m) m.PreviewMode = false;
        RebuildHistoryRows();
    }

    /// <summary>在信息面板里显示当前难度的最佳成绩。</summary>
    private void RefreshBestScore()
    {
        if (_bestLabel == null) return;

        string path = CurrentChartPath();
        if (path.Length == 0)
        {
            _bestLabel.Text = "";
            _bestLabel.Visible = false;
            return;
        }

        var rec = ScoreStore.Best(path, _mods.Rate);
        if (rec != null) rec = ScoreRecalc.ConvertToGlobal(rec); // 历史成绩按全局判定换算显示
        _bestLabel.Visible = true;
        string rateSuffix = Math.Abs(_mods.Rate - 1.0) > 0.0001 ? $" @{_mods.Rate:0.###}x" : "";
        if (rec == null)
        {
            _bestLabel.Text = "  ·  " + Ui.T("score.none") + rateSuffix;
            _bestLabel.AddThemeColorOverride("font_color", TextDim);
        }
        else
        {
            _bestLabel.Text = "  ·  " + ScoreSuffix(rec) + rateSuffix;
            _bestLabel.AddThemeColorOverride("font_color", Ui.Accent);
        }

        RefreshFavoriteButton();
    }

    /// <summary>刷新收藏按钮外观。</summary>
    private void RefreshFavoriteButton()
    {
        if (_favButton == null || _song == null) return;
        bool fav = Collections.IsSongFavorite(_song);
        _favButton.Text = fav ? Ui.T("fav.starred") : Ui.T("fav.star");
        _favButton.AddThemeColorOverride("font_color", fav ? new Color("ffe066") : TextDim);
    }

    /// <summary>刷新谱面星级胶囊（会按需解析一次谱面，缓存后很快）。</summary>
    private void RefreshRatingLabel()
    {
        if (_starChips == null) return;

        foreach (var child in _starChips.GetChildren())
        {
            _starChips.RemoveChild(child);
            child.QueueFree();
        }

        string path = CurrentChartPath();
        if (path.Length == 0 || _song == null || _song.Charts.Count == 0) return;

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        var chart = _song.Charts[index];
        var star = PeekChartStar(chart);
        if (star == null)
        {
            _starChips.AddChild(Ui.MakeChip(Ui.T("select.calculatingShort"), TextDim, 13));
            return;
        }

        StarChips.AddTo(_starChips, star, 13);
        if (Settings.ShowPp)
        {
            int hits = star.NoteCount > 0 ? star.NoteCount : chart.Notes.Length;
            double pp = ManiaPerformance.Pp(star.Osu, hits, 1.0);
            _starChips.AddChild(Ui.MakeChip(ManiaPerformance.Format(pp), new Color("ffe066"), 13));
        }
    }

    /// <summary>切换当前歌曲收藏。</summary>
    private void OnToggleFavorite()
    {
        if (_song == null) return;
        bool now = Collections.ToggleSongFavorite(_song);
        RefreshFavoriteButton();
        Game.Instance?.Notify(Ui.T(now ? "fav.added" : "fav.removed"), "success", 2.0);
    }

    /// <summary>打开练习设置对话框。</summary>
    private void OnPracticePressed()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        // 先取预览位置，StopPreview() 会把播放位置归零。
        double previewMs = PreviewTimeMs;
        StopPreview();

        double total = TotalChartMs();
        double start = Settings.AutoplayFromPreview
            ? Math.Clamp(previewMs, 0, Math.Max(0, total - 1000))
            : 0;

        OpenPracticeDialog(start, 0);
    }

    private void OpenPracticeDialog(double startMs, double endMs)
    {
        if (_song == null || _song.Charts.Count == 0) return;

        double total = TotalChartMs();
        _practiceDialog ??= BuildPracticeDialog();
        if (_practiceDialog.GetParent() == null) AddChild(_practiceDialog);
        SyncPracticeDialog(total, startMs, endMs);

        // ConfirmationDialog 的内容较多时，Godot 的 PopupCentered 会先按内容最小尺寸撑高；
        // 这里在弹出后统一锁定尺寸并重新居中，避免对话框跑到屏幕顶部、按钮看不见。
        var desired = new Vector2I(
            Mathf.RoundToInt(820f * Ui.Scale),
            Mathf.RoundToInt(480f * Ui.Scale));
        _practiceDialog.PopupCentered(desired);
        _practiceDialog.MaxSize = desired;
        _practiceDialog.Size = desired;
        var viewport = GetViewport().GetVisibleRect().Size;
        _practiceDialog.Position = new Vector2I(
            Mathf.Max(0, Mathf.RoundToInt((viewport.X - desired.X) * 0.5f)),
            Mathf.Max(0, Mathf.RoundToInt((viewport.Y - desired.Y) * 0.5f)));
    }

    private ConfirmationDialog BuildPracticeDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("practice.pickTitle"),
            OkButtonText = Ui.T("practice.begin"),
            CancelButtonText = Ui.T("folders.cancel"),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(740, 340) };
        box.AddThemeConstantOverride("separation", 12);
        dialog.AddChild(box);

        var note = Ui.MakeLabel(Ui.T("practice.note"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(note);

        // 起点
        var startRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        startRow.AddThemeConstantOverride("separation", 10);
        var startLabel = Ui.MakeLabel(Ui.T("practice.start"), 15, Ui.Text);
        startLabel.CustomMinimumSize = new Vector2(60, 0);
        startLabel.VerticalAlignment = VerticalAlignment.Center;
        startRow.AddChild(startLabel);

        _practiceStartBar = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1000,
            Step = 10,
            CustomMinimumSize = new Vector2(390, 28),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            NudgeStep = 1000,
        };
        _practiceStartBar.ValueChanged += _ => UpdatePracticeLabels();
        startRow.AddChild(_practiceStartBar);

        _practiceStartValue = Ui.MakeLabel("0:00.000", 15, Accent);
        _practiceStartValue.CustomMinimumSize = new Vector2(90, 0);
        _practiceStartValue.VerticalAlignment = VerticalAlignment.Center;
        startRow.AddChild(_practiceStartValue);

        _practiceStartInput = MakePracticeTimeInput();
        _practiceStartInput.TextSubmitted += _ => ApplyPracticeInput(start: true);
        _practiceStartInput.FocusExited += () => ApplyPracticeInput(start: true);
        startRow.AddChild(_practiceStartInput);
        box.AddChild(startRow);

        // 终点
        var endRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        endRow.AddThemeConstantOverride("separation", 10);
        var endLabel = Ui.MakeLabel(Ui.T("practice.end"), 15, Ui.Text);
        endLabel.CustomMinimumSize = new Vector2(60, 0);
        endLabel.VerticalAlignment = VerticalAlignment.Center;
        endRow.AddChild(endLabel);

        _practiceEndBar = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1000,
            Step = 10,
            CustomMinimumSize = new Vector2(390, 28),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            NudgeStep = 1000,
        };
        _practiceEndBar.ValueChanged += _ => UpdatePracticeLabels();
        endRow.AddChild(_practiceEndBar);

        _practiceEndValue = Ui.MakeLabel(Ui.T("practice.toEnd"), 15, Accent);
        _practiceEndValue.CustomMinimumSize = new Vector2(90, 0);
        _practiceEndValue.VerticalAlignment = VerticalAlignment.Center;
        endRow.AddChild(_practiceEndValue);

        _practiceEndInput = MakePracticeTimeInput();
        _practiceEndInput.TextSubmitted += _ => ApplyPracticeInput(start: false);
        _practiceEndInput.FocusExited += () => ApplyPracticeInput(start: false);
        endRow.AddChild(_practiceEndInput);
        box.AddChild(endRow);

        var formatHint = Ui.MakeLabel(Ui.T("practice.manualHint"), 12, TextDim);
        formatHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(formatHint);

        // 循环
        _practiceLoopToggle = new CheckBox { Text = Ui.T("practice.loop"), ButtonPressed = true };
        _practiceLoopToggle.AddThemeFontSizeOverride("font_size", 15);
        box.AddChild(_practiceLoopToggle);

        // 从全谱预览选段：打开预览页，拖动选定后可直接开始练习。
        var previewBtn = Ui.MakeButton(Ui.T("practice.previewSelect"), () =>
        {
            _practiceDialog?.Hide();
            OnOpenPracticePreviewPressed();
        }, 14);
        previewBtn.CustomMinimumSize = new Vector2(0, 34);
        box.AddChild(previewBtn);

        dialog.Confirmed += BeginPractice;
        return dialog;
    }

    private static LineEdit MakePracticeTimeInput()
    {
        return new LineEdit
        {
            PlaceholderText = "0:00.000",
            CustomMinimumSize = new Vector2(104, 36),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Alignment = HorizontalAlignment.Right,
        };
    }

    /// <summary>把对话框里的滑条同步到当前歌/难度的时长。</summary>
    private void SyncPracticeDialog(double totalMs, double startMs, double endMs)
    {
        if (_practiceStartBar == null || _practiceEndBar == null) return;

        totalMs = Math.Max(1000, totalMs);
        _practiceStartBar.MaxValue = totalMs;
        _practiceEndBar.MaxValue = totalMs;
        _practiceStartBar.SetValueSilent(Math.Clamp(startMs, 0, totalMs));
        _practiceEndBar.SetValueSilent(endMs > 0 ? Math.Clamp(endMs, 0, totalMs) : 0);
        UpdatePracticeLabels(forceInputs: true);
    }

    private void UpdatePracticeLabels(bool forceInputs = false)
    {
        if (_practiceStartValue == null || _practiceEndValue == null) return;

        double start = _practiceStartBar?.Value ?? 0;
        double end = _practiceEndBar?.Value ?? 0;
        _practiceStartValue.Text = FormatPracticeTime(start);
        _practiceEndValue.Text = end <= 1 ? Ui.T("practice.toEnd") : FormatPracticeTime(end);

        if (_syncingPracticeInputs) return;
        _syncingPracticeInputs = true;
        try
        {
            if (forceInputs || _practiceStartInput == null || !_practiceStartInput.HasFocus())
                if (_practiceStartInput != null) _practiceStartInput.Text = FormatPracticeTime(start);
            if (forceInputs || _practiceEndInput == null || !_practiceEndInput.HasFocus())
                if (_practiceEndInput != null)
                    _practiceEndInput.Text = end <= 1 ? "" : FormatPracticeTime(end);
        }
        finally
        {
            _syncingPracticeInputs = false;
        }
    }

    private void ApplyPracticeInput(bool start)
    {
        if (_syncingPracticeInputs) return;
        var input = start ? _practiceStartInput : _practiceEndInput;
        var bar = start ? _practiceStartBar : _practiceEndBar;
        if (input == null || bar == null) return;

        string text = input.Text.Trim();
        if (text.Length == 0 && !start)
        {
            bar.SetValueSilent(0);
            UpdatePracticeLabels();
            return;
        }

        if (!TryParsePracticeTime(text, out double ms))
        {
            UpdatePracticeLabels(forceInputs: true);
            return;
        }

        bar.SetValueSilent(Math.Clamp(ms, bar.MinValue, bar.MaxValue));
        UpdatePracticeLabels();
    }

    private static bool TryParsePracticeTime(string text, out double ms)
    {
        ms = 0;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;

        string[] parts = text.Split(':');
        if (parts.Length > 2) return false;

        double secondsPart;
        if (parts.Length == 2)
        {
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes)
                || minutes < 0)
                return false;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out secondsPart)
                || secondsPart < 0)
                return false;
            ms = (minutes * 60.0 + secondsPart) * 1000.0;
        }
        else
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out secondsPart)
                || secondsPart < 0)
                return false;
            ms = secondsPart * 1000.0;
        }

        return true;
    }

    private static string FormatPracticeTime(double ms)
    {
        int total = Math.Max(0, (int)Math.Round(ms));
        int minutes = total / 60000;
        int seconds = total / 1000 % 60;
        int millis = total % 1000;
        return $"{minutes}:{seconds:00}.{millis:000}";
    }

    private void BeginPractice()
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);

        double start = _practiceStartBar?.Value ?? 0;
        double end = _practiceEndBar?.Value ?? 0;
        bool loop = _practiceLoopToggle?.ButtonPressed ?? false;
        StartPractice(_song.Charts[index], _mods, start, end, loop);
    }

    /// <summary>
    /// 启动练习。endMs = 0 表示练到结尾；否则范围内没有音符时留在选歌页并提示，
    /// 避免进游戏后只看到一条空白轨道。
    /// </summary>
    private void StartPractice(ChartInfo chart, GameMods mods, double startMs, double endMs, bool loop)
    {
        double total = 0;
        foreach (var n in chart.Notes) total = Math.Max(total, n.EndTime);
        startMs = Math.Clamp(startMs, 0, Math.Max(0, total));
        if (endMs > 0) endMs = Math.Clamp(endMs, 0, Math.Max(0, total));

        if (endMs > 0 && endMs <= startMs + 100)
        {
            Game.Instance?.Notify(Ui.T("practice.invalidRange"), "error");
            return;
        }

        int notes = CountPracticeNotes(chart, startMs, endMs);
        if (notes == 0)
        {
            Game.Instance?.Notify(Ui.T("practice.emptyRange"), "error");
            return;
        }

        var practice = new PracticeSettings
        {
            Enabled = true,
            StartMs = startMs,
            EndMs = endMs,
            Loop = loop,
        };
        Game.Instance?.StartPlay(chart, mods, practice);
    }

    private static int CountPracticeNotes(ChartInfo chart, double startMs, double endMs)
    {
        int count = 0;
        foreach (var note in chart.Notes)
        {
            if (note.Time + 0.5 < startMs) continue;
            if (endMs > 0 && note.Time > endMs + 0.5) continue;
            count++;
        }
        return count;
    }

    /// <summary>当前难度总时长（毫秒）。</summary>
    private double TotalChartMs()
    {
        if (_song == null || _song.Charts.Count == 0) return 0;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        var chart = _song.Charts[index];
        double last = 0;
        foreach (var n in chart.Notes) last = Math.Max(last, n.EndTime);
        return last > 0 ? last + 1000 : Math.Max(0, chart.AudioLength * 1000.0);
    }

    // ---------- 歌单管理 ----------

    private void OnPlaylistsPressed()
    {
        _playlistDialog ??= BuildPlaylistDialog();
        if (_playlistDialog.GetParent() == null) AddChild(_playlistDialog);
        RefreshPlaylistDialog();
        _playlistDialog.PopupCentered(new Vector2I(640, 560));
    }

    private ConfirmationDialog BuildPlaylistDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("playlist.title"),
            OkButtonText = Ui.T("help.close"),
            CancelButtonText = Ui.T("folders.cancel"),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(580, 420) };
        box.AddThemeConstantOverride("separation", 10);
        dialog.AddChild(box);

        var note = Ui.MakeLabel(Ui.T("playlist.note"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(note);

        _playlistList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AutoHeight = false,
            CustomMinimumSize = new Vector2(0, 220),
        };
        _playlistList.ItemSelected += _ => RefreshPlaylistStatus();
        box.AddChild(ListFactory.Wrap(_playlistList, 10));

        _playlistStatus = Ui.MakeLabel("", 14, Accent);
        box.AddChild(_playlistStatus);

        // 新建
        var createRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        createRow.AddThemeConstantOverride("separation", 8);
        _playlistName = new LineEdit
        {
            PlaceholderText = Ui.T("playlist.newPlaceholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 38),
        };
        createRow.AddChild(_playlistName);

        var create = Ui.MakeButton(Ui.T("playlist.create"), () =>
        {
            string name = _playlistName?.Text.Trim() ?? "";
            if (!Collections.CreatePlaylist(name))
            {
                Game.Instance?.Notify(Ui.T("playlist.exists"), "error");
                return;
            }
            if (_playlistName != null) _playlistName.Text = "";
            Game.Instance?.Notify(Ui.T("playlist.created", name), "success", 2.5);
            RefreshPlaylistDialog();
        }, 15);
        create.CustomMinimumSize = new Vector2(0, 38);
        createRow.AddChild(create);
        box.AddChild(createRow);

        // 操作
        var actionRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
        actionRow.AddThemeConstantOverride("separation", 8);

        var add = Ui.MakeButton(Ui.T("playlist.addCurrent"), () =>
        {
            string? name = SelectedPlaylist();
            if (name == null || _song == null) return;
            Collections.AddSongToPlaylist(name, _song.Charts.Select(c => c.ChartPath));
            Game.Instance?.Notify(Ui.T("playlist.added", name), "success", 2.0);
            RefreshPlaylistDialog();
        }, 14);
        add.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actionRow.AddChild(add);

        var remove = Ui.MakeButton(Ui.T("playlist.removeCurrent"), () =>
        {
            string? name = SelectedPlaylist();
            if (name == null || _song == null) return;
            Collections.RemoveSongFromPlaylist(name, _song.Charts.Select(c => c.ChartPath));
            Game.Instance?.Notify(Ui.T("playlist.removed", name), "success", 2.0);
            RefreshPlaylistDialog();
        }, 14);
        remove.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actionRow.AddChild(remove);

        var del = Ui.MakeButton(Ui.T("playlist.delete"), () =>
        {
            string? name = SelectedPlaylist();
            if (name == null) return;
            Collections.DeletePlaylist(name);
            Game.Instance?.Notify(Ui.T("playlist.deleted", name), "success", 2.0);
            RefreshPlaylistDialog();
        }, 14);
        del.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actionRow.AddChild(del);

        box.AddChild(actionRow);
        return dialog;
    }

    private string? SelectedPlaylist()
    {
        var selected = _playlistList?.GetSelectedItems() ?? Array.Empty<int>();
        if (selected.Length == 0) return null;
        var names = Collections.PlaylistNames;
        int i = selected[0];
        return i >= 0 && i < names.Count ? names[i] : null;
    }

    private void RefreshPlaylistDialog()
    {
        if (_playlistList == null) return;

        int keep = _playlistList.GetSelectedItems().Length > 0 ? _playlistList.GetSelectedItems()[0] : -1;
        _playlistList.Clear();

        var names = Collections.PlaylistNames;
        foreach (var name in names)
            _playlistList.AddItem($"{name}   ({Ui.T("playlist.count", Collections.PlaylistCount(name))})");

        if (names.Count == 0)
        {
            _playlistList.AddItem(Ui.T("playlist.empty"));
            _playlistList.Select(0);
        }
        else if (keep >= 0 && keep < names.Count)
        {
            _playlistList.Select(keep);
        }

        RefreshPlaylistStatus();
    }

    private void RefreshPlaylistStatus()
    {
        if (_playlistStatus == null) return;
        string? name = SelectedPlaylist();
        if (name == null)
        {
            _playlistStatus.Text = "";
            return;
        }
        _playlistStatus.Text = $"{name} · {Ui.T("playlist.count", Collections.PlaylistCount(name))}";
    }

    // ---------- 右侧「历史成绩」滑出抽屉 ----------

    /// <summary>在右侧边缘建一个「卡片边缘」标签；鼠标悬停时整块历史成绩卡片从右往左滑出。</summary>
    private void BuildHistoryDrawer()
    {
        _historyRoot = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(_historyRoot);
        AddChild(_historyRoot);

        // 滑出卡片本体（后加，绘制在标签之上，盖住标签右接缝）
        _historyPanel = Ui.MakeCard(Ui.Panel, Ui.Accent with { A = 0.35f }, 12, 12);
        _historyPanel.MouseFilter = MouseFilterEnum.Stop;
        _historyPanel.Visible = false;
        _historyRoot.AddChild(_historyPanel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        _historyPanel.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        box.AddChild(head);
        _historyTitle = Ui.MakeLabel(Ui.T("scores.title"), 17, Ui.Accent);
        _historyTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _historyTitle.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(_historyTitle);
        var drawerClose = Ui.MakeGhostButton("×", ToggleHistoryDrawer, 14);
        drawerClose.CustomMinimumSize = new Vector2(Ui.Px(30), Ui.Px(30));
        head.AddChild(drawerClose);

        // 排序条：主排序 / 次排序，各自带正序、逆序。
        var primaryRow = BuildHistorySortRow(
            "scores.sortPrimary", _historySortPrimary, _historySortPrimaryAscending,
            out _historySortPrimaryOption, out _historySortPrimaryOrderOption);
        box.AddChild(primaryRow);

        _historySortPrimaryOption!.ItemSelected += index =>
        {
            _historySortPrimary = HistorySortAt((int)index);
            _historySortPrimaryAscending = DefaultHistoryAscending(_historySortPrimary);
            if (_historySortPrimaryOrderOption != null)
                _historySortPrimaryOrderOption.Selected = _historySortPrimaryAscending ? 0 : 1;
            RebuildHistoryRows();
        };
        _historySortPrimaryOrderOption!.ItemSelected += index =>
        {
            _historySortPrimaryAscending = index == 0;
            RebuildHistoryRows();
        };

        var secondaryRow = BuildHistorySortRow(
            "scores.sortSecondary", _historySortSecondary, _historySortSecondaryAscending,
            out _historySortSecondaryOption, out _historySortSecondaryOrderOption);
        box.AddChild(secondaryRow);

        _historySortSecondaryOption!.ItemSelected += index =>
        {
            _historySortSecondary = HistorySortAt((int)index);
            _historySortSecondaryAscending = DefaultHistoryAscending(_historySortSecondary);
            if (_historySortSecondaryOrderOption != null)
                _historySortSecondaryOrderOption.Selected = _historySortSecondaryAscending ? 0 : 1;
            RebuildHistoryRows();
        };
        _historySortSecondaryOrderOption!.ItemSelected += index =>
        {
            _historySortSecondaryAscending = index == 0;
            RebuildHistoryRows();
        };

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        _historyRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _historyRows.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_historyRows);
    }

    /// <summary>建一行「排序字段 + 正序/逆序」；主排序和次排序共用同一套布局。</summary>
    private static HBoxContainer BuildHistorySortRow(
        string labelKey, HistorySortMode mode, bool ascending,
        out OptionButton sortOption, out OptionButton orderOption)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);

        var label = Ui.MakeMonoLabel(Ui.T(labelKey), Ui.Fs(10), TextDim);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        sortOption = Ui.MakeOption(12);
        sortOption.CustomMinimumSize = new Vector2(Ui.Px(190), Ui.Px(30));
        Ui.FillOption(sortOption,
            Ui.T("scores.sortTime"), Ui.T("scores.sortRate"), Ui.T("scores.sortAcc"),
            Ui.T("scores.sortCombo"), Ui.T("scores.sortGrade"),
            Ui.T("scores.sortTopJudge"), Ui.T("scores.sortBottomJudge"));
        sortOption.Selected = HistorySortChoiceIndex(mode);
        row.AddChild(sortOption);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        orderOption = Ui.MakeOption(12);
        orderOption.CustomMinimumSize = new Vector2(Ui.Px(82), Ui.Px(30));
        Ui.FillOption(orderOption, Ui.T("scores.sortAsc"), Ui.T("scores.sortDesc"));
        orderOption.Selected = ascending ? 0 : 1;
        row.AddChild(orderOption);

        return row;
    }

    private static int HistorySortChoiceIndex(HistorySortMode mode)
    {
        int index = Array.IndexOf(HistorySortChoices, mode);
        return index < 0 ? 0 : index;
    }

    private static HistorySortMode HistorySortAt(int choiceIndex)
        => HistorySortChoices[Mathf.Clamp(choiceIndex, 0, HistorySortChoices.Length - 1)];

    /// <summary>在历史成绩标签下方建「消息记录」标签；鼠标悬停弹出通知卡片列表。</summary>
    /// <summary>按窗口尺寸摆放滑出卡片：收起时几乎全在屏幕外，展开时整张滑进来。</summary>
    private void LayoutHistoryDrawer()
    {
        if (_historyRoot == null || _historyPanel == null) return;

        var size = Size;
        if (size.X < 80) size = GetViewportRect().Size;

        const float margin = 14f;
        float panelW = Mathf.Min(440f, size.X * 0.34f);
        float panelH = size.Y - 2 * margin;

        _historyPanel.Size = new Vector2(panelW, panelH);

        float openX = size.X - panelW;
        float closedX = size.X - 2f;
        float t = _historyOpenT * _historyOpenT * (3f - 2f * _historyOpenT); // smoothstep
        float px = Mathf.Lerp(closedX, openX, t);
        _historyPanel.Position = new Vector2(px, margin);
        _historyPanel.Visible = _historyOpenT > 0.005f;
    }

    /// <summary>每帧：向「历史」按钮设定的开合目标平滑过渡。</summary>
    private void UpdateHistoryDrawer(double delta)
    {
        if (_historyRoot == null || _historyPanel == null) return;

        float target = _historyOpenTarget ? 1f : 0f;
        _historyOpenT += (target - _historyOpenT) * (1f - Mathf.Exp(-12f * (float)delta));
        if (Mathf.Abs(target - _historyOpenT) < 0.0015f) _historyOpenT = target;

        LayoutHistoryDrawer();
    }

    /// <summary>难度区的「历史」按钮 / 抽屉上的 ×：开合历史成绩抽屉。</summary>
    private void ToggleHistoryDrawer()
    {
        _historyOpenTarget = !_historyOpenTarget;
        if (_historyOpenTarget) RebuildHistoryRows();
    }

    /// <summary>重建消息记录卡片（最新在上）。</summary>
    /// <summary>历史成绩排序字段切换时的默认方向。</summary>
    private static bool DefaultHistoryAscending(HistorySortMode mode)
        => mode is HistorySortMode.PlayTime or HistorySortMode.Rate
            or HistorySortMode.Grade or HistorySortMode.BottomJudge;

    /// <summary>单个排序字段的比较（不处理方向）。</summary>
    private static int CompareHistoryField(ScoreRecord a, ScoreRecord b, JudgeSet gradeSet, HistorySortMode mode)
        => mode switch
        {
            HistorySortMode.PlayTime => a.AtUtc.CompareTo(b.AtUtc),
            HistorySortMode.Accuracy => a.Accuracy.CompareTo(b.Accuracy),
            HistorySortMode.MaxCombo => a.MaxCombo.CompareTo(b.MaxCombo),
            HistorySortMode.Grade => HistoryGradeRank(a, gradeSet).CompareTo(HistoryGradeRank(b, gradeSet)),
            HistorySortMode.TopJudge => HistoryJudgeCount(a, 0).CompareTo(HistoryJudgeCount(b, 0)),
            HistorySortMode.BottomJudge => HistoryJudgeCount(a, a.JudgeCounts.Length - 1)
                .CompareTo(HistoryJudgeCount(b, b.JudgeCounts.Length - 1)),
            HistorySortMode.Rate => a.Rate.CompareTo(b.Rate),
            _ => 0,
        };

    /// <summary>历史成绩按主排序、次排序两级字段排序，方向各自独立；仍相同则按游玩时间倒序兜底。</summary>
    private int CompareHistoryRecords(ScoreRecord a, ScoreRecord b, JudgeSet gradeSet)
    {
        int cmp = CompareHistoryField(a, b, gradeSet, _historySortPrimary);
        if (!_historySortPrimaryAscending) cmp = -cmp;
        if (cmp != 0) return cmp;

        cmp = CompareHistoryField(a, b, gradeSet, _historySortSecondary);
        if (!_historySortSecondaryAscending) cmp = -cmp;
        if (cmp != 0) return cmp;

        return b.AtUtc.CompareTo(a.AtUtc);
    }

    private static int HistoryJudgeCount(ScoreRecord rec, int index)
        => rec.JudgeCounts is { Length: > 0 } counts && index >= 0 && index < counts.Length
            ? counts[index] : 0;

    private static int HistoryGradeRank(ScoreRecord rec, JudgeSet set)
    {
        if (set.Grades.Rules.Count == 0) return int.MaxValue;
        bool fullCombo = ScoreRecalc.IsFullCombo(rec, set);
        var rule = set.Grades.Resolve(rec.Accuracy * 100.0, fullCombo);
        int index = set.Grades.Rules.FindIndex(r =>
            ReferenceEquals(r, rule) || string.Equals(r.Name, rule.Name, StringComparison.Ordinal));
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>重建右侧历史成绩列表（当前难度的历史）。</summary>
    private void RebuildHistoryRows()
    {
        if (_historyRows == null) return;
        foreach (var child in _historyRows.GetChildren())
        {
            _historyRows.RemoveChild(child);
            child.QueueFree();
        }

        string path = CurrentChartPath();
        var history = path.Length > 0 ? ScoreStore.History(path) : new List<ScoreRecord>();
        if (_historyTitle != null)
            _historyTitle.Text = history.Count > 0 ? Ui.T("scores.titleCount", history.Count) : Ui.T("scores.title");

        if (history.Count == 0)
        {
            var empty = Ui.MakeLabel(Ui.T("scores.empty"), 13, TextDim);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _historyRows.AddChild(empty);
            return;
        }

        ChartInfo? chartRef = _song != null && _song.Charts.Count > 0
            ? _song.Charts[Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1)]
            : null;
        var gradeSet = JudgeSets.Resolve(CurrentChartOd());

        var entries = new List<(ScoreRecord Raw, ScoreRecord Display)>(history.Count);
        foreach (var rawRec in history)
            entries.Add((rawRec, ScoreRecalc.ConvertToGlobal(rawRec)));
        entries.Sort((a, b) => CompareHistoryRecords(a.Display, b.Display, gradeSet));

        int rank = 0;
        foreach (var (rawRec, rec) in entries)
        {
            rank++;
            var rawRef = rawRec;
            var chart = chartRef;

            var rowBtn = new Button
            {
                Flat = true,
                CustomMinimumSize = new Vector2(0, Ui.Px(58)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                TooltipText = Ui.T("scores.openResult"),
            };
            Ui.ApplyGhostButtonStyle(rowBtn);
            if (chart != null)
                rowBtn.Pressed += () => Game.Instance?.ShowResult(chart, rawRef, null, false);

            var vb = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            Ui.Fill(vb);
            vb.AddThemeConstantOverride("separation", 1);
            rowBtn.AddChild(vb);

            var top = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            top.AddThemeConstantOverride("separation", 8);
            vb.AddChild(top);

            var idx = Ui.MakeLabel($"#{rank}", 12, rank == 1 ? new Color("ffe066") : TextDim);
            idx.VerticalAlignment = VerticalAlignment.Center;
            idx.MouseFilter = MouseFilterEnum.Ignore;
            top.AddChild(idx);

            var when = Ui.MakeLabel(rec.AtUtc.ToString("MM-dd HH:mm"), 12, TextDim);
            when.VerticalAlignment = VerticalAlignment.Center;
            when.MouseFilter = MouseFilterEnum.Ignore;
            top.AddChild(when);

            top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

            var bottom = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            bottom.AddThemeConstantOverride("separation", 10);
            vb.AddChild(bottom);

            var gradeRule = gradeSet.Grades.Resolve(rec.Accuracy * 100.0,
                ScoreRecalc.IsFullCombo(rec, gradeSet));
            var grade = Ui.MakeLabel(gradeRule.Name, 12, gradeRule.Color);
            grade.MouseFilter = MouseFilterEnum.Ignore;
            bottom.AddChild(grade);

            var acc = Ui.MakeLabel($"{rec.Accuracy * 100:0.00}%", 12, Ui.Text);
            acc.MouseFilter = MouseFilterEnum.Ignore;
            bottom.AddChild(acc);

            var combo = Ui.MakeLabel($"x{rec.MaxCombo}", 12, Ui.Pink);
            combo.MouseFilter = MouseFilterEnum.Ignore;
            bottom.AddChild(combo);

            string tag = rec.ModsLabel;
            if (tag.Length > 0)
            {
                var chip = Ui.MakeChip(tag, Ui.Pink, 11);
                IgnoreMouseDeep(chip);
                bottom.AddChild(chip);
            }

            _historyRows.AddChild(rowBtn);
        }
    }

    // ---------- 成绩历史 ----------

    /// <summary>把控件（含子节点）设为鼠标穿透，便于整行按钮接收点击。</summary>
    private static void IgnoreMouseDeep(Node node)
    {
        if (node is Control c) c.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var child in node.GetChildren()) IgnoreMouseDeep(child);
    }

    private void RefreshStartButton()
    {
        _playButton.Disabled = _song == null || _song.Charts.Count == 0 || _chartList.ItemCount == 0;
    }

    /// <summary>刷新谱面统计行：普通音符数 / 长条数 /（osu）OD / HP。</summary>
    private void RefreshChartStats(ChartDetailsData data)
    {
        if (_statsRow == null) return;

        foreach (var child in _statsRow.GetChildren())
        {
            _statsRow.RemoveChild(child);
            child.QueueFree();
        }

        if (_song == null || _song.Charts.Count == 0)
        {
            _statsRow.Visible = false;
            return;
        }

        _statsRow.Visible = true;

        // 普通音符（米）/ 长条（面）
        _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statNote", data.NoteCount), Ui.Accent, 13));
        _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statLong", data.LongNoteCount), Ui.Pink, 13));

        if (data.HasSv)
            _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statSv", data.SvCount), Ui.Pink, 13));

        // osu 谱面额外显示 OD / HP
        if (data.IsOsu)
        {
            _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statOd", $"{data.Od:0.#}"), TextDim, 13));
            if (data.Hp >= 0)
                _statsRow.AddChild(Ui.MakeChip(Ui.T("select.statHp", $"{data.Hp:0.#}"), TextDim, 13));
        }

        // 谱面 BPM：单一 BPM 显示主值；多 BPM 显示范围，悬停可看主 BPM 与范围。
        // 当前速率会改变实际播放 BPM，这里按当前速率实时换算。
        var bpm = data.Bpm;
        if (bpm.HasChart)
        {
            double rate = Math.Max(0.01, data.Rate);
            double dominantBpm = bpm.DominantBpm * rate;
            double minBpm = bpm.MinBpm * rate;
            double maxBpm = bpm.MaxBpm * rate;

            string bpmText;
            if (bpm.DistinctCount <= 1 || Math.Abs(maxBpm - minBpm) < 0.01)
            {
                bpmText = Ui.T("select.statBpm", $"{dominantBpm:0.#}");
            }
            else
            {
                bpmText = Ui.T("select.statBpmRange",
                    $"{minBpm:0.#}", $"{maxBpm:0.#}");
            }

            var bpmChip = Ui.MakeChip(bpmText, Ui.Gold, 13);
            if (bpm.DistinctCount > 1)
            {
                bpmChip.TooltipText = Ui.T("select.statBpmTip",
                    $"{dominantBpm:0.##}", $"{minBpm:0.##}",
                    $"{maxBpm:0.##}", bpm.DistinctCount);
            }
            _statsRow.AddChild(bpmChip);
        }
    }

    private int SelectedChartIndex()
    {
        var selected = _chartList.GetSelectedItems();
        return selected.Length > 0 ? selected[0] : 0;
    }

    /// <summary>
    /// 选中难度变化后的统一刷新：星数胶囊 / 最佳成绩 / 米面统计 / 概览图 /
    /// 判定面板 / 历史成绩全部跟着换。程序化 Select（键盘切难度）不触发
    /// ItemSelected 信号，所以鼠标点击与键盘切换两处都必须走这里。
    /// </summary>
    private void OnChartSelectionChanged(bool syncPreview = true)
    {
        RefreshStartButton();
        RefreshChartPanel();
        RefreshBestScore();
        RefreshRatingLabel();
        RefreshMapperLabel();
        QueueChartDetailsRefresh();
        RebuildHistoryRows();
        // 同一谱包的不同倍速版本可能是不同音频，切难度时同步试听
        if (syncPreview && !_updatingChartList) StartPreview();
    }

    /// <summary>刷新当前难度对应的谱师；不同难度可以有不同的 Creator。</summary>
    private void RefreshMapperLabel()
    {
        if (_mapper == null) return;
        if (_song == null || _song.Charts.Count == 0)
        {
            _mapper.Text = "";
            _mapper.Visible = false;
            return;
        }

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        string creator = _song.Charts[index].Creator.Trim();
        if (creator.Length == 0) creator = "—";
        _mapper.Text = Ui.T("chart.mapper", creator);
        _mapper.TooltipText = creator == "—" ? "" : creator;
        _mapper.Visible = true;
    }

    /// <summary>把耗时的音符统计/概览计算推迟到下一帧，先让切歌动作立即完成。</summary>
    private void QueueChartDetailsRefresh()
    {
        _detailsPendingSong = _song;
        _detailsPendingChartPath = CurrentChartPath();
        if (_detailsRefreshQueued) return;
        _detailsRefreshQueued = true;
        CallDeferred(nameof(RefreshChartDetailsDeferred));
    }

    private void RefreshChartDetailsDeferred()
    {
        _detailsRefreshQueued = false;
        if (!IsInstanceValid(this) || _song == null) return;
        if (!ReferenceEquals(_song, _detailsPendingSong)) return;
        if (!string.Equals(CurrentChartPath(), _detailsPendingChartPath, StringComparison.OrdinalIgnoreCase)) return;

        var song = _song;
        string chartPath = _detailsPendingChartPath;
        int index = Math.Clamp(SelectedChartIndex(), 0, song.Charts.Count - 1);
        if (index < 0 || index >= song.Charts.Count) return;
        var chart = song.Charts[index];
        var mods = _mods.Clone();
        bool showBars = Settings.VizShowBars, showKps = Settings.VizShowKps;
        bool showRadar = Settings.VizShowRadar, showDan = Settings.VizShowDan;
        bool useSongLength = Settings.KpsLength == Settings.KpsLengthMode.Song;
        int version = ++_detailsRequestVersion;

        _ = Task.Run(() =>
        {
            try
            {
                var data = ComputeChartDetails(chart, mods, showBars, showKps, showRadar, showDan, useSongLength);
                if (version != System.Threading.Volatile.Read(ref _detailsRequestVersion)) return;
                Callable.From(() => ApplyChartDetails(version, song, chartPath, data)).CallDeferred();
            }
            catch (Exception e)
            {
                GD.PushWarning($"谱面详情计算失败 {chart.ChartPath}: {e.Message}");
            }
        });
    }

    private static ChartDetailsData ComputeChartDetails(ChartInfo chart, GameMods mods,
        bool showBars, bool showKps, bool showRadar, bool showDan, bool useSongLength)
    {
        // 米/面数量也要按当前 Mod 计算（例如 LN 转换 Mod 会把米转成面）。
        var (rice, noodle, moddedKeys) = ChartDensity.RiceNoodle(chart, mods);
        int riceTotal = 0, noodleTotal = 0;
        foreach (int v in rice) riceTotal += v;
        foreach (int v in noodle) noodleTotal += v;

        var data = new ChartDetailsData
        {
            NoteCount = riceTotal,
            LongNoteCount = noodleTotal,
            HasSv = chart.HasSv,
            SvCount = chart.ScrollVelocities.Length,
            Od = chart.OverallDifficulty,
            Hp = chart.HpDrain,
            IsOsu = chart.IsOsu,
            Rate = mods.Rate,
            Bpm = ChartBpm.Analyze(chart),
            ShowBars = showBars,
            ShowKps = showKps,
            ShowRadar = showRadar,
            ShowDan = showDan,
            VizKeys = moddedKeys,
        };

        if (showKps)
        {
            var (kps, length) = ChartDensity.Kps(chart, mods, useSongLength);
            data.Kps = kps;
            data.KpsLength = length;
        }

        if (showBars || showDan)
        {
            data.Rice = rice;
            data.Noodle = noodle;
        }

        if (showRadar || showDan)
            data.Skills = ChartSkillset.Compute(chart, mods);

        return data;
    }

    private void ApplyChartDetails(int version, SongSet song, string chartPath, ChartDetailsData data)
    {
        if (!IsInstanceValid(this) || version != _detailsRequestVersion) return;
        if (!ReferenceEquals(_song, song)) return;
        if (!string.Equals(CurrentChartPath(), chartPath, StringComparison.OrdinalIgnoreCase)) return;

        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        if (index < 0 || index >= _song.Charts.Count) return;
        var chart = _song.Charts[index];

        RefreshChartStats(data);
        ApplyChartViz(chart, data);
    }

    /// <summary>刷新谱面概览：KPS 密度折线与米/面比例。</summary>
    private void ApplyChartViz(ChartInfo chart, ChartDetailsData data)
    {
        if (_vizPanel == null) return;

        if (_song == null || _song.Charts.Count == 0)
        {
            _vizPanel.Visible = false;
            return;
        }

        bool any = data.ShowBars || data.ShowKps || data.ShowRadar || data.ShowDan;
        _vizPanel.Visible = any;
        if (!any) return;

        _laneRow.Visible = data.ShowBars;
        _kpsGraph.Visible = data.ShowKps;
        _radarRow.Visible = data.ShowRadar;
        _danRow.Visible = data.ShowDan;

        _kpsGraph.HoverWindowSec = Settings.KpsHoverWindowSec;
        _kpsGraph.SetData(data.Kps, data.KpsLength);

        _riceNoodle.SetData(data.Rice, data.Noodle, Math.Max(1, data.VizKeys));
        int tr = 0, tn = 0;
        foreach (var v in data.Rice) tr += v;
        foreach (var v in data.Noodle) tn += v;
        _rnValue.Text = Ui.T("viz.rnValue", tr, tn);
        _rnValue.Visible = data.ShowBars;

        if (data.ShowRadar && data.Skills != null)
        {
            SetRadar(_radarRc, ChartSkillset.RcAxisKeys, data.Skills.Rc);
            SetRadar(_radarLn, ChartSkillset.LnAxisKeys, data.Skills.Ln);
        }
        if (data.ShowDan)
            RebuildDanRow(chart, data);
    }

    private Control MakeRadarBox(string titleKey, RadarChart radar, Color color)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 0);
        var t = Ui.MakeLabel(Ui.T(titleKey), 15, color);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(t);
        radar.Accent = color;
        box.AddChild(radar);
        return box;
    }

    private static void SetRadar(RadarChart radar, string[] axisKeys, double[] values)
    {
        var labels = new string[axisKeys.Length];
        for (int i = 0; i < axisKeys.Length; i++) labels[i] = Ui.T(axisKeys[i]);
        radar.SetData(labels, values, Math.Max(10.0, Settings.AnalysisRadarMax));
    }

    private void RebuildDanRow(ChartInfo chart, ChartDetailsData data)
    {
        foreach (var child in _danRow.GetChildren())
        {
            _danRow.RemoveChild(child);
            child.QueueFree();
        }

        var star = PeekChartStar(chart);
        if (star == null) return;
        double sunnySR = star.HasSunny && star.Sunny > 0 ? star.Sunny : star.Osu;
        int keys = Math.Max(1, chart.KeyCount);
        int tableKey = Settings.DanTableFor(keys);

        _danRow.AddChild(MakeDanPanel("viz.rc", false, tableKey, sunnySR, Ui.Success));

        // LN 占比低于阈值 → 不算 LN，直接空着
        int total = 0, noodleTotal = 0;
        foreach (var v in data.Rice) total += v;
        foreach (var v in data.Noodle) { total += v; noodleTotal += v; }
        double lnPct = total > 0 ? noodleTotal * 100.0 / total : 0;

        if (lnPct >= Settings.DanLnThresholdPercent)
            _danRow.AddChild(MakeDanPanel("viz.ln", true, tableKey, sunnySR, new Color("ffa51f")));
        else
            _danRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
    }

    private Control MakeDanPanel(string titleKey, bool ln, int tableKey, double sunnySR, Color color)
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color(1, 1, 1, 0.05f), 8, 10);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        card.AddChild(box);

        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddThemeConstantOverride("separation", 12);
        box.AddChild(row);

        var head = Ui.MakeLabel(Ui.T(titleKey), 14, color);
        head.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(head);

        row.AddChild(MakeDanBadge(tableKey, ln, sunnySR, color));

        return card;
    }

    /// <summary>段位徽章：圆形段位图 + 变体（如 ++），没有图时退回完整文字。</summary>
    private static Control MakeDanBadge(int tableKey, bool ln, double sunnySR, Color color)
    {
        var wrap = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        wrap.AddThemeConstantOverride("separation", 0);

        if (!ChartDan.TryLookup(tableKey, ln, sunnySR, out var dan))
            return wrap;

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        var tex = ChartDan.TrimmedTexture(tableKey, ln, dan.Bare);
        if (tex != null)
        {
            row.AddChild(new TextureRect
            {
                Texture = tex,
                CustomMinimumSize = new Vector2(34, 26),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            });

            string variant = dan.Label.StartsWith(dan.Bare, StringComparison.Ordinal)
                ? dan.Label[dan.Bare.Length..]
                : dan.Label;
            if (variant.Length > 0)
            {
                var v = Ui.MakeLabel(variant, 20, color);
                v.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(v);
            }
        }
        else
        {
            var full = Ui.MakeLabel(dan.Label, 20, color);
            full.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(full);
        }

        wrap.AddChild(row);
        return wrap;
    }

    private void StartSelected()
    {
        if (_song == null || _song.Charts.Count == 0) return;
        int index = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        StopPreview();
        Game.Instance?.StartPlay(_song.Charts[index], _mods);
    }

    private void OnSettingsPressed()
    {
        StopPreview();
        Game.Instance?.ShowSettings();
    }

    // ---------- 顶栏全局播放控制（上一首 / 播放暂停 / 下一首 + 当听歌界面） ----------

    private Control BuildPlayerControls()
    {
        var box = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        box.AddThemeConstantOverride("separation", 6);

        var prev = new TransportButton { Kind = TransportKind.Previous, Tint = Ui.TextDim };
        prev.Pressed += () => SwitchSongByButton(-1);
        prev.TooltipText = Ui.T("listen.prev");
        box.AddChild(prev);

        var play = new TransportButton { Kind = TransportKind.PlayPause, Tint = Ui.Accent };
        play.Pressed += TogglePlayPause;
        play.TooltipText = Ui.T("listen.play");
        _ppPlay = play;
        box.AddChild(play);

        var next = new TransportButton { Kind = TransportKind.Next, Tint = Ui.TextDim };
        next.Pressed += () => SwitchSongByButton(1);
        next.TooltipText = Ui.T("listen.next");
        box.AddChild(next);

        _listenToggle = new CheckBox
        {
            Text = Ui.T("select.treatAsPlayer"),
            ButtonPressed = _listenAsPlayer,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _listenToggle.TooltipText = Ui.T("select.treatAsPlayerTip");
        _listenToggle.Toggled += OnListenToggle;
        box.AddChild(_listenToggle);

        return box;
    }

    /// <summary>
    /// 顶栏按钮切歌：切到上一/下一首并从头播放；切歌后进入「全局播放」语境，
    /// 之后歌曲播完会遵循全局切歌设置（随机 / 循环 / 单曲循环）。
    /// </summary>
    private void SwitchSongByButton(int delta)
    {
        var music = Game.Instance?.Music;
        if (music == null || _visible.Count == 0) return;

        int cur = -1;
        if (music.CurrentSong != null)
            cur = _visible.FindIndex(s => string.Equals(s.FolderPath, music.CurrentSong.FolderPath, StringComparison.OrdinalIgnoreCase));
        if (cur < 0 && _song != null) cur = _visible.IndexOf(_song);
        if (cur < 0) cur = 0;

        int target = ((cur + delta) % _visible.Count + _visible.Count) % _visible.Count;
        SelectSong(target, autoPreview: false);
        music.PlayFromStart(_visible[target]);
        music.PreviewMode = false;

        _previewDuration = music.Duration;
        _previewTimer = 0;
        _previewBar.DragEnded -= OnPreviewBarDrag;
        _previewBar.DragEnded += OnPreviewBarDrag;
    }

    /// <summary>顶栏播放/暂停按钮。</summary>
    private void TogglePlayPause()
    {
        var music = Game.Instance?.Music;
        if (music == null) return;

        if (music.CurrentSong == null) { StartPreview(); return; }
        if (music.IsPlaying) music.PauseKeep();
        else if (music.IsPaused) music.ResumeKeep();
        else music.PlayFromStart(music.CurrentSong, music.CurrentChart ?? music.CurrentSong.Charts[0]);
    }

    /// <summary>勾选「当听歌界面」：选歌界面照听歌模式处理，播完按全局切歌方式且从头播放。</summary>
    private void OnListenToggle(bool on)
    {
        _listenAsPlayer = on;
        var music = Game.Instance?.Music;
        if (music == null) return;

        // 立即切换当前这首歌播完后的行为：开 = 全局（从头），关 = 循环当前预览
        music.PreviewMode = !on;
        if (on && music.CurrentSong == null) StartPreview();
    }

    // ---------- 预览播放（交给全局 MusicManager，跨界面不断） ----------

    private void StartPreview()
    {
        if (_song == null || _song.Charts.Count == 0) return;

        var music = Game.Instance?.Music;
        if (music == null) return;

        // 曲库灌给音乐管理器，供随机/顺序播放使用
        music.SetLibrary(_songs);

        int chartIndex = Math.Clamp(SelectedChartIndex(), 0, _song.Charts.Count - 1);
        var chart = _song.Charts[chartIndex];

        // 谱面与音频不强关联：选中没带音频的谱面（guest difficulty / 异常包很常见）
        // 也能正常选中查看，只是没有试听——停掉当前预览，保持安静即可。
        if (chart.AudioPath.Length == 0)
        {
            if (music.IsPlaying || music.IsPaused) music.Stop();
            _previewDuration = 0;
            _previewBar.SetValueSilent(0);
            _previewTime.Text = "0:00";
            return;
        }

        // 全局同步：同一首歌且同一倍速版本才保持原样；切换难度/倍速要换对应音频。
        bool sameSong = music.CurrentSong != null
            && string.Equals(music.CurrentSong.FolderPath, _song.FolderPath, StringComparison.OrdinalIgnoreCase)
            && music.CurrentChart != null
            && string.Equals(music.CurrentChart.ChartPath, chart.ChartPath, StringComparison.OrdinalIgnoreCase);

        if (sameSong)
        {
            // 正在播放或（听歌里手动）暂停都保持不变；只有在停止（如刚游玩回来）时才续播。
            if (!music.IsPlaying && !music.IsPaused)
                music.ResumeIfPaused();
        }
        else
        {
            // 换到另一首歌 / 另一个倍速版本：当听歌界面时从头播，否则按谱面预览点试听
            if (_listenAsPlayer) music.PlayFromStart(_song, chart);
            else music.Play(_song, chart, -1);
        }

        // 语境：默认循环当前预览；勾选「当听歌界面」后按全局切歌方式（从头）切歌
        music.PreviewMode = !_listenAsPlayer;

        _previewDuration = music.Duration;
        _previewTimer = 0;
        _previewBar.DragEnded -= OnPreviewBarDrag;
        _previewBar.DragEnded += OnPreviewBarDrag;
    }

    /// <summary>只把拖动状态复位；真正的停/暂停由界面切换或全局设置决定。</summary>
    private void StopPreview()
    {
        _previewDragging = false;
    }

    public override void _Process(double delta)
    {
        UpdateHistoryDrawer(delta);

        // lazer 导入/预热完成 → 曲库快照失效，重新读取合并后的曲库
        if (!_libraryLoading && LazerLibrary.Version != _lazerVersionSeen)
        {
            ChartLibrary.InvalidateCache();
            SongLibraryCache.Invalidate();
            LoadLibraryAsync();
        }

        // 难度缓存定义变化（显示算法 / Sunny 参数）→ 刷新当前谱包。
        if (ChartDifficulty.Revision != _lastDiffRevision)
        {
            _lastDiffRevision = ChartDifficulty.Revision;
            _cachedView = null;
            if (_song != null) { RefreshChartListScores(); RefreshRatingLabel(); }
            StartStarPrefill();
            _starFilterPending = true;
            _starFilterDebounceTimer = 0.35;
        }

        // 后台难度库更新（每批 16/32 张）→ 刷新当前可见行与难度列表
        if (ChartDifficulty.DataRevision != _lastDataRevision)
        {
            _lastDataRevision = ChartDifficulty.DataRevision;
            RefreshSongItemTexts();
            if (_song != null) { RefreshChartListScores(); RefreshRatingLabel(); }
            if (UsesDifficultyDataForView)
            {
                _cachedView = null;
                bool starFilterActive = _starMinimum > 0 || _starMaximum < 20;
                if (starFilterActive)
                {
                    _starFilterPending = true;
                    _starFilterDebounceTimer = 0.55;
                }
                else if (_resortTimer <= 0)
                {
                    _resortTimer = 0.6;
                }
            }
        }

        if (_resortTimer > 0)
        {
            _resortTimer -= delta;
            if (_resortTimer <= 0) RequestFilter();
        }

        // 速率/Mod 变化防抖后重算星级（拖滑条时不逐帧重算 Sunny）
        if (_starDirty)
        {
            _starDebounceTimer -= delta;
            if (_starDebounceTimer <= 0)
            {
                _starDirty = false;
                if (_song != null) RefreshChartListScores();
                RefreshRatingLabel();
                QueueChartDetailsRefresh();
                StartStarPrefill();
            }
        }

        // 搜索延迟计时
        if (_searchPending)
        {
            _searchDelayTimer -= delta;
            if (_searchDelayTimer <= 0) RequestFilter();
        }

        if (_starFilterPending)
        {
            _starFilterDebounceTimer -= delta;
            if (_starFilterDebounceTimer <= 0)
            {
                _starFilterPending = false;
                RequestFilter();
            }
        }

        // 后台筛选结果回收（主线程）
        _filter?.Poll();

        // 顶栏播放控件状态 + 跟随正在播放的歌（按钮/全局切歌后同步选中项）
        var mm = Game.Instance?.Music;
        if (mm != null)
        {
            if (_ppPlay != null && _ppPlay.Playing != mm.IsPlaying)
            {
                _ppPlay.Playing = mm.IsPlaying;
                _ppPlay.QueueRedraw();
            }

            if (mm.CurrentSong != null && _visible.Count > 0)
            {
                // 只在「正在播放的歌真的切了」时跟随选中（顶栏切歌 / 听歌模式自动切歌）。
                // 不能拿「选中 != 正在播」当条件：手动选中一首没音频的歌时，音乐还停在
                // 上一首，按旧逻辑会把选中弹回去，表现为「点了选不中」。
                // 谱面与音频不强关联：能不能试听不影响能不能选中。
                string playing = mm.CurrentSong.FolderPath;
                if (!string.Equals(playing, _followedSongFolder, StringComparison.OrdinalIgnoreCase))
                {
                    _followedSongFolder = playing;
                    if (_song == null || !string.Equals(_song.FolderPath, playing, StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = _visible.FindIndex(s => string.Equals(s.FolderPath, playing, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0) SelectSong(idx, autoPreview: false);
                    }
                }
            }
        }

        var music = Game.Instance?.Music;
        if (music == null || !music.IsPlaying) return;

        // 只处理「正在显示的那首歌」的进度同步；全局在别的界面放歌时不干扰
        if (_song == null || music.CurrentSong == null
            || !string.Equals(music.CurrentSong.FolderPath, _song.FolderPath, StringComparison.OrdinalIgnoreCase))
            return;

        _previewTimer += delta;

        double pos = music.PositionMs;
        if (_previewDragging)
        {
            double target = _previewBar.Value;
            music.Seek(target / 100.0 * _previewDuration * 1000.0);
            UpdatePreviewTimeLabel();
            return;
        }

        if (_previewDuration > 1)
        {
            _previewBar.SetValueSilent(pos / (_previewDuration * 1000.0) * 100.0);
            UpdatePreviewTimeLabel();
        }
    }

    private void UpdatePreviewTimeLabel()
    {
        double pos = (Game.Instance?.Music?.PositionMs ?? 0) / 1000.0;
        _previewTime.Text = $"{(int)(pos / 60)}:{pos % 60:00.0}";
    }

    private void OnPreviewBarDrag(bool dragging)
    {
        _previewDragging = dragging;
    }

    private bool _previewDragging;

    public override void _ExitTree()
    {
        SaveSessionStateIfEnabled();
        ScoreStore.Changed -= OnScoresChanged;
        Collections.Changed -= OnCollectionsChanged;
        ChartLibrary.Imported -= OnLibraryImported;
        SongLibraryCache.Changed -= OnLibraryCacheChanged;
        Settings.SongSelectDifficultyMetricChanged -= OnSongSelectDifficultyMetricChanged;
        // 难度预计算是全局后台任务：离开选歌仍继续，进入游玩时由 Game 切到低优先级。
        _filter?.Dispose();
        base._ExitTree();
    }

    // ---------- 键盘 ----------

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_modOverlay != null && _modOverlay.Visible) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        // 搜索框等文本控件聚焦时，键盘属于文本编辑 / 输入法：
        // 中文输入法下 A、Enter、方向键都可能是在选候选词，绝不能触发选歌快捷键。
        if (IsTextInputFocused())
        {
            // 搜索框里按 Esc 先退出输入焦点，再按一次才返回上一页。
            if (key.Keycode == Key.Escape && _searchBox.HasFocus())
            {
                _searchBox.ReleaseFocus();
                AcceptEvent();
            }
            return;
        }

        // 固定界面按键：↑/↓ 切换当前选中的歌曲 / 难度，Enter 开始。
        // 这组操作独立于可自定义快捷键，受设置里的「界面按键操控」开关控制。
        if (Settings.UiKeyboardNavigation)
        {
            if (key.Keycode == Key.Up)
            {
                if (_keyboardNavTarget == KeyboardNavTarget.Charts) MoveChart(-1);
                else MoveSong(-1);
                AcceptEvent();
                return;
            }
            if (key.Keycode == Key.Down)
            {
                if (_keyboardNavTarget == KeyboardNavTarget.Charts) MoveChart(1);
                else MoveSong(1);
                AcceptEvent();
                return;
            }
            if (key.Keycode is Key.Enter or Key.KpEnter)
            {
                StartSelected();
                AcceptEvent();
                return;
            }
        }

        if (KeyBindings.Matches(key, BindAction.SelectBack))
        {
            StopPreview();
            Game.Instance?.GoBack();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectPlay)
            || (key.Keycode == Key.KpEnter && KeyBindings.IsEnabled(BindAction.SelectPlay)))
        {
            StartSelected();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectPrevSong))
        {
            MoveSong(-1);
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectNextSong))
        {
            MoveSong(1);
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectPrevChart))
        {
            MoveChart(-1);
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectNextChart))
        {
            MoveChart(1);
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectFavorite))
        {
            OnToggleFavorite();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectPractice))
        {
            OnPracticePressed();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectAutoplay))
        {
            OnAutoplayPressed();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectFullPreview))
        {
            OnOpenPreviewPressed();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectRateDown))
        {
            _mods.Rate = Math.Clamp(_mods.Rate - GameMods.RateStep, GameMods.MinRate, GameMods.MaxRate);
            Settings.SetActiveMods(_mods);
            RefreshModsPanel();
            AcceptEvent();
            return;
        }

        if (KeyBindings.Matches(key, BindAction.SelectRateUp))
        {
            _mods.Rate = Math.Clamp(_mods.Rate + GameMods.RateStep, GameMods.MinRate, GameMods.MaxRate);
            Settings.SetActiveMods(_mods);
            RefreshModsPanel();
            AcceptEvent();
        }
    }

    private void MoveSong(int delta)
    {
        if (_visible.Count == 0) return;
        _keyboardNavTarget = KeyboardNavTarget.Songs;
        int index = _song == null ? 0 : _visible.IndexOf(_song);
        if (index < 0) index = 0;
        SelectSong(Math.Clamp(index + delta, 0, _visible.Count - 1));
    }

    private void MoveChart(int delta)
    {
        if (_chartList.ItemCount == 0) return;
        _keyboardNavTarget = KeyboardNavTarget.Charts;
        int index = Mathf.Clamp(SelectedChartIndex() + delta, 0, _chartList.ItemCount - 1);
        if (index == SelectedChartIndex()) return;
        _chartList.Select(index);
        _chartList.EnsureCurrentIsVisible();
        OnChartSelectionChanged();
    }
}
