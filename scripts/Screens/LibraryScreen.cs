using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 曲库页面：导入 .osz 谱面包与 .osk 皮肤包，查看目录与导入日志。
/// 任何界面拖入文件都会走到这里（由 Game 统一转发）。
/// </summary>
public sealed partial class LibraryScreen : Screen
{
    private Label _status = null!;
    private Label _log = null!;
    private Label _songCount = null!;
    private Label _chartCount = null!;
    private Label _skinCount = null!;
    private ProgressBar _progress = null!;
    private Button _pickButton = null!;
    private Button _lazerButton = null!;
    private SignalSwitch _lazerCollectionsCheck = null!;
    private FileDialog? _dialog;
    private FileDialog? _lazerFolderPicker;
    private ConfirmationDialog? _realmDialog;
    private OptionButton? _realmOption;
    private Label? _realmTip;
    private List<string> _pendingRealms = new();

    private VBoxContainer _folderRows = null!;

    // 谱面清洁 / 隐藏管理
    private Window? _cleanupWindow;
    private VBoxContainer? _cleanupCandidateRows;
    private VBoxContainer? _cleanupHiddenRows;
    private Label? _cleanupStatus;
    private Label? _cleanupHiddenStatus;
    private Button? _cleanupScanButton;
    private Button? _cleanupHideAllButton;
    private List<ChartCleanupCandidate> _cleanupCandidates = new();
    private List<SongSet> _cleanupSongs = new();
    private int _cleanupGeneration;
    private bool _cleanupBusy;

    private readonly List<string> _lines = new();
    private bool _busy;
    private bool _rescanBusy;
    private bool _folderBusy;
    private int _refreshVersion;
    private int _overviewVersion;

