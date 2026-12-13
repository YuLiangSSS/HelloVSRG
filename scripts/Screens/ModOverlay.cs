using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的 Mod 覆盖层。布局参考 osu!/Ez2Lazer 的 Mod 选择界面并做了适配：
/// <list type="bullet">
///   <item>左侧分类栏：按 <see cref="ModCategory"/> 过滤，并显示每类「已启用/总数」。</item>
///   <item>中间：可搜索的 Mod 卡片网格，按分类分区排列，卡片显示名称 + 说明，点击即启用/关闭。</item>
///   <item>右侧：所选 Mod 的参数自定义面板。</item>
///   <item>顶部：搜索框 + 预设（保存/载入整套配置）。</item>
/// </list>
/// 相比原来的「一条长列表」布局，分类分区 + 卡片网格 + 搜索在 Mod 变多后依然好找好用。
/// 不兼容规则仍写在每个 <see cref="ModDef.Incompatible"/> 里：选中一个 Mod 后，与它不兼容的 Mod 立即变灰不可选。
/// </summary>
public sealed partial class ModOverlay : Control
{
    private const float ColumnWidth = 268f;   // 单个 Mod 卡片宽度
    private const float SidebarWidth = 196f;  // 左侧分类栏宽度
    private const float DetailWidth = 372f;   // 右侧参数面板宽度

    private GameMods _mods = new();
    private string _selectedId = "";
    private string _searchTerm = "";
    private ModCategory? _categoryFilter;

    // 主体控件
    private VBoxContainer _sectionsBox = null!;
    private ScrollContainer _cardsScroll = null!;
    private LineEdit _searchEdit = null!;

    private VBoxContainer _detailBox = null!;
    private Label _detailTitle = null!;
    private Label _detailDesc = null!;
    private ScrollContainer _detailScroll = null!;
    private Button _detailControlTab = null!;
    private Button _detailOrderTab = null!;

    private enum DetailTab
    {
        Control,
        Order,
    }

    private DetailTab _detailTab = DetailTab.Control;

    // 顶部 / 侧栏
    private Label _activeChip = null!;
    private Button _allButton = null!;
    private readonly Dictionary<ModCategory, Button> _catButtons = new();

    // 数据视图
    private readonly List<ModCardView> _cards = new();
    private readonly Dictionary<ModCategory, List<ModCardView>> _cardsByCategory = new();
    private readonly Dictionary<ModCategory, Label> _sectionCountLabels = new();

    /// <summary>已启用 Mod 的启用顺序，用于「显示所有 Mod」时右侧的堆叠顺序。</summary>
    private readonly List<string> _activeOrder = new();

    // 悬停提示（自定义 tooltip：鼠标停一会儿后显示完整说明）
    private PanelContainer _tooltip = null!;
    private Label _tooltipTitle = null!;
    private Label _tooltipDesc = null!;
    private Timer _tooltipTimer = null!;
    private ModDef? _hoverDef;
    private PanelContainer _surface = null!;
    private SignalOverlayEffect _overlayEffect = null!;
    private bool _closing;

    // 预设
    private OptionButton _presetOption = null!;
    private LineEdit _presetName = null!;

    public event Action<GameMods>? Changed;

    public void Load(GameMods mods)
    {
        _mods = mods.Clone();
        if (_selectedId.Length == 0)
            _selectedId = ModRegistry.PanelToggles.FirstOrDefault()?.Id ?? "";
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        SetProcessUnhandledKeyInput(true);
        Visible = false;
        Build();
    }

    // =====================================================================
    // 构建
    // =====================================================================

