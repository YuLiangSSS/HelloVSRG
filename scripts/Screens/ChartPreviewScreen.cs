using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 全谱预览覆盖页：把整首谱面「折叠」成左右多列的缩略图。
///
/// 布局思路（对齐 Rizu/DJMAX 那种一屏看完整首的谱面预览）：
/// - 整个时间轴被切成若干时间片，从左到右排成一列列，列与列之间留出明显间隔；
/// - 每一列内部，纵向 = 该时间片内的时间（下早晚上），横向 = 该时间片内的各 key 轨道；
/// - 音符画成固定大小的色块，长条画成竖向色条（跨片的长条自动折到右列同一轨道：
///   到列顶后从右列底部继续）。
/// - 短谱自动铺满整屏；长谱保持可读的音符尺寸、总宽超出屏幕，底部出现横向滚动条。
/// </summary>
public sealed partial class ChartPreviewScreen : Screen
{
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }

    private ChartInfo _chart = null!;
    private ChartNote[] _notes = Array.Empty<ChartNote>();
    private int _keyCount = 4;
    private GameMods _mods = new();
    private ChartBpmInfo _bpmInfo = new();

    private HBoxContainer _headerChips = null!;
    private Label _diffLabel = null!;
    private Label _infoLabel = null!;
    private Label _practiceInfo = null!;
    private OptionButton _judgePicker = null!;
    private Button _modsButton = null!;
    private ModOverlay _modOverlay = null!;
    private PreviewCanvas _canvas = null!;
    private PreviewScrollBar _scrollBar = null!;
    private NpsGraph _npsGraph = null!;
    private Button _practiceToggle = null!;
    private Button _practiceStartBtn = null!;
    private SignalSwitch _practiceLoop = null!;
    private Label _zoomLabel = null!;
    private Label _rateValue = null!;
    private ValueSlider _rateSlider = null!;

    /// <summary>全谱预览的缩放倍率（1 = 默认）。</summary>
    private float _zoom = 1f;

    private const float MinZoom = 0.5f;
    private const float MaxZoom = 3f;
    private const float ZoomStep = 0.25f;

    // 倍速滑条连续拖动时延迟落盘，避免每一格都写一次 settings.cfg。
    private bool _modsSavePending;
    private double _modsSaveTimer;

    private double _practiceStartMs = -1;
    private double _practiceEndMs = -1;

    public Action? OnBack { get; set; }

    /// <summary>拖选练习区间后点「开始练习此段」时回调：起点、终点、是否循环、当前 Mod。</summary>
    public Action<double, double, bool, GameMods>? OnPracticeRange { get; set; }

    /// <summary>打开时直接进入练习选段模式（从选歌界面的「预览选段」进入时使用）。</summary>
    public bool OpenInPracticeMode { get; set; }

    public void Setup(ChartInfo chart, GameMods? mods = null)
    {
        _chart = chart;
        _mods = mods?.Clone() ?? new GameMods();
        _bpmInfo = ChartBpm.Analyze(chart);
        ReloadChart();
    }

    /// <summary>按当前 Mod 重新生成预览音符（有些 Mod 会改键数 / 列 / 长条）。</summary>
    private void ReloadChart()
    {
        // 固定随机种子：预览里看到的随机谱面与真正开始练习时保持一致。
        _mods.FreezeRandomSeeds();
        _notes = _mods.Apply(_chart, _chart.Notes, out int keyCount);
        _keyCount = Mathf.Clamp(keyCount, 1, 18);
    }

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(_chart.Title, () => Back(), out var trailing, titleSize: 22);

        _diffLabel = Ui.MakeLabel("", 14, TextDim);
        _diffLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_diffLabel);
        column.AddChild(header);

        _headerChips = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _headerChips.AddThemeConstantOverride("separation", Ui.Px(5));
        trailing.AddChild(_headerChips);

        RefreshHeaderChips();

        // 练习选段工具条：开启后按住左键在谱面上拖动，直接框选练习时间区间。
        var practiceRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 38) };
        practiceRow.AddThemeConstantOverride("separation", 10);

        _practiceToggle = new Button
        {
            Text = Ui.T("preview.practiceSelect"),
            ToggleMode = true,
            CustomMinimumSize = new Vector2(0, 32),
        };
        _practiceToggle.AddThemeFontSizeOverride("font_size", 14);
        _practiceToggle.TooltipText = Ui.T("preview.practiceHint");
        _practiceToggle.Toggled += OnPracticeModeToggled;
        practiceRow.AddChild(_practiceToggle);

        // 判定调整：直接选当前使用的判定集（与选歌页共享同一份设置）。
        _judgePicker = Ui.MakeOption(13);
        _judgePicker.CustomMinimumSize = new Vector2(Ui.Px(210), Ui.Px(30));
        _judgePicker.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _judgePicker.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _judgePicker.ClipText = true;
        _judgePicker.ItemSelected += OnJudgeSelected;
        practiceRow.AddChild(_judgePicker);
        RefreshJudgePicker();

        _modsButton = Ui.MakeGhostButton(Ui.T("preview.modsButton"), OpenModsMenu, 13);
        _modsButton.CustomMinimumSize = new Vector2(Ui.Px(68), Ui.Px(30));
        _modsButton.TooltipText = Ui.T("preview.modsHint");
        practiceRow.AddChild(_modsButton);

        _practiceInfo = Ui.MakeLabel(Ui.T("preview.practiceNone"), 13, TextDim);
        _practiceInfo.TooltipText = Ui.T("preview.practiceHint");
        _practiceInfo.VerticalAlignment = VerticalAlignment.Center;
        _practiceInfo.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _practiceInfo.ClipText = true;
        _practiceInfo.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        practiceRow.AddChild(_practiceInfo);

        // 缩放：谱面太密时可放大看细节，也可缩小快速看全貌。
        var zoomOut = Ui.MakeGhostButton("−", () => ChangeZoom(-ZoomStep), 13);
        zoomOut.CustomMinimumSize = new Vector2(Ui.Px(30), Ui.Px(30));
        zoomOut.TooltipText = Ui.T("preview.zoomOut");
        practiceRow.AddChild(zoomOut);

        _zoomLabel = Ui.MakeMonoLabel("100%", Ui.Fs(11), TextDim);
        _zoomLabel.CustomMinimumSize = new Vector2(Ui.Px(48), 0);
        _zoomLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _zoomLabel.VerticalAlignment = VerticalAlignment.Center;
        practiceRow.AddChild(_zoomLabel);

        var zoomIn = Ui.MakeGhostButton("＋", () => ChangeZoom(ZoomStep), 13);
        zoomIn.CustomMinimumSize = new Vector2(Ui.Px(30), Ui.Px(30));
        zoomIn.TooltipText = Ui.T("preview.zoomIn");
        practiceRow.AddChild(zoomIn);

        column.AddChild(practiceRow);

        var rateRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 38) };
        rateRow.AddThemeConstantOverride("separation", 12);

        // 倍速：只改本局 / 本次练习使用的速率，不改谱面文件。
        var rateLabel = Ui.MakeMonoLabel(Ui.T("preview.rateLabel"), Ui.Fs(10), TextDim);
        rateLabel.VerticalAlignment = VerticalAlignment.Center;
        rateRow.AddChild(rateLabel);

        _rateSlider = new ValueSlider
        {
            MinValue = GameMods.MinRate,
            MaxValue = GameMods.MaxRate,
            Step = GameMods.RateStep,
            CustomMinimumSize = new Vector2(Ui.Px(150), Ui.Px(30)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _rateSlider.SetValueSilent(_mods.Rate);
        _rateSlider.ValueChanged += OnRateChanged;
        _rateSlider.DragEnded += dragging =>
        {
            if (!dragging) RefreshHeaderChips();
        };
        rateRow.AddChild(_rateSlider);

        _rateValue = Ui.MakeMonoLabel($"{_mods.Rate:0.###}x", Ui.Fs(10), Accent);
        _rateValue.CustomMinimumSize = new Vector2(Ui.Px(52), 0);
        _rateValue.VerticalAlignment = VerticalAlignment.Center;
        rateRow.AddChild(_rateValue);

        _practiceLoop = new SignalSwitch { Text = Ui.T("preview.practiceLoop"), ButtonPressed = true };
        _practiceLoop.AddThemeFontSizeOverride("font_size", 13);
        rateRow.AddChild(_practiceLoop);

        _practiceStartBtn = Ui.MakeButton(Ui.T("preview.practiceStart"), StartSelectedPractice, 14);
        _practiceStartBtn.CustomMinimumSize = new Vector2(0, 32);
        _practiceStartBtn.Disabled = true;
        _practiceStartBtn.Visible = OnPracticeRange != null;
        rateRow.AddChild(_practiceStartBtn);

        var clearBtn = Ui.MakeButton(Ui.T("preview.practiceClear"), ClearPracticeSelection, 14);
        clearBtn.CustomMinimumSize = new Vector2(0, 32);
        rateRow.AddChild(clearBtn);

        column.AddChild(rateRow);

        var holder = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        holder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(holder);

        // 横向滚动条：只在谱面长到一屏放不下时出现（由 Canvas 计算后回调控制）
        _scrollBar = new PreviewScrollBar();
        _scrollBar.Scrolled += OnScrollBarScrolled;

        _canvas = new PreviewCanvas(this) { ClipContents = true };
        Ui.Fill(_canvas);
        holder.AddChild(_canvas);

        column.AddChild(_scrollBar);

        // 底部密度曲线：一眼看出谱面的高潮段与休息段
        _npsGraph = new NpsGraph
        {
            Notes = _notes,
            TotalMs = TotalMs(),
            CustomMinimumSize = new Vector2(0, 84),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        column.AddChild(_npsGraph);

        // Mod 选择覆盖层：改 Mod 后重新生成预览谱面。
        _modOverlay = new ModOverlay();
        _modOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_modOverlay);
        _modOverlay.Changed += OnModsChanged;

        RefreshInfo();
        _canvas.QueueRedraw();

        if (OpenInPracticeMode)
        {
            _practiceToggle.ButtonPressed = true;
            _canvas.SetSelectionMode(true);
        }
    }

    /// <summary>重建顶部概览胶囊（键数 / 判定或 OD / 星级 / BPM / 统计）。</summary>
    private void RefreshHeaderChips()
    {
        if (_headerChips == null) return;

        if (_diffLabel != null)
            _diffLabel.Text = $"{_chart.Artist}   [{_keyCount}K] {_chart.Version}";

        foreach (var child in _headerChips.GetChildren())
        {
            _headerChips.RemoveChild(child);
            child.QueueFree();
        }

        _headerChips.AddChild(Ui.MakeChip($"{_keyCount}K", Ui.Accent, 13));

        if (JudgeSets.FollowChartOd)
        {
            _headerChips.AddChild(Ui.MakeChip(
                Ui.T("preview.odChip", $"{_chart.OverallDifficulty:0.#}"), Ui.AccentDim, 13));
        }
        else
        {
            var judge = JudgeSets.Resolve(_chart.OverallDifficulty);
            _headerChips.AddChild(Ui.MakeChip(Ui.T("preview.judgeChip", judge.Name), Ui.AccentDim, 13));
        }

        var best = ScoreStore.BestOverall(_chart.ChartPath);
        if (best != null)
        {
            best = ScoreRecalc.ConvertToGlobal(best);
            _headerChips.AddChild(Ui.MakeChip($"★ {best.Accuracy * 100:0.00}%", Ui.Pink, 13));
        }

        StarChips.AddTo(_headerChips, ChartDifficulty.For(_chart, _mods), 13);

        if (_chart.HasSv)
            _headerChips.AddChild(Ui.MakeChip(Ui.T("preview.svChip", _chart.ScrollVelocities.Length), Ui.Pink, 13));

        if (_bpmInfo.HasChart)
        {
            string text = _bpmInfo.DistinctCount <= 1
                          || Math.Abs(_bpmInfo.MaxBpm - _bpmInfo.MinBpm) < 0.01
                ? Ui.T("select.statBpm", $"{_bpmInfo.DominantBpm:0.#}")
                : Ui.T("select.statBpmRange", $"{_bpmInfo.MinBpm:0.#}", $"{_bpmInfo.MaxBpm:0.#}");
            var bpmChip = Ui.MakeChip(text, Ui.Gold, 13);
            if (_bpmInfo.DistinctCount > 1)
            {
                bpmChip.TooltipText = Ui.T("select.statBpmTip",
                    $"{_bpmInfo.DominantBpm:0.##}", $"{_bpmInfo.MinBpm:0.##}",
                    $"{_bpmInfo.MaxBpm:0.##}", _bpmInfo.DistinctCount);
            }
            _headerChips.AddChild(bpmChip);
        }

        _infoLabel = Ui.MakeLabel("", 13, TextDim);
        _infoLabel.VerticalAlignment = VerticalAlignment.Center;
        _headerChips.AddChild(_infoLabel);
        RefreshInfo();
    }

    /// <summary>刷新判定集下拉，选中当前全局判定。</summary>
    private void RefreshJudgePicker()
    {
        if (_judgePicker == null) return;

        var sets = JudgeSets.All();
        _judgePicker.Clear();
        foreach (var set in sets)
            _judgePicker.AddItem(Ui.T("preview.judgeChip", set.Name));

        int index = sets.FindIndex(s => s.Id == Settings.JudgeSetId);
        _judgePicker.Selected = index >= 0 ? index : 0;
        _judgePicker.TooltipText = Ui.T("preview.judgeHint");
    }

    private void OnJudgeSelected(long index)
    {
        var sets = JudgeSets.All();
        if (index < 0 || index >= sets.Count) return;
        Settings.SetJudgeSetId(sets[(int)index].Id);
        RefreshHeaderChips();
    }

    private void OpenModsMenu()
    {
        _modOverlay.Load(_mods);
        _modOverlay.Open();
    }

    /// <summary>Mod 改动后重新生成预览谱面（转谱 / 随机 / LN 等都可能改谱面结构）。</summary>
    private void OnModsChanged(GameMods mods)
    {
        if (mods.StorageLabel() == _mods.StorageLabel()) return;

        _mods = mods.Clone();
        ReloadChart();
        Settings.SetActiveMods(_mods);

        _rateSlider?.SetValueSilent(_mods.Rate);
        if (_rateValue != null) _rateValue.Text = $"{_mods.Rate:0.###}x";
        RefreshHeaderChips();
        RefreshModsButton();

        if (_npsGraph != null)
        {
            _npsGraph.Notes = _notes;
            _npsGraph.TotalMs = TotalMs();
            _npsGraph.QueueRedraw();
        }

        _canvas?.ReloadNotes();
        UpdatePracticeInfo();
    }

    private void RefreshModsButton()
    {
        if (_modsButton == null) return;
        string label = _mods.ShortLabel();
        _modsButton.TooltipText = label.Length > 0 ? label : Ui.T("preview.modsHint");
    }

    private void ChangeZoom(float delta)
    {
        _zoom = Mathf.Clamp(_zoom + delta, MinZoom, MaxZoom);
        if (_zoomLabel != null) _zoomLabel.Text = $"{_zoom * 100:0}%";
        _canvas?.ApplyZoom();
    }

    private void OnRateChanged(double value)
    {
        _mods.Rate = Mathf.Clamp(value, GameMods.MinRate, GameMods.MaxRate);
        if (_rateValue != null) _rateValue.Text = $"{_mods.Rate:0.###}x";
        _modsSavePending = true;
        _modsSaveTimer = 0.3;
    }

    private bool HasPracticeSelection
        => _practiceStartMs >= 0 && _practiceEndMs > _practiceStartMs + 50;

    public double PracticeSelectionStart => _practiceStartMs;
    public double PracticeSelectionEnd => _practiceEndMs;
    public bool PracticeSelectionMode => _practiceToggle?.ButtonPressed ?? false;

    private void OnPracticeModeToggled(bool on)
    {
        // 关掉选段后保留已经选好的区间，方便看一眼再继续调整。
        _canvas.SetSelectionMode(on);
        UpdatePracticeInfo();
    }

    /// <summary>画布拖动时回报时间；自动按大小排序，允许从后往前拖。</summary>
    public void SetPracticeSelectionFromCanvas(double a, double b)
    {
        double total = TotalMs();
        a = Math.Clamp(a, 0, total);
        b = Math.Clamp(b, 0, total);
        _practiceStartMs = Math.Min(a, b);
        _practiceEndMs = Math.Max(a, b);
        UpdatePracticeInfo();
        _canvas.QueueRedraw();
    }

    public void ClearPracticeSelection()
    {
        _practiceStartMs = -1;
        _practiceEndMs = -1;
        UpdatePracticeInfo();
        _canvas.QueueRedraw();
    }

    private void UpdatePracticeInfo()
    {
        if (_practiceInfo == null) return;

        if (!HasPracticeSelection)
        {
            _practiceInfo.Text = Ui.T("preview.practiceNone");
            if (_practiceStartBtn != null) _practiceStartBtn.Disabled = true;
            return;
        }

        int notes = CountNotes(_practiceStartMs, _practiceEndMs);
        _practiceInfo.Text = notes > 0
            ? Ui.T("preview.practiceRange", FormatTime(_practiceStartMs), FormatTime(_practiceEndMs),
                $"{(_practiceEndMs - _practiceStartMs) / 1000.0:0.000}", notes)
            : Ui.T("preview.practiceRangeEmpty", FormatTime(_practiceStartMs), FormatTime(_practiceEndMs));
        if (_practiceStartBtn != null)
            _practiceStartBtn.Disabled = OnPracticeRange == null || notes == 0;
    }

    private int CountNotes(double startMs, double endMs)
    {
        // 音符按时间排序，拖动时用二分而不是每次扫整张谱。
        int lo = LowerBound(_notes, startMs - 0.5);
        int hi = LowerBound(_notes, endMs + 0.5001);
        return Math.Max(0, hi - lo);
    }

    private static int LowerBound(ChartNote[] notes, double timeMs)
    {
        int lo = 0, hi = notes.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (notes[mid].Time < timeMs) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private void StartSelectedPractice()
    {
        if (!HasPracticeSelection || OnPracticeRange == null) return;
        _modsSavePending = false;
        Settings.SetActiveMods(_mods);
        OnPracticeRange(_practiceStartMs, _practiceEndMs,
            _practiceLoop?.ButtonPressed ?? true, _mods.Clone());
    }

    private static string FormatTime(double ms)
    {
        int total = Math.Max(0, (int)Math.Round(ms));
        return $"{total / 60000}:{total / 1000 % 60:00}.{total % 1000:000}";
    }

    private void RefreshInfo()
    {
        double last = 0;
        int holds = 0;
        foreach (var n in _notes) { last = Math.Max(last, n.EndTime); if (n.IsHold) holds++; }

        double seconds = last / 1000.0;
        double nps = seconds > 0.01 ? _notes.Length / seconds : 0;

        _infoLabel.Text = Ui.T("preview.info",
            _notes.Length, holds, _keyCount, TimeText(seconds))
            + "   ·   " + Ui.T("preview.nps", $"{nps:0.##}");
    }

    private static string TimeText(double seconds)
        => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

    /// <summary>谱面总时长（毫秒）。</summary>
    private double TotalMs()
    {
        double last = 0;
        foreach (var n in _notes) last = Math.Max(last, n.EndTime);
        return Math.Max(1000, last);
    }

    /// <summary>Canvas 算完内容宽度后回调：配置滚动条可见性与比例。</summary>
    private void UpdateScrollBar(float contentWidth, float viewportWidth)
        => _scrollBar.Configure(contentWidth, viewportWidth);

    /// <summary>滚动条拖动/点击。</summary>
    private void OnScrollBarScrolled(float value)
    {
        _canvas.SetScroll(value);
        _scrollBar.SetValueSilent(_canvas.ScrollX);
    }

    /// <summary>Canvas 内拖动或滚轮滚动时调用。</summary>
    private void ScrollPreviewTo(float value)
    {
        _canvas.SetScroll(value);
        _scrollBar.SetValueSilent(_canvas.ScrollX);
    }

    public override void _Process(double delta)
    {
        if (!_modsSavePending) return;
        _modsSaveTimer -= delta;
        if (_modsSaveTimer > 0) return;
        _modsSavePending = false;
        Settings.SetActiveMods(_mods);
    }

    public override void _ExitTree()
    {
        if (_modsSavePending)
        {
            _modsSavePending = false;
            Settings.SetActiveMods(_mods);
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_modOverlay != null && _modOverlay.Visible) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            Back();
            AcceptEvent();
        }
    }

    // ---------- 绘制 ----------

    private sealed partial class PreviewCanvas : Control
    {
        private readonly ChartPreviewScreen _owner;

        // 固定音符尺寸：不再随着列数缩小，保证任何谱面都看得清。
        private const float LaneWidth = 11f;   // 单条轨道的宽度（含轨道间缝隙）
        private const float LaneGap = 2f;      // 同一列内相邻轨道之间的缝隙
        private const float NoteWidth = LaneWidth - LaneGap;
        private const float ColumnGap = 16f;   // 列与列之间的间隔
        private const float PadY = 8f;
        private const double MaxSliceMs = 9000.0; // 单列最多覆盖 9 秒，再长就横向展开
        private const int MaxColumns = 512;

        private float _scrollX;
        private float _contentW = 1f;
        private int _columns;
        private double _sliceMs = 1;
        private List<ChartNote>[]? _buckets;
        private double _bucketsSliceMs = -1;
        private int _bucketsNoteCount = -1;

        private bool _panning;
        private bool _selecting;
        private double _selectionAnchorMs;
        private float _panStartX;
        private float _panStartScroll;

        public float ScrollX => _scrollX;

        public PreviewCanvas(ChartPreviewScreen owner)
        {
            _owner = owner;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.Arrow;
        }

        public override void _Ready()
        {
            Resized += OnResized;
            Callable.From(RefreshLayout).CallDeferred();
        }

        private void OnResized()
        {
            RefreshLayout();
            QueueRedraw();
        }

        /// <summary>按当前视口宽高、键数与时长重新计算列布局与内容宽度。</summary>
        public void RefreshLayout()
        {
            float viewportW = Size.X;
            if (viewportW < 80f) return;

            int keys = Math.Max(1, _owner._keyCount);
            double totalMs = _owner.TotalMs();
            float scale = Mathf.Clamp(Ui.Scale, 0.8f, 1.4f);
            float zoom = Mathf.Clamp(_owner._zoom, MinZoom, MaxZoom);

            float laneWidth = LaneWidth * scale * zoom;
            float columnGap = ColumnGap * scale * zoom;
            float columnW = keys * laneWidth;

            // 短谱：列数刚好铺满一屏；长谱：按缩放调整每列时长，放大后列更多、更宽，音符更容易看清。
            int fitColumns = Mathf.Max(1, Mathf.FloorToInt((viewportW + columnGap) / (columnW + columnGap)));
            double maxSliceMs = MaxSliceMs / zoom;
            int desiredColumns = Mathf.Max(1, Mathf.CeilToInt((float)(totalMs / maxSliceMs)));
            int columns = Mathf.Clamp(Mathf.Max(fitColumns, desiredColumns), 1, MaxColumns);

            float contentW = columns * columnW + (columns - 1) * columnGap;
            double sliceMs = totalMs / columns;

            if (columns != _columns || Math.Abs(sliceMs - _sliceMs) > 0.001)
            {
                _columns = columns;
                _sliceMs = sliceMs;
                _buckets = null;
            }

            _contentW = contentW;
            _scrollX = Mathf.Clamp(_scrollX, 0, Mathf.Max(0, _contentW - viewportW));
            MouseDefaultCursorShape = _owner.PracticeSelectionMode
                ? CursorShape.Cross
                : (_contentW > viewportW + 0.5f ? CursorShape.Drag : CursorShape.Arrow);

            EnsureBuckets();
            _owner.UpdateScrollBar(_contentW, viewportW);
            _owner.ScrollPreviewTo(_scrollX);
        }

        /// <summary>缩放倍率变化后重排，并尽量保持视口中心的时间位置不变。</summary>
        public void ApplyZoom()
        {
            float oldW = _contentW;
            float anchor = oldW > 1f ? (_scrollX + Size.X * 0.5f) / oldW : 0.5f;
            _buckets = null;
            RefreshLayout();
            SetScroll(anchor * _contentW - Size.X * 0.5f);
            _owner.ScrollPreviewTo(_scrollX);
        }

        /// <summary>谱面被 Mod 重新生成后，丢弃分桶缓存并按新音符重排。</summary>
        public void ReloadNotes()
        {
            _buckets = null;
            _bucketsSliceMs = -1;
            _bucketsNoteCount = -1;
            RefreshLayout();
            QueueRedraw();
        }

        public void SetScroll(float value)
        {
            float max = Mathf.Max(0, _contentW - Size.X);
            _scrollX = Mathf.Clamp(value, 0, max);
            QueueRedraw();
        }

        public void SetSelectionMode(bool on)
        {
            _selecting = false;
            _panning = false;
            MouseDefaultCursorShape = on
                ? CursorShape.Cross
                : (_contentW > Size.X + 0.5f ? CursorShape.Drag : CursorShape.Arrow);
            QueueRedraw();
        }

        /// <summary>鼠标位置 → 折列布局里的谱面时间（毫秒）。</summary>
        private double TimeAt(Vector2 position)
        {
            if (_columns <= 0) return 0;

            int keys = Math.Max(1, _owner._keyCount);
            float scale = Mathf.Clamp(Ui.Scale, 0.8f, 1.4f);
            float zoom = Mathf.Clamp(_owner._zoom, MinZoom, MaxZoom);
            float columnW = keys * LaneWidth * scale * zoom;
            float pitch = columnW + ColumnGap * scale * zoom;
            float offsetX = Mathf.Max(0, (Size.X - _contentW) * 0.5f) - _scrollX;

            int column = Mathf.FloorToInt((position.X - offsetX) / Mathf.Max(1f, pitch));
            column = Mathf.Clamp(column, 0, _columns - 1);

            float drawH = Mathf.Max(1f, Size.Y - PadY * 2);
            float y = Mathf.Clamp(position.Y, PadY, PadY + drawH);
            double sliceStart = column * _sliceMs;
            double sliceEnd = sliceStart + _sliceMs;
            double timeMs = sliceEnd - (y - PadY) / drawH * _sliceMs;
            return Math.Clamp(timeMs, 0, _owner.TotalMs());
        }

        /// <summary>把音符按列分桶，滚动重绘时只遍历当前可见列的音符。</summary>
        private void EnsureBuckets()
        {
            var notes = _owner._notes;
            if (_buckets != null && _buckets.Length == _columns &&
                Math.Abs(_bucketsSliceMs - _sliceMs) < 0.001 &&
                _bucketsNoteCount == notes.Length)
                return;

            _buckets = new List<ChartNote>[_columns];
            _bucketsSliceMs = _sliceMs;
            _bucketsNoteCount = notes.Length;
            for (int c = 0; c < _columns; c++) _buckets[c] = new List<ChartNote>();

            foreach (var note in notes)
            {
                if (note.IsHold)
                {
                    int c0 = (int)Math.Floor(note.Time / _sliceMs);
                    int c1 = (int)Math.Floor(Math.Max(note.Time, note.EndTime - 0.001) / _sliceMs);
                    c0 = Math.Clamp(c0, 0, _columns - 1);
                    c1 = Math.Clamp(c1, 0, _columns - 1);
                    for (int c = c0; c <= c1; c++) _buckets[c].Add(note);
                }
                else
                {
                    int c = (int)Math.Floor(note.Time / _sliceMs);
                    if (c >= 0 && c < _columns) _buckets[c].Add(note);
                }
            }
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == MouseButton.WheelDown || mb.ButtonIndex == MouseButton.WheelLeft)
                {
                    if (mb.Pressed) _owner.ScrollPreviewTo(_scrollX + 120f * Mathf.Clamp(Ui.Scale, 0.8f, 1.4f));
                    AcceptEvent();
                    return;
                }
                if (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelRight)
                {
                    if (mb.Pressed) _owner.ScrollPreviewTo(_scrollX - 120f * Mathf.Clamp(Ui.Scale, 0.8f, 1.4f));
                    AcceptEvent();
                    return;
                }

                // 选段模式：右键清空选区。
                if (mb.ButtonIndex == MouseButton.Right && mb.Pressed && _owner.PracticeSelectionMode)
                {
                    _owner.ClearPracticeSelection();
                    AcceptEvent();
                    return;
                }

                if (mb.ButtonIndex == MouseButton.Left)
                {
                    if (mb.Pressed)
                    {
                        if (_owner.PracticeSelectionMode)
                        {
                            _selecting = true;
                            _selectionAnchorMs = TimeAt(mb.Position);
                            _owner.SetPracticeSelectionFromCanvas(_selectionAnchorMs, _selectionAnchorMs);
                            MouseDefaultCursorShape = CursorShape.Cross;
                        }
                        else
                        {
                            _panning = true;
                            _panStartX = mb.Position.X;
                            _panStartScroll = _scrollX;
                            MouseDefaultCursorShape = CursorShape.Drag;
                        }
                    }
                    else
                    {
                        if (_selecting)
                        {
                            _selecting = false;
                            double t = TimeAt(mb.Position);
                            _owner.SetPracticeSelectionFromCanvas(_selectionAnchorMs, t);
                            MouseDefaultCursorShape = CursorShape.Cross;
                        }
                        else if (_panning)
                        {
                            _panning = false;
                            MouseDefaultCursorShape = CursorShape.Drag;
                        }
                    }
                    AcceptEvent();
                }
                return;
            }

            if (@event is InputEventMouseMotion mm)
            {
                if (_selecting && (mm.ButtonMask & MouseButtonMask.Left) != 0)
                {
                    double t = TimeAt(mm.Position);
                    _owner.SetPracticeSelectionFromCanvas(_selectionAnchorMs, t);
                    AcceptEvent();
                }
                else if (_panning)
                {
                    _owner.ScrollPreviewTo(_panStartScroll + (_panStartX - mm.Position.X));
                    AcceptEvent();
                }
            }
        }

        public override void _Draw()
        {
            var size = Size;
            if (size.X < 80 || size.Y < 80 || _columns <= 0) return;

            DrawRect(new Rect2(Vector2.Zero, size), Ui.Bg);

            int keys = Math.Max(1, _owner._keyCount);
            float scale = Mathf.Clamp(Ui.Scale, 0.8f, 1.4f);
            float zoom = Mathf.Clamp(_owner._zoom, MinZoom, MaxZoom);
            float laneWidth = LaneWidth * scale * zoom;
            float laneGap = LaneGap * scale * zoom;
            float noteWidth = NoteWidth * scale * zoom;
            float columnGap = ColumnGap * scale * zoom;
            float columnW = keys * laneWidth;
            float noteH = Mathf.Clamp(5f * scale * Mathf.Sqrt(zoom), 4f, 12f);

            float drawH = size.Y - PadY * 2;
            float offsetX = Mathf.Max(0, (size.X - _contentW) * 0.5f) - _scrollX;
            double sliceMs = _sliceMs;
            bool holdCap = ColumnColors.HoldCap;

            // 列背景（交替微差 + 列间空档，便于分辨列边界）
            for (int c = 0; c < _columns; c++)
            {
                float colX = offsetX + c * (columnW + columnGap);
                if (colX + columnW < 0 || colX > size.X) continue;

                float shade = (c % 2 == 0) ? 0.030f : 0.045f;
                DrawRect(new Rect2(colX, PadY, columnW, drawH), new Color(1, 1, 1, shade));
            }

            // 音符：只遍历可见列，每列内按桶取音符
            if (_buckets == null) return;
            int firstCol = Mathf.Max(0, Mathf.FloorToInt((-offsetX) / (columnW + columnGap)) - 1);
            int lastCol = Mathf.Min(_columns - 1, Mathf.FloorToInt((size.X - offsetX) / (columnW + columnGap)) + 1);

            for (int c = firstCol; c <= lastCol; c++)
            {
                double sliceStart = c * sliceMs;
                double sliceEnd = (c + 1) * sliceMs;
                float colX = offsetX + c * (columnW + columnGap);

                foreach (var note in _buckets[c])
                {
                    // 长条：取它与本时间片的重叠段；点按：只在本片画
                    double segStart = note.IsHold ? Math.Max(note.Time, sliceStart) : note.Time;
                    double segEnd = note.IsHold ? Math.Min(note.EndTime, sliceEnd) : note.Time;

                    if (!note.IsHold)
                    {
                        if (note.Time < sliceStart || note.Time >= sliceEnd) continue;
                    }
                    else if (note.EndTime < sliceStart || note.Time > sliceEnd) continue;

                    int lane = Math.Clamp(note.Column, 0, keys - 1);
                    float x = colX + lane * laneWidth + laneGap * 0.5f;

                    float Y(double timeMs)
                        => PadY + (float)((sliceEnd - timeMs) / sliceMs) * drawH;

                    if (note.IsHold)
                    {
                        float headY = Y(note.Time);
                        float tailY = Y(note.EndTime);
                        float segTop = Y(segEnd);
                        float segBottom = Y(segStart);
                        if (segBottom < segTop) (segTop, segBottom) = (segBottom, segTop);

                        // 面尾 note 开启时，身体两端各外扩半个 note 高，
                        // 使长条色块与同位置的普通 note 上下边缘对齐（头到 note 顶部、尾到 note 底部）
                        var body = ColumnColors.GetBody(keys, lane);
                        float bodyTop = segTop - (holdCap ? noteH * 0.5f : 0f);
                        float bodyBottom = segBottom + (holdCap ? noteH * 0.5f : 0f);
                        bodyTop = Mathf.Max(PadY, bodyTop);
                        bodyBottom = Mathf.Min(PadY + drawH, bodyBottom);
                        DrawRect(new Rect2(x, bodyTop, noteWidth, Mathf.Max(2f, bodyBottom - bodyTop)), body);

                        // 面尾 note：在头 / 尾所在的那一列各画一个 note 色小方块
                        if (holdCap)
                        {
                            var cap = ColumnColors.Get(keys, lane);
                            if (note.Time >= sliceStart && note.Time < sliceEnd)
                                DrawRect(new Rect2(x, headY - noteH * 0.5f, noteWidth, noteH), cap);
                            if (note.EndTime >= sliceStart && note.EndTime <= sliceEnd)
                                DrawRect(new Rect2(x, tailY - noteH * 0.5f, noteWidth, noteH), cap);
                        }
                    }
                    else
                    {
                        float center = Y(note.Time);
                        var color = ColumnColors.Get(keys, lane);
                        DrawRect(new Rect2(x, center - noteH * 0.5f, noteWidth, noteH), color);
                    }
                }
            }

            // 练习选区：在谱面上盖一层半透明高亮，起点 / 终点各画一条横线。
            if (_owner.PracticeSelectionStart >= 0
                && _owner.PracticeSelectionEnd > _owner.PracticeSelectionStart)
            {
                double selStart = _owner.PracticeSelectionStart;
                double selEnd = _owner.PracticeSelectionEnd;
                var fill = Ui.Accent with { A = 0.16f };
                var line = Ui.Accent with { A = 0.90f };

                for (int c = firstCol; c <= lastCol; c++)
                {
                    double sliceStart = c * sliceMs;
                    double sliceEnd = (c + 1) * sliceMs;
                    if (selEnd < sliceStart || selStart > sliceEnd) continue;

                    float colX = offsetX + c * (columnW + columnGap);
                    double segStart = Math.Max(selStart, sliceStart);
                    double segEnd = Math.Min(selEnd, sliceEnd);
                    if (segEnd > segStart)
                    {
                        float top = PadY + (float)((sliceEnd - segEnd) / sliceMs) * drawH;
                        float bottom = PadY + (float)((sliceEnd - segStart) / sliceMs) * drawH;
                        DrawRect(new Rect2(colX, top, columnW, Mathf.Max(2f, bottom - top)), fill);
                        DrawLine(new Vector2(colX, top), new Vector2(colX + columnW, top), line, 1.5f);
                        DrawLine(new Vector2(colX, bottom), new Vector2(colX + columnW, bottom), line, 1.5f);
                    }

                    if (selStart >= sliceStart && selStart <= sliceEnd)
                    {
                        float y = PadY + (float)((sliceEnd - selStart) / sliceMs) * drawH;
                        DrawLine(new Vector2(colX, y), new Vector2(colX + columnW, y), line, 2f);
                    }
                    if (selEnd >= sliceStart && selEnd <= sliceEnd)
                    {
                        float y = PadY + (float)((sliceEnd - selEnd) / sliceMs) * drawH;
                        DrawLine(new Vector2(colX, y), new Vector2(colX + columnW, y), line, 2f);
                    }
                }
            }

            // 底部提示（带半透明底衬，避免与音符色块糊在一起看不清）
            var font = GetThemeDefaultFont();
            if (font != null)
            {
                bool canScroll = _contentW > size.X + 0.5f;
                string hint = Loc.T(canScroll ? "preview.hintFoldedScroll" : "preview.hintFolded");
                DrawRect(new Rect2(0, size.Y - 26, size.X, 26), new Color(Ui.Panel.R, Ui.Panel.G, Ui.Panel.B, 0.9f));
                DrawString(font, new Vector2(10, size.Y - 8), hint,
                    HorizontalAlignment.Left, size.X - 20, 12, new Color(1, 1, 1, 0.55f));
            }
        }
    }

    /// <summary>
    /// 全谱预览专用横向滚动条：自绘，避免 Godot 默认滚动条在纯代码暗色主题下突兀。
    /// 支持拖动滑块、点击轨道跳转与滚轮微调。
    /// </summary>
    private sealed partial class PreviewScrollBar : Control
    {
        private const float TrackPadX = 8f;
        private const float TrackH = 6f;
        private const float ThumbH = 12f;
        private const float MinThumbW = 48f;

        private float _value;
        private float _scrollMax;
        private float _page = 1f;
        private bool _dragging;
        private float _dragOffset;
        private bool _hover;

        private readonly StyleBoxFlat _trackStyle;
        private readonly StyleBoxFlat _thumbStyle;
        private readonly StyleBoxFlat _thumbHoverStyle;

        public event Action<float>? Scrolled;

        public PreviewScrollBar()
        {
            CustomMinimumSize = new Vector2(0, 20);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.Hsize;
            Visible = false;

            _trackStyle = Ui.Style(0, new Color("14110d"), new Color("3a3329"), 1, Ui.Px(3));
            _thumbStyle = Ui.Style(0, new Color("625748"), new Color("897966"), 0, Ui.Px(3));
            _thumbHoverStyle = Ui.Style(0, Ui.AccentDim, Ui.Accent with { A = 0.45f }, 0, Ui.Px(3));
        }

        public void Configure(float contentWidth, float viewportWidth)
        {
            _page = Mathf.Max(1f, viewportWidth);
            _scrollMax = Mathf.Max(0f, contentWidth - viewportWidth);
            _value = _scrollMax <= 0.5f ? 0f : Mathf.Clamp(_value, 0f, _scrollMax);

            bool show = _scrollMax > 0.5f;
            if (Visible != show)
            {
                Visible = show;
                if (!show) _dragging = false;
            }
            QueueRedraw();
        }

        public void SetValueSilent(float value)
        {
            float next = Mathf.Clamp(value, 0f, _scrollMax);
            if (Math.Abs(next - _value) < 0.01f) return;
            _value = next;
            QueueRedraw();
        }

        private Rect2 TrackRect()
            => new(TrackPadX, (Size.Y - TrackH) * 0.5f, Mathf.Max(1f, Size.X - TrackPadX * 2), TrackH);

        private Rect2 ThumbRect()
        {
            var track = TrackRect();
            float ratio = _scrollMax <= 0 ? 0 : _value / _scrollMax;
            float thumbW = Mathf.Clamp(track.Size.X * (_page / (_page + _scrollMax)), MinThumbW, track.Size.X);
            float x = track.Position.X + (track.Size.X - thumbW) * ratio;
            return new Rect2(x, (Size.Y - ThumbH) * 0.5f, thumbW, ThumbH);
        }

        private void ApplyFromX(float x)
        {
            var track = TrackRect();
            var thumb = ThumbRect();
            float travel = Mathf.Max(1f, track.Size.X - thumb.Size.X);
            float ratio = Mathf.Clamp((x - _dragOffset - track.Position.X) / travel, 0f, 1f);
            _value = ratio * _scrollMax;
            QueueRedraw();
            Scrolled?.Invoke(_value);
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == MouseButton.Left)
                {
                    if (mb.Pressed)
                    {
                        var thumb = ThumbRect();
                        if (thumb.HasPoint(mb.Position))
                        {
                            _dragOffset = mb.Position.X - thumb.Position.X;
                        }
                        else
                        {
                            _dragOffset = thumb.Size.X * 0.5f;
                            ApplyFromX(mb.Position.X);
                        }
                        _dragging = true;
                        AcceptEvent();
                    }
                    else if (_dragging)
                    {
                        _dragging = false;
                        AcceptEvent();
                    }
                    return;
                }

                if (mb.ButtonIndex == MouseButton.WheelDown || mb.ButtonIndex == MouseButton.WheelLeft)
                {
                    if (mb.Pressed) Nudge(1);
                    AcceptEvent();
                    return;
                }
                if (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelRight)
                {
                    if (mb.Pressed) Nudge(-1);
                    AcceptEvent();
                    return;
                }
            }

            if (@event is InputEventMouseMotion mm)
            {
                if (_dragging) ApplyFromX(mm.Position.X);
                else
                {
                    bool hover = ThumbRect().HasPoint(mm.Position);
                    if (hover != _hover) { _hover = hover; QueueRedraw(); }
                }
            }
        }

        private void Nudge(int sign)
        {
            float step = Mathf.Max(80f, _page * 0.18f);
            _value = Mathf.Clamp(_value + sign * step, 0f, _scrollMax);
            QueueRedraw();
            Scrolled?.Invoke(_value);
        }

        public override void _Notification(int what)
        {
            if (what == NotificationMouseExit)
            {
                _hover = false;
                QueueRedraw();
            }
        }

        public override void _Draw()
        {
            if (_scrollMax <= 0.5f) return;

            var track = TrackRect();
            DrawStyleBox(_trackStyle, track);

            var thumb = ThumbRect();
            DrawStyleBox(_hover || _dragging ? _thumbHoverStyle : _thumbStyle, thumb);
        }
    }
}

