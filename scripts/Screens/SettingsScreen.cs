using Godot;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 设置界面。左上角返回，返回目标由打开它的界面决定。
/// 左侧导航切换分区（显示 / 游玩 / 快捷键），右侧是内容。
/// 分区切换用重建实现，代码简单且不会漏刷新。
/// </summary>
public sealed partial class SettingsScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    private enum Section
    {
        Display,
        Audio,
        Gameplay,
        Difficulty,
        Interface,
        Keys,
        Lanes,
        Library,
    }

    /// <summary>点返回时执行的动作，由打开设置的界面提供。</summary>
    public Action? OnBack { get; set; }

    private Section _section = Section.Display;
    private string _initialQuery = "";

    private VBoxContainer _content = null!;
    private ScrollContainer _scroll = null!;
    private readonly Dictionary<Section, Button> _navButtons = new();
    private Label _statusLabel = null!;

    private double _statusTimer;
    private HitSfx? _hitSoundPreview;

    // 设置搜索
    private LineEdit _searchEdit = null!;
    private bool _suppressSearch;
    private bool _searchPending;
    private string _pendingQuery = "";
    private double _searchTimer;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin(46, 22);
        AddChild(margin);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", Ui.Px(11));
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("settings.title"), OnBackPressed, out var trailing,
            "HELLOVSRG / CONFIGURATION", 30);
        column.AddChild(header);

        _statusLabel = Ui.MakeMonoLabel("", Ui.Fs(11), Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_statusLabel);

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", Ui.Px(12));
        column.AddChild(body);

        var navCard = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 16, 0);
        navCard.CustomMinimumSize = new Vector2(Ui.Px(238), 0);
        navCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(navCard);

        var nav = new VBoxContainer();
        nav.AddThemeConstantOverride("separation", Ui.Px(4));
        navCard.AddChild(nav);
        nav.AddChild(Ui.MakeKicker("SECTIONS / CONFIG"));
        nav.AddChild(Ui.MakeDisplayLabel(Ui.T("settings.navTitle"), Ui.Fs(20), Colors.White));
        nav.AddChild(Ui.MakeDivider());
        nav.AddChild(Ui.Spacer(Ui.Px(2)));

        AddNav(nav, Section.Display, "settings.display", "01");
        AddNav(nav, Section.Audio, "settings.audio", "02");
        AddNav(nav, Section.Gameplay, "settings.gameplay", "03");
        AddNav(nav, Section.Difficulty, "settings.difficulty", "04");
        AddNav(nav, Section.Interface, "settings.interface", "05");
        AddNav(nav, Section.Keys, "settings.keys", "06");
        AddNav(nav, Section.Lanes, "settings.lanes", "07");
        AddNav(nav, Section.Library, "settings.library", "08");

        nav.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var rightSide = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        rightSide.AddThemeConstantOverride("separation", Ui.Px(8));
        body.AddChild(rightSide);

        var searchCard = Ui.MakePanel(new Color("0d0b08"), 10);
        rightSide.AddChild(searchCard);
        var searchRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(38)) };
        searchRow.AddThemeConstantOverride("separation", Ui.Px(9));
        searchCard.AddChild(searchRow);

        var searchLabel = Ui.MakeMonoLabel(Ui.T("settings.searchLabel"), Ui.Fs(10), TextDim);
        searchLabel.VerticalAlignment = VerticalAlignment.Center;
        searchRow.AddChild(searchLabel);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Ui.T("settings.searchPlaceholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, Ui.Px(34)),
        };
        _searchEdit.TextChanged += OnSettingsSearchChanged;
        searchRow.AddChild(_searchEdit);

        _content = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _content.AddThemeConstantOverride("separation", Ui.Px(14));

        // 内容过长时可滚动（右侧显示滚动条，支持鼠标滚轮 / 拖动条）
        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        _scroll.AddChild(_content);
        rightSide.AddChild(_scroll);

        ShowSection(_section);
        if (_initialQuery.Length > 0)
        {
            _suppressSearch = true;
            _searchEdit.Text = _initialQuery;
            _suppressSearch = false;
            _pendingQuery = _initialQuery;
            ShowSearchResults(_initialQuery);
        }
    }

    internal SettingsScreen CreateRefresh()
    {
        return new SettingsScreen
        {
            OnBack = OnBack,
            _section = _section,
            _initialQuery = _searchEdit?.Text ?? _pendingQuery,
        };
    }

    private void AddNav(VBoxContainer nav, Section section, string labelKey, string index)
    {
        var button = Ui.MakeGhostButton($"{index}   {Ui.T(labelKey)}", () => ShowSection(section), Ui.Fs(13));
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.Alignment = HorizontalAlignment.Left;
        button.CustomMinimumSize = new Vector2(0, Ui.Px(36));
        button.AddThemeColorOverride("font_color", Ui.TextDim);
        nav.AddChild(button);
        _navButtons[section] = button;
    }

    private void ShowSection(Section section)
    {
        _section = section;

        // 切分区时清掉搜索框（避免搜索状态残留）
        if (_searchEdit != null && _searchEdit.Text.Length > 0)
        {
            _suppressSearch = true;
            _searchEdit.Text = "";
            _suppressSearch = false;
        }
        _searchPending = false;

        // 当前分区用主色「高亮 + 左侧竖线」表示，其余保持普通样式（不再统统禁用导致看不出哪个选中）
        foreach (var pair in _navButtons)
        {
            var b = pair.Value;
            bool active = pair.Key == section;
            b.Disabled = active;
            if (active)
            {
                b.AddThemeStyleboxOverride("disabled",
                    Ui.Style(0, Ui.Accent with { A = 0.14f }, Ui.Accent, 1, 0, Ui.Px(12), Ui.Px(9)));
                b.AddThemeColorOverride("font_disabled_color", Ui.Accent);
            }
        }

        ClearContent();

        switch (section)
        {
            case Section.Display:
                _content.AddChild(MakeDisplayPanel());
                _content.AddChild(MakeLanguagePanel());
                break;
            case Section.Audio:
                _content.AddChild(MakeAudioPanel());
                break;
            case Section.Gameplay:
                _content.AddChild(MakeGameplayPanel());
                break;
            case Section.Difficulty:
                _content.AddChild(MakeDifficultyPanel());
                break;
            case Section.Interface:
                _content.AddChild(MakeInterfacePanel());
                break;
            case Section.Keys:
                _content.AddChild(MakeKeysPanel());
                break;
            case Section.Lanes:
                _content.AddChild(MakeLanesPanel());
                break;
            case Section.Library:
                _content.AddChild(MakeLibraryPanel());
                break;
        }

        // 切换分区后回到顶部，避免沿用上一分区的滚动位置
        CallDeferred(nameof(ResetScroll));
    }

    private void ResetScroll() => _scroll?.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, 0);

    // ---------- 设置搜索 ----------

    private void ClearContent()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void OnSettingsSearchChanged(string text)
    {
        if (_suppressSearch) return;
        _pendingQuery = text;
        _searchPending = true;
        _searchTimer = 0.12;
    }

    private void ApplySearch(string query)
    {
        if (query.Trim().Length == 0)
        {
            ShowSection(_section);
            return;
        }
        ShowSearchResults(query);
    }

    private void ShowSearchResults(string query)
    {
        ClearContent();

        var tokens = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool any = false;

        foreach (var (titleKey, build) in SectionPanels())
        {
            PanelContainer panel;
            try { panel = build(); }
            catch { continue; }

            if (panel.GetChildCount() == 0) { panel.QueueFree(); continue; }
            var box = panel.GetChild(0) as VBoxContainer;
            if (box == null) { panel.QueueFree(); continue; }

            // 分区标题/关键词命中 → 整段显示（例如搜 keybind 会显示整个按键绑定分区）
            bool sectionHit = Matches(Ui.T(titleKey), tokens);
            if (sectionHit)
            {
                any = true;
                _content.AddChild(panel);
                _content.AddChild(Ui.Spacer(6));
                continue;
            }

            bool sectionMatch = false;
            foreach (var child in box.GetChildren())
            {
                if (child is not Control c) continue;
                string? label = RowLabel(c);
                bool match = label != null && Matches(label, tokens);
                c.Visible = match;
                if (match) sectionMatch = true;
            }

            if (sectionMatch)
            {
                any = true;
                _content.AddChild(Ui.MakeSectionTitle(Ui.T(titleKey), 18));
                _content.AddChild(panel);
                _content.AddChild(Ui.Spacer(6));
            }
            else
            {
                panel.QueueFree();
            }
        }

        if (!any)
            _content.AddChild(Ui.MakeLabel(Ui.T("settings.searchNoResults"), 18, TextDim));

        CallDeferred(nameof(ResetScroll));
    }

    /// <summary>取一个设置行的可搜索标题：复选框取 Text，普通行取第一个 Label。</summary>
    private static string? RowLabel(Control c)
    {
        if (c is CheckBox cb) return string.IsNullOrEmpty(cb.Text) ? null : cb.Text;
        if (c is HBoxContainer h && h.GetChildCount() > 0 && h.GetChild(0) is Label l && !string.IsNullOrEmpty(l.Text))
            return l.Text;
        return null;
    }

    /// <summary>标题（当前语言）或任意语言原文或关键词命中所有搜索词即算匹配。</summary>
    private static bool Matches(string label, string[] tokens)
    {
        var sb = new System.Text.StringBuilder(label);
        string? key = Loc.KeyForLabel(label);
        if (key != null)
        {
            sb.Append(' ').Append(Loc.ZhOf(key)).Append(' ').Append(Loc.EnOf(key));
            if (SearchKeywords.TryGetValue(key, out var kw))
                sb.Append(' ').Append(string.Join(" ", kw));
        }
        string hay = sb.ToString().ToLowerInvariant();
        foreach (var t in tokens)
            if (!hay.Contains(t, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>搜索时遍历的所有设置面板（与分区对应）。</summary>
    private IEnumerable<(string TitleKey, Func<PanelContainer> Build)> SectionPanels()
    {
        yield return ("settings.display", MakeDisplayPanel);
        yield return ("settings.language", MakeLanguagePanel);
        yield return ("settings.audio", MakeAudioPanel);
        yield return ("settings.gameplay", MakeGameplayPanel);
        yield return ("settings.difficulty", MakeDifficultyPanel);
        yield return ("settings.interface", MakeInterfacePanel);
        yield return ("settings.keysTitle", MakeKeysPanel);
        yield return ("settings.lanesTitle", MakeLanesPanel);
        yield return ("settings.library", MakeLibraryPanel);
    }

    /// <summary>设置项关键词表：让「keybind / keybinding / 快捷键」等任意语言都能搜到对应组件。</summary>
    private static readonly Dictionary<string, string[]> SearchKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["settings.keysTitle"] = new[] { "keybinding", "keybind", "key", "keys", "hotkey", "shortcut", "bind", "按键", "绑定", "快捷键", "键位" },
        ["settings.lanesTitle"] = new[] { "keybinding", "keybind", "lane", "lanes", "keys", "keycount", "按键", "键位", "轨道", "键数" },
        ["settings.lanesMode"] = new[] { "keybinding", "keybind", "keycount", "keys", "按键", "键数", "键位" },
        ["settings.keys"] = new[] { "keybinding", "keybind", "key", "hotkey", "按键", "绑定", "快捷键" },
        ["settings.scroll"] = new[] { "scroll", "speed", "scrollspeed", "note", "落速", "滚动", "速度", "音符" },
        ["settings.retryDelay"] = new[] { "retry", "delay", "hold", "重试", "延迟", "按住" },
        ["settings.preRoll"] = new[] { "preroll", "leadin", "lead", "intro", "empty", "前摇", "空段", "空段落", "准备" },
        ["settings.globalOffset"] = new[] { "offset", "latency", "delay", "偏移", "延迟", "校准" },
        ["settings.offsetTarget"] = new[] { "offset", "latency", "偏移", "延迟" },
        ["settings.volumeMaster"] = new[] { "volume", "audio", "sound", "master", "音量", "声音" },
        ["settings.volumeMusic"] = new[] { "volume", "music", "audio", "sound", "音量", "音乐" },
        ["settings.volumeSfx"] = new[] { "volume", "sfx", "effect", "audio", "音量", "音效" },
        ["settings.volumeHit"] = new[] { "volume", "hitsound", "hit", "audio", "打击音", "音量" },
        ["settings.hitSoundSource"] = new[] { "hitsound", "hit sound", "sound", "audio", "打击音", "音效" },
        ["settings.musicFocusDuck"] = new[] { "volume", "music", "focus", "unfocused", "background", "duck", "audio", "音量", "音乐", "失焦", "后台", "切出", "衰减" },
        ["settings.musicFade"] = new[] { "music", "fade", "crossfade", "audio", "transition", "音乐", "淡入", "淡出", "淡入淡出", "交叉淡化", "切歌" },
        ["settings.musicFadeDuration"] = new[] { "music", "fade", "duration", "time", "ms", "音乐", "淡入", "淡出", "时长", "毫秒" },
        ["settings.language"] = new[] { "language", "locale", "english", "chinese", "语言", "中文", "英文" },
        ["settings.themeColor"] = new[] { "theme", "color", "accent", "colour", "主题", "颜色", "配色" },
        ["settings.uiScale"] = new[] { "scale", "ui", "zoom", "缩放", "界面" },
        ["settings.resolution"] = new[] { "resolution", "render", "size", "分辨率", "渲染" },
        ["settings.frameRate"] = new[] { "fps", "frame", "rate", "vsync", "帧率", "垂直同步" },
        ["settings.performanceMode"] = new[] { "performance", "priority", "gpu", "stutter", "frame", "性能", "优先", "优先级", "卡顿", "帧", "显卡" },
        ["settings.lowPerformanceMode"] = new[] { "performance", "low performance", "low end", "effects", "slow", "低性能", "低配", "性能", "特效", "卡顿" },
        ["settings.uiControlAnimations"] = new[] { "ui", "control", "animation", "checkbox", "combobox", "button", "控件", "动画", "开关", "下拉", "按钮" },
        ["settings.loggingSection"] = new[] { "log", "logging", "日志", "排错" },
        ["settings.logEnabled"] = new[] { "log", "logging", "log file", "日志", "日志输出", "排错" },
        ["settings.screenTransitions"] = new[] { "transition", "transitions", "screen", "animation", "切换", "转场", "动画" },
        ["settings.screenTransitionStyle"] = new[] { "transition", "style", "fade", "wipe", "scanline", "转场", "样式", "淡入", "扫描线" },
        ["settings.overlayAnimationSection"] = new[] { "overlay", "popup", "dialog", "animation", "fade", "shatter", "shard", "弹层", "弹窗", "覆盖层", "动画", "淡入淡出", "碎片", "碎裂" },
        ["settings.overlayAnimationOpen"] = new[] { "overlay", "popup", "open", "animation", "弹层", "打开", "动画" },
        ["settings.overlayAnimationClose"] = new[] { "overlay", "popup", "close", "animation", "shatter", "shard", "弹层", "关闭", "动画", "碎片", "碎裂" },
        ["settings.difficulty"] = new[] { "difficulty", "star", "sunny", "osu", "sr", "rating", "难度", "星级" },
        ["settings.diffFilterMetric"] = new[] { "difficulty", "filter", "range", "sunny", "osu", "难度", "筛选", "区间", "太阳", "月亮" },
        ["settings.sunnyParamsSection"] = new[] { "sunny", "star", "difficulty", "难度", "星级" },
        ["settings.diffOdSource"] = new[] { "od", "difficulty", "overall", "recalc", "realtime", "难度", "实时" },
        ["settings.judgePopup"] = new[] { "judge", "popup", "判定" },
        ["settings.pacemaker"] = new[] { "pacemaker", "pace", "差值" },
        ["settings.slant"] = new[] { "slant", "tilt", "3d", "倾斜", "斜轨" },
        ["settings.kpsDisplay"] = new[] { "kps", "keys per second", "按键速度" },
        ["settings.kpsHoverWindow"] = new[] { "kps", "hover", "tooltip", "curve", "graph", "密度", "悬浮", "曲线" },
        ["settings.searchDelayEnabled"] = new[] { "search", "delay", "搜索", "延迟" },
        ["settings.rememberSongSelectFilters"] = new[] { "search", "filter", "remember", "persist", "搜索", "筛选", "记住", "持久化" },
        ["settings.listRowHeight"] = new[] { "row", "height", "list", "行高", "列表" },
        ["settings.modPanelShowAll"] = new[] { "mod", "panel", "mod面板" },
        ["settings.oszTarget"] = new[] { "import", "osz", "target", "导入", "曲库" },
        ["settings.libraryCacheMode"] = new[] { "cache", "library", "scan", "memory", "disk", "缓存", "曲库", "扫描" },
        ["colors.openEditor"] = new[] { "color", "lane", "轨道", "颜色" },
        ["settings.restSkipThreshold"] = new[] { "skip", "rest", "跳段", "休息" },
        ["settings.skipLead"] = new[] { "skip", "lead", "跳段", "提前量" },
        ["settings.playEndLabel"] = new[] { "playback", "loop", "shuffle", "播放" },
        ["settings.songSelectAsPlayer"] = new[] { "song select", "player", "playback", "preview", "选歌", "听歌", "播放", "预览" },
        ["settings.analysisSection"] = new[] { "analysis", "radar", "skill", "分析", "雷达", "技巧" },
        ["settings.showAnalysis"] = new[] { "analysis", "radar", "analyze", "分析", "雷达" },
        ["settings.showPp"] = new[] { "pp", "performance", "⚡", "表现分" },
        ["settings.radarMax"] = new[] { "analysis", "radar", "scale", "max", "分析", "雷达", "上限" },
    };



    private PanelContainer MakeDisplayPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.display"));

        // 窗口模式
        var mode = Ui.MakeOption();
        Ui.FillOption(mode, Ui.T("settings.windowed"), Ui.T("settings.fullscreen"));
        mode.Selected = Settings.Fullscreen ? 1 : 0;
        mode.ItemSelected += index =>
        {
            Settings.SetFullscreen(index == 1);
            ShowSection(_section);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.windowMode"), mode));

        // 分辨率
        var resolution = Ui.MakeOption();
        var labels = new List<string>();
        foreach (var res in Settings.Resolutions) labels.Add($"{res.X} × {res.Y}");
        Ui.FillOption(resolution, labels.ToArray());
        int current = Array.IndexOf(Settings.Resolutions, Settings.Resolution);
        if (current < 0) current = Math.Max(0, Array.IndexOf(Settings.Resolutions, new Vector2I(1600, 900)));
        resolution.Selected = current;
        resolution.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, Settings.Resolutions.Length - 1);
            Settings.SetResolution(Settings.Resolutions[i]);
            ShowSection(_section);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.resolution"), resolution));

        var note = Ui.MakeLabel(ResolutionNoteText(), 15, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(note);

        box.AddChild(Ui.Spacer(6));

        // 帧率模式：垂直同步 / 无限制 / 限制
        var frameMode = Ui.MakeOption();
        Ui.FillOption(frameMode,
            Ui.T("settings.frameVsync"),
            Ui.T("settings.frameUnlimited"),
            Ui.T("settings.frameLimited"));
        frameMode.Selected = (int)Settings.FrameRateMode;
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.frameRate"), frameMode));

        // 「限制」时在下方展开具体帧率
        var limitRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        limitRow.AddThemeConstantOverride("separation", 20);
        limitRow.Visible = Settings.FrameRateMode == Settings.FrameMode.Limited;

        var limitLabel = Ui.MakeLabel(Ui.T("settings.frameLimit"), 19, Ui.Text);
        limitLabel.CustomMinimumSize = new Vector2(200, 0);
        limitLabel.VerticalAlignment = VerticalAlignment.Center;
        limitRow.AddChild(limitLabel);

        var limitOption = Ui.MakeOption();
        var fpsLabels = new List<string>();
        foreach (int fps in Settings.FrameLimits) fpsLabels.Add($"{fps} FPS");
        Ui.FillOption(limitOption, fpsLabels.ToArray());
        int limitIndex = Array.IndexOf(Settings.FrameLimits, Settings.FrameLimit);
        limitOption.Selected = limitIndex >= 0 ? limitIndex : 0;
        limitOption.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, Settings.FrameLimits.Length - 1);
            Settings.SetFrameLimit(Settings.FrameLimits[i]);
        };
        limitRow.AddChild(limitOption);
        limitRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(limitRow);

        frameMode.ItemSelected += index =>
        {
            Settings.SetFrameMode((Settings.FrameMode)index);
            if (GodotObject.IsInstanceValid(limitRow))
                limitRow.Visible = Settings.FrameRateMode == Settings.FrameMode.Limited;
        };

        var frameNote = Ui.MakeLabel(Ui.T("settings.frameNote"), 15, TextDim);
        frameNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(frameNote);

        // 一键匹配显示器刷新率：无限制会把帧率飙到上千，反而容易因为 GPU 满载产生微抖动
        var matchRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 48) };
        matchRow.AddThemeConstantOverride("separation", 14);

        var matchButton = Ui.MakeButton(
            Ui.T("settings.matchRefresh", Settings.ScreenRefreshRate()),
            () =>
            {
                Settings.MatchScreenRefreshRate();
                ShowSection(_section);
            }, 16);
        matchButton.CustomMinimumSize = new Vector2(0, 44);
        matchRow.AddChild(matchButton);

        var matchNote = Ui.MakeLabel(Ui.T("settings.matchRefreshNote"), 15, TextDim);
        matchNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        matchNote.VerticalAlignment = VerticalAlignment.Center;
        matchNote.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        matchRow.AddChild(matchNote);
        box.AddChild(matchRow);

        box.AddChild(Ui.Spacer(6));
        var performanceToggle = new SignalSwitch
        {
            Text = Ui.T("settings.performanceMode"),
            ButtonPressed = Settings.PerformanceMode,
        };
        performanceToggle.Toggled += Settings.SetPerformanceMode;
        box.AddChild(performanceToggle);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.performanceModeNote"), 13, TextDim, true));

        return panel;
    }

    /// <summary>把「设定值 / 实际渲染尺寸」讲清楚，免得又以为没生效。</summary>
    private static string ResolutionNoteText()
    {
        var applied = Settings.AppliedResolution;
        var screen = Settings.ScreenUsableSize();
        string appliedText = $"{applied.X} × {applied.Y}";

        if (Settings.Fullscreen)
        {
            bool low = applied.X * applied.Y < screen.X * screen.Y;
            return Ui.T(low ? "settings.noteFullscreenLow" : "settings.noteFullscreen",
                appliedText, $"{screen.X} × {screen.Y}");
        }

        var window = Settings.WindowedSize();
        if (window != Settings.Resolution)
        {
            return Ui.T("settings.noteClamped",
                $"{Settings.Resolution.X} × {Settings.Resolution.Y}", $"{window.X} × {window.Y}");
        }

        return Ui.T("settings.noteWindowed", appliedText);
    }

    private PanelContainer MakeLanguagePanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.language"));

        var language = Ui.MakeOption();
        Ui.FillOption(language, Ui.T("settings.langZh"), Ui.T("settings.langEn"));
        language.Selected = Settings.Language == Loc.En ? 1 : 0;
        language.ItemSelected += index =>
        {
            string target = index == 1 ? Loc.En : Loc.ZhCn;
            if (target == Settings.Language) return;

            Settings.SetLanguage(target);

            // 文案全变了，重开当前这一屏让所有标签刷新
            Game.Instance?.ShowSettings(OnBack);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.language"), language));

        return panel;
    }

    // ---------- 音频 ----------

    private PanelContainer MakeAudioPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.audio"));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.audioNote"), 15, TextDim));
        box.AddChild(Ui.Spacer(6));

        box.AddChild(MakeVolumeRow("settings.volumeMaster",
            Settings.VolumeMaster, Settings.SetVolumeMaster, 0.2, null));

        box.AddChild(MakeVolumeRow("settings.volumeMusic",
            Settings.VolumeMusic, Settings.SetVolumeMusic, 0.35, null));

        box.AddChild(MakeVolumeRow("settings.volumeSfx",
            Settings.VolumeSfx, Settings.SetVolumeSfx, 0.85, UiSounds.Click));

        box.AddChild(MakeVolumeRow("settings.volumeHit",
            Settings.VolumeHitSound, Settings.SetVolumeHitSound, 0.0, PlayHitSoundPreview));

        var hitSoundSourceOption = Ui.MakeOption(18);
        var hitSoundSourceLabels = new List<string>();
        foreach (var source in HitSoundLibrary.AllSources)
            hitSoundSourceLabels.Add(Ui.T(HitSoundLibrary.DisplayKey(source)));
        Ui.FillOption(hitSoundSourceOption, hitSoundSourceLabels.ToArray());
        hitSoundSourceOption.Selected = Math.Max(0, Array.IndexOf(HitSoundLibrary.AllSources, Settings.HitSoundSource));
        hitSoundSourceOption.ItemSelected += index =>
        {
            if (index >= 0 && index < HitSoundLibrary.AllSources.Length)
                Settings.SetHitSoundSource(HitSoundLibrary.AllSources[index]);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.hitSoundSource"), hitSoundSourceOption));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.hitSoundSourceNote"), 15, TextDim, true));

        box.AddChild(MakeVolumeRow("settings.musicFocusDuck",
            Settings.MusicFocusDuck, Settings.SetMusicFocusDuck, 1.0, null));

        var focusNote = Ui.MakeLabel(Ui.T("settings.musicFocusDuckNote"), 15, TextDim);
        focusNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(focusNote);

        box.AddChild(Ui.Spacer(10));
        box.AddChild(Ui.MakeDivider());

        var fadeToggle = new SignalSwitch
        {
            Text = Ui.T("settings.musicFade"),
            ButtonPressed = Settings.MusicFadeEnabled,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        box.AddChild(fadeToggle);

        var fadeNote = Ui.MakeLabel(Ui.T("settings.musicFadeNote"), 15, TextDim);
        fadeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(fadeNote);

        var fadeBar = new ValueSlider
        {
            MinValue = Settings.MinMusicFadeMs,
            MaxValue = Settings.MaxMusicFadeMs,
            Step = Settings.MusicFadeStepMs,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Disabled = !Settings.MusicFadeEnabled,
        };
        fadeBar.SetValueSilent(Settings.MusicFadeMs);
        fadeBar.WithDefault(800);

        var fadeValue = Ui.MakeLabel($"{Settings.MusicFadeMs:0} ms", 19, Accent);
        fadeValue.CustomMinimumSize = new Vector2(110, 0);
        fadeValue.VerticalAlignment = VerticalAlignment.Center;
        fadeValue.HorizontalAlignment = HorizontalAlignment.Right;
        fadeBar.ValueChanged += value =>
        {
            Settings.SetMusicFadeMs(value);
            fadeBar.SetValueSilent(Settings.MusicFadeMs);
            fadeValue.Text = $"{Settings.MusicFadeMs:0} ms";
        };

        box.AddChild(MakeSliderRow(Ui.T("settings.musicFadeDuration"), fadeBar, fadeValue));

        var fadeDurationNote = Ui.MakeLabel(Ui.T("settings.musicFadeDurationNote"), 15, TextDim);
        fadeDurationNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(fadeDurationNote);

        fadeToggle.Toggled += on =>
        {
            Settings.SetMusicFadeEnabled(on);
            fadeBar.Disabled = !on;
            var alpha = new Color(1f, 1f, 1f, on ? 1f : 0.55f);
            fadeDurationNote.Modulate = alpha;
            fadeValue.Modulate = alpha;
        };
        var initialAlpha = new Color(1f, 1f, 1f, Settings.MusicFadeEnabled ? 1f : 0.55f);
        fadeDurationNote.Modulate = initialAlpha;
        fadeValue.Modulate = initialAlpha;

        return panel;
    }

    /// <summary>一行音量：标题 + 滑条 + 百分比 + 试听按钮。</summary>
    private static HBoxContainer MakeVolumeRow(string titleKey, float initial,
        Action<float> setter, double defaultVal, Action? preview)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(Ui.T(titleKey), 19, Ui.Text);
        label.CustomMinimumSize = new Vector2(200, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.01,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(initial);
        slider.WithDefault(defaultVal);
        row.AddChild(slider);

        var value = Ui.MakeLabel($"{initial * 100:0}%", 17, Ui.Accent);
        value.CustomMinimumSize = new Vector2(80, 0);
        value.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(value);

        slider.ValueChanged += v =>
        {
            setter((float)v);
            value.Text = $"{(float)v * 100:0}%";
        };

        if (preview != null)
        {
            var button = Ui.MakeButton(Ui.T("settings.preview"), preview, 15);
            button.CustomMinimumSize = new Vector2(0, 40);
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            // 试听按钮自己发声（例如打击音试听），不让 AttachToButtons 再叠一层通用点击音。
            UiSounds.MarkCustomSound(button);
            row.AddChild(button);
        }

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    /// <summary>「打击音」试听：与游玩同款打击音，走 HitSound 总线，随「打击音」音量变化。</summary>
    private void PlayHitSoundPreview()
    {
        _hitSoundPreview ??= new HitSfx(this, 3);
        _hitSoundPreview.LoadPreview(Settings.HitSoundSource, Settings.ResolveSkin());
        _hitSoundPreview.Play(1f);
    }

    // ---------- 游玩 ----------
    private PanelContainer MakeGameplayPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.gameplay"));

        // 滚动速度：滑条 + ±1 微调 + 数值
        var scrollBar = new ValueSlider
        {
            MinValue = Settings.MinScrollMs,
            MaxValue = Settings.MaxScrollMs,
            Step = 1,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        scrollBar.SetValueSilent(Settings.ScrollMs);
        scrollBar.WithDefault(700);

        var scrollValue = Ui.MakeLabel($"{Settings.ScrollMs:0} ms", 19, Accent);
        scrollValue.CustomMinimumSize = new Vector2(110, 0);
        scrollValue.VerticalAlignment = VerticalAlignment.Center;
        scrollValue.HorizontalAlignment = HorizontalAlignment.Right;

        var scrollNote = Ui.MakeLabel("", 15, TextDim);

        void ApplyScroll(double value)
        {
            var clamped = Math.Clamp(value, Settings.MinScrollMs, Settings.MaxScrollMs);
            Settings.SetScrollMs(clamped);
            scrollBar.SetValueSilent(Settings.ScrollMs);
            scrollValue.Text = $"{Settings.ScrollMs:0} ms";
            scrollNote.Text = Ui.T("settings.scrollNote", $"{Settings.ScrollMs:0}");
        }

        scrollBar.ValueChanged += ApplyScroll;

        box.AddChild(MakeSliderRow(Ui.T("settings.scroll"), scrollBar, scrollValue));

        scrollNote.Text = Ui.T("settings.scrollNote", $"{Settings.ScrollMs:0}");
        box.AddChild(scrollNote);

        // 重试延迟：开启后需按住重试键达到设定时长才触发，防止误触。
        var retryDelayBar = new ValueSlider
        {
            MinValue = Settings.MinRetryDelayMs,
            MaxValue = Settings.MaxRetryDelayMs,
            Step = Settings.RetryDelayStepMs,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        retryDelayBar.SetValueSilent(Settings.RetryDelayMs);
        retryDelayBar.WithDefault(600);

        var retryDelayValue = Ui.MakeLabel($"{Settings.RetryDelayMs:0} ms", 19, Accent);
        retryDelayValue.CustomMinimumSize = new Vector2(110, 0);
        retryDelayValue.VerticalAlignment = VerticalAlignment.Center;
        retryDelayValue.HorizontalAlignment = HorizontalAlignment.Right;

        var retryDelaySwitch = new SignalSwitch
        {
            Text = Ui.T("settings.retryDelayEnabled"),
            ButtonPressed = Settings.RetryDelayEnabled,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        retryDelayBar.Enabled = Settings.RetryDelayEnabled;

        var retryDelayNote = Ui.MakeLabel(Ui.T("settings.retryDelayNote", $"{Settings.RetryDelayMs:0}"), 15, TextDim);

        void ApplyRetryDelay(double value)
        {
            Settings.SetRetryDelayMs(value);
            retryDelayBar.SetValueSilent(Settings.RetryDelayMs);
            retryDelayValue.Text = $"{Settings.RetryDelayMs:0} ms";
            retryDelayNote.Text = Ui.T("settings.retryDelayNote", $"{Settings.RetryDelayMs:0}");
        }

        retryDelayBar.ValueChanged += ApplyRetryDelay;
        retryDelaySwitch.Toggled += on =>
        {
            Settings.SetRetryDelayEnabled(on);
            if (GodotObject.IsInstanceValid(retryDelayBar)) retryDelayBar.Enabled = on;
        };

        box.AddChild(MakeSliderRow(Ui.T("settings.retryDelay"), retryDelayBar, retryDelayValue, retryDelaySwitch));

        retryDelayNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(retryDelayNote);

        // 前摇 / 空段落：歌曲开始前额外插入的空白准备时间（0~3s，步长 0.1s）
        var preRollBar = new ValueSlider
        {
            MinValue = Settings.MinPreRollMs,
            MaxValue = Settings.MaxPreRollMs,
            Step = Settings.PreRollStepMs,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        preRollBar.SetValueSilent(Settings.PreRollMs);
        preRollBar.WithDefault(2000);

        var preRollValue = Ui.MakeLabel($"{Settings.PreRollMs / 1000.0:0.0} s", 19, Accent);
        preRollValue.CustomMinimumSize = new Vector2(110, 0);
        preRollValue.VerticalAlignment = VerticalAlignment.Center;
        preRollValue.HorizontalAlignment = HorizontalAlignment.Right;

        var preRollNote = Ui.MakeLabel("", 15, TextDim);

        void ApplyPreRoll(double value)
        {
            Settings.SetPreRollMs(value);
            preRollBar.SetValueSilent(Settings.PreRollMs);
            preRollValue.Text = $"{Settings.PreRollMs / 1000.0:0.0} s";
            preRollNote.Text = Ui.T("settings.preRollNote", $"{Settings.PreRollMs / 1000.0:0.0}");
        }

        preRollBar.ValueChanged += ApplyPreRoll;
        box.AddChild(MakeSliderRow(Ui.T("settings.preRoll"), preRollBar, preRollValue));

        preRollNote.Text = Ui.T("settings.preRollNote", $"{Settings.PreRollMs / 1000.0:0.0}");
        preRollNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(preRollNote);

        // 速率调节步长：0.05 / 0.025 / 0.01（默认 0.025）
        var rateStepOption = Ui.MakeOption();
        var stepLabels = new List<string>();
        foreach (double step in Settings.RateSteps) stepLabels.Add($"{step:0.###}x");
        Ui.FillOption(rateStepOption, stepLabels.ToArray());
        int stepIndex = Array.FindIndex(Settings.RateSteps, s => Math.Abs(s - Settings.RateStep) < 1e-6);
        rateStepOption.Selected = stepIndex >= 0 ? stepIndex : 1;
        rateStepOption.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, Settings.RateSteps.Length - 1);
            Settings.SetRateStep(Settings.RateSteps[i]);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.rateStep"), rateStepOption));

        var rateStepNote = Ui.MakeLabel(Ui.T("settings.rateStepNote"), 15, TextDim);
        rateStepNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(rateStepNote);

        // 变速是否变调：和选歌界面 Mod 面板共用同一个设置
        var pitchToggle = new SignalSwitch
        {
            Text = Ui.T("settings.pitchFollowsRateCheck"),
            ButtonPressed = Settings.PitchFollowsRate,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        pitchToggle.Toggled += on => Settings.SetPitchFollowsRate(on);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.pitchFollowsRate"), pitchToggle));

        var pitchNote = Ui.MakeLabel(Ui.T("settings.pitchFollowsRateNote"), 15, TextDim);
        pitchNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(pitchNote);

        box.AddChild(Ui.Spacer(6));

        // 全局偏移：滑条 + ±1 微调 + 数值
        var offsetBar = new ValueSlider
        {
            MinValue = Settings.MinOffsetMs,
            MaxValue = Settings.MaxOffsetMs,
            Step = 1,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        offsetBar.SetValueSilent(Settings.GlobalOffsetMs);
        offsetBar.WithDefault(0);

        var offsetValue = Ui.MakeLabel(FormatOffset(Settings.GlobalOffsetMs), 19, Accent);
        offsetValue.CustomMinimumSize = new Vector2(110, 0);
        offsetValue.VerticalAlignment = VerticalAlignment.Center;
        offsetValue.HorizontalAlignment = HorizontalAlignment.Right;

        var offsetNote = Ui.MakeLabel("", 15, TextDim);

        void ApplyOffset(double value)
        {
            var clamped = Math.Clamp(value, Settings.MinOffsetMs, Settings.MaxOffsetMs);
            Settings.SetGlobalOffsetMs(clamped);
            offsetBar.SetValueSilent(Settings.GlobalOffsetMs);
            offsetValue.Text = FormatOffset(Settings.GlobalOffsetMs);
            offsetNote.Text = Ui.T("settings.globalOffsetNote", $"{Settings.GlobalOffsetMs:0}");
        }

        offsetBar.ValueChanged += ApplyOffset;

        box.AddChild(MakeSliderRow(Ui.T("settings.globalOffset"), offsetBar, offsetValue));

        offsetNote.Text = Ui.T("settings.globalOffsetNote", $"{Settings.GlobalOffsetMs:0}");
        box.AddChild(offsetNote);

        box.AddChild(Ui.Spacer(6));

        // 游玩中偏移快捷键调整谁
        var target = Ui.MakeOption();
        Ui.FillOption(target, Ui.T("settings.offsetTargetChart"), Ui.T("settings.offsetTargetGlobal"));
        target.Selected = Settings.OffsetAffectsGlobal ? 1 : 0;
        target.ItemSelected += index => Settings.SetOffsetAffectsGlobal(index == 1);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.offsetTarget"), target));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.offsetTargetNote"), 15, TextDim));

        // 延迟校准入口
        var calibRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 48) };
        calibRow.AddThemeConstantOverride("separation", 14);
        var calibBtn = Ui.MakeButton(Ui.T("calib.title"), () => Game.Instance?.ShowCalibration(), 16);
        calibBtn.CustomMinimumSize = new Vector2(220, 44);
        calibRow.AddChild(calibBtn);
        var calibNote = Ui.MakeLabel(Ui.T("calib.desc").Replace("\n", " "), 13, TextDim);
        calibNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        calibNote.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        calibNote.VerticalAlignment = VerticalAlignment.Center;
        calibRow.AddChild(calibNote);
        box.AddChild(calibRow);

        box.AddChild(Ui.Spacer(8));

        // 判定文字 pop 动画开关
        var popupBox = new SignalSwitch
        {
            Text = Ui.T("settings.judgePopup"),
            ButtonPressed = Settings.JudgePopupEnabled,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        popupBox.Toggled += on => Settings.SetJudgePopupEnabled(on);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.judgePopupLabel"), popupBox));

        var popupNote = Ui.MakeLabel(Ui.T("settings.judgePopupNote"), 15, TextDim);
        popupNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(popupNote);

        // 结算界面切换判定集时是否同步到全局
        var judgeSyncBox = new SignalSwitch
        {
            Text = Ui.T("settings.resultJudgeSync"),
            ButtonPressed = Settings.ResultJudgeSyncGlobal,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        judgeSyncBox.Toggled += on => Settings.SetResultJudgeSyncGlobal(on);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.resultJudgeSyncLabel"), judgeSyncBox));

        var judgeSyncNote = Ui.MakeLabel(Ui.T("settings.resultJudgeSyncNote"), 15, TextDim);
        judgeSyncNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(judgeSyncNote);

        box.AddChild(Ui.Spacer(6));

        // Pacemaker 开关
        var paceBox = new SignalSwitch
        {
            Text = Ui.T("settings.pacemaker"),
            ButtonPressed = Settings.PacemakerEnabled,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        paceBox.Toggled += on => Settings.SetPacemakerEnabled(on);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.pacemakerLabel"), paceBox));

        var paceNote = Ui.MakeLabel(Ui.T("settings.pacemakerNote"), 14, TextDim);
        paceNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(paceNote);

        box.AddChild(Ui.Spacer(10));

        // ---- 辅助 / 视觉 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.assistSection"), 17));
        box.AddChild(Ui.Spacer(4));

        // 斜轨倾斜度（伪 3D）
        var slantBar = new ValueSlider
        {
            MinValue = Settings.MinSlant,
            MaxValue = Settings.MaxSlant,
            Step = 5,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slantBar.SetValueSilent(Settings.Slant);
        slantBar.WithDefault(0);

        var slantValue = Ui.MakeLabel($"{Settings.Slant:0}", 19, Accent);
        slantValue.CustomMinimumSize = new Vector2(110, 0);
        slantValue.VerticalAlignment = VerticalAlignment.Center;
        slantValue.HorizontalAlignment = HorizontalAlignment.Right;

        slantBar.ValueChanged += v =>
        {
            Settings.SetSlant((float)Math.Clamp(v, Settings.MinSlant, Settings.MaxSlant));
            slantBar.SetValueSilent(Settings.Slant);
            slantValue.Text = $"{Settings.Slant:0}";
        };

        box.AddChild(MakeSliderRow(Ui.T("settings.slant"), slantBar, slantValue));
        var slantNote = Ui.MakeLabel(Ui.T("settings.slantNote"), 15, TextDim);
        slantNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(slantNote);

        box.AddChild(Ui.Spacer(6));

        // KPS 组件显示模式
        var kpsOpt = Ui.MakeOption();
        Ui.FillOption(kpsOpt, Ui.T("settings.kpsOff"), Ui.T("settings.kpsTotal"), Ui.T("settings.kpsPerKey"));
        kpsOpt.Selected = (int)Settings.KpsMode;
        kpsOpt.ItemSelected += index =>
            Settings.SetKpsMode((Settings.KpsDisplayMode)Mathf.Clamp((int)index, 0, 2));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.kpsDisplay"), kpsOpt));

        var kpsNote = Ui.MakeLabel(Ui.T("settings.kpsNote"), 15, TextDim);
        kpsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(kpsNote);

        box.AddChild(Ui.Spacer(10));

        // ---- 搜索延迟 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.searchDelaySection"), 17));
        box.AddChild(Ui.Spacer(4));

        var delayToggle = new SignalSwitch
        {
            Text = Ui.T("settings.searchDelayEnabled"),
            ButtonPressed = Settings.SearchDelayEnabled,
        };
        delayToggle.Toggled += on => Settings.SetSearchDelayEnabled(on);
        box.AddChild(delayToggle);

        var delayRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        delayRow.AddThemeConstantOverride("separation", 12);

        var delayLabel = Ui.MakeLabel(Ui.T("settings.searchDelaySeconds"), 16, Ui.Text);
        delayLabel.CustomMinimumSize = new Vector2(200, 0);
        delayLabel.VerticalAlignment = VerticalAlignment.Center;
        delayRow.AddChild(delayLabel);

        var delaySlider = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 1.0,
            Step = 0.01,
            CustomMinimumSize = new Vector2(300, 30),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        delaySlider.SetValueSilent(Settings.SearchDelaySeconds);
        delaySlider.WithDefault(0.25);
        delaySlider.Enabled = Settings.SearchDelayEnabled;
        delayRow.AddChild(delaySlider);

        var delayValue = Ui.MakeLabel($"{Settings.SearchDelaySeconds:0.00} s", 16, Accent);
        delayValue.CustomMinimumSize = new Vector2(72, 0);
        delayValue.VerticalAlignment = VerticalAlignment.Center;
        delayRow.AddChild(delayValue);
        delayRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(delayRow);

        var delayNote = Ui.MakeLabel(Ui.T("settings.searchDelayNote", $"{Settings.SearchDelaySeconds:0.00}"), 14, TextDim);
        delayNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(delayNote);

        delaySlider.ValueChanged += v =>
        {
            Settings.SetSearchDelaySeconds(v);
            delayValue.Text = $"{v:0.00} s";
            delayNote.Text = Ui.T("settings.searchDelayNote", $"{v:0.00}");
        };

        delayToggle.Toggled += on =>
        {
            if (GodotObject.IsInstanceValid(delaySlider)) delaySlider.Enabled = on;
        };

        box.AddChild(Ui.Spacer(10));

        // ---- 轨道配色入口 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("colors.title"), 17));
        box.AddChild(Ui.Spacer(4));

        var colorsNote = Ui.MakeLabel(Ui.T("colors.settingsNote"), 14, TextDim);
        colorsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(colorsNote);

        var openColors = Ui.MakeButton(Ui.T("colors.openEditor"), () =>
            Game.Instance?.ShowColorEditor(), 16);
        openColors.CustomMinimumSize = new Vector2(0, 44);
        openColors.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        box.AddChild(openColors);

        box.AddChild(Ui.Spacer(10));

        // ---- 自动回放 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.autoplaySection"), 17));
        box.AddChild(Ui.Spacer(4));

        var autoplayOption = Ui.MakeOption();
        Ui.FillOption(autoplayOption,
            Ui.T("settings.autoplayFromPreview"),
            Ui.T("settings.autoplayFromHead"));
        autoplayOption.Selected = Settings.AutoplayFromPreview ? 0 : 1;
        autoplayOption.ItemSelected += index =>
            Settings.SetAutoplayFromPreview(index == 0);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.autoplayStartLabel"), autoplayOption));

        var autoplayNote = Ui.MakeLabel(Ui.T("settings.autoplayStartNote"), 14, TextDim);
        autoplayNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(autoplayNote);

        var replayClearCover = new SignalSwitch
        {
            Text = Ui.T("settings.replayClearCover"),
            ButtonPressed = Settings.ReplayClearCover,
            TooltipText = Ui.T("settings.replayClearCoverNote"),
        };
        replayClearCover.Toggled += Settings.SetReplayClearCover;
        box.AddChild(replayClearCover);

        var replayClearCoverNote = Ui.MakeLabel(Ui.T("settings.replayClearCoverNote"), 14, TextDim);
        replayClearCoverNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(replayClearCoverNote);

        box.AddChild(Ui.Spacer(10));

        // ---- 音乐播放 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.musicSection"), 17));
        box.AddChild(Ui.Spacer(4));

        // 启动时：继续上次 / 随机
        var launchOption = Ui.MakeOption();
        Ui.FillOption(launchOption,
            Ui.T("settings.launchResume"),
            Ui.T("settings.launchRandom"));
        launchOption.Selected = Settings.PlayOnLaunch == Settings.PlayOnLaunchMode.Random ? 1 : 0;
        launchOption.ItemSelected += index =>
            Settings.SetPlayOnLaunch(index == 1
                ? Settings.PlayOnLaunchMode.Random
                : Settings.PlayOnLaunchMode.ResumeLast);
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.launchModeLabel"), launchOption));

        // 一首播完后：单曲循环 / 随机 / 顺序循环
        var endOption = Ui.MakeOption();
        Ui.FillOption(endOption,
            Ui.T("settings.playEndLoopOne"),
            Ui.T("settings.playEndShuffle"),
            Ui.T("settings.playEndSequential"));
        endOption.Selected = (int)Settings.PlayEnd;
        endOption.ItemSelected += index =>
            Settings.SetPlayEnd((Settings.PlayEndMode)Mathf.Clamp((int)index, 0, 2));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.playEndLabel"), endOption));

        box.AddChild(Ui.Spacer(4));
        var songSelectPlayer = new SignalSwitch
        {
            Text = Ui.T("settings.songSelectAsPlayer"),
            ButtonPressed = Settings.SongSelectAsPlayer,
            TooltipText = Ui.T("settings.songSelectAsPlayerNote"),
        };
        songSelectPlayer.Toggled += Settings.SetSongSelectAsPlayer;
        box.AddChild(songSelectPlayer);
        var songSelectPlayerNote = Ui.MakeLabel(Ui.T("settings.songSelectAsPlayerNote"), 14, TextDim);
        songSelectPlayerNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(songSelectPlayerNote);
        box.AddChild(Ui.Spacer(2));

        // 全局音乐：跨界面常驻播放（见 Game 的界面切换逻辑），不再提供关闭开关
        var musicNote = Ui.MakeLabel(Ui.T("settings.musicNote"), 14, TextDim);
        musicNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(musicNote);

        box.AddChild(Ui.Spacer(10));

        // ---- 界面操作 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.uiSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var escToggle = new SignalSwitch
        {
            Text = Ui.T("settings.escQuit"),
            ButtonPressed = Settings.EscQuitsOnMainMenu,
        };
        escToggle.Toggled += on => Settings.SetEscQuitsOnMainMenu(on);
        box.AddChild(escToggle);

        var escNote = Ui.MakeLabel(Ui.T("settings.escQuitNote"), 14, TextDim);
        escNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(escNote);

        var escConfirmToggle = new SignalSwitch
        {
            Text = Ui.T("settings.escConfirm"),
            ButtonPressed = Settings.MainMenuEscConfirm,
        };
        escConfirmToggle.Toggled += on => Settings.SetMainMenuEscConfirm(on);
        box.AddChild(escConfirmToggle);

        box.AddChild(Ui.Spacer(10));

        // ---- 跳段（前奏 / 休息段） ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.skipSection"), 17));
        box.AddChild(Ui.Spacer(4));

        // 休息段阈值（秒）
        var restRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 48) };
        restRow.AddThemeConstantOverride("separation", 12);
        var restLabel = Ui.MakeLabel(Ui.T("settings.restSkipThreshold"), 19, Ui.Text);
        restLabel.CustomMinimumSize = new Vector2(200, 0);
        restLabel.VerticalAlignment = VerticalAlignment.Center;
        restRow.AddChild(restLabel);

        var restBar = new ValueSlider
        {
            MinValue = Settings.MinRestSkipThreshold,
            MaxValue = Settings.MaxRestSkipThreshold,
            Step = 1,
            CustomMinimumSize = new Vector2(300, 30),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        restBar.SetValueSilent(Settings.RestSkipThresholdSec);
        restBar.WithDefault(5);
        restRow.AddChild(restBar);

        var restVal = Ui.MakeLabel($"{Settings.RestSkipThresholdSec:0} s", 19, Accent);
        restVal.CustomMinimumSize = new Vector2(80, 0);
        restVal.VerticalAlignment = VerticalAlignment.Center;
        restRow.AddChild(restVal);
        restRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(restRow);

        // 说明（含当前快捷键）：跳段落点统一跟随上面的「前摇 / 空段落」设置，
        // 不再单独维护一套提前量，避免两个数值互相打架。
        string skipKey = KeyBindings.DisplayName(BindAction.SkipRest);
        double effectiveLeadSec = Math.Max(250.0, Settings.PreRollMs) / 1000.0;
        var skipNote = Ui.MakeLabel(Ui.T("settings.skipNote",
            $"{Settings.RestSkipThresholdSec:0}",
            skipKey, $"{effectiveLeadSec:0.#}"), 14, TextDim);
        skipNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(skipNote);

        restBar.ValueChanged += v =>
        {
            Settings.SetRestSkipThresholdSec(v);
            restVal.Text = $"{v:0} s";
            skipNote.Text = Ui.T("settings.skipNote", $"{v:0}", skipKey,
                $"{Math.Max(250.0, Settings.PreRollMs) / 1000.0:0.#}");
        };

        box.AddChild(Ui.Spacer(10));

        // 长条判定机制已移到「判定集」里（每个判定集各有一份），这里只给入口提示
        var holdNote = Ui.MakeLabel(Ui.T("settings.holdMovedNote"), 14, TextDim);
        holdNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(holdNote);

        return panel;
    }

    // ---------- 界面 ----------

    private PanelContainer MakeInterfacePanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.interfacePanel"));

        // ---- 操作辅助 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.operationSection"), 17));
        box.AddChild(Ui.Spacer(4));
        var guardToggle = new SignalSwitch
        {
            Text = Ui.T("settings.sliderGuard"),
            ButtonPressed = Settings.SliderGuard,
        };
        guardToggle.Toggled += on => Settings.SetSliderGuard(on);
        box.AddChild(guardToggle);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.sliderGuardNote"), 13, TextDim, true));

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.visualEffectsSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var lowPerformanceToggle = new SignalSwitch
        {
            Text = Ui.T("settings.lowPerformanceMode"),
            ButtonPressed = Settings.LowPerformanceMode,
        };
        lowPerformanceToggle.Toggled += Settings.SetLowPerformanceMode;
        box.AddChild(lowPerformanceToggle);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.lowPerformanceModeNote"), 13, TextDim, true));

        var uiControlAnimations = new SignalSwitch
        {
            Text = Ui.T("settings.uiControlAnimations"),
            ButtonPressed = Settings.UiControlAnimationsEnabled,
        };
        uiControlAnimations.Toggled += Settings.SetUiControlAnimationsEnabled;
        box.AddChild(uiControlAnimations);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.uiControlAnimationsNote"), 13, TextDim, true));

        var transitionsToggle = new SignalSwitch
        {
            Text = Ui.T("settings.screenTransitions"),
            ButtonPressed = Settings.ScreenTransitionsEnabled,
        };
        box.AddChild(transitionsToggle);

        var transitionStyle = Ui.MakeOption();
        Ui.FillOption(transitionStyle,
            Ui.T("settings.transitionFade"),
            Ui.T("settings.transitionWipe"),
            Ui.T("settings.transitionScanline"));
        transitionStyle.Selected = Settings.ScreenTransitionStyle switch
        {
            "wipe" => 1,
            "scanline" => 2,
            _ => 0,
        };
        transitionStyle.Disabled = !Settings.ScreenTransitionsEnabled;
        transitionStyle.ItemSelected += index =>
        {
            string style = index switch
            {
                1 => "wipe",
                2 => "scanline",
                _ => "fade",
            };
            Settings.SetScreenTransitionStyle(style);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.screenTransitionStyle"), transitionStyle));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.screenTransitionsNote"), 13, TextDim, true));

        transitionsToggle.Toggled += enabled =>
        {
            Settings.SetScreenTransitionsEnabled(enabled);
            transitionStyle.Disabled = !enabled;
        };

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.overlayAnimationSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var overlayOpen = Ui.MakeOption(15);
        Ui.FillOption(overlayOpen,
            Ui.T("settings.overlayAnimationFade"),
            Ui.T("settings.overlayAnimationSignal"));
        overlayOpen.Selected = (int)Settings.OverlayOpenAnimation;
        overlayOpen.ItemSelected += index => Settings.SetOverlayOpenAnimation(
            (Settings.OverlayAnimationStyle)Mathf.Clamp((int)index, 0, 1));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.overlayAnimationOpen"), overlayOpen));

        var overlayClose = Ui.MakeOption(15);
        Ui.FillOption(overlayClose,
            Ui.T("settings.overlayAnimationFade"),
            Ui.T("settings.overlayAnimationSignal"),
            Ui.T("settings.overlayAnimationShards"));
        overlayClose.Selected = (int)Settings.OverlayCloseAnimation;
        overlayClose.ItemSelected += index => Settings.SetOverlayCloseAnimation(
            (Settings.OverlayAnimationStyle)Mathf.Clamp((int)index, 0, 2));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.overlayAnimationClose"), overlayClose));

        var overlayAnimationNote = Ui.MakeLabel(Ui.T("settings.overlayAnimationNote"), 13, TextDim, true);
        box.AddChild(overlayAnimationNote);

        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.Spacer(8));

        // ---- 选歌列表 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.listSection"), 17));
        box.AddChild(Ui.Spacer(4));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.listNote"), 14, TextDim));
        box.AddChild(Ui.Spacer(4));

        var keepSelectionToggle = new SignalSwitch
        {
            Text = Ui.T("settings.keepSelectionOnFilter"),
            ButtonPressed = Settings.KeepSelectionOnFilter,
            TooltipText = Ui.T("settings.keepSelectionOnFilterNote"),
        };
        keepSelectionToggle.Toggled += Settings.SetKeepSelectionOnFilter;
        box.AddChild(keepSelectionToggle);

        var keepSelectionNote = Ui.MakeLabel(Ui.T("settings.keepSelectionOnFilterNote"), 13, TextDim);
        keepSelectionNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(keepSelectionNote);

        var rememberFiltersToggle = new SignalSwitch
        {
            Text = Ui.T("settings.rememberSongSelectFilters"),
            ButtonPressed = Settings.RememberSongSelectFilters,
            TooltipText = Ui.T("settings.rememberSongSelectFiltersNote"),
        };
        rememberFiltersToggle.Toggled += Settings.SetRememberSongSelectFilters;
        box.AddChild(rememberFiltersToggle);

        var rememberFiltersNote = Ui.MakeLabel(Ui.T("settings.rememberSongSelectFiltersNote"), 13, TextDim);
        rememberFiltersNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(rememberFiltersNote);

        // 显示艺术家
        var artistToggle = new SignalSwitch
        {
            Text = Ui.T("settings.listShowArtist"),
            ButtonPressed = Settings.ListShowArtist,
        };
        artistToggle.Toggled += on => Settings.SetListShowArtist(on);
        box.AddChild(artistToggle);

        // 显示时长
        var durToggle = new SignalSwitch
        {
            Text = Ui.T("settings.listShowDuration"),
            ButtonPressed = Settings.ListShowDuration,
        };
        durToggle.Toggled += on => Settings.SetListShowDuration(on);
        box.AddChild(durToggle);

        // 显示键数
        var keyToggle = new SignalSwitch
        {
            Text = Ui.T("settings.listShowKeys"),
            ButtonPressed = Settings.ListShowKeys,
        };
        keyToggle.Toggled += on => Settings.SetListShowKeys(on);
        box.AddChild(keyToggle);

        box.AddChild(Ui.Spacer(6));

        // 行高：窄 / 中 / 宽
        var heightOption = Ui.MakeOption();
        Ui.FillOption(heightOption,
            Ui.T("settings.listRowNarrow"),
            Ui.T("settings.listRowMedium"),
            Ui.T("settings.listRowWide"));
        heightOption.Selected = (int)Settings.ListRowHeight;
        heightOption.ItemSelected += index =>
            Settings.SetListRowHeight((Settings.SongRowHeight)Mathf.Clamp((int)index, 0, 2));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.listRowHeight"), heightOption));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.listApplyNote"), 13, TextDim));

        box.AddChild(Ui.Spacer(10));

        // ---- 界面缩放 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.uiScaleSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var scaleOption = Ui.MakeOption();
        var scaleLabels = new List<string>();
        foreach (var s in Settings.UiScales) scaleLabels.Add($"{s * 100:0}%");
        Ui.FillOption(scaleOption, scaleLabels.ToArray());
        int scaleIndex = Array.IndexOf(Settings.UiScales, Settings.UiScale);
        scaleOption.Selected = scaleIndex >= 0 ? scaleIndex : 1;
        scaleOption.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, Settings.UiScales.Length - 1);
            Settings.SetUiScale(Settings.UiScales[i]);
            Game.Instance?.ApplyTheme();
            // 缩放影响全界面，重开设置页让所有控件重新按新比例排布
            Game.Instance?.ShowSettings(OnBack);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.uiScale"), scaleOption));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.uiScaleNote"), 13, TextDim));

        // 界面字体（默认 / Inter）
        var fontOption = Ui.MakeOption();
        Ui.FillOption(fontOption, Ui.T("settings.fontDefault"), Ui.T("settings.fontInter"));
        fontOption.Selected = Settings.UiFont == Settings.UiFontKind.Inter ? 1 : 0;
        fontOption.ItemSelected += index =>
        {
            Settings.SetUiFont(index == 1 ? Settings.UiFontKind.Inter : Settings.UiFontKind.Default);
            Game.Instance?.ApplyTheme();
            Game.Instance?.ShowSettings(OnBack);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.font"), fontOption));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.fontNote"), 13, TextDim, true));

        box.AddChild(Ui.Spacer(10));

        // ---- 主题色 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.themeSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var themeOption = Ui.MakeOption();
        var themeLabels = new List<string>();
        foreach (var preset in Settings.AccentPresets) themeLabels.Add(Ui.T(preset.Key));
        Ui.FillOption(themeOption, themeLabels.ToArray());

        int themeIndex = Array.FindIndex(Settings.AccentPresets,
            p => string.Equals(p.Hex, Settings.ThemeAccent, StringComparison.OrdinalIgnoreCase));
        themeOption.Selected = themeIndex >= 0 ? themeIndex : 0;
        themeOption.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, Settings.AccentPresets.Length - 1);
            Settings.SetThemeAccent(Settings.AccentPresets[i].Hex);
            Game.Instance?.ApplyTheme();
            Game.Instance?.ShowSettings(OnBack);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.themeColor"), themeOption));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.themeNote"), 13, TextDim));

        box.AddChild(Ui.Spacer(10));

        // ---- Mod 菜单右侧面板 ----
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.modMenuSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var showAllToggle = new SignalSwitch
        {
            Text = Ui.T("settings.modPanelShowAll"),
            ButtonPressed = Settings.ModPanelShowAll,
        };
        showAllToggle.Toggled += on => Settings.SetModPanelShowAll(on);
        box.AddChild(showAllToggle);

        var showAllNote = Ui.MakeLabel(Ui.T("settings.modPanelShowAllNote"), 13, TextDim);
        showAllNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(showAllNote);

        box.AddChild(Ui.Spacer(4));

        var hideDescToggle = new SignalSwitch
        {
            Text = Ui.T("settings.modPanelHideDesc"),
            ButtonPressed = Settings.ModPanelHideDesc,
        };
        hideDescToggle.Toggled += on => Settings.SetModPanelHideDesc(on);
        box.AddChild(hideDescToggle);

        var hideDescNote = Ui.MakeLabel(Ui.T("settings.modPanelHideDescNote"), 13, TextDim);
        hideDescNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hideDescNote);

        // ---- 谱面概览显示 ----
        box.AddChild(Ui.Spacer(10));
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.vizSection"), 17));
        box.AddChild(Ui.Spacer(4));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.vizNote"), 13, TextDim, true));

        var vizBars = new SignalSwitch { Text = Ui.T("settings.vizBars"), ButtonPressed = Settings.VizShowBars };
        vizBars.Toggled += on => Settings.SetVizShowBars(on);
        box.AddChild(vizBars);

        var vizKps = new SignalSwitch { Text = Ui.T("settings.vizKps"), ButtonPressed = Settings.VizShowKps };
        vizKps.Toggled += on => Settings.SetVizShowKps(on);
        box.AddChild(vizKps);

        var vizKpsLength = Ui.MakeOption(14);
        Ui.FillOption(vizKpsLength,
            Ui.T("settings.kpsLengthSong"),
            Ui.T("settings.kpsLengthChart"));
        vizKpsLength.Selected = (int)Settings.KpsLength;
        vizKpsLength.ItemSelected += index =>
            Settings.SetKpsLengthMode((Settings.KpsLengthMode)Mathf.Clamp((int)index, 0, 1));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.kpsLength"), vizKpsLength));
        var kpsLengthNote = Ui.MakeLabel(Ui.T("settings.kpsLengthNote"), 14, TextDim);
        kpsLengthNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(kpsLengthNote);

        box.AddChild(MakeSettingSlider(
            "settings.kpsHoverWindow",
            Settings.MinKpsHoverWindowSec, Settings.MaxKpsHoverWindowSec, 0.5,
            Settings.KpsHoverWindowSec, 2.0,
            v => $"{v:0.#} s",
            v => Settings.SetKpsHoverWindowSec(v)));
        var kpsHoverNote = Ui.MakeLabel(Ui.T("settings.kpsHoverNote"), 14, TextDim);
        kpsHoverNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(kpsHoverNote);

        var vizRadar = new SignalSwitch { Text = Ui.T("settings.vizRadar"), ButtonPressed = Settings.VizShowRadar };
        vizRadar.Toggled += on => Settings.SetVizShowRadar(on);
        box.AddChild(vizRadar);

        var vizDan = new SignalSwitch { Text = Ui.T("settings.vizDan"), ButtonPressed = Settings.VizShowDan };
        vizDan.Toggled += on => Settings.SetVizShowDan(on);
        box.AddChild(vizDan);

        // 各键型段位表来源（4/6/7K 任选；按 Sunny SR 换算，段位图随表）
        box.AddChild(Ui.Spacer(6));
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.danTableSection"), 15));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.danTableNote"), 13, TextDim, true));
        for (int k = 4; k <= 10; k++)
        {
            int key = k;
            var opt = Ui.MakeOption(14);
            Ui.FillOption(opt, "4K", "6K", "7K");
            int cur = Settings.DanTableFor(key);
            opt.Selected = cur == 4 ? 0 : cur == 6 ? 1 : 2;
            opt.ItemSelected += idx =>
                Settings.SetDanTableFor(key, (int)idx == 0 ? 4 : (int)idx == 1 ? 6 : 7);
            box.AddChild(Ui.MakeSettingRow(Ui.T("settings.danTableFor", key), opt));
        }

        box.AddChild(MakeSettingSlider(
            "settings.danLnThreshold", 0, 100, 1,
            Settings.DanLnThresholdPercent, 30.0,
            v => $"{v:0}%",
            v => Settings.SetDanLnThresholdPercent(v)));

        // ---- 日志（排错）----
        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.loggingSection"), 17));
        box.AddChild(Ui.Spacer(4));

        var logToggle = new SignalSwitch
        {
            Text = Ui.T("settings.logEnabled"),
            ButtonPressed = Settings.LogEnabled,
        };
        logToggle.Toggled += Settings.SetLogEnabled;
        box.AddChild(logToggle);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.logEnabledNote"), 13, TextDim, true));

        return panel;
    }

    /// <summary>「标题 + 滑条 + 数值」一行。微调用选中后滚轮/方向键（见 ValueSlider），不再配 −1/+1 按钮。</summary>
    private static HBoxContainer MakeSliderRow(string title, ValueSlider slider, Label valueLabel, Control? trailing = null)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(title, 19, Ui.Text);
        label.CustomMinimumSize = new Vector2(200, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        row.AddChild(slider);

        row.AddChild(valueLabel);
        if (trailing != null) row.AddChild(trailing);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    private static string FormatOffset(double value) => $"{value:+0;-0;0} ms";

    // ---------- 快捷键 ----------

    private PanelContainer MakeKeysPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.keysTitle"));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.keysNote"), 15, TextDim));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.keysHint"), 15, TextDim));

        var uiNavToggle = new SignalSwitch
        {
            Text = Ui.T("settings.uiKeyboardNavigation"),
            ButtonPressed = Settings.UiKeyboardNavigation,
        };
        uiNavToggle.Toggled += Settings.SetUiKeyboardNavigation;
        box.AddChild(uiNavToggle);
        box.AddChild(Ui.MakeLabel(Ui.T("settings.uiKeyboardNavigationNote"), 13, TextDim, true));
        box.AddChild(Ui.Spacer(4));

        var buttons = new List<KeyBindButton>();
        foreach (var scope in KeyBindings.Scopes)
        {
            box.AddChild(Ui.Spacer(4));
            box.AddChild(Ui.MakeSectionTitle(Ui.T(KeyBindings.ScopeLabelKey(scope)), 16));

            foreach (var action in KeyBindings.ForScope(scope))
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
                row.AddThemeConstantOverride("separation", 12);

                var enabledBox = new SignalSwitch
                {
                    ButtonPressed = KeyBindings.IsEnabled(action),
                    TooltipText = Ui.T("settings.keyEnable"),
                    CustomMinimumSize = new Vector2(Ui.Px(48), 0),
                };
                row.AddChild(enabledBox);

                var label = Ui.MakeLabel(Ui.T(KeyBindings.LabelKey(action)), 19, Ui.Text);
                label.CustomMinimumSize = new Vector2(220, 0);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(label);

                var button = new KeyBindButton { Action = action };
                row.AddChild(button);
                buttons.Add(button);

                enabledBox.Toggled += on =>
                {
                    KeyBindings.SetEnabled(action, on);
                    button.Refresh();
                };

                var reset = Ui.MakeButton(Ui.T("settings.keysResetOne"), () =>
                {
                    KeyBindings.Reset(action);
                    RefreshAll(buttons);
                }, 16);
                reset.CustomMinimumSize = new Vector2(120, 48);
                row.AddChild(reset);

                row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                box.AddChild(row);
            }
        }

        foreach (var button in buttons)
        {
            button.Bound += () => RefreshAll(buttons);
            button.Conflict += message => SetStatus(message, isError: true);
        }

        box.AddChild(Ui.Spacer(8));

        var resetAll = Ui.MakeButton(Ui.T("settings.keysReset"), () =>
        {
            KeyBindings.ResetAll();
            RefreshAll(buttons);
            SetStatus(Ui.T("settings.keysReset"), isError: false);
        }, 17);
        resetAll.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        box.AddChild(resetAll);

        return panel;
    }

    private static void RefreshAll(List<KeyBindButton> buttons)
    {
        foreach (var button in buttons) button.Refresh();
    }

    // ---------- 游玩按键 ----------

    /// <summary>当前正在编辑的键数。</summary>
    private static int _laneMode = 4;

    private int _lanePendingLane = -1;
    private int _lanePendingSlot = -1;
    private List<(KeyBindButton Button, int Lane, int Slot)> _laneTargets = new();

    private PanelContainer MakeLanesPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.lanesTitle"));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.lanesNote"), 14, TextDim, true));
        box.AddChild(Ui.Spacer(4));

        // 键数选择
        var modeOption = Ui.MakeOption();
        var labels = new List<string>();
        foreach (int mode in KeyBindings.KeyModes) labels.Add($"{mode}K");
        Ui.FillOption(modeOption, labels.ToArray());
        int modeIndex = Array.IndexOf(KeyBindings.KeyModes, _laneMode);
        modeOption.Selected = modeIndex >= 0 ? modeIndex : 3;
        modeOption.ItemSelected += index =>
        {
            _laneMode = KeyBindings.KeyModes[Mathf.Clamp((int)index, 0, KeyBindings.KeyModes.Length - 1)];
            _lanePendingLane = -1;
            _lanePendingSlot = -1;
            ShowSection(_section);
        };

        var modeRow = Ui.MakeSettingRow(Ui.T("settings.lanesMode"), modeOption);

        var resetMode = Ui.MakeButton(Ui.T("settings.keysReset"), () =>
        {
            KeyBindings.ResetLaneMode(_laneMode);
            ShowSection(_section);
            SetStatus(Ui.T("settings.keysReset"), isError: false);
        }, 16);
        resetMode.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        modeRow.AddChild(resetMode);
        modeRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(modeRow);

        box.AddChild(Ui.Spacer(4));

        int lanes = _laneMode;
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            // 视口高度跟着键数走：4K 短，10K/18K 自动拉长，其余滚动。
            CustomMinimumSize = new Vector2(0, Mathf.Clamp(lanes * Ui.Px(64) + Ui.Px(20), Ui.Px(220), Ui.Px(760))),
        };
        box.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", Ui.Px(5));
        scroll.AddChild(list);

        var buttons = new List<KeyBindButton>();
        var targets = new List<(KeyBindButton Button, int Lane, int Slot)>();
        _laneTargets = targets;
        int maxSlots = 1;
        for (int lane = 0; lane < lanes; lane++)
            maxSlots = Math.Max(maxSlots, KeyBindings.GetLaneSlotCount(_laneMode, lane));

        for (int lane = 0; lane < lanes; lane++)
        {
            int laneIndex = lane;
            int slotCount = KeyBindings.GetLaneSlotCount(_laneMode, lane);
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(50)) };
            row.AddThemeConstantOverride("separation", Ui.Px(7));

            var label = Ui.MakeLabel(Ui.T("settings.laneLabel", lane + 1), 16, Ui.Text);
            label.CustomMinimumSize = new Vector2(Ui.Px(76), 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);

            for (int slot = 0; slot < slotCount; slot++)
            {
                int slotIndex = slot;
                var button = new KeyBindButton
                {
                    KeyMode = _laneMode,
                    Lane = laneIndex,
                    LaneSlot = slotIndex,
                    CustomMinimumSize = new Vector2(Ui.Px(104), Ui.Px(44)),
                };
                row.AddChild(button);
                buttons.Add(button);
                targets.Add((button, laneIndex, slotIndex));
            }

            var add = Ui.MakeGhostButton("＋", () =>
            {
                if (!KeyBindings.AddLaneKey(_laneMode, laneIndex)) return;
                _lanePendingLane = laneIndex;
                _lanePendingSlot = KeyBindings.GetLaneSlotCount(_laneMode, laneIndex) - 1;
                ShowSection(_section);
            }, 16);
            add.CustomMinimumSize = new Vector2(Ui.Px(36), Ui.Px(36));
            add.TooltipText = Ui.T("settings.laneAdd");
            add.Disabled = slotCount >= KeyBindings.MaxKeysPerLane;
            add.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(add);

            var remove = Ui.MakeGhostButton("－", () =>
            {
                if (!KeyBindings.RemoveLaneKey(_laneMode, laneIndex)) return;
                _lanePendingLane = laneIndex;
                _lanePendingSlot = Math.Max(0, KeyBindings.GetLaneSlotCount(_laneMode, laneIndex) - 1);
                ShowSection(_section);
            }, 16);
            remove.CustomMinimumSize = new Vector2(Ui.Px(36), Ui.Px(36));
            remove.TooltipText = Ui.T("settings.laneRemove");
            remove.Disabled = slotCount <= 1;
            remove.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(remove);

            var resetOne = Ui.MakeButton(Ui.T("settings.keysResetOne"), () =>
            {
                KeyBindings.ResetLane(_laneMode, laneIndex);
                _lanePendingLane = -1;
                ShowSection(_section);
            }, 13);
            resetOne.CustomMinimumSize = new Vector2(0, Ui.Px(38));
            resetOne.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(resetOne);

            list.AddChild(row);
            list.AddChild(Ui.MakeDivider());
        }

        // 连续录入顺序：先第一键位所有列，再第二键位所有列，依次往下。
        targets.Sort((a, b) => a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : a.Lane.CompareTo(b.Lane));
        foreach (var button in buttons)
        {
            button.Bound += () =>
            {
                RefreshAll(buttons);
                int index = targets.FindIndex(t => t.Button == button);
                if (index >= 0 && index + 1 < targets.Count)
                {
                    var next = targets[index + 1].Button;
                    CallDeferred(nameof(StartNextLaneBinding), next);
                }
            };
            button.Conflict += message => SetStatus(message, isError: true);
            button.Canceled += () => RefreshAll(buttons);
        }

        if (_lanePendingLane >= 0 && _lanePendingSlot >= 0)
            CallDeferred(nameof(StartPendingLaneBinding));

        return panel;
    }

    private void StartNextLaneBinding(KeyBindButton button)
    {
        if (IsInstanceValid(button)) button.BeginListening();
    }

    private void StartPendingLaneBinding()
    {
        int lane = _lanePendingLane;
        int slot = _lanePendingSlot;
        _lanePendingLane = -1;
        _lanePendingSlot = -1;
        var target = _laneTargets.Find(t => t.Lane == lane && t.Slot == slot);
        if (target.Button != null && IsInstanceValid(target.Button)) target.Button.BeginListening();
    }

    // ---------- 难度算法 ----------

    private PanelContainer MakeDifficultyPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.difficulty"));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.diffIntro"), 15, TextDim, true));
        box.AddChild(Ui.Spacer(8));

        // 显示哪些算法
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.diffShowSection"), 16));
        box.AddChild(Ui.Spacer(2));

        var sunnyToggle = new SignalSwitch
        {
            Text = Ui.T("settings.diffShowSunny"),
            ButtonPressed = Settings.ShowSunnyStar,
        };
        sunnyToggle.Toggled += on => { Settings.SetShowSunnyStar(on); };
        box.AddChild(sunnyToggle);

        var osuToggle = new SignalSwitch
        {
            Text = Ui.T("settings.diffShowOsu"),
            ButtonPressed = Settings.ShowOsuStar,
        };
        osuToggle.Toggled += on => Settings.SetShowOsuStar(on);
        box.AddChild(osuToggle);

        box.AddChild(Ui.MakeLabel(Ui.T("settings.diffShowNote"), 14, TextDim, true));

        box.AddChild(Ui.Spacer(8));
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.diffFilterMetricSection"), 16));
        var filterMetric = Ui.MakeOption(15);
        Ui.FillOption(filterMetric,
            Ui.T("settings.diffFilterMetricSunny"),
            Ui.T("settings.diffFilterMetricOsu"));
        filterMetric.Selected = (int)Settings.SongSelectDifficultyMetric;
        filterMetric.ItemSelected += index => Settings.SetSongSelectDifficultyMetric(
            (Settings.DifficultyFilterMetric)Mathf.Clamp((int)index, 0, 1));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.diffFilterMetric"), filterMetric, 250));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.diffFilterMetricNote"), 14, TextDim, true));

        box.AddChild(Ui.Spacer(10));

        // 难度缓存 / 选中重算
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.diffCacheSection"), 16));
        box.AddChild(Ui.Spacer(2));

        var realtimeToggle = new SignalSwitch
        {
            Text = Ui.T("settings.diffRealtimeRecalc"),
            ButtonPressed = Settings.DifficultyRealtimeRecalc,
            CustomMinimumSize = new Vector2(0, 40),
        };
        realtimeToggle.Toggled += on => Settings.SetDifficultyRealtimeRecalc(on);
        box.AddChild(realtimeToggle);

        var realtimeNote = Ui.MakeLabel(Ui.T("settings.diffRealtimeRecalcNote"), 14, TextDim, true);
        box.AddChild(realtimeNote);

        box.AddChild(Ui.Spacer(10));

        // OD 来源
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.diffOdSection"), 16));
        box.AddChild(Ui.Spacer(2));

        var odOption = Ui.MakeOption();
        Ui.FillOption(odOption,
            Ui.T("settings.diffOdChart"),
            Ui.T("settings.diffOdJudge"),
            Ui.T("settings.diffOdCustom"));
        odOption.Selected = (int)Settings.DifficultyOdSource;
        odOption.ItemSelected += index =>
        {
            Settings.SetDifficultyOdSource((Settings.DiffOdSource)Mathf.Clamp((int)index, 0, 2));
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.diffOdSource"), odOption));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.diffOdNote"), 14, TextDim, true));

        // 自定义 OD
        box.AddChild(MakeSettingSlider(
            "settings.diffCustomOd",
            Settings.MinCustomOd, Settings.MaxCustomOd, 0.1,
            Settings.DifficultyCustomOd, 8.0,
            v => $"{v:0.0}",
            v => Settings.SetDifficultyCustomOd(v)));

        var customNote = Ui.MakeLabel(Ui.T("settings.diffCustomOdNote"), 14, TextDim, true);
        box.AddChild(customNote);

        box.AddChild(Ui.Spacer(10));

        // Sunny Star 可调参数
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.sunnyParamsSection"), 16));
        box.AddChild(Ui.Spacer(2));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.sunnyParamsNote"), 14, TextDim, true));
        box.AddChild(Ui.Spacer(4));

        box.AddChild(MakeSettingSlider(
            "settings.sunnyHighThreshold",
            Settings.MinSunnyThreshold, Settings.MaxSunnyThreshold, 0.1,
            Settings.SunnyHighThreshold, 9.0,
            v => $"{v:0.0}",
            v => Settings.SetSunnyHighThreshold(v)));

        box.AddChild(MakeSettingSlider(
            "settings.sunnyHighFactor",
            Settings.MinSunnyFactor, Settings.MaxSunnyFactor, 0.01,
            Settings.SunnyHighFactor, 1.0 / 1.2,
            v => $"{v:0.000}",
            v => Settings.SetSunnyHighFactor(v)));

        box.AddChild(MakeSettingSlider(
            "settings.sunnyFinalScale",
            Settings.MinSunnyFinalScale, Settings.MaxSunnyFinalScale, 0.005,
            Settings.SunnyFinalScale, 0.975,
            v => $"{v:0.000}",
            v => Settings.SetSunnyFinalScale(v)));

        box.AddChild(MakeSettingSlider(
            "settings.sunnyLengthBonus",
            Settings.MinSunnyLengthBonus, Settings.MaxSunnyLengthBonus, 1,
            Settings.SunnyLengthBonus, 60.0,
            v => $"{v:0}",
            v => Settings.SetSunnyLengthBonus(v)));

        box.AddChild(Ui.Spacer(10));

        // 谱面分析（技巧雷达）
        box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.analysisSection"), 16));
        box.AddChild(Ui.Spacer(2));

        var analysisToggle = new SignalSwitch
        {
            Text = Ui.T("settings.showAnalysis"),
            ButtonPressed = Settings.ShowAnalysis,
        };
        analysisToggle.Toggled += on => Settings.SetShowAnalysis(on);
        box.AddChild(analysisToggle);

        var ppToggle = new SignalSwitch
        {
            Text = Ui.T("settings.showPp"),
            ButtonPressed = Settings.ShowPp,
        };
        ppToggle.Toggled += on => Settings.SetShowPp(on);
        box.AddChild(ppToggle);

        box.AddChild(Ui.MakeLabel(Ui.T("settings.analysisNote"), 14, TextDim, true));
        box.AddChild(Ui.Spacer(4));

        box.AddChild(MakeSettingSlider(
            "settings.radarMax",
            Settings.MinAnalysisRadarMax, Settings.MaxAnalysisRadarMax, 0.5,
            Settings.AnalysisRadarMax, 10.0,
            v => $"{v:0.0}",
            v => Settings.SetAnalysisRadarMax(v)));

        return panel;
    }

    /// <summary>通用「标题 + 滑条 + 数值」一行，带默认值恢复提示。</summary>
    private static HBoxContainer MakeSettingSlider(string labelKey, double min, double max, double step,
        double value, double defaultValue, Func<double, string> format, Action<double> setter)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(Ui.T(labelKey), 19, Ui.Text);
        label.CustomMinimumSize = new Vector2(240, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            CustomMinimumSize = new Vector2(300, 32),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(value);
        slider.WithDefault(defaultValue);
        row.AddChild(slider);

        double shown = slider.Value;
        var valueLabel = Ui.MakeLabel(format(shown), 19, Accent);
        valueLabel.CustomMinimumSize = new Vector2(96, 0);
        valueLabel.VerticalAlignment = VerticalAlignment.Center;
        valueLabel.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(valueLabel);

        slider.ValueChanged += v =>
        {
            setter(v);
            valueLabel.Text = format(v);
        };

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    // ---------- 曲库设置 ----------

    private FileDialog? _libraryFolderPicker;

    private PanelContainer MakeLibraryPanel()
    {
        var (panel, box) = MakeSection(Ui.T("settings.library"));

        box.AddChild(Ui.MakeLabel(Ui.T("settings.libraryNote"), 15, TextDim));
        box.AddChild(Ui.Spacer(4));

        var cacheMode = Ui.MakeOption();
        Ui.FillOption(cacheMode,
            Ui.T("settings.libraryCacheProcess"),
            Ui.T("settings.libraryCacheExternal"),
            Ui.T("settings.libraryCacheOff"));
        cacheMode.Selected = (int)Settings.SongLibraryCacheMode;
        cacheMode.ItemSelected += index => Settings.SetLibraryCacheMode(
            (Settings.LibraryCacheMode)Mathf.Clamp((int)index, 0, 2));
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.libraryCacheMode"), cacheMode));
        box.AddChild(Ui.MakeLabel(Ui.T("settings.libraryCacheNote"), 14, TextDim, true));
        box.AddChild(Ui.Spacer(8));

        var target = Ui.MakeOption();
        Ui.FillOption(target,
            Ui.T("settings.oszTargetMapset"),
            Ui.T("settings.oszTargetOsu"),
            Ui.T("settings.oszTargetLazer"));
        target.Selected = (int)Settings.OszTarget;
        target.ItemSelected += index =>
        {
            Settings.SetOszTarget((Settings.OszImportTarget)Mathf.Clamp((int)index, 0, 2));
            ShowSection(_section);
        };
        box.AddChild(Ui.MakeSettingRow(Ui.T("settings.oszTarget"), target));

        // 导入完成后是否立即刷新歌曲列表（默认开；关掉则保持旧行为）
        var autoRefresh = new SignalSwitch
        {
            Text = Ui.T("settings.importAutoRefresh"),
            ButtonPressed = Settings.ImportAutoRefresh,
            CustomMinimumSize = new Vector2(0, 40),
        };
        autoRefresh.Toggled += on => Settings.SetImportAutoRefresh(on);
        box.AddChild(autoRefresh);

        if (Settings.OszTarget == Settings.OszImportTarget.OsuSongs)
        {
            box.AddChild(MakePathRow(Ui.T("settings.osuSongsFolder"), Settings.OsuSongsFolder, path =>
            {
                Settings.SetOsuSongsFolder(path);
                ShowSection(_section);
            }));
            box.AddChild(Ui.MakeLabel(Ui.T("settings.osuSongsHint"), 14, TextDim));
        }
        else if (Settings.OszTarget == Settings.OszImportTarget.LazerData)
        {
            box.AddChild(MakePathRow(Ui.T("settings.lazerRoot"), Settings.LazerDataRoot, path =>
            {
                Settings.SetLazerDataRoot(path);
                ShowSection(_section);
            }));

            box.AddChild(Ui.Spacer(4));
            box.AddChild(Ui.MakeSectionTitle(Ui.T("settings.lazerRealms"), 17));
            box.AddChild(Ui.MakeLabel(Ui.T("settings.lazerRealmsHint"), 14, TextDim));

            var realmList = new VBoxContainer();
            realmList.AddThemeConstantOverride("separation", 4);
            box.AddChild(realmList);
            _ = LoadLazerRealmsAsync(realmList, Settings.LazerDataRoot);
        }

        return panel;
    }

    private int _realmScanVersion;

    /// <summary>扫描 lazer 数据目录可能很慢，放到后台填列表，不阻塞设置页打开。</summary>
    private async Task LoadLazerRealmsAsync(VBoxContainer container, string root)
    {
        int request = ++_realmScanVersion;
        var loading = Ui.MakeLabel(Ui.T("select.loading"), 15, TextDim);
        container.AddChild(loading);

        List<string> realms;
        try
        {
            realms = await Task.Run(() => LazerImporter.FindRealms(root, 2));
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer realm 列表扫描失败：{e.Message}");
            realms = new List<string>();
        }

        if (!IsInstanceValid(this) || !IsInstanceValid(container)
            || request != _realmScanVersion || !container.IsInsideTree())
            return;

        loading.QueueFree();

        if (realms.Count == 0)
        {
            container.AddChild(Ui.MakeLabel(Ui.T("settings.lazerNoRealms"), 15, TextDim));
            return;
        }

        foreach (var realm in realms)
        {
            string rel;
            try { rel = System.IO.Path.GetRelativePath(root, realm); }
            catch { rel = realm; }

            var check = new SignalSwitch
            {
                Text = rel,
                ButtonPressed = Settings.IsLazerRealmSelected(realm),
                CustomMinimumSize = new Vector2(0, 40),
            };
            check.Toggled += pressed => Settings.SetLazerRealmSelected(realm, pressed);
            container.AddChild(check);
        }
    }

    private HBoxContainer MakePathRow(string labelText, string path, Action<string> onPicked)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        row.AddThemeConstantOverride("separation", 16);

        var label = Ui.MakeLabel(labelText, 19, Ui.Text);
        label.CustomMinimumSize = new Vector2(200, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var value = Ui.MakeLabel(string.IsNullOrEmpty(path) ? "—" : path, 14, TextDim);
        value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        value.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        value.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(value);

        var pick = Ui.MakeButton(Ui.T("settings.chooseFolder"), () =>
        {
            PickLibraryFolder(labelText, path, onPicked);
        }, 15);
        pick.CustomMinimumSize = new Vector2(0, 40);
        pick.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(pick);

        return row;
    }

    private void PickLibraryFolder(string title, string initial, Action<string> onPicked)
    {
        if (_libraryFolderPicker != null)
        {
            _libraryFolderPicker.QueueFree();
            _libraryFolderPicker = null;
        }

        var dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = title,
            UseNativeDialog = true,
        };
        if (!string.IsNullOrWhiteSpace(initial) && System.IO.Directory.Exists(initial))
            dialog.CurrentDir = initial;

        dialog.DirSelected += path =>
        {
            dialog.QueueFree();
            _libraryFolderPicker = null;
            onPicked(path);
        };
        AddChild(dialog);
        _libraryFolderPicker = dialog;
        dialog.PopupCentered(new Vector2I(1000, 700));
    }

    // ---------- 通用 ----------

    /// <summary>统一的分区面板：标题 + 若干行。</summary>
    private static (PanelContainer Panel, VBoxContainer Box) MakeSection(string title)
    {
        var panel = Ui.MakeCard(Ui.Presets.CardBg, new Color("3a3329"), 22, 0);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Ui.Px(7));
        panel.AddChild(box);

        box.AddChild(Ui.MakeDisplayLabel(title, Ui.Fs(22), Colors.White));
        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.Spacer(Ui.Px(3)));
        return (panel, box);
    }

    private void SetStatus(string message, bool isError)
    {
        _statusLabel.Text = message;
        _statusLabel.AddThemeColorOverride("font_color", isError ? Ui.Danger : Accent);
        _statusTimer = 3.0;
    }

    public override void _Process(double delta)
    {
        // 搜索防抖：避免每敲一个字就重建所有设置面板
        if (_searchPending)
        {
            _searchTimer -= delta;
            if (_searchTimer <= 0)
            {
                _searchPending = false;
                ApplySearch(_pendingQuery);
            }
        }

        if (_statusTimer <= 0) return;
        _statusTimer -= delta;
        if (_statusTimer <= 0) _statusLabel.Text = "";
    }

    private void OnBackPressed() => Back();

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (key.Keycode == Key.Escape)
        {
            if (_searchEdit?.HasFocus() == true)
            {
                _searchEdit.ReleaseFocus();
                AcceptEvent();
                return;
            }

            OnBackPressed();
            AcceptEvent();
        }
    }
}