    private void Build()
    {
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.72f) };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
        };
        AddChild(dim);

        // 用 MarginContainer 让卡片自适应窗口大小，而不是固定 1180×820。
        var margin = new MarginContainer();
        Ui.Fill(margin);
        margin.AddThemeConstantOverride("margin_left", 48);
        margin.AddThemeConstantOverride("margin_right", 48);
        margin.AddThemeConstantOverride("margin_top", 40);
        margin.AddThemeConstantOverride("margin_bottom", 40);
        AddChild(margin);

        var card = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.5f }, 22, 18);
        _surface = card;
        margin.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        card.AddChild(root);

        BuildHeader(root);
        BuildSearchRow(root);
        BuildPresetRow(root);

        // 主体：左侧分类栏 + 中间卡片网格 + 右侧参数面板
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 16);
        root.AddChild(body);

        BuildAllCards();          // 先建卡片视图（用于侧栏计数与分区）
        body.AddChild(BuildSidebar());
        body.AddChild(BuildCardsArea());
        body.AddChild(BuildDetailPanel());

        BuildTooltip();           // 最后添加，保证提示绘制在最上层

        _overlayEffect = new SignalOverlayEffect();
        Ui.Fill(_overlayEffect);
        AddChild(_overlayEffect);
    }

    private void BuildHeader(VBoxContainer root)
    {
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        root.AddChild(header);

        var title = Ui.MakeLabel(Ui.T("mods.menuTitle"), 26, Colors.White);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(title);

        var hint = Ui.MakeLabel(Ui.T("mods.menuHint"), 13, Ui.TextDim);
        hint.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(hint);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var reset = Ui.MakeGhostButton(Ui.T("mods.resetAll"), () =>
        {
            _mods = new GameMods();
            _activeOrder.Clear();
            Persist();
            RefreshCards();
            RebuildDetail();
        }, Ui.Fs(13));
        reset.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        header.AddChild(reset);

        var close = Ui.MakeOverlayCloseButton(Ui.T("help.close"), Close, Ui.Fs(13));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(close);
    }

    private void BuildSearchRow(VBoxContainer root)
    {
        var toolbar = new HBoxContainer();
        toolbar.AddThemeConstantOverride("separation", 10);
        root.AddChild(toolbar);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Ui.T("mods.searchPlaceholder"),
            CustomMinimumSize = new Vector2(0, 40),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
        };
        _searchEdit.TextChanged += text =>
        {
            _searchTerm = text ?? "";
            RebuildSections();
        };
        toolbar.AddChild(_searchEdit);

        _activeChip = Ui.MakeLabel("", 14, Ui.Accent);
        _activeChip.VerticalAlignment = VerticalAlignment.Center;
        _activeChip.CustomMinimumSize = new Vector2(96, 0);
        _activeChip.HorizontalAlignment = HorizontalAlignment.Right;
        toolbar.AddChild(_activeChip);
    }

    /// <summary>预设：把当前整套 Mod 配置（启用的 Mod + 参数 + 速率）保存成命名预设。</summary>
    private void BuildPresetRow(VBoxContainer root)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        root.AddChild(row);

        var presetLabel = Ui.MakeLabel(Ui.T("mods.preset"), 14, Ui.TextDim);
        presetLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(presetLabel);

        _presetOption = Ui.MakeOption(14);
        _presetOption.CustomMinimumSize = new Vector2(220, 0);
        _presetOption.ItemSelected += i =>
        {
            int idx = (int)i - 1;
            if (_presetName != null && idx >= 0 && idx < ModPresetStore.Items.Count)
                _presetName.Text = ModPresetStore.Items[idx].Name;
        };
        row.AddChild(_presetOption);

        var loadBtn = Ui.MakeGhostButton(Ui.T("mods.preset.load"), LoadSelectedPreset, Ui.Fs(12));
        loadBtn.CustomMinimumSize = new Vector2(0, Ui.Px(36));
        row.AddChild(loadBtn);

        var delBtn = Ui.MakeDangerButton(Ui.T("mods.preset.delete"), DeleteSelectedPreset, Ui.Fs(12));
        delBtn.CustomMinimumSize = new Vector2(0, Ui.Px(36));
        row.AddChild(delBtn);

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _presetName = new LineEdit
        {
            PlaceholderText = Ui.T("mods.preset.nameHint"),
            CustomMinimumSize = new Vector2(240, 38),
        };
        row.AddChild(_presetName);

        var savePresetBtn = Ui.MakePrimaryButton(Ui.T("mods.preset.save"), SavePresetFromUi, Ui.Fs(12), compact: true);
        savePresetBtn.CustomMinimumSize = new Vector2(Ui.Px(170), Ui.Px(36));
        row.AddChild(savePresetBtn);
    }

    private Control BuildSidebar()
    {
        var side = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(SidebarWidth, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        side.AddThemeConstantOverride("separation", 6);

        var cap = Ui.MakeLabel(Ui.T("mods.categoryTitle"), 13, Ui.TextDim);
        side.AddChild(cap);
        side.AddChild(Ui.Spacer(2));

        _allButton = MakeCategoryButton(Ui.T("mods.filterAll"), () =>
        {
            _categoryFilter = null;
            RebuildSections();
            UpdateCounts();
        });
        side.AddChild(_allButton);

        foreach (var cat in _cardsByCategory.Keys.OrderBy(c => (int)c))
        {
            var localCat = cat;
            var btn = MakeCategoryButton(CategoryName(localCat), () =>
            {
                _categoryFilter = localCat;
                RebuildSections();
                UpdateCounts();
            });
            _catButtons[localCat] = btn;
            side.AddChild(btn);
        }

        side.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        return side;
    }

    private Button MakeCategoryButton(string text, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(0, 40),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        b.AddThemeFontSizeOverride("font_size", 15);
        b.AddThemeConstantOverride("alignment", (int)HorizontalAlignment.Left);
        b.Pressed += onClick;
        return b;
    }

    private Control BuildCardsArea()
    {
        var wrap = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        wrap.AddThemeConstantOverride("separation", 8);

        _cardsScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        wrap.AddChild(_cardsScroll);

        _sectionsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _sectionsBox.AddThemeConstantOverride("separation", 10);
        _cardsScroll.AddChild(_sectionsBox);

        return wrap;
    }

    private Control BuildDetailPanel()
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(DetailWidth, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, Ui.Presets.CardBg, new Color("3a3329"), 1, 0, Ui.Px(18), Ui.Px(16)));

        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        panel.AddChild(v);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 6);
        _detailControlTab = MakeDetailTab(Ui.T("mods.tabControl"), DetailTab.Control);
        _detailOrderTab = MakeDetailTab(Ui.T("mods.tabOrder"), DetailTab.Order);
        tabs.AddChild(_detailControlTab);
        tabs.AddChild(_detailOrderTab);
        tabs.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        v.AddChild(tabs);

        _detailTitle = Ui.MakeLabel("", 20, Ui.Accent);
        v.AddChild(_detailTitle);

        _detailDesc = Ui.MakeLabel("", 13, Ui.TextDim);
        _detailDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_detailDesc);

        _detailScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        v.AddChild(_detailScroll);

        _detailBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detailBox.AddThemeConstantOverride("separation", 10);
        _detailScroll.AddChild(_detailBox);

        return panel;
    }

    private Button MakeDetailTab(string text, DetailTab tab)
    {
        var button = new Button
        {
            Text = text,
            ToggleMode = true,
            CustomMinimumSize = new Vector2(Ui.Px(96), Ui.Px(32)),
            FocusMode = FocusModeEnum.All,
        };
        button.AddThemeFontSizeOverride("font_size", Ui.Fs(13));
        button.Pressed += () => SwitchDetailTab(tab);
        return button;
    }

    private void SwitchDetailTab(DetailTab tab)
    {
        _detailTab = tab;
        RefreshDetailTabStyles();
        RebuildDetail();
    }

    private void RefreshDetailTabStyles()
    {
        StyleDetailTab(_detailControlTab, _detailTab == DetailTab.Control);
        StyleDetailTab(_detailOrderTab, _detailTab == DetailTab.Order);
    }

    private static void StyleDetailTab(Button button, bool selected)
    {
        var normal = Ui.Style(0,
            selected ? Ui.Presets.AccentCardBg : new Color("17110f"),
            selected ? Ui.Accent : new Color("3a3329"),
            1, 0, Ui.Px(10), Ui.Px(5));
        var hover = Ui.Style(0,
            selected ? Ui.Presets.AccentCardBg : Ui.Presets.CardBgHi,
            selected ? Ui.Accent : Ui.Accent with { A = 0.55f },
            1, 0, Ui.Px(10), Ui.Px(5));
        foreach (string state in new[] { "normal", "hover", "pressed" })
            button.AddThemeStyleboxOverride(state, state == "hover" ? hover : normal);
        button.AddThemeColorOverride("font_color", selected ? Ui.Accent : Ui.Text);
        button.AddThemeColorOverride("font_hover_color", selected ? Ui.Accent : Colors.White);
        button.AddThemeColorOverride("font_pressed_color", selected ? Ui.Accent : Colors.White);
        button.SetPressedNoSignal(selected);
    }

    // =====================================================================
    // 悬停提示
    // =====================================================================

    private void BuildTooltip()
    {
        _tooltipTimer = new Timer { OneShot = true, WaitTime = 0.5, Autostart = false };
        _tooltipTimer.Timeout += ShowTooltip;
        AddChild(_tooltipTimer);

        _tooltip = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = 200,
        };
        _tooltip.AddThemeStyleboxOverride("panel",
            Ui.Style(0, Ui.Presets.CardBg, Ui.Accent with { A = 0.7f }, 1, Ui.Px(3), Ui.Px(16), Ui.Px(13)));

        var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        v.AddThemeConstantOverride("separation", 4);
        _tooltip.AddChild(v);

        _tooltipTitle = Ui.MakeLabel("", 16, Ui.Accent);
        _tooltipTitle.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(_tooltipTitle);

        _tooltipDesc = Ui.MakeLabel("", 13, Ui.Text);
        _tooltipDesc.MouseFilter = MouseFilterEnum.Ignore;
        _tooltipDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tooltipDesc.CustomMinimumSize = new Vector2(320, 0);
        v.AddChild(_tooltipDesc);

        AddChild(_tooltip);
    }

    private void OnCardHoverEnter(ModDef def)
    {
        _hoverDef = def;
        _tooltipTimer?.Start();
    }

    private void OnCardHoverExit(ModDef def)
    {
        if (_hoverDef == def) HideTooltip();
    }

    private void ShowTooltip()
    {
        if (!Visible || _hoverDef == null || _tooltip == null || !IsInstanceValid(_tooltip)) return;

        var def = _hoverDef;
        if (ModRegistry.Find(def.Id) == null) return;

        _tooltipTitle.Text = Ui.T(def.NameKey);
        _tooltipTitle.AddThemeColorOverride("font_color", CategoryAccent(def.Category));
        _tooltipDesc.Text = Ui.T(def.DescKey);

        var need = _tooltip.GetCombinedMinimumSize();
        _tooltip.Size = need;

        // 默认放在鼠标右下角；靠近屏幕边缘时翻到另一侧，最后再夹到视口内。
        float pad = 10f;
        Vector2 m = GetLocalMousePosition();
        float x = m.X + 18f;
        float y = m.Y + 22f;
        if (x + need.X > Size.X - pad) x = m.X - 18f - need.X;
        if (y + need.Y > Size.Y - pad) y = m.Y - 22f - need.Y;

        float maxX = Math.Max(pad, Size.X - need.X - pad);
        float maxY = Math.Max(pad, Size.Y - need.Y - pad);
        x = Mathf.Clamp(x, pad, maxX);
        y = Mathf.Clamp(y, pad, maxY);

        _tooltip.Position = new Vector2(x, y);
        _tooltip.Visible = true;
        _tooltip.MoveToFront();
    }

    private void HideTooltip()
    {
        _hoverDef = null;
        _tooltipTimer?.Stop();
        if (_tooltip != null && IsInstanceValid(_tooltip)) _tooltip.Visible = false;
    }

    // =====================================================================
    // 卡片
    // =====================================================================

    private void BuildAllCards()
    {
        _cards.Clear();
        _cardsByCategory.Clear();

        foreach (var def in ModRegistry.PanelToggles)
        {
            var view = BuildModCard(def);
            _cards.Add(view);
            if (!_cardsByCategory.TryGetValue(def.Category, out var list))
            {
                list = new List<ModCardView>();
                _cardsByCategory[def.Category] = list;
            }
            list.Add(view);
        }
    }

    private ModCardView BuildModCard(ModDef def)
    {
        Color accent = CategoryAccent(def.Category);

        var root = new PanelContainer
        {
            CustomMinimumSize = new Vector2(ColumnWidth, 0),
            MouseFilter = MouseFilterEnum.Stop,
        };

        var normal = Ui.Style(0, Ui.Presets.CardBg, new Color("3a3329"), 1, Ui.Px(3), Ui.Px(14), Ui.Px(10));
        var hover = Ui.Style(0, Ui.Presets.CardBgHi, accent with { A = 0.62f }, 1, Ui.Px(3), Ui.Px(14), Ui.Px(10));
        var active = Ui.Style(0, Ui.Presets.CardBg.Lerp(accent, 0.20f), accent with { A = 0.85f }, 1, Ui.Px(3), Ui.Px(14), Ui.Px(10));
        var blocked = Ui.Style(0, new Color("14110d"), new Color("342e26"), 1, Ui.Px(3), Ui.Px(14), Ui.Px(10));

        var vbox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 2);
        root.AddChild(vbox);

        var top = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        top.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(top);

        var marker = Ui.MakeLabel("○", 15, Ui.TextDim);
        marker.MouseFilter = MouseFilterEnum.Ignore;
        marker.VerticalAlignment = VerticalAlignment.Center;
        marker.CustomMinimumSize = new Vector2(18, 0);
        top.AddChild(marker);

        var name = Ui.MakeLabel(Ui.T(def.NameKey), 16, Ui.Text);
        name.MouseFilter = MouseFilterEnum.Ignore;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.ClipText = true;
        name.VerticalAlignment = VerticalAlignment.Center;
        top.AddChild(name);

        Label? gear = null;
        if (def.Options.Count > 0)
        {
            gear = Ui.MakeLabel("⚙", 13, Ui.TextDim);
            gear.MouseFilter = MouseFilterEnum.Ignore;
            gear.VerticalAlignment = VerticalAlignment.Center;
            top.AddChild(gear);
        }

        var desc = Ui.MakeLabel(Ui.T(def.DescKey), 12, Ui.TextDim);
        desc.MouseFilter = MouseFilterEnum.Ignore;
        desc.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        desc.ClipText = true;
        vbox.AddChild(desc);

        var view = new ModCardView
        {
            Def = def,
            Root = root,
            Marker = marker,
            NameLabel = name,
            DescLabel = desc,
            Gear = gear,
            NormalStyle = normal,
            HoverStyle = hover,
            ActiveStyle = active,
            BlockedStyle = blocked,
        };

        root.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                OnCardClicked(def);
        };
        root.MouseEntered += () =>
        {
            view.Hovered = true;
            ApplyCardVisual(view);
            OnCardHoverEnter(def);
        };
        root.MouseExited += () =>
        {
            view.Hovered = false;
            ApplyCardVisual(view);
            OnCardHoverExit(def);
        };

        return view;
    }

    private void ApplyCardVisual(ModCardView v)
    {
        bool active = _mods.IsActive(v.Def.Id);
        bool blocked = IsBlocked(v.Def);
        Color accent = CategoryAccent(v.Def.Category);

        StyleBoxFlat sb = blocked ? v.BlockedStyle
            : active ? v.ActiveStyle
            : v.Hovered ? v.HoverStyle
            : v.NormalStyle;
        v.Root.AddThemeStyleboxOverride("panel", sb);

        v.Marker.Text = active ? "✓" : blocked ? "✕" : "○";
        v.Marker.AddThemeColorOverride("font_color",
            active ? accent : blocked ? Ui.Danger with { A = 0.6f } : Ui.TextDim);
        v.NameLabel.AddThemeColorOverride("font_color",
            active ? accent : blocked ? Ui.TextDim : Ui.Text);
        v.DescLabel.AddThemeColorOverride("font_color",
            blocked ? Ui.TextDim with { A = 0.58f } : Ui.TextDim);
        if (v.Gear != null)
            v.Gear.AddThemeColorOverride("font_color", active ? accent : Ui.TextDim);
    }

    private void OnCardClicked(ModDef def)
    {
        HideTooltip();
        _selectedId = def.Id;
        SetModActive(def, !_mods.IsActive(def.Id));
    }

    private void SetModActive(ModDef def, bool on)
    {
        if (on && IsBlocked(def))
        {
            RefreshCards();
            RebuildDetail();
            return;
        }

        _mods.SetActive(def.Id, on);
        if (on)
        {
            if (!_activeOrder.Contains(def.Id)) _activeOrder.Add(def.Id);
            DisableIncompatible(def);
        }
        else
        {
            _activeOrder.Remove(def.Id);
        }
        Persist();
        RefreshCards();
        RebuildDetail();
    }

    // =====================================================================
    // 分区 / 过滤
    // =====================================================================

    private void RebuildSections()
    {
        if (_sectionsBox == null) return;

        DetachCardsAndClearSections();

        foreach (var kv in _cardsByCategory.OrderBy(k => (int)k.Key))
        {
            var cat = kv.Key;
            if (_categoryFilter != null && _categoryFilter != cat) continue;

            var visible = kv.Value.Where(v => MatchesSearch(v.Def)).ToList();
            if (visible.Count == 0) continue;

            _sectionsBox.AddChild(BuildSectionHeader(cat));
            _sectionsBox.AddChild(BuildFlow(visible));
            _sectionsBox.AddChild(Ui.Spacer(2));
        }

        if (_sectionsBox.GetChildCount() == 0)
            _sectionsBox.AddChild(Ui.MakeLabel(Ui.T("mods.noMatch"), 15, Ui.TextDim));

        UpdateCounts();
    }

    private HFlowContainer BuildFlow(IReadOnlyList<ModCardView> views)
    {
        var flow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        flow.AddThemeConstantOverride("h_separation", 10);
        flow.AddThemeConstantOverride("v_separation", 10);
        foreach (var v in views) flow.AddChild(v.Root);
        return flow;
    }

    private Control BuildSectionHeader(ModCategory cat)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 30) };
        row.AddThemeConstantOverride("separation", 10);

        var bar = new ColorRect
        {
            Color = CategoryAccent(cat),
            CustomMinimumSize = new Vector2(4, 0),
            SizeFlagsVertical = SizeFlags.Fill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(bar);

        var name = Ui.MakeLabel(CategoryName(cat), 18, CategoryAccent(cat));
        name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(name);

        var count = Ui.MakeLabel("", 13, Ui.TextDim);
        count.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(count);
        _sectionCountLabels[cat] = count;

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    /// <summary>把卡片从旧父节点摘下（保留实例），再清空分区容器，避免重建时释放卡片。</summary>
    private void DetachCardsAndClearSections()
    {
        HideTooltip();

        foreach (var v in _cards)
        {
            if (v.Root.GetParent() is { } parent)
                parent.RemoveChild(v.Root);
        }

        foreach (Node child in _sectionsBox.GetChildren())
        {
            _sectionsBox.RemoveChild(child);
            child.QueueFree();
        }

        _sectionCountLabels.Clear();
    }

    private bool MatchesSearch(ModDef def)
    {
        string q = _searchTerm.Trim().ToLowerInvariant();
        if (q.Length == 0) return true;

        return Ui.T(def.NameKey).ToLowerInvariant().Contains(q)
            || def.Id.ToLowerInvariant().Contains(q)
            || Ui.T(def.DescKey).ToLowerInvariant().Contains(q)
            || CategoryName(def.Category).ToLowerInvariant().Contains(q);
    }

    private void RefreshCards()
    {
        foreach (var v in _cards) ApplyCardVisual(v);
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        int total = _cards.Count;
        int active = _cards.Count(v => _mods.IsActive(v.Def.Id));

        if (_activeChip != null)
            _activeChip.Text = Ui.T("mods.activeCount", active);

        if (_allButton != null)
        {
            _allButton.Text = $"{Ui.T("mods.filterAll")}   {active}/{total}";
            RestyleCategoryButton(_allButton, _categoryFilter == null, Ui.Accent);
        }

        foreach (var kv in _catButtons)
        {
            if (!_cardsByCategory.TryGetValue(kv.Key, out var list)) continue;
            int a = list.Count(v => _mods.IsActive(v.Def.Id));
            kv.Value.Text = $"{CategoryName(kv.Key)}   {a}/{list.Count}";
            RestyleCategoryButton(kv.Value, _categoryFilter == kv.Key, CategoryAccent(kv.Key));
        }

        foreach (var kv in _sectionCountLabels)
        {
            if (!_cardsByCategory.TryGetValue(kv.Key, out var list)) continue;
            int a = list.Count(v => _mods.IsActive(v.Def.Id));
            kv.Value.Text = $"{a}/{list.Count}";
        }
    }

    private static void RestyleCategoryButton(Button b, bool selected, Color accent)
    {
        if (selected)
        {
            var sb = Ui.Style(0, Ui.Presets.AccentCardBg, accent, 1, Ui.Px(3), Ui.Px(14), Ui.Px(9));
            b.AddThemeStyleboxOverride("normal", sb);
            b.AddThemeStyleboxOverride("hover", sb);
            b.AddThemeColorOverride("font_color", accent);
            b.AddThemeColorOverride("font_hover_color", accent);
            b.AddThemeColorOverride("font_pressed_color", accent);
        }
        else
        {
            b.RemoveThemeStyleboxOverride("normal");
            b.RemoveThemeStyleboxOverride("hover");
            b.RemoveThemeColorOverride("font_color");
            b.RemoveThemeColorOverride("font_hover_color");
            b.RemoveThemeColorOverride("font_pressed_color");
        }
    }

    // =====================================================================
    // 打开 / 关闭
    // =====================================================================

    public void Open()
    {
        if (_closing) return;
        if (_selectedId.Length == 0)
            _selectedId = ModRegistry.PanelToggles.FirstOrDefault()?.Id ?? "";

        _categoryFilter = null;
        _searchTerm = "";
        if (_searchEdit != null) _searchEdit.Text = "";

        RebuildActiveOrderFromMods();
        HideTooltip();
        RebuildPresetOption();
        RebuildSections();
        RefreshCards();
        RebuildDetail();

        _overlayEffect.Open(this, _surface);
    }

    public void Close()
    {
        if (_closing || !Visible) return;
        _closing = true;
        HideTooltip();
        Changed?.Invoke(_mods.Clone());
        if (!_overlayEffect.Close(this, _surface, () => _closing = false))
            _closing = false;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Visible || _closing) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            Close();
            AcceptEvent();
        }
    }

    private void Persist() => Changed?.Invoke(_mods.Clone());

    // =====================================================================
    // 预设
    // =====================================================================

    private void RebuildPresetOption()
    {
        if (_presetOption == null) return;

        ModPresetStore.EnsureLoaded();
        _presetOption.Clear();
        _presetOption.AddItem(Ui.T("mods.preset.none"));
        foreach (var p in ModPresetStore.Items) _presetOption.AddItem(p.Name);
        _presetOption.Selected = 0;
    }

    private int SelectedPresetIndex => _presetOption == null ? -1 : _presetOption.Selected - 1;

    private void LoadSelectedPreset()
    {
        int idx = SelectedPresetIndex;
        if (idx < 0 || idx >= ModPresetStore.Items.Count) return;

        var preset = ModPresetStore.Items[idx];
        var loaded = GameMods.FromStorage(preset.Label);
        loaded.Autoplay = false;
        _mods = loaded;
        RebuildActiveOrderFromMods();

        _selectedId = ModRegistry.PanelToggles.FirstOrDefault()?.Id ?? _selectedId;
        Persist();
        RefreshCards();
        RebuildDetail();
        if (_presetName != null) _presetName.Text = preset.Name;
    }

    private void DeleteSelectedPreset()
    {
        int idx = SelectedPresetIndex;
        if (idx < 0 || idx >= ModPresetStore.Items.Count) return;

        ModPresetStore.RemoveAt(idx);
        RebuildPresetOption();
        if (_presetName != null) _presetName.Text = "";
    }

    private void SavePresetFromUi()
    {
        string name = (_presetName?.Text ?? "").Trim();
        int idx = SelectedPresetIndex;
        if (name.Length == 0)
        {
            name = idx >= 0 && idx < ModPresetStore.Items.Count
                ? ModPresetStore.Items[idx].Name
                : Ui.T("mods.preset.autoName", ModPresetStore.Items.Count + 1);
        }

        var clone = _mods.Clone();
        clone.Autoplay = false;
        ModPresetStore.AddOrUpdate(name, clone.StorageLabel());

        RebuildPresetOption();
        int newIdx = ModPresetStore.IndexOf(name);
        if (_presetOption != null && newIdx >= 0) _presetOption.Selected = newIdx + 1;
        if (_presetName != null) _presetName.Text = name;
    }

    // =====================================================================
    // 参数面板
    // =====================================================================

    private void RebuildDetail()
    {
        if (_detailBox == null) return;
        foreach (var child in _detailBox.GetChildren()) { _detailBox.RemoveChild(child); child.QueueFree(); }

        RefreshDetailTabStyles();

        if (_detailTab == DetailTab.Order)
        {
            BuildOrderTab();
            return;
        }

        bool showAll = Settings.ModPanelShowAll;
        bool hideDesc = Settings.ModPanelHideDesc;

        // ---- 单 Mod 模式：只显示当前选中的 Mod ----
        if (!showAll)
        {
            var def = ModRegistry.Find(_selectedId);
            if (def == null)
            {
                _detailTitle.Text = Ui.T("mods.noSelection");
                _detailTitle.AddThemeColorOverride("font_color", Ui.Accent);
                _detailDesc.Text = Ui.T("mods.selectHint");
                _detailDesc.Visible = true;
                return;
            }

            _detailTitle.Text = Ui.T(def.NameKey);
            _detailTitle.AddThemeColorOverride("font_color", CategoryAccent(def.Category));
            _detailDesc.Text = Ui.T(def.DescKey);
            _detailDesc.Visible = !hideDesc;

            _detailBox.AddChild(ToggleRow("mods.enable", _mods.IsActive(def.Id), on => SetModActive(def, on)));
            AddIncompatibleNote(def);
            foreach (var opt in def.Options)
                _detailBox.AddChild(BuildOptionRow(def, opt));
            if (def.Options.Count == 0)
                _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.noOptions"), 13, Ui.TextDim));
            return;
        }

        // ---- 显示所有 Mod 模式：按启用顺序堆叠每个 Mod 的一组参数 ----
        _detailTitle.Text = Ui.T("mods.detailTitle");
        _detailTitle.AddThemeColorOverride("font_color", Ui.Accent);
        _detailDesc.Visible = false;

        var defs = BuildDetailDefs();
        if (defs.Count == 0)
        {
            _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.selectHint"), 13, Ui.TextDim));
            return;
        }

        bool first = true;
        foreach (var def in defs)
        {
            if (!first) _detailBox.AddChild(MakeDivider());
            first = false;

            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", 8);
            var name = Ui.MakeLabel(Ui.T(def.NameKey), 17, CategoryAccent(def.Category));
            name.VerticalAlignment = VerticalAlignment.Center;
            header.AddChild(name);
            header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _detailBox.AddChild(header);

            if (!hideDesc)
            {
                var d = Ui.MakeLabel(Ui.T(def.DescKey), 12, Ui.TextDim);
                d.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _detailBox.AddChild(d);
            }

            _detailBox.AddChild(ToggleRow("mods.enable", _mods.IsActive(def.Id), on => SetModActive(def, on)));
            AddIncompatibleNote(def);
            foreach (var opt in def.Options)
                _detailBox.AddChild(BuildOptionRow(def, opt));
            if (def.Options.Count == 0)
                _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.noOptions"), 12, Ui.TextDim));
        }
    }

    /// <summary>右侧「Mod 列表」页：按执行顺序排列，越靠上越先执行。</summary>
    private void BuildOrderTab()
    {
        _detailTitle.Text = Ui.T("mods.orderTitle");
        _detailTitle.AddThemeColorOverride("font_color", Ui.Accent);
        _detailDesc.Text = Ui.T("mods.orderHint");
        _detailDesc.Visible = true;

        var ids = _mods.ActiveOrder;
        if (ids.Count == 0)
        {
            _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.orderEmpty"), 13, Ui.TextDim));
            return;
        }

        var ordered = new List<ModDef>();
        foreach (var id in ids)
        {
            var def = ModRegistry.Find(id);
            if (def != null && _mods.IsActive(id)) ordered.Add(def);
        }
        if (ordered.Count == 0)
        {
            _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.orderEmpty"), 13, Ui.TextDim));
            return;
        }

        for (int i = 0; i < ordered.Count; i++)
        {
            var def = ordered[i];
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
            row.AddThemeConstantOverride("separation", Ui.Px(7));

            var index = Ui.MakeMonoLabel($"{i + 1:00}", Ui.Fs(10), Ui.TextDim);
            index.CustomMinimumSize = new Vector2(Ui.Px(24), 0);
            index.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(index);

            var name = Ui.MakeLabel(Ui.T(def.NameKey), Ui.Fs(15), CategoryAccent(def.Category));
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.VerticalAlignment = VerticalAlignment.Center;
            name.ClipText = true;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(name);

            var up = Ui.MakeGhostButton("∧", () => MoveActiveMod(def.Id, -1), Ui.Fs(12));
            up.CustomMinimumSize = new Vector2(Ui.Px(32), Ui.Px(30));
            up.TooltipText = Ui.T("mods.moveUp");
            up.Disabled = i == 0;
            row.AddChild(up);

            var down = Ui.MakeGhostButton("∨", () => MoveActiveMod(def.Id, 1), Ui.Fs(12));
            down.CustomMinimumSize = new Vector2(Ui.Px(32), Ui.Px(30));
            down.TooltipText = Ui.T("mods.moveDown");
            down.Disabled = i == ordered.Count - 1;
            row.AddChild(down);

            _detailBox.AddChild(row);
            if (i < ordered.Count - 1) _detailBox.AddChild(MakeDivider());
        }
    }

    private void MoveActiveMod(string id, int delta)
    {
        if (!_mods.MoveActive(id, delta)) return;
        Persist();
        RebuildActiveOrderFromMods();
        RebuildDetail();
    }

    /// <summary>「显示所有 Mod」模式下右侧渲染的 Mod：按执行顺序排列。</summary>
    private List<ModDef> BuildDetailDefs()
    {
        var list = new List<ModDef>();

        foreach (var id in _activeOrder)
        {
            var d = ModRegistry.Find(id);
            if (d != null && _mods.IsActive(id) && !list.Contains(d)) list.Add(d);
        }
        foreach (var id in _mods.ActiveIds)
        {
            var d = ModRegistry.Find(id);
            if (d != null && _mods.IsActive(id) && !list.Contains(d)) list.Add(d);
        }

        var sel = ModRegistry.Find(_selectedId);
        if (sel != null && !list.Contains(sel)) list.Add(sel);
        return list;
    }

    private void AddIncompatibleNote(ModDef def)
    {
        if (def.Incompatible.Length == 0) return;
        var others = def.Incompatible.Where(x => !string.Equals(x, def.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (others.Length == 0) return;

        var note = Ui.MakeLabel(Ui.T("mods.incompatibleWith",
            string.Join(" / ", others.Select(ModRegistry.NameOf))), 13, Ui.Danger);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detailBox.AddChild(note);
    }

    private static Control MakeDivider()
    {
        var wrap = new VBoxContainer();
        wrap.AddThemeConstantOverride("separation", 2);
        wrap.AddChild(new ColorRect
        {
            Color = new Color(1, 1, 1, 0.08f),
            CustomMinimumSize = new Vector2(0, 1),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        return wrap;
    }

    private void RebuildActiveOrderFromMods()
    {
        _activeOrder.Clear();
        foreach (var id in _mods.ActiveOrder)
            if (_mods.IsActive(id)) _activeOrder.Add(id);
        foreach (var id in _mods.ActiveIds)
            if (!_activeOrder.Contains(id, StringComparer.OrdinalIgnoreCase)) _activeOrder.Add(id);
    }

    private Control BuildOptionRow(ModDef def, ModOption opt)
    {
        switch (opt.Type)
        {
            case ModOptionType.Toggle:
                return ToggleRow(opt.LabelKey, _mods.GetBool(def.Id, opt.Id, opt.DefaultText == "1"), on =>
                {
                    _mods.SetText(def.Id, opt.Id, on ? "1" : "0");
                    Persist();
                });

            case ModOptionType.Text:
            {
                var box = new VBoxContainer();
                box.AddChild(Ui.MakeLabel(Ui.T(opt.LabelKey), 14, Ui.Text));
                var edit = new LineEdit
                {
                    Text = _mods.GetText(def.Id, opt.Id, opt.DefaultText),
                    CustomMinimumSize = new Vector2(0, 38),
                    PlaceholderText = opt.Id == "seed" ? Ui.T("mods.seedPlaceholder") : "",
                };
                edit.TextChanged += text =>
                {
                    _mods.SetText(def.Id, opt.Id, text);
                    Persist();
                };
                box.AddChild(edit);
                if (opt.Id == "seed")
                    box.AddChild(Ui.MakeLabel(Ui.T("mods.seedNote"), 12, Ui.TextDim));
                return box;
            }

            case ModOptionType.Choice:
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
                row.AddThemeConstantOverride("separation", 10);

                var label = Ui.MakeLabel(Ui.T(opt.LabelKey), 14, Ui.Text);
                label.CustomMinimumSize = new Vector2(120, 0);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(label);

                var option = Ui.MakeOption(14);
                option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                var labels = opt.Choices.Select(c => Ui.T(c.LabelKey)).ToArray();
                Ui.FillOption(option, labels);

                string currentValue = _mods.GetText(def.Id, opt.Id, opt.DefaultText);
                int selected = Array.FindIndex(opt.Choices, c => c.Value == currentValue);
                option.Selected = selected >= 0 ? selected : 0;
                option.ItemSelected += index =>
                {
                    int i = Mathf.Clamp((int)index, 0, opt.Choices.Length - 1);
                    _mods.SetText(def.Id, opt.Id, opt.Choices[i].Value);
                    Persist();
                };

                row.AddChild(option);
                return row;
            }

            case ModOptionType.Color:
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
                row.AddThemeConstantOverride("separation", 10);

                var label = Ui.MakeLabel(Ui.T(opt.LabelKey), 14, Ui.Text);
                label.CustomMinimumSize = new Vector2(120, 0);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(label);

                var picker = new ColorPickerButton
                {
                    Color = ParseHexColor(_mods.GetText(def.Id, opt.Id, opt.DefaultText)),
                    CustomMinimumSize = new Vector2(160, 36),
                };
                picker.ColorChanged += c =>
                {
                    _mods.SetText(def.Id, opt.Id, "#" + c.ToHtml(false));
                    Persist();
                };
                row.AddChild(picker);

                row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                return row;
            }

            default:
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
                row.AddThemeConstantOverride("separation", 10);

                var label = Ui.MakeLabel(Ui.T(opt.LabelKey), 14, Ui.Text);
                label.CustomMinimumSize = new Vector2(120, 0);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(label);

                bool isInt = opt.Type == ModOptionType.Int;
                var slider = new ValueSlider
                {
                    MinValue = opt.Min,
                    MaxValue = opt.Max,
                    Step = opt.Step <= 0 ? 1 : opt.Step,
                    CustomMinimumSize = new Vector2(140, 28),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                };
                double current = isInt ? _mods.GetInt(def.Id, opt.Id, int.Parse(opt.DefaultText))
                                       : _mods.GetFloat(def.Id, opt.Id, double.Parse(opt.DefaultText, System.Globalization.CultureInfo.InvariantCulture));
                slider.SetValueSilent(current);
                row.AddChild(slider);

                var value = Ui.MakeLabel(isInt ? $"{current:0}" : $"{current:0.###}", 13, Ui.Accent);
                value.CustomMinimumSize = new Vector2(56, 0);
                value.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(value);

                slider.ValueChanged += v =>
                {
                    if (isInt)
                    {
                        int iv = (int)Math.Round(v);
                        _mods.SetText(def.Id, opt.Id, iv.ToString());
                        value.Text = $"{iv:0}";
                    }
                    else
                    {
                        _mods.SetText(def.Id, opt.Id, v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                        value.Text = $"{v:0.###}";
                    }
                    Persist();
                };

                return row;
            }
        }
    }

    private static Control ToggleRow(string labelKey, bool value, Action<bool> onChange)
    {
        var box = new SignalSwitch { Text = Ui.T(labelKey), ButtonPressed = value };
        box.AddThemeFontSizeOverride("font_size", 15);
        box.Toggled += on => onChange(on);
        return box;
    }

    // =====================================================================
    // 不兼容
    // =====================================================================

    private bool IsBlocked(ModDef def)
    {
        if (_mods.IsActive(def.Id)) return false;

        foreach (var other in ModRegistry.All)
        {
            if (other.Id == def.Id || !_mods.IsActive(other.Id)) continue;
            if (other.Incompatible.Contains(def.Id, StringComparer.OrdinalIgnoreCase) ||
                def.Incompatible.Contains(other.Id, StringComparer.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void DisableIncompatible(ModDef def)
    {
        foreach (var other in ModRegistry.All)
        {
            if (other.Id == def.Id || !_mods.IsActive(other.Id)) continue;
            if (other.Incompatible.Contains(def.Id, StringComparer.OrdinalIgnoreCase) ||
                def.Incompatible.Contains(other.Id, StringComparer.OrdinalIgnoreCase))
            {
                _mods.SetActive(other.Id, false);
                _activeOrder.Remove(other.Id);
            }
        }
    }

    // =====================================================================
    // 工具
    // =====================================================================

    private static Color ParseHexColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Colors.White;
        string s = text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        try { return Color.FromHtml(s); }
        catch { return Colors.White; }
    }

    private static string CategoryName(ModCategory category) => category switch
    {
        ModCategory.Rate => Ui.T("mods.cat.rate"),
        ModCategory.Mirror => Ui.T("mods.cat.mirror"),
        ModCategory.Random => Ui.T("mods.cat.random"),
        ModCategory.Convert => Ui.T("mods.cat.convert"),
        ModCategory.LN => Ui.T("mods.cat.ln"),
        ModCategory.Visual => Ui.T("mods.cat.visual"),
        ModCategory.Gameplay => Ui.T("mods.cat.gameplay"),
        ModCategory.Fun => Ui.T("mods.cat.fun"),
        _ => category.ToString(),
    };

    /// <summary>每个分类的主题色，用于分区标题、卡片高亮与侧栏，方便快速辨认。</summary>
    private static Color CategoryAccent(ModCategory category) => category switch
    {
        ModCategory.Rate => Ui.Accent,
        ModCategory.Mirror => Ui.Success,
        ModCategory.Random => new Color("b9a7ff"),
        ModCategory.Convert => new Color("ffb454"),
        ModCategory.LN => Ui.Success,
        ModCategory.Visual => Ui.Pink,
        ModCategory.Gameplay => Ui.Gold,
        ModCategory.Fun => new Color("ffe26b"),
        _ => Ui.Accent,
    };

    private sealed class ModCardView
    {
        public ModDef Def = null!;
        public PanelContainer Root = null!;
        public Label Marker = null!;
        public Label NameLabel = null!;
        public Label DescLabel = null!;
        public Label? Gear;
        public StyleBoxFlat NormalStyle = null!;
        public StyleBoxFlat HoverStyle = null!;
        public StyleBoxFlat ActiveStyle = null!;
        public StyleBoxFlat BlockedStyle = null!;
        public bool Hovered;
    }
}