/// <summary>谱面密度曲线：按秒统计 NPS，画出整首的起伏，方便找高潮段/休息段。</summary>
internal sealed partial class NpsGraph : Control
{
    public ChartNote[] Notes = Array.Empty<ChartNote>();
    public double TotalMs = 1;

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 20 || size.Y < 20 || Notes.Length == 0) return;

        double totalSec = Math.Max(1, TotalMs / 1000.0);
        int buckets = Math.Clamp((int)(size.X / 4), 60, 480);
        var counts = new int[buckets];

        foreach (var n in Notes)
        {
            int b = (int)(n.Time / 1000.0 / totalSec * buckets);
            if (b >= 0 && b < buckets) counts[b]++;
        }

        int max = 1;
        foreach (int c in counts) max = Math.Max(max, c);

        float w = size.X / buckets;
        for (int i = 0; i < buckets; i++)
        {
            float h = counts[i] / (float)max * (size.Y - 18);
            if (h < 0.5f) continue;
            var color = Ui.Accent with { A = 0.55f };
            DrawRect(new Rect2(i * w, size.Y - 14 - h, Mathf.Max(1f, w - 0.6f), h), color);
        }

        DrawRect(new Rect2(0, size.Y - 14, size.X, 1), new Color(1, 1, 1, 0.12f));

        var font = GetThemeDefaultFont();
        if (font == null) return;
        DrawString(font, new Vector2(2, size.Y - 3),
            Loc.T("preview.npsCurve", $"{Notes.Length / totalSec:0.0}"), HorizontalAlignment.Left,
            size.X - 4, 11, Ui.TextDim);
    }
}