    // 后台 lazer 任务观察状态
    private int _jobVersionSeen = -1;
    private int _jobRunSeen = -1;
    private int _jobLogCount;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("library.title"), () => Game.Instance?.GoBack(),
            out var actions, "HELLOVSRG / LIBRARY", 30);
        column.AddChild(header);

        actions.AddChild(Ui.MakeGhostButton(Ui.T("library.cleanup"), OpenCleanupWindow, Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("common.openFolder"), OpenDataFolder, Ui.Fs(12)));
        actions.AddChild(Ui.MakeGhostButton(Ui.T("library.rescan"), OnRescanPressed, Ui.Fs(12)));

        var top = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(252)) };
        top.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(top);

        top.AddChild(BuildImportCard());
        top.AddChild(BuildOverviewCard());

        var bottom = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        bottom.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(bottom);

        bottom.AddChild(BuildFoldersCard());
        bottom.AddChild(BuildLogCard());

        // 文件选择框
        _dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFiles,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = Ui.T("library.pick"),
            UseNativeDialog = true,
        };
        _dialog.AddFilter("*.osz,*.osk,*.zip", "osu! (*.osz, *.osk, *.zip)");
        _dialog.FilesSelected += OnFilesSelected;
        AddChild(_dialog);

        _lazerFolderPicker = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = Ui.T("library.lazerPickTitle"),
            UseNativeDialog = true,
        };
        _lazerFolderPicker.DirSelected += OnLazerFolderSelected;
        AddChild(_lazerFolderPicker);

        _realmDialog = MakeRealmDialog();
        AddChild(_realmDialog);

        // 曲库统计走后台扫描；这里绝不调用 ChartLibrary.Scan()，否则会和启动预热抢锁。
        _ = RefreshOverviewStatsAsync();
    }

    private Control BuildImportCard()
    {
        var card = Ui.MakeCard(Ui.Presets.AccentCardBg, Ui.Accent with { A = 0.55f }, 22, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.38f;
        card.TooltipText = Ui.T("library.importTip");

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeKicker("01 / IMPORT"));
        head.AddChild(Ui.MakeChip("DROP .OSZ / .OSK", Ui.Accent, 10));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(head);

        box.AddChild(Ui.MakeDisplayLabel(Ui.T("library.importTitle"), Ui.Fs(28), Colors.White));
        var desc = Ui.MakeLabel(Ui.T("library.importDesc"), Ui.Fs(13), TextDim, true);
        desc.CustomMinimumSize = new Vector2(0, Ui.Px(36));
        box.AddChild(desc);

        _status = Ui.MakeMonoLabel(Ui.T("library.hint"), Ui.Fs(11), TextColor);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_status);

        _progress = new ProgressBar
        {
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, Ui.Px(5)),
        };
        box.AddChild(_progress);

        var buttons = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(46)) };
        buttons.AddThemeConstantOverride("separation", Ui.Px(8));
        box.AddChild(buttons);

        _pickButton = Ui.MakePrimaryButton(Ui.T("library.pick"), OnPickPressed, Ui.Fs(15));
        _pickButton.CustomMinimumSize = new Vector2(Ui.Px(168), Ui.Px(44));
        buttons.AddChild(_pickButton);

        _lazerButton = Ui.MakeGhostButton(Ui.T("library.importLazer"), OnImportLazerPressed, Ui.Fs(13));
        _lazerButton.CustomMinimumSize = new Vector2(0, Ui.Px(44));
        buttons.AddChild(_lazerButton);

        _lazerCollectionsCheck = new SignalSwitch
        {
            Text = Ui.T("library.lazerCollections"),
            ButtonPressed = true,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _lazerCollectionsCheck.AddThemeFontSizeOverride("font_size", Ui.Fs(12));
        _lazerCollectionsCheck.TooltipText = Ui.T("library.lazerCollectionsHint");
        buttons.AddChild(_lazerCollectionsCheck);

        return card;
    }

    private Control BuildOverviewCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("463b2d"), 20, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.92f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("library.overview"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(head);

        var stats = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(62)) };
        stats.AddThemeConstantOverride("separation", Ui.Px(14));
        stats.AddChild(Metric(Ui.T("library.songs"), Ui.Accent, out _songCount));
        stats.AddChild(Metric(Ui.T("library.charts"), Ui.Pink, out _chartCount));
        stats.AddChild(Metric(Ui.T("library.skins"), Ui.Success, out _skinCount));
        box.AddChild(stats);

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeMonoLabel(Ui.T("library.quickPaths"), Ui.Fs(9), TextDim));
        box.AddChild(PathLine(Ui.T("library.mapset", ChartLibrary.MapsetPath), ChartLibrary.MapsetPath));
        box.AddChild(PathLine(Ui.T("library.skins", SkinLibrary.SkinPath), SkinLibrary.SkinPath));
        box.AddChild(PathLine(Ui.T("library.cache", AppPaths.CacheRoot), AppPaths.CacheRoot));

        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var open = Ui.MakeGhostButton(Ui.T("common.openFolder"), OpenDataFolder, Ui.Fs(11));
        open.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        box.AddChild(open);
        return card;
    }

    private static Control Metric(string label, Color color, out Label valueLabel)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 0);
        box.AddChild(Ui.MakeMonoLabel(label, Ui.Fs(9), Ui.TextDim));
        valueLabel = Ui.MakeMonoLabel("000", Ui.Fs(25), color);
        box.AddChild(valueLabel);
        return box;
    }

    private async Task RefreshOverviewStatsAsync(List<SongSet>? songs = null)
    {
        if (_songCount == null || _chartCount == null || _skinCount == null) return;

        int request = ++_overviewVersion;
        _songCount.Text = "···";
        _chartCount.Text = "···";
        _skinCount.Text = "···";

        try
        {
            songs ??= LibraryVisibility.FilterForSelection(await SongLibraryCache.GetAsync());
            int skinCount = (await SkinLibrary.ScanAsync()).Count;
            if (!IsInstanceValid(this) || request != _overviewVersion) return;

            int charts = 0;
            foreach (var song in songs) charts += song.Charts.Count;

            _songCount.Text = songs.Count.ToString("000");
            _chartCount.Text = charts.ToString("000");
            _skinCount.Text = skinCount.ToString("000");
        }
        catch (Exception e)
        {
            GD.PushWarning($"曲库概览刷新失败：{e.Message}");
        }
    }

    private static Control PathLine(string text, string tooltip)
    {
        var label = Ui.MakeMonoLabel(text, Ui.Fs(9), Ui.TextDim);
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.TooltipText = tooltip;
        return label;
    }

    private Control BuildFoldersCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 18, 0);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 1.2f;
        card.TooltipText = Ui.T("folders.noteTip");

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", Ui.Px(8));
        head.AddChild(Ui.MakeSectionTitle(Ui.T("folders.title"), 16));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(Ui.MakeGhostButton(Ui.T("folders.add"), OnAddFolderPressed, Ui.Fs(11)));
        box.AddChild(head);

        var note = Ui.MakeLabel(Ui.T("folders.note"), Ui.Fs(11), TextDim, true);
        note.CustomMinimumSize = new Vector2(0, Ui.Px(30));
        box.AddChild(note);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        _folderRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _folderRows.AddThemeConstantOverride("separation", Ui.Px(4));
        scroll.AddChild(_folderRows);

        var hint = Ui.MakeMonoLabel(Ui.T("folders.unsupportedNote"), Ui.Fs(9), TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);

        _addDialog = MakeTypeDialog();
        AddChild(_addDialog);
        return card;
    }

    private Control BuildLogCard()
    {
        var card = Ui.MakeCard(Ui.Presets.CardBgHi, new Color("463b2d"), 18, 0);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.82f;

        var box = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        card.AddChild(box);

        box.AddChild(Ui.MakeSectionTitle(Ui.T("library.logTitle"), 16));

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);

        _log = Ui.MakeMonoLabel(Ui.T("library.logEmpty"), Ui.Fs(10), TextDim);
        _log.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _log.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _log.SizeFlagsVertical = SizeFlags.ExpandFill;
        scroll.AddChild(_log);
        return card;
    }

    private void OpenDataFolder()
    {
        AppPaths.EnsureDataDirectories();
        OS.ShellShowInFileManager(AppPaths.DataRoot);
    }

    // ---------- 谱面清洁 / 隐藏管理 ----------

    private void OpenCleanupWindow()
    {
        _cleanupWindow ??= BuildCleanupWindow();
        if (_cleanupWindow.GetParent() == null) AddChild(_cleanupWindow);
        _cleanupWindow.PopupCentered(new Vector2I(980, 720));
        _ = RefreshCleanupAsync();
    }

    private Window BuildCleanupWindow()
    {
        var window = new Window
        {
            Title = Ui.T("library.cleanup"),
            Size = new Vector2I(980, 720),
            MinSize = new Vector2I(760, 520),
            Exclusive = true,
            Transient = true,
            Theme = Theme,
        };
        window.CloseRequested += window.Hide;

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 18);
        margin.AddThemeConstantOverride("margin_right", 18);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
        window.AddChild(margin);

        var root = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", Ui.Px(7));
        margin.AddChild(root);

        root.AddChild(Ui.MakeDisplayLabel(Ui.T("library.cleanupTitle"), Ui.Fs(24), Colors.White));
        var desc = Ui.MakeLabel(Ui.T("library.cleanupDesc"), Ui.Fs(13), TextDim, true);
        desc.CustomMinimumSize = new Vector2(0, Ui.Px(46));
        root.AddChild(desc);

        var actionRow = new HBoxContainer();
        actionRow.AddThemeConstantOverride("separation", Ui.Px(8));
        root.AddChild(actionRow);

        _cleanupScanButton = Ui.MakeGhostButton(Ui.T("library.cleanupScan"), () => _ = RefreshCleanupAsync(), Ui.Fs(12));
        _cleanupScanButton.CustomMinimumSize = new Vector2(150, 36);
        actionRow.AddChild(_cleanupScanButton);

        _cleanupHideAllButton = Ui.MakeGhostButton(Ui.T("library.cleanupHideAll"), HideAllCleanupCandidates, Ui.Fs(12));
        _cleanupHideAllButton.CustomMinimumSize = new Vector2(150, 36);
        _cleanupHideAllButton.Disabled = true;
        actionRow.AddChild(_cleanupHideAllButton);

        _cleanupStatus = Ui.MakeMonoLabel("", Ui.Fs(10), TextDim);
        _cleanupStatus.VerticalAlignment = VerticalAlignment.Center;
        actionRow.AddChild(_cleanupStatus);

        root.AddChild(Ui.MakeDivider());
        root.AddChild(Ui.MakeSectionTitle(Ui.T("library.cleanupCandidates"), 15));

        var candidateScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 260),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        root.AddChild(candidateScroll);

        _cleanupCandidateRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cleanupCandidateRows.AddThemeConstantOverride("separation", Ui.Px(2));
        candidateScroll.AddChild(_cleanupCandidateRows);

        root.AddChild(Ui.MakeDivider());
        var hiddenHead = new HBoxContainer();
        hiddenHead.AddThemeConstantOverride("separation", Ui.Px(8));
        hiddenHead.AddChild(Ui.MakeSectionTitle(Ui.T("library.cleanupHidden"), 15));
        hiddenHead.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        root.AddChild(hiddenHead);

        _cleanupHiddenStatus = Ui.MakeMonoLabel("", Ui.Fs(10), TextDim);
        root.AddChild(_cleanupHiddenStatus);

        var hiddenScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 150),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        root.AddChild(hiddenScroll);

        _cleanupHiddenRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cleanupHiddenRows.AddThemeConstantOverride("separation", Ui.Px(2));
        hiddenScroll.AddChild(_cleanupHiddenRows);

        RebuildCleanupLists();
        return window;
    }

    private async Task RefreshCleanupAsync()
    {
        if (_cleanupBusy) return;
        _cleanupBusy = true;
        int generation = ++_cleanupGeneration;
        if (_cleanupStatus != null) _cleanupStatus.Text = Ui.T("library.cleanupScanning");
        if (_cleanupScanButton != null) _cleanupScanButton.Disabled = true;

        try
        {
            LibraryVisibility.Load();
            var songs = await SongLibraryCache.GetAsync();
            var candidates = await Task.Run(() => ChartCleanup.FindCandidates(songs));
            if (!IsInstanceValid(this) || generation != _cleanupGeneration) return;

            _cleanupSongs = songs;
            _cleanupCandidates = candidates;
            RebuildCleanupLists();
        }
        catch (Exception e)
        {
            if (IsInstanceValid(this) && generation == _cleanupGeneration)
            {
                if (_cleanupStatus != null) _cleanupStatus.Text = Ui.T("library.cleanupFailed");
                GD.PushWarning($"谱面清洁扫描失败：{e.Message}");
            }
        }
        finally
        {
            if (IsInstanceValid(this) && generation == _cleanupGeneration)
            {
                _cleanupBusy = false;
                if (_cleanupScanButton != null) _cleanupScanButton.Disabled = false;
            }
        }
    }

    private void RebuildCleanupLists()
    {
        if (_cleanupCandidateRows == null || _cleanupHiddenRows == null) return;

        ClearChildren(_cleanupCandidateRows);
        ClearChildren(_cleanupHiddenRows);

        const int maxDisplayedCandidates = 200;
        if (_cleanupStatus != null)
        {
            _cleanupStatus.Text = _cleanupCandidates.Count == 0
                ? Ui.T("library.cleanupNone")
                : _cleanupCandidates.Count > maxDisplayedCandidates
                    ? Ui.T("library.cleanupFoundLimited", _cleanupCandidates.Count, maxDisplayedCandidates)
                    : Ui.T("library.cleanupFound", _cleanupCandidates.Count);
        }

        if (_cleanupHideAllButton != null)
            _cleanupHideAllButton.Disabled = _cleanupCandidates.Count == 0;

        foreach (var candidate in _cleanupCandidates.Take(maxDisplayedCandidates))
            _cleanupCandidateRows.AddChild(BuildCleanupCandidateRow(candidate));

        int hiddenSongs = LibraryVisibility.HiddenSongCount;
        int hiddenCharts = LibraryVisibility.HiddenChartCount;
        if (_cleanupHiddenStatus != null)
            _cleanupHiddenStatus.Text = Ui.T("library.cleanupHiddenCount", hiddenSongs, hiddenCharts);

        var songsByFolder = new Dictionary<string, SongSet>(StringComparer.OrdinalIgnoreCase);
        var chartsByPath = new Dictionary<string, (SongSet Song, ChartInfo Chart)>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in _cleanupSongs)
        {
            songsByFolder[song.FolderPath] = song;
            foreach (var chart in song.Charts)
                chartsByPath[chart.ChartPath] = (song, chart);
        }

        foreach (string folder in LibraryVisibility.HiddenSongPaths())
        {
            songsByFolder.TryGetValue(folder, out var song);
            string label = song?.DisplayName ?? folder;
            _cleanupHiddenRows.AddChild(BuildHiddenRow(label, Ui.T("library.cleanupUnhideSong"), () =>
            {
                LibraryVisibility.UnhideSong(folder);
                RebuildCleanupLists();
            }));
        }

        foreach (string path in LibraryVisibility.HiddenChartPaths())
        {
            chartsByPath.TryGetValue(path, out var pair);
            string label = pair.Chart != null
                ? $"{pair.Song.DisplayName}  ·  {pair.Chart.DiffTag}"
                : path;
            _cleanupHiddenRows.AddChild(BuildHiddenRow(label, Ui.T("library.cleanupUnhideChart"), () =>
            {
                LibraryVisibility.UnhideChart(path);
                RebuildCleanupLists();
            }));
        }
    }

    private Control BuildCleanupCandidateRow(ChartCleanupCandidate candidate)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
        row.AddThemeConstantOverride("separation", Ui.Px(8));

        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(Ui.MakeLabel($"{candidate.Song.DisplayName}  ·  {candidate.Chart.DiffTag}", 13, Ui.Text));
        text.AddChild(Ui.MakeMonoLabel(candidate.Reason, Ui.Fs(10), TextDim));
        row.AddChild(text);

        var hide = Ui.MakeGhostButton(Ui.T("library.cleanupHideOne"), () => HideCleanupCandidate(candidate), Ui.Fs(11));
        hide.CustomMinimumSize = new Vector2(70, 30);
        row.AddChild(hide);
        return row;
    }

    private Control BuildHiddenRow(string label, string buttonText, Action action)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34) };
        row.AddThemeConstantOverride("separation", Ui.Px(8));
        var text = Ui.MakeLabel(label, 12, TextDim);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(text);
        var button = Ui.MakeGhostButton(buttonText, action, Ui.Fs(10));
        button.CustomMinimumSize = new Vector2(70, 28);
        row.AddChild(button);
        return row;
    }

    private void HideCleanupCandidate(ChartCleanupCandidate candidate)
    {
        if (!LibraryVisibility.HideChart(candidate.Chart)) return;
        _cleanupCandidates.Remove(candidate);
        RebuildCleanupLists();
    }

    private void HideAllCleanupCandidates()
    {
        int count = LibraryVisibility.HideCharts(_cleanupCandidates.Select(c => c.Chart));
        _cleanupCandidates.Clear();
        RebuildCleanupLists();
        if (count > 0) Game.Instance?.Notify(Ui.T("library.cleanupDone", count), "success", 2.5);
    }

    private static void ClearChildren(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    private async void OnRescanPressed()
    {
        if (_rescanBusy) return;
        _rescanBusy = true;
        try
        {
            ChartLibrary.ClearFolderScanCache();
            await RefreshLibraryAfterChangeAsync(invalidate: true, updateStatus: true, showBusy: true);
        }
        finally
        {
            _rescanBusy = false;
        }
    }

    // ---------- lazer 数据导入 ----------

    private ConfirmationDialog MakeRealmDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("library.lazerRealmTitle"),
            OkButtonText = Ui.T("library.lazerImport"),
            CancelButtonText = Ui.T("folders.cancel"),
            Size = new Vector2I(640, 220),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(600, 120) };
        box.AddThemeConstantOverride("separation", 10);
        dialog.AddChild(box);

        var tip = Ui.MakeLabel("", 14, Ui.TextDim);
        tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tip);
        _realmTip = tip;

        var option = Ui.MakeOption(15);
        box.AddChild(option);
        _realmOption = option;

        dialog.Confirmed += () =>
        {
            int idx = _realmOption?.Selected ?? -1;
            if (idx >= 0 && idx < _pendingRealms.Count)
                StartLazerImport(_pendingRealms[idx]);
        };

        return dialog;
    }

    private void OnImportLazerPressed()
    {
        if (_busy) return;
        if (LazerImportJob.IsBusy)
        {
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
            return;
        }
        _lazerFolderPicker?.PopupCentered(new Vector2I(1100, 700));
    }

    private async void OnLazerFolderSelected(string path)
    {
        if (_busy) return;
        if (LazerImportJob.IsBusy)
        {
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
            return;
        }

        // 递归找 .realm 也可能碰到大目录 / 慢盘，放到后台。
        List<string> realms;
        try
        {
            realms = await Task.Run(() => LazerImporter.FindRealms(path));
        }
        catch (Exception e)
        {
            Game.Instance?.Notify(Ui.T("library.lazerNoRealm"), "error");
            GD.PushWarning($"lazer realm 扫描失败：{e.Message}");
            return;
        }

        if (!IsInstanceValid(this)) return;
        if (realms.Count == 0)
        {
            Game.Instance?.Notify(Ui.T("library.lazerNoRealm"), "error");
            return;
        }

        if (realms.Count == 1)
        {
            StartLazerImport(realms[0]);
            return;
        }

        _pendingRealms = realms;
        if (_realmOption != null)
        {
            _realmOption.Clear();
            foreach (var r in realms)
            {
                string rel;
                try { rel = Path.GetRelativePath(path, r); }
                catch { rel = r; }
                _realmOption.AddItem(rel);
            }
            _realmOption.Selected = 0;
        }
        if (_realmTip != null) _realmTip.Text = Ui.T("library.lazerChooseRealm", realms.Count);
        _realmDialog?.PopupCentered();
    }

    /// <summary>启动常驻后台任务；页面关掉也不会中断。</summary>
    private void StartLazerImport(string realmPath)
    {
        if (LazerImportJob.IsBusy)
        {
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
            return;
        }

        bool readCollections = _lazerCollectionsCheck?.ButtonPressed ?? true;
        if (!LazerImportJob.Start(realmPath, readCollections))
        {
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
            return;
        }

        _lines.Clear();
        _log.Text = "";
        _progress.Value = 0;
        _jobVersionSeen = -1;
        _jobRunSeen = -1;
        _jobLogCount = 0;
        SyncLazerJob();
    }

    /// <summary>把后台任务的状态同步到当前页面（离开期间完成的也会补上日志）。</summary>
    private void SyncLazerJob()
    {
        int version = LazerImportJob.Version;
        if (version == _jobVersionSeen) return;

        var state = LazerImportJob.Snapshot();
        if (state.RunId != _jobRunSeen)
        {
            _jobRunSeen = state.RunId;
            _jobLogCount = 0;
        }
        if (_jobLogCount > state.Lines.Length) _jobLogCount = 0;

        for (int i = _jobLogCount; i < state.Lines.Length; i++)
            AppendLog(state.Lines[i]);
        _jobLogCount = state.Lines.Length;

        if (state.Running)
        {
            _progress.Value = state.Progress;
            if (!string.IsNullOrWhiteSpace(state.Status)) _status.Text = state.Status;
        }
        else if (state.Summary != null)
        {
            var summary = state.Summary;
            _progress.Value = 1;
            _status.Text = summary.Errors.Count > 0
                ? Ui.T("library.doneWithErrors", summary.Songs, summary.Charts, summary.Errors.Count)
                : Ui.T("library.done", summary.Songs, summary.Charts);
            // 读取完成后目标目录已注册，刷新歌曲文件夹列表与统计（统计走后台扫描）
            RefreshFolderList();
            _ = RefreshOverviewStatsAsync();
        }
        else if (!string.IsNullOrWhiteSpace(state.Status))
        {
            _status.Text = state.Status;
        }

        _jobVersionSeen = version;
        UpdateActionButtons();
    }

    public override void _Ready()
    {
        base._Ready();
        GetWindow().FilesDropped += OnFilesDropped;
        SongFolders.Load();
        RefreshFolderList();
        SyncLazerJob();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        SyncLazerJob();
    }

    public override void _ExitTree()
    {
        GetWindow().FilesDropped -= OnFilesDropped;
        base._ExitTree();
    }

    private void OnPickPressed()
    {
        if (_busy) return;
        _dialog?.PopupCentered(new Vector2I(1100, 700));
    }

    private void OnFilesSelected(string[] paths) => ImportPaths(new Godot.Collections.Array<string>(paths));

    private void OnFilesDropped(string[] paths) => ImportDropped(paths);

    /// <summary>供 Game 转发拖放 / 外部触发的导入。</summary>
    public void ImportDropped(string[] paths) => ImportPaths(new Godot.Collections.Array<string>(paths));

    /// <summary>按扩展名分流：.osk 当皮肤，其余当谱面包。</summary>
    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".osz" or ".osk" or ".zip";
    }

    private async void ImportPaths(Godot.Collections.Array<string> paths)
    {
        if (_busy) return;

        var targets = new List<string>();
        foreach (var path in paths)
        {
            if (IsSupported(path) && File.Exists(path)) targets.Add(path);
        }

        if (targets.Count == 0)
        {
            AppendLog(Ui.T("library.noFiles"));
            _status.Text = Ui.T("library.noFiles");
            return;
        }

        _busy = true;
        UpdateActionButtons();
        _progress.Value = 0;
        _log.Text = "";
        _lines.Clear();

        int songs = 0;
        int charts = 0;
        int skins = 0;
        var errors = new List<string>();

        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            string name = Path.GetFileName(target);
            string ext = Path.GetExtension(target).ToLowerInvariant();

            _status.Text = Ui.T("library.progress", i + 1, targets.Count, name);
            AppendLog($"== {name}");

            if (ext == ".osk")
            {
                // 解压 / 复制皮肤可能很大，放后台线程，避免导入时界面卡住。
                var result = await Task.Run(() => SkinLibrary.ImportOsk(target));
                AppendLog(result.Message);

                if (result.Ok)
                {
                    skins++;
                    Game.Instance?.Notify(Ui.T("notify.skinImported"), "success");
                }
                else
                {
                    errors.Add(result.Message);
                    Game.Instance?.Notify(Ui.T("notify.skinFailed", result.Message), "error");
                }
            }
            else
            {
                var summary = await OszImporter.ImportWithSettingsAsync(target);

                songs += summary.Songs;
                charts += summary.Charts;
                foreach (var line in summary.ToMessage().Split('\n')) AppendLog(line);

                if (summary.Songs > 0)
                {
                    int noticeId = Game.Instance?.Notify(
                        Ui.T("notify.songImported", summary.Songs, summary.Charts), "success") ?? 0;
                    Game.Instance?.AttachImportNotification(noticeId, summary.Imported);
                }
                else
                    Game.Instance?.Notify(Ui.T("notify.songFailed", name), "error");

                errors.AddRange(summary.Errors);
            }

            _progress.Value = (i + 1) / (double)targets.Count;
        }

        _busy = false;
        UpdateActionButtons();

        _status.Text = errors.Count > 0
            ? Ui.T("library.doneWithErrors", songs, charts, errors.Count)
            : Ui.T("library.done", songs, charts);

        AppendLog("");
        AppendLog(Ui.T("library.allDone", songs, charts, skins));
        AppendLog(Ui.T("library.goSelect"));

        // 曲库变了：失效扫描缓存与选歌快照；统计与列表刷新全部后台完成。
        // 同时后台为新导入的谱面补难度 SQLite，任务完成会弹右上角通知。
        ChartLibrary.InvalidateCache();
        SongLibraryCache.Invalidate();
        _ = RefreshLibraryAfterChangeAsync(invalidate: false, updateStatus: false, showBusy: false);
        if (Settings.ImportAutoRefresh) ChartLibrary.NotifyImported();
        DifficultyPrefillService.ScheduleImportedWarmup();
    }

    // ---------- 歌曲文件夹系统 ----------

    private ConfirmationDialog _addDialog = null!;
    private Label _pendingPathLabel = null!;
    private OptionButton _typeOption = null!;
    private string _pendingPath = "";

    private ConfirmationDialog MakeTypeDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("folders.typeTitle"),
            OkButtonText = Ui.T("folders.addConfirm"),
            CancelButtonText = Ui.T("folders.cancel"),
            Size = new Vector2I(520, 200),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(480, 100) };
        box.AddThemeConstantOverride("separation", 10);
        dialog.AddChild(box);

        _pendingPathLabel = Ui.MakeLabel("", 14, Ui.TextDim);
        _pendingPathLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_pendingPathLabel);

        box.AddChild(Ui.MakeLabel(Ui.T("folders.typeLabel"), 15, Ui.Text));
        var option = Ui.MakeOption(15);
        // 目前只有 osu 是实现了的；其它作为占位显示
        option.AddItem(Ui.T("folders.typeOsu"));
        option.AddItem(Ui.T("folders.typeBms") + Ui.T("folders.unimplementedSuffix"));
        option.AddItem(Ui.T("folders.typeMalody") + Ui.T("folders.unimplementedSuffix"));
        option.AddItem(Ui.T("folders.typeQuaver") + Ui.T("folders.unimplementedSuffix"));
        option.Selected = 0;
        box.AddChild(option);
        _typeOption = option;

        dialog.Confirmed += () =>
        {
            // 类型下拉：0 = osu（已实现），1~3 = 未实现占位
            var type = (SongFolderType)_typeOption.Selected;
            if (!SongFolders.IsSupported(type))
            {
                Game.Instance?.Notify(Ui.T("folders.unimplemented"), "error");
                return;
            }

            if (SongFolders.Add(_pendingPath, type))
            {
                RefreshFolderList();
                Game.Instance?.Notify(Ui.T("folders.added", System.IO.Path.GetFileName(_pendingPath)), "success");
                _ = RefreshLibraryAfterChangeAsync(invalidate: true, updateStatus: true, showBusy: true);
                DifficultyPrefillService.ScheduleImportedWarmup();
            }
            else
            {
                Game.Instance?.Notify(Ui.T("folders.alreadyExists"), "error");
            }
        };

        return dialog;
    }

    private void OnAddFolderPressed()
    {
        if (_busy) return;

        // 用 Godot 文件夹选择器
        if (_folderPicker == null)
        {
            _folderPicker = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenDir,
                Access = FileDialog.AccessEnum.Filesystem,
                Title = Ui.T("folders.pickTitle"),
                UseNativeDialog = true,
            };
            AddChild(_folderPicker);
            _folderPicker.DirSelected += OnFolderPicked;
        }

        _folderPicker.PopupCentered(new Vector2I(1100, 700));
    }

    private FileDialog? _folderPicker;

    private void OnFolderPicked(string path)
    {
        if (!Directory.Exists(path))
        {
            Game.Instance?.Notify(Ui.T("folders.notFound", path), "error");
            return;
        }

        _pendingPath = System.IO.Path.GetFullPath(path);
        _pendingPathLabel.Text = _pendingPath;
        _addDialog.PopupCentered();
    }

    private void OnFolderToggled(SongFolder folder, bool enabled)
    {
        if (!SongFolders.SetEnabled(folder, enabled)) return;

        // 只重建「启用文件夹」的组合视图，保留各文件夹已有扫描结果 / lazer 解析缓存。
        // 这样取消勾选只是从选歌列表移除，不销毁缓存；重新勾选不必重读 realm。
        if (!ChartLibrary.InvalidateCombinedCacheOnly())
            ChartLibrary.InvalidateCache();
        SongLibraryCache.Invalidate();
        RefreshFolderList();

        if (enabled)
        {
            DifficultyPrefillService.ScheduleImportedWarmup();
            if (folder.Type == SongFolderType.Lazer)
                _ = RefreshLazerFolderAsync(folder);
            else
                _ = RefreshLibraryAfterChangeAsync(invalidate: false, updateStatus: true, showBusy: true);
        }
        else
        {
            _ = RefreshLibraryAfterChangeAsync(invalidate: false, updateStatus: true, showBusy: true);
        }
    }

    /// <summary>
    /// 重新勾选 lazer 文件夹时，若内存里还没有预热结果，从磁盘 catalog 恢复；
    /// 这一步放到后台，避免在曲库页主线程卡住。
    /// </summary>
    private async Task RefreshLazerFolderAsync(SongFolder folder)
    {
        int request = ++_refreshVersion;
        _status.Text = Ui.T("library.rescanning");
        try
        {
            await Task.Run(() => LazerLibrary.GetSongs(folder.Path));
            if (!IsInstanceValid(this) || request != _refreshVersion) return;

            ChartLibrary.InvalidateCombinedCacheOnly();
            SongLibraryCache.Invalidate();
            var songs = await ChartLibrary.ScanAsync();
            if (!IsInstanceValid(this) || request != _refreshVersion) return;
            RefreshLibraryStatusFromSongs(songs);
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer 曲库恢复失败 {folder.Path}: {e.Message}");
        }
    }

    private async void OnRemoveFolder(SongFolder folder)
    {
        if (folder.IsDefault || _folderBusy) return;
        _folderBusy = true;

        string name = System.IO.Path.GetFileName(folder.Path);
        int progressId = Game.Instance?.BeginProgress(Ui.T("folders.removing", name)) ?? -1;

        try
        {
            // 只移除注册表，不删磁盘文件；先更新行列表，再在后台重扫统计。
            if (!SongFolders.Remove(folder))
            {
                FinishProgress(progressId, Ui.T("folders.removeFailed", name), "error", 5.0);
                return;
            }

            RefreshFolderList();
            _status.Text = Ui.T("folders.removing", name);
            await RefreshLibraryAfterChangeAsync(invalidate: true, updateStatus: true, showBusy: false);

            // 移除本身已成功；即使统计刷新失败也不改报移除失败。
            FinishProgress(progressId, Ui.T("folders.removed", name), "success", 5.0);
        }
        catch (Exception e)
        {
            GD.PushWarning($"移除歌曲文件夹失败 {folder.Path}: {e.Message}");
            FinishProgress(progressId, Ui.T("folders.removeFailed", e.Message), "error", 5.0);
        }
        finally
        {
            _folderBusy = false;
        }
    }

    private static void FinishProgress(int id, string message, string kind, double life)
    {
        if (id >= 0) Game.Instance?.FinishProgress(id, message, kind, life);
        else Game.Instance?.Notify(message, kind, life);
    }

    private void RefreshFolderList()
    {
        if (_folderRows == null) return;

        foreach (var child in _folderRows.GetChildren())
        {
            _folderRows.RemoveChild(child);
            child.QueueFree();
        }

        foreach (var folder in SongFolders.Entries)
            _folderRows.AddChild(MakeFolderRow(folder));
    }

    /// <summary>一行歌曲文件夹：勾选开关 + 类型 + 名称/路径 + 移除（默认目录没有移除按钮）。</summary>
    private Control MakeFolderRow(SongFolder folder)
    {
        bool exists = folder.Type == SongFolderType.Lazer
            ? File.Exists(folder.Path)
            : Directory.Exists(folder.Path);
        bool missing = SongFolders.IsSupported(folder.Type) && !exists;
        bool unsupported = !SongFolders.IsSupported(folder.Type);

        var row = new PanelContainer { CustomMinimumSize = new Vector2(0, 48) };
        row.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(1, 1, 1, folder.Enabled ? 0.035f : 0.012f),
                new Color(0, 0, 0, 0), 0, 8, 10, 4));

        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        row.AddChild(box);

        var check = new SignalSwitch
        {
            ButtonPressed = folder.Enabled,
            Text = "",
            CustomMinimumSize = new Vector2(Ui.Px(48), Ui.Px(34)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = Ui.T("folders.checkHint"),
        };
        check.Toggled += pressed => OnFolderToggled(folder, pressed);
        box.AddChild(check);

        var typeChip = Ui.MakeChip(folder.TypeLabel, folder.Enabled ? Accent : TextDim, 12);
        typeChip.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        box.AddChild(typeChip);

        var textBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        textBox.AddThemeConstantOverride("separation", 1);
        textBox.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        box.AddChild(textBox);

        string title = folder.IsDefault
            ? Ui.T("folders.defaultTitle")
            : string.IsNullOrWhiteSpace(folder.Name) ? folder.Path : folder.Name;

        var titleLabel = Ui.MakeLabel(title, 15, folder.Enabled ? TextColor : TextDim);
        titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        textBox.AddChild(titleLabel);

        string subtitle = folder.IsDefault || !string.IsNullOrWhiteSpace(folder.Name) ? folder.Path : "";
        if (subtitle.Length > 0)
        {
            var pathLabel = Ui.MakeLabel(subtitle, 12, TextDim);
            pathLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pathLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            textBox.AddChild(pathLabel);
        }

        if (missing || unsupported)
        {
            var status = Ui.MakeChip(unsupported ? Ui.T("folders.unimplementedSuffix").Trim()
                : Ui.T("folders.missing"), Ui.Danger, 11);
            status.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            box.AddChild(status);
        }

        if (SongFolders.IsSupported(folder.Type) && exists)
        {
            var recalc = MakeFolderActionButton(Ui.T("folders.recalcDifficulty"), () => RecalcDifficulty(folder));
            recalc.TooltipText = Ui.T("folders.recalcDifficultyNote",
                ChartDifficulty.DatabasePathFor(folder.Path));
            box.AddChild(recalc);
        }

        if (folder.Type == SongFolderType.Lazer)
        {
            box.AddChild(MakeFolderActionButton(Ui.T("folders.reimportSongs"), () => ReimportLazerFolder(folder, false)));
            box.AddChild(MakeFolderActionButton(Ui.T("folders.reimportCollections"), () => ReimportLazerFolder(folder, true)));
        }

        if (folder.IsDefault)
        {
            var badge = Ui.MakeChip(Ui.T("folders.defaultBadge"), Ui.AccentDim, 11);
            badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            box.AddChild(badge);
        }
        else
        {
            var remove = new Button
            {
                Text = Ui.T("folders.removeOne"),
                Flat = true,
                CustomMinimumSize = new Vector2(Ui.Px(72), Ui.Px(36)),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            Ui.ApplyGhostButtonStyle(remove);
            remove.AddThemeFontSizeOverride("font_size", Ui.Fs(14));
            remove.AddThemeColorOverride("font_hover_color", Ui.Danger);
            remove.Pressed += () => OnRemoveFolder(folder);
            box.AddChild(remove);
        }

        return row;
    }

    private static Button MakeFolderActionButton(string text, Action pressed)
    {
        var button = new Button
        {
            Text = text,
            Flat = true,
            CustomMinimumSize = new Vector2(Ui.Px(112), Ui.Px(36)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        Ui.ApplyGhostButtonStyle(button);
        button.AddThemeFontSizeOverride("font_size", Ui.Fs(13));
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.Pressed += pressed;
        return button;
    }

    /// <summary>重算某个歌曲文件夹自己的难度 SQLite（后台 + 通知）。</summary>
    private async void RecalcDifficulty(SongFolder folder)
    {
        try
        {
            var songs = await ChartLibrary.ScanAsync();
            if (!IsInstanceValid(this)) return;
            if (!DifficultyPrefillService.RecalculateFolder(folder, songs))
                Game.Instance?.Notify(Ui.T("folders.diffAlreadyRunning"), "info", 2.5);
        }
        catch (Exception e)
        {
            Game.Instance?.Notify(Ui.T("notify.diffFailed", e.Message), "error", 5.0);
        }
    }

    private void ReimportLazerFolder(SongFolder folder, bool collectionsOnly)
    {
        if (LazerImportJob.IsBusy)
        {
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
            return;
        }

        bool ok = collectionsOnly
            ? LazerImportJob.StartCollections(folder.Path)
            : LazerImportJob.Start(folder.Path, readCollections: false);

        if (!ok && !collectionsOnly)
            Game.Instance?.Notify(Ui.T("notify.importBusy"), "info");
    }

    private void UpdateActionButtons()
    {
        if (_pickButton == null || _lazerButton == null) return;
        _pickButton.Disabled = _busy;
        _lazerButton.Disabled = _busy || LazerImportJob.IsBusy;
    }

    /// <summary>
    /// 曲库变化后的统一刷新：失效缓存 → 后台扫描 → 回主线程更新状态与统计。
    /// 扫描期间界面保持可操作，重复操作以最后一次为准。
    /// </summary>
    private async Task<bool> RefreshLibraryAfterChangeAsync(bool invalidate, bool updateStatus, bool showBusy)
    {
        int request = ++_refreshVersion;
        if (invalidate)
        {
            ChartLibrary.InvalidateCache();
            SongLibraryCache.Invalidate();
        }
        if (showBusy && _status != null)
            _status.Text = Ui.T("library.rescanning");

        try
        {
            var songs = await ChartLibrary.ScanAsync();
            if (!IsInstanceValid(this) || request != _refreshVersion) return false;

            if (updateStatus) RefreshLibraryStatusFromSongs(songs);
            else _ = RefreshOverviewStatsAsync(songs);
            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"后台刷新曲库失败：{e.Message}");
            if (IsInstanceValid(this) && request == _refreshVersion && _status != null)
                _status.Text = Ui.T("select.libraryLoadFailed", e.Message);
            return false;
        }
    }

    private void RefreshLibraryStatusFromSongs(List<SongSet> songs)
    {
        int charts = 0;
        foreach (var s in songs) charts += s.Charts.Count;
        _status.Text = Ui.T("library.library", songs.Count, charts);
        _ = RefreshOverviewStatsAsync(songs);
    }

    private void AppendLog(string line)
    {
        _lines.Add(line);
        if (_lines.Count > 500) _lines.RemoveRange(0, _lines.Count - 500);
        _log.Text = string.Join("\n", _lines);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || _busy) return;
        if (key.Keycode == Key.Escape)
        {
            Game.Instance?.GoBack();
            AcceptEvent();
        }
    }
}
