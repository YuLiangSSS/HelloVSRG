using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.Play;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// HUD 编辑器（B 档）。参考 YAVSRG 的 EditHUD：
/// 编辑器本身是一个跑自动回放的完整游玩界面，元素直接叠在真实画面上。
///
/// 功能：
/// - 自动回放背景（真实判定集、真实 HUD 更新）
/// - 元素选中（点击）与拖拽（鼠标按住移动）
/// - 拖拽吸附到 5px 网格
/// - 键盘方向键微调（Shift = 大步进）
/// - 元素开关与透明度等参数即时生效
/// - 保存到皮肤目录 hud.json
/// </summary>
public sealed partial class HudEditorScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    public Action? OnBack { get; set; }

    private SkinInfo? _skin;
    private HudConfig _config = new();
    private JudgeSet _judgeSet = JudgeDefaults.OsuMania(8);

    /// <summary>回放引擎。</summary>
    private Autoplay? _autoplay;

    private PlayScreen? _play;

    /// <summary>当前选中的元素。</summary>
    private HudLayout.Element _selected = HudLayout.Element.JudgeCounter;

    /// <summary>是否正在拖拽。</summary>
    private bool _dragging;

    /// <summary>拖拽起始偏移（避免点击瞬间跳动）。</summary>
    private Vector2 _dragStart;

    private Label _statusLabel = null!;
    private double _statusTimer;
    private VBoxContainer _propBox = null!;
    private LineEdit _presetName = null!;

    private enum EditorPage
    {
        Hud,
        Skin,
        Elements,
        Parameters,
    }

    private EditorPage _editorPage = EditorPage.Hud;
    private VBoxContainer _hudPage = null!;
    private VBoxContainer _skinPage = null!;
    private VBoxContainer _elementsPage = null!;
    private VBoxContainer _parametersPage = null!;
    private SkinEditorScreen _skinEditor = null!;
    private SkinElementControlPanel _elementPanel = null!;
    private SkinParameterControlPanel _parameterPanel = null!;
    private Button _hudTab = null!;
    private Button _skinTab = null!;
    private Button _elementsTab = null!;
    private Button _parametersTab = null!;

    private Control _header = null!;
    private Control _leftPanel = null!;
    private Control _playAspect = null!;
    private Control _playHolder = null!;
    private Control _playHolderParent = null!;
    private Control _fullscreenOverlay = null!;
    private Control _fullscreenAnim = null!;
    private Button _fullscreenButton = null!;
    private Button _exitFullscreenButton = null!;
    private bool _isFullscreen;
    private Rect2 _fullscreenSmallRect;

    private const float FullscreenDuration = 0.34f;
    private const float ChromeFadeDuration = 0.18f;

    /// <summary>从选歌界面的「皮肤编辑」进入时，直接打开皮肤页。</summary>
    public bool StartOnSkinPage { get; set; }

    /// <summary>
    /// 从暂停菜单进入时传入的暂停中 PlayScreen：直接用它当预览（同一个实例，冻结原状），
    /// 不新建自动回放、不播放任何音频。
    /// </summary>
    public PlayScreen? PausedPreview { get; set; }

    private static readonly HudLayout.Element[] ElementOrder =
    {
        HudLayout.Element.JudgeCounter,
        HudLayout.Element.ErrorBar,
        HudLayout.Element.JudgeText,
        HudLayout.Element.Combo,
        HudLayout.Element.Accuracy,
        HudLayout.Element.ProgressBar,
        HudLayout.Element.FastSlow,
        HudLayout.Element.Kps,
        HudLayout.Element.Text,
        HudLayout.Element.Image,
    };

    protected override void Build()
    {
        _skin = Settings.ResolveSkin();
        _config = HudConfig.Load(_skin);

        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        // 顶栏
        var header = Ui.MakeNavBar(Ui.T("editor.title"), () => Back(), out var trailing, titleSize: 26);
        _header = header;

        _fullscreenButton = Ui.MakeGhostButton(Ui.T("hud.fullscreen"), ToggleFullscreen, 14);
        _fullscreenButton.CustomMinimumSize = new Vector2(0, Ui.Px(40));
        trailing.AddChild(_fullscreenButton);

        _statusLabel = Ui.MakeLabel("", 14, Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_statusLabel);
        column.AddChild(header);

        // 主体：左属性面板 + 右回放画面
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 14);
        column.AddChild(body);

        // 左：HUD / 皮肤编辑页切换 + 当前页参数
        var leftPanel = Ui.MakePanel();
        leftPanel.CustomMinimumSize = new Vector2(Ui.Px(540), 0);
        leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(leftPanel);
        _leftPanel = leftPanel;

        var leftRoot = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        leftRoot.AddThemeConstantOverride("separation", 10);
        leftPanel.AddChild(leftRoot);

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 6);
        _hudTab = MakeEditorTab(Ui.T("editor.tabHud"), EditorPage.Hud);
        _skinTab = MakeEditorTab(Ui.T("editor.tabSkin"), EditorPage.Skin);
        _elementsTab = MakeEditorTab(Ui.T("editor.tabElements"), EditorPage.Elements);
        _parametersTab = MakeEditorTab(Ui.T("editor.tabParameters"), EditorPage.Parameters);
        tabs.AddChild(_hudTab);
        tabs.AddChild(_skinTab);
        tabs.AddChild(_elementsTab);
        tabs.AddChild(_parametersTab);
        tabs.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        leftRoot.AddChild(tabs);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        leftRoot.AddChild(scroll);

        var leftBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        leftBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(leftBox);

        _hudPage = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _hudPage.AddThemeConstantOverride("separation", 8);
        leftBox.AddChild(_hudPage);

        _skinPage = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _skinPage.AddThemeConstantOverride("separation", 8);
        leftBox.AddChild(_skinPage);

        _elementsPage = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _elementsPage.AddThemeConstantOverride("separation", 8);
        leftBox.AddChild(_elementsPage);

        _parametersPage = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _parametersPage.AddThemeConstantOverride("separation", 8);
        leftBox.AddChild(_parametersPage);

        BuildLeftPanel(_hudPage);

        _skinEditor = new SkinEditorScreen();
        _skinEditor.BuildEmbedded(_skinPage, (tuning, vsrg) =>
        {
            _play?.ApplySkinEditorSettings(tuning, vsrg);
            SetStatus(Ui.T("skin.saved"));
        });
        _skinPage.Visible = false;

        _elementPanel = new SkinElementControlPanel();
        _elementsPage.AddChild(_elementPanel);
        _elementPanel.Build(_skin!, () => _play?.RefreshSkinFromElementSettings());
        _elementsPage.Visible = false;

        _parameterPanel = new SkinParameterControlPanel();
        _parametersPage.AddChild(_parameterPanel);
        _parameterPanel.Build(_skin!, () => _play?.RefreshSkinFromElementSettings());
        _parametersPage.Visible = false;
        SwitchEditorPage(StartOnSkinPage ? EditorPage.Skin : EditorPage.Hud);

        // 右：回放画面（PlayScreen 带 Autoplay）。
        // 预览比例跟随当前窗口，16:10 屏幕上也按 16:10 显示，避免小屏预览与全屏预览构图不一致。
        var playAspect = new AspectRatioContainer
        {
            Ratio = PreviewAspectRatio(),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        body.AddChild(playAspect);
        _playAspect = playAspect;

        var playHolder = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        playHolder.SizeFlagsVertical = SizeFlags.ExpandFill;
        playAspect.AddChild(playHolder);
        _playHolder = playHolder;
        _playHolderParent = body;

        BuildFullscreenOverlay();
        if (PausedPreview != null) AttachPausedPreview(playHolder);
        else StartAutoplay(playHolder);
    }

    private HudDragLayer _dragLayer = null!;

    private void BuildFullscreenOverlay()
    {
        _fullscreenOverlay = new Control
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = 50,
        };
        _fullscreenOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_fullscreenOverlay);

        _fullscreenAnim = new Control
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _fullscreenOverlay.AddChild(_fullscreenAnim);

        _exitFullscreenButton = Ui.MakeGhostButton(Ui.T("hud.exitFullscreen"), ExitFullscreen, 15);
        _exitFullscreenButton.CustomMinimumSize = new Vector2(Ui.Px(170), Ui.Px(42));
        _exitFullscreenButton.SetAnchorsPreset(LayoutPreset.TopRight);
        _exitFullscreenButton.OffsetLeft = -Ui.Px(194);
        _exitFullscreenButton.OffsetTop = Ui.Px(18);
        _exitFullscreenButton.OffsetRight = -Ui.Px(20);
        _exitFullscreenButton.OffsetBottom = Ui.Px(60);
        _exitFullscreenButton.Visible = false;
        _fullscreenOverlay.AddChild(_exitFullscreenButton);
    }

    /// <summary>实时预览比例跟随当前窗口，16:10 窗口下也会按 16:10 预览。</summary>
    private float PreviewAspectRatio()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X < 2f || viewport.Y < 2f) return 16f / 9f;
        return Mathf.Clamp(viewport.X / viewport.Y, 4f / 3f, 21f / 9f);
    }

    private void RefreshPreviewAspect()
    {
        if (_playAspect is AspectRatioContainer aspect)
            aspect.Ratio = PreviewAspectRatio();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
            CallDeferred(nameof(RefreshPreviewAspect));
    }

    private void ToggleFullscreen()
    {
        if (_fullscreenTween != null && _fullscreenTween.IsRunning()) return;
        if (_isFullscreen) ExitFullscreen();
        else EnterFullscreen();
    }

    private void EnterFullscreen()
    {
        if (_playAspect == null || _playAspect.GetParent() == null) return;

        RefreshPreviewAspect();
        _isFullscreen = true;
        _fullscreenButton.Text = Ui.T("hud.exitFullscreen");

        var full = Size;
        if (full.X < 2 || full.Y < 2) full = GetViewportRect().Size;
        var smallGlobal = _playHolder.GetGlobalRect();
        _fullscreenSmallRect = new Rect2(
            smallGlobal.Position - _fullscreenOverlay.GlobalPosition,
            smallGlobal.Size);

        _playHolderParent.RemoveChild(_playAspect);
        _fullscreenAnim.AddChild(_playAspect);
        _fullscreenAnim.MoveToFront();
        _fullscreenOverlay.MoveChild(_exitFullscreenButton, -1);

        _fullscreenAnim.Position = _fullscreenSmallRect.Position;
        _fullscreenAnim.Size = _fullscreenSmallRect.Size;
        _playAspect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _playAspect.Position = Vector2.Zero;
        _playAspect.Size = _fullscreenSmallRect.Size;

        _fullscreenOverlay.Visible = true;
        _fullscreenAnim.Visible = true;
        SetChromeAlpha(1f);
        _exitFullscreenButton.Modulate = new Color(1, 1, 1, 0);
        _exitFullscreenButton.Visible = true;

        _fullscreenTween = CreateTween();
        _fullscreenTween.SetTrans(Tween.TransitionType.Quint).SetEase(Tween.EaseType.Out);
        _fullscreenTween.SetParallel(true);
        _fullscreenTween.TweenProperty(_fullscreenAnim, "position", Vector2.Zero, FullscreenDuration);
        _fullscreenTween.TweenProperty(_fullscreenAnim, "size", full, FullscreenDuration);
        FadeChrome(_fullscreenTween, 0f, ChromeFadeDuration);
        _fullscreenTween.TweenProperty(_exitFullscreenButton, "modulate:a", 1f, ChromeFadeDuration).SetDelay(0.12);
        _fullscreenTween.Finished += FinishEnterFullscreen;
    }

    private void FinishEnterFullscreen()
    {
        if (!_isFullscreen) return;
        _header.Visible = false;
        _leftPanel.Visible = false;
    }

    private void ExitFullscreen()
    {
        if (!_isFullscreen || _fullscreenOverlay == null) return;
        _isFullscreen = false;
        _fullscreenButton.Text = Ui.T("hud.fullscreen");

        // 先以透明状态显示编辑界面，再让它随预览收回一起淡入。
        _header.Visible = true;
        _leftPanel.Visible = true;
        SetChromeAlpha(0f);

        _fullscreenTween = CreateTween();
        _fullscreenTween.SetTrans(Tween.TransitionType.Quint).SetEase(Tween.EaseType.Out);
        _fullscreenTween.SetParallel(true);
        _fullscreenTween.TweenProperty(_fullscreenAnim, "position", _fullscreenSmallRect.Position, 0.32);
        _fullscreenTween.TweenProperty(_fullscreenAnim, "size", _fullscreenSmallRect.Size, 0.32);
        FadeChrome(_fullscreenTween, 1f, 0.22f, 0.08f);
        _fullscreenTween.TweenProperty(_exitFullscreenButton, "modulate:a", 0f, ChromeFadeDuration);
        _fullscreenTween.Finished += FinishExitFullscreen;
    }

    /// <summary>编辑界面的非预览部分（顶栏、左侧面板）一起做透明度过渡。</summary>
    private void FadeChrome(Tween tween, float alpha, float duration, float delay = 0f)
    {
        var headerTween = tween.TweenProperty(_header, "modulate:a", alpha, duration)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        var panelTween = tween.TweenProperty(_leftPanel, "modulate:a", alpha, duration)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        if (delay > 0f)
        {
            headerTween.SetDelay(delay);
            panelTween.SetDelay(delay);
        }
    }

    private void SetChromeAlpha(float alpha)
    {
        var color = new Color(1, 1, 1, alpha);
        _header.Modulate = color;
        _leftPanel.Modulate = color;
    }

    private void FinishExitFullscreen()
    {
        if (_isFullscreen || _playAspect == null || _fullscreenOverlay == null) return;
        _fullscreenAnim.RemoveChild(_playAspect);
        _playHolderParent.AddChild(_playAspect);
        _playAspect.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        _playAspect.Size = Vector2.Zero;
        _playAspect.Position = Vector2.Zero;
        _fullscreenAnim.Visible = false;
        _fullscreenOverlay.Visible = false;
        _header.Visible = true;
        _leftPanel.Visible = true;
        SetChromeAlpha(1f);
        _exitFullscreenButton.Visible = false;
        _exitFullscreenButton.Modulate = new Color(1, 1, 1, 1);
    }

    private Tween? _fullscreenTween;

    private Button MakeEditorTab(string text, EditorPage page)
    {
        var button = new Button
        {
            Text = text,
            ToggleMode = true,
            CustomMinimumSize = new Vector2(Ui.Px(120), Ui.Px(34)),
            FocusMode = FocusModeEnum.All,
        };
        button.AddThemeFontSizeOverride("font_size", Ui.Fs(14));
        button.Pressed += () => SwitchEditorPage(page);
        return button;
    }

    private void SwitchEditorPage(EditorPage page)
    {
        _editorPage = page;
        if (_hudPage != null) _hudPage.Visible = page == EditorPage.Hud;
        if (_skinPage != null) _skinPage.Visible = page == EditorPage.Skin;
        if (_elementsPage != null) _elementsPage.Visible = page == EditorPage.Elements;
        if (_parametersPage != null) _parametersPage.Visible = page == EditorPage.Parameters;
        if (page == EditorPage.Parameters) _parameterPanel?.RefreshFormatFromConfig();
        ApplyEditorPageState();
        RefreshEditorTabStyles();
    }

    private void ApplyEditorPageState()
    {
        bool hudPage = _editorPage == EditorPage.Hud;
        if (_dragLayer != null)
        {
            _dragLayer.AllowEditing = hudPage;
            _dragLayer.Visible = true;
            _dragLayer.MouseFilter = MouseFilterEnum.Stop;
        }
        // 皮肤页由 HudDragLayer 把进度条点击转发给 PlayScreen，避免拖拽层挡住进度条。
        _play?.SetSeekBarInteractive(false);
    }

    private void RefreshEditorTabStyles()
    {
        StyleEditorTab(_hudTab, _editorPage == EditorPage.Hud);
        StyleEditorTab(_skinTab, _editorPage == EditorPage.Skin);
        StyleEditorTab(_elementsTab, _editorPage == EditorPage.Elements);
        StyleEditorTab(_parametersTab, _editorPage == EditorPage.Parameters);
    }

    private static void StyleEditorTab(Button button, bool selected)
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

    private void BuildLeftPanel(VBoxContainer box)
    {
        // HUD 预设：把当前布局存成命名预设（选歌界面可一键套用）
        box.AddChild(Ui.MakeLabel(Ui.T("hud.presetSection"), 16, Accent));
        var presetRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        presetRow.AddThemeConstantOverride("separation", 6);
        _presetName = new LineEdit
        {
            PlaceholderText = Ui.T("hud.presetNameHint"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 38),
        };
        presetRow.AddChild(_presetName);
        var savePreset = Ui.MakeButton(Ui.T("hud.presetSave"), SavePresetFromUi, 14);
        savePreset.CustomMinimumSize = new Vector2(0, 38);
        presetRow.AddChild(savePreset);
        box.AddChild(presetRow);
        var presetNote = Ui.MakeLabel(Ui.T("hud.presetNote"), 13, TextDim);
        presetNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(presetNote);

        box.AddChild(Ui.Spacer(8));

        box.AddChild(Ui.MakeLabel(Ui.T("hud.elements"), 16, Accent));

        // 元素选择按钮
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        box.AddChild(grid);

        foreach (var el in ElementOrder)
        {
            var btn = Ui.MakeButton(ElementName(el), () => SelectElement(el), 14);
            btn.CustomMinimumSize = new Vector2(0, Ui.Px(36));
            btn.Name = $"el_{el}";
            grid.AddChild(btn);
        }

        box.AddChild(Ui.Spacer(6));

        // 提示
        var hint = Ui.MakeLabel(Ui.T("hud.hint"), 13, TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);

        // 属性区（随选中元素变化）；先建容器再选中元素，否则首次 RebuildProps 会空跑
        box.AddChild(Ui.Spacer(6));
        box.AddChild(Ui.MakeLabel(Ui.T("hud.properties"), 16, Accent));
        _propBox = new VBoxContainer();
        _propBox.AddThemeConstantOverride("separation", 8);
        _propBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(_propBox);

        SelectElement(HudLayout.Element.JudgeCounter);
    }

    private static string ElementName(HudLayout.Element el) => el switch
    {
        HudLayout.Element.JudgeCounter => Ui.T("hud.elCounter"),
        HudLayout.Element.ErrorBar => Ui.T("hud.elErrorBar"),
        HudLayout.Element.JudgeText => Ui.T("hud.elJudge"),
        HudLayout.Element.Combo => Ui.T("hud.elCombo"),
        HudLayout.Element.Accuracy => Ui.T("hud.elAccuracy"),
        HudLayout.Element.ProgressBar => Ui.T("hud.elProgress"),
        HudLayout.Element.FastSlow => Ui.T("hud.elFastSlow"),
        HudLayout.Element.Kps => Ui.T("hud.elKps"),
        HudLayout.Element.Text => Ui.T("hud.elText"),
        HudLayout.Element.Image => Ui.T("hud.elImage"),
        _ => el.ToString(),
    };

    private void SelectElement(HudLayout.Element el)
    {
        _selected = el;
        // _dragLayer 在 Build 末尾才创建；创建完成后这里同步选中项
        _dragLayer?.Select(el);
        RebuildProps();

        // 高亮选中按钮
        foreach (var child in GetTree().Root.GetChildren())
        {
            // 无需遍历整棵树：按钮在 BuildLeftPanel 的 grid 里
            break;
        }
    }

    /// <summary>按选中元素重建右侧属性面板。</summary>
    private void RebuildProps()
    {
        if (_propBox == null) return;

        foreach (var c in _propBox.GetChildren())
        {
            _propBox.RemoveChild(c);
            c.QueueFree();
        }

        // 全局：吸附开关（对所有元素生效）
        var snapBox = new SignalSwitch
        {
            Text = Ui.T("hud.snapEnabled"),
            ButtonPressed = _dragLayer != null && _dragLayer.SnapEnabled,
        };
        snapBox.Toggled += on => { if (_dragLayer != null) _dragLayer.SnapEnabled = on; };
        _propBox.AddChild(snapBox);

        var snapNote = Ui.MakeLabel(Ui.T("hud.snapNote"), 13, TextDim);
        snapNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _propBox.AddChild(snapNote);

        _propBox.AddChild(Ui.Spacer(4));

        switch (_selected)
        {
            case HudLayout.Element.JudgeCounter:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowJudgeCounter,
                    v => { _config.ShowJudgeCounter = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.width"), 120, 400,
                    _config.JudgeCounterWidth, v => { _config.JudgeCounterWidth = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.rowHeight"), 14, 40,
                    _config.JudgeCounterRowHeight, v => { _config.JudgeCounterRowHeight = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.right"), 0, 300,
                    _config.JudgeCounterRight, v => { _config.JudgeCounterRight = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.vertical"), 0, 1,
                    _config.JudgeCounterY, v => { _config.JudgeCounterY = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.opacity"), 0, 1,
                    _config.JudgeCounterOpacity, v => { _config.JudgeCounterOpacity = (float)v; Apply(); }));
                break;

            case HudLayout.Element.ErrorBar:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowErrorBar,
                    v => { _config.ShowErrorBar = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.width"), 300, 1400,
                    _config.ErrorBarWidth, v => { _config.ErrorBarWidth = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.height"), 30, 160,
                    _config.ErrorBarHeight, v => { _config.ErrorBarHeight = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.bottom"), 0, 300,
                    _config.ErrorBarBottom, v => { _config.ErrorBarBottom = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.opacity"), 0, 1,
                    _config.ErrorBarOpacity, v => { _config.ErrorBarOpacity = (float)v; Apply(); }));
                break;

            case HudLayout.Element.JudgeText:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowJudgeText,
                    v => { _config.ShowJudgeText = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.judgeOffset"), 60, 400,
                    _config.JudgeTextOffset, v => { _config.JudgeTextOffset = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.fontSize"), 16, 64,
                    _config.JudgeTextSize, v => { _config.JudgeTextSize = (int)v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.popup"), _config.JudgePopup,
                    v => { _config.JudgePopup = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.popScale"), 1.0, 3.0,
                    _config.JudgePopScale, v => { _config.JudgePopScale = (float)v; Apply(); }));
                break;

            case HudLayout.Element.Combo:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowCombo,
                    v => { _config.ShowCombo = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.comboY"), 100, 700,
                    _config.ComboY, v => { _config.ComboY = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.fontSize"), 24, 120,
                    _config.ComboSize, v => { _config.ComboSize = (int)v; Apply(); }));
                break;

            case HudLayout.Element.Accuracy:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowAccuracy,
                    v => { _config.ShowAccuracy = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.top"), 0, 200,
                    _config.ScorePos, v => { _config.ScorePos = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.right"), 0, 300,
                    _config.AccRight, v => { _config.AccRight = (float)v; Apply(); }));
                break;

            case HudLayout.Element.ProgressBar:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowProgressBar,
                    v => { _config.ShowProgressBar = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.width"), 400, 1500,
                    _config.ProgressBarWidth, v => { _config.ProgressBarWidth = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.height"), 10, 60,
                    _config.ProgressBarHeight, v => { _config.ProgressBarHeight = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.bottom"), 0, 200,
                    _config.ProgressBarBottom, v => { _config.ProgressBarBottom = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.opacity"), 0, 1,
                    _config.ProgressBarOpacity, v => { _config.ProgressBarOpacity = (float)v; Apply(); }));

                var styleRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
                styleRow.AddThemeConstantOverride("separation", 10);
                var styleLabel = Ui.MakeLabel(Ui.T("hud.progStyle"), 15, Ui.Text);
                styleLabel.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
                styleLabel.VerticalAlignment = VerticalAlignment.Center;
                styleRow.AddChild(styleLabel);

                var styleOption = Ui.MakeOption(14);
                styleOption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                Ui.FillOption(styleOption,
                    Ui.T("hud.progStyle.wave"),
                    Ui.T("hud.progStyle.neon"),
                    Ui.T("hud.progStyle.seg"),
                    Ui.T("hud.progStyle.bars"));
                styleOption.Selected = Mathf.Clamp(_config.ProgressBarStyle, 0, 3);
                styleOption.ItemSelected += index =>
                {
                    _config.ProgressBarStyle = Mathf.Clamp((int)index, 0, 3);
                    Apply();
                };
                styleRow.AddChild(styleOption);
                _propBox.AddChild(styleRow);
                break;

            case HudLayout.Element.FastSlow:
            {
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowFastSlow,
                    v => { _config.ShowFastSlow = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.fontSize"), 8, 100,
                    _config.FastSlowFontSize, v => { _config.FastSlowFontSize = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.fastSlowGap"), 0, 200,
                    _config.FastSlowGap, v => { _config.FastSlowGap = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.fastSlowFade"), 0, 2000,
                    _config.FastSlowFade, v => { _config.FastSlowFade = (float)v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.fastSlowVertical"), _config.FastSlowVertical,
                    v => { _config.FastSlowVertical = v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.fastSlowOnlyOne"), _config.FastSlowOnlyOne,
                    v => { _config.FastSlowOnlyOne = v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.fastSlowShowMiss"), _config.FastSlowShowMiss,
                    v => { _config.FastSlowShowMiss = v; Apply(); }));
                _propBox.AddChild(TextRow(Ui.T("hud.fastSlowFastText"), _config.FastSlowFastText,
                    v => { _config.FastSlowFastText = v; Apply(); }));
                _propBox.AddChild(TextRow(Ui.T("hud.fastSlowSlowText"), _config.FastSlowSlowText,
                    v => { _config.FastSlowSlowText = v; Apply(); }));
                _propBox.AddChild(ColorRow(Ui.T("hud.fastSlowFastColor"), _config.FastSlowFastColor,
                    v => { _config.FastSlowFastColor = v; Apply(); }));
                _propBox.AddChild(ColorRow(Ui.T("hud.fastSlowSlowColor"), _config.FastSlowSlowColor,
                    v => { _config.FastSlowSlowColor = v; Apply(); }));
                _propBox.AddChild(OptionRow(Ui.T("hud.fastSlowColumn"),
                    new[] { Ui.T("hud.colNone"), Ui.T("hud.colLeft"), Ui.T("hud.colRight"), Ui.T("hud.colMiddle") },
                    _config.FastSlowColumnMode, i => { _config.FastSlowColumnMode = i; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.colLower"), 1, 18,
                    _config.FastSlowLower, v => { _config.FastSlowLower = (int)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.colUpper"), 1, 18,
                    _config.FastSlowUpper, v => { _config.FastSlowUpper = (int)v; Apply(); }));
                _propBox.AddChild(OptionRow(Ui.T("hud.font"),
                    new[] { Ui.T("hud.fontDefault"), Ui.T("hud.fontInter") },
                    _config.FastSlowFont, i => { _config.FastSlowFont = i; Apply(); }));

                _propBox.AddChild(OptionRow(Ui.T("hud.fastSlowFastStyle"),
                    new[] { Ui.T("hud.colorStyle.single"), Ui.T("hud.colorStyle.horizontal"), Ui.T("hud.colorStyle.vertical") },
                    _config.FastSlowFastStyle, i => { _config.FastSlowFastStyle = i; Apply(); }));
                _propBox.AddChild(ColorRow(Ui.T("hud.fastSlowFastGrad"), _config.FastSlowFastColorGrad,
                    v => { _config.FastSlowFastColorGrad = v; Apply(); }));
                _propBox.AddChild(OptionRow(Ui.T("hud.fastSlowSlowStyle"),
                    new[] { Ui.T("hud.colorStyle.single"), Ui.T("hud.colorStyle.horizontal"), Ui.T("hud.colorStyle.vertical") },
                    _config.FastSlowSlowStyle, i => { _config.FastSlowSlowStyle = i; Apply(); }));
                _propBox.AddChild(ColorRow(Ui.T("hud.fastSlowSlowGrad"), _config.FastSlowSlowColorGrad,
                    v => { _config.FastSlowSlowColorGrad = v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.fastSlowLnSwitch"), _config.FastSlowLnSwitch,
                    v => { _config.FastSlowLnSwitch = v; Apply(); }));
                _propBox.AddChild(TextRow(Ui.T("hud.fastSlowFastTextLn"), _config.FastSlowFastTextLn,
                    v => { _config.FastSlowFastTextLn = v; Apply(); }));
                _propBox.AddChild(TextRow(Ui.T("hud.fastSlowSlowTextLn"), _config.FastSlowSlowTextLn,
                    v => { _config.FastSlowSlowTextLn = v; Apply(); }));
                var judgeLimitItems = new string[_judgeSet.Windows.Count];
                for (int i = 0; i < judgeLimitItems.Length; i++)
                    judgeLimitItems[i] = Ui.T("hud.fastSlowJudgeLimitItem", _judgeSet.NameOf(i));
                _propBox.AddChild(OptionRow(Ui.T("hud.fastSlowJudgeLimit"), judgeLimitItems,
                    _config.FastSlowJudgeThreshold, i => { _config.FastSlowJudgeThreshold = i; Apply(); }));
                var judgeLimitHint = Ui.MakeLabel(Ui.T("hud.fastSlowJudgeLimitHint"), 13, TextDim);
                judgeLimitHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _propBox.AddChild(judgeLimitHint);
                _propBox.AddChild(ToggleRow(Ui.T("hud.fastSlowTest"), _config.FastSlowTest,
                    v => { _config.FastSlowTest = v; Apply(); }));
                _propBox.AddChild(TextRow(Ui.T("hud.fastSlowTestText"), _config.FastSlowTestText,
                    v => { _config.FastSlowTestText = v; Apply(); }));
                break;
            }

            case HudLayout.Element.Kps:
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowKps,
                    v => { _config.ShowKps = v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.kpsScale"), 0.3, 3.0,
                    _config.KpsScale, v => { _config.KpsScale = (float)v; Apply(); }));
                _propBox.AddChild(ToggleRow(Ui.T("hud.kpsSplit"), _config.KpsSplit,
                    v => { _config.KpsSplit = v; Apply(); }));
                var kpsHint = Ui.MakeLabel(Ui.T("hud.kpsHint"), 13, TextDim);
                kpsHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _propBox.AddChild(kpsHint);
                break;

            case HudLayout.Element.Text:
            {
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowText,
                    v => { _config.ShowText = v; Apply(); }));

                var contentBox = new VBoxContainer();
                contentBox.AddChild(Ui.MakeLabel(Ui.T("hud.textContent"), 14, Ui.Text));
                var contentEdit = new LineEdit
                {
                    Text = _config.TextContent,
                    CustomMinimumSize = new Vector2(0, 38),
                };
                contentEdit.TextChanged += text => { _config.TextContent = text; Apply(); };
                contentBox.AddChild(contentEdit);
                _propBox.AddChild(contentBox);

                _propBox.AddChild(SliderRow(Ui.T("hud.fontSize"), 10, 160,
                    _config.TextSize, v => { _config.TextSize = (int)v; Apply(); }));

                var colorRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
                colorRow.AddThemeConstantOverride("separation", 10);
                var colorLabel = Ui.MakeLabel(Ui.T("hud.textColor"), 15, Ui.Text);
                colorLabel.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
                colorLabel.VerticalAlignment = VerticalAlignment.Center;
                colorRow.AddChild(colorLabel);
                var picker = new ColorPickerButton
                {
                    Color = ParseHexColor(_config.TextColor),
                    CustomMinimumSize = new Vector2(Ui.Px(160), Ui.Px(36)),
                };
                picker.ColorChanged += c => { _config.TextColor = "#" + c.ToHtml(false); Apply(); };
                colorRow.AddChild(picker);
                _propBox.AddChild(colorRow);
                break;
            }

            case HudLayout.Element.Image:
            {
                _propBox.AddChild(ToggleRow(Ui.T("hud.show"), _config.ShowImage,
                    v => { _config.ShowImage = v; Apply(); }));

                var imgRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
                imgRow.AddThemeConstantOverride("separation", 10);
                var imgLabel = Ui.MakeLabel(Ui.T("hud.imageFile"), 15, Ui.Text);
                imgLabel.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
                imgLabel.VerticalAlignment = VerticalAlignment.Center;
                imgRow.AddChild(imgLabel);

                var imgOption = Ui.MakeOption(14);
                imgOption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                var images = HudAssetLibrary.ListImages();
                var labels = new List<string> { Ui.T("hud.imageNone") };
                labels.AddRange(images);
                Ui.FillOption(imgOption, labels.ToArray());
                int sel = images.FindIndex(n => string.Equals(n, _config.ImageFile, StringComparison.OrdinalIgnoreCase));
                imgOption.Selected = sel >= 0 ? sel + 1 : 0;
                imgOption.ItemSelected += index =>
                {
                    int i = (int)index;
                    _config.ImageFile = i <= 0 ? "" : images[Mathf.Clamp(i - 1, 0, images.Count - 1)];
                    Apply();
                };
                imgRow.AddChild(imgOption);
                _propBox.AddChild(imgRow);

                _propBox.AddChild(SliderRow(Ui.T("hud.width"), 10, 2000,
                    _config.ImageWidth, v => { _config.ImageWidth = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.height"), 10, 2000,
                    _config.ImageHeight, v => { _config.ImageHeight = (float)v; Apply(); }));
                _propBox.AddChild(SliderRow(Ui.T("hud.opacity"), 0, 1,
                    _config.ImageOpacity, v => { _config.ImageOpacity = (float)v; Apply(); }));

                var imgHint = Ui.MakeLabel(Ui.T("hud.imageHint", AppPaths.PicturePath), 12, TextDim);
                imgHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _propBox.AddChild(imgHint);
                break;
            }
        }
    }

    private static Color ParseHexColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Colors.White;
        string s = text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        try { return Color.FromHtml(s); }
        catch { return Colors.White; }
    }

    private Control ToggleRow(string title, bool value, Action<bool> onChange)
    {
        var box = new SignalSwitch { Text = title, ButtonPressed = value };
        box.Toggled += on => onChange(on);
        return box;
    }

    private Control TextRow(string title, string value, Action<string> onChange)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(0, 0) };
        box.AddChild(Ui.MakeLabel(title, 14, Ui.Text));
        var edit = new LineEdit { Text = value, CustomMinimumSize = new Vector2(0, Ui.Px(36)) };
        edit.TextChanged += t => onChange(t);
        box.AddChild(edit);
        return box;
    }

    private Control ColorRow(string title, string hex, Action<string> onChange)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        row.AddThemeConstantOverride("separation", 10);
        var label = Ui.MakeLabel(title, 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        var picker = new ColorPickerButton
        {
            Color = ParseHexColor(hex),
            CustomMinimumSize = new Vector2(Ui.Px(160), Ui.Px(36)),
        };
        picker.ColorChanged += c => onChange("#" + c.ToHtml(false));
        row.AddChild(picker);
        return row;
    }

    private Control OptionRow(string title, string[] items, int selected, Action<int> onChange)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        row.AddThemeConstantOverride("separation", 10);
        var label = Ui.MakeLabel(title, 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        var opt = Ui.MakeOption(14);
        opt.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Ui.FillOption(opt, items);
        opt.Selected = Mathf.Clamp(selected, 0, Math.Max(0, items.Length - 1));
        opt.ItemSelected += i => onChange(Mathf.Clamp((int)i, 0, Math.Max(0, items.Length - 1)));
        row.AddChild(opt);
        return row;
    }

    private Control SliderRow(string title, double min, double max, float value, Action<double> onChange)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        row.AddThemeConstantOverride("separation", 10);

        var label = Ui.MakeLabel(title, 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(120), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = (max - min) / 200.0,
            CustomMinimumSize = new Vector2(Ui.Px(180), Ui.Px(26)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(value);
        row.AddChild(slider);

        var valueLabel = Ui.MakeLabel($"{value:0.##}", 14, Ui.Accent);
        valueLabel.CustomMinimumSize = new Vector2(Ui.Px(56), 0);
        valueLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(valueLabel);

        slider.ValueChanged += v =>
        {
            valueLabel.Text = $"{v:0.##}";
            onChange(v);
        };

        return row;
    }

    private void Apply()
    {
        if (_skin != null) HudConfig.Save(_skin, _config);
        _play?.ApplyHudConfig(_config);
        SetStatus(Ui.T("hud.applied"));
    }

    /// <summary>把当前 HUD 布局存成预设。</summary>
    private void SavePresetFromUi()
    {
        string name = (_presetName?.Text ?? "").Trim();
        if (name.Length == 0)
            name = Ui.T("hud.presetAutoName", HudPresetStore.Items.Count + 1);

        HudPresetStore.SavePreset(name, _config);
        if (_presetName != null) _presetName.Text = name;
        SetStatus(Ui.T("hud.presetSaved", name));
    }

    private async void StartAutoplay(Control holder)
    {
        // 预览当前正在播放/选中的那首歌和难度；没有播放上下文时才退回曲库第一首。
        var music = Game.Instance?.Music;
        bool useExternalMusic = music?.CurrentSong != null && music.CurrentChart != null;
        var chart = music?.CurrentChart;
        var musicSong = music?.CurrentSong;
        if (chart == null && musicSong is { Charts.Count: > 0 })
            chart = musicSong.Charts[0];

        if (chart == null)
        {
            // 曲库预热通常已完成，这里只读快照；没完成则异步等，绝不在主线程扫盘。
            var snapshot = SongLibraryCache.TryGetSnapshot();
            if (snapshot == null)
            {
                var loading = Ui.MakeLabel(Ui.T("select.loading"), 18, Ui.TextDim);
                loading.HorizontalAlignment = HorizontalAlignment.Center;
                loading.VerticalAlignment = VerticalAlignment.Center;
                Ui.Fill(loading);
                holder.AddChild(loading);
                try
                {
                    snapshot = await SongLibraryCache.GetAsync();
                }
                catch (Exception e)
                {
                    GD.PushWarning($"HUD 编辑器读取曲库失败：{e.Message}");
                    snapshot = Array.Empty<SongSet>();
                }

                if (!IsInstanceValid(this)) return;
                loading.QueueFree();
            }

            if (snapshot.Count == 0 || snapshot[0].Charts.Count == 0)
            {
                holder.AddChild(Ui.MakeLabel(Ui.T("hud.noChart"), 18, Ui.TextDim));
                return;
            }

            chart = snapshot[0].Charts[0];
        }

        _judgeSet = JudgeSets.Resolve(chart.OverallDifficulty);
        if (_selected == HudLayout.Element.FastSlow) RebuildProps();
        // 预览按当前选歌的 Mod 转谱后的谱面来，Key 数也按转谱后的结果。
        var previewMods = Settings.CurrentMods().Clone();
        previewMods.FreezeRandomSeeds();
        var previewNotes = previewMods.Apply(chart, chart.Notes, out int previewKeyCount);
        previewKeyCount = Mathf.Clamp(previewKeyCount, 1, 18);
        _autoplay = new Autoplay(chart, _judgeSet, previewKeyCount, previewNotes);
        _autoplay.Playing = true;
        double startMs = useExternalMusic ? music!.DisplayPositionMs : 0;
        if (startMs <= 0 && chart.Notes.Length > 0)
            startMs = Math.Max(0, chart.Notes[0].Time - 1500);
        _autoplay.Seek(startMs);

        _play = new PlayScreen();
        _play.EmbeddedPreview = true;
        // 有外部歌曲时不再加载自己的音频，直接用 MusicManager 正在播的时间节点做视觉预览。
        _play.SuppressAudio = useExternalMusic;
        _play.Setup(chart, _autoplay, previewMods);
        _parameterPanel?.SetPreviewKeyCount(_play.KeyCount);
        _skinEditor?.SetPreviewKeyCount(_play.KeyCount);
        _play.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        holder.AddChild(_play);
        _play.ApplyHudConfig(_config);

        // 拖拽叠加层：画在回放画面之上，处理点选/拖拽/手柄/吸附
        _dragLayer = new HudDragLayer();
        Ui.Fill(_dragLayer);
        holder.AddChild(_dragLayer);
        _dragLayer.Setup(_play, _config, _selected);
        _dragLayer.Select(_selected);
        _dragLayer.DragCommitted += () => { HudConfig.Save(_skin!, _config); SetStatus(Ui.T("hud.applied")); };
        _dragLayer.ElementClicked += SelectElement;
        _dragLayer.EmptyAreaClicked += ToggleFullscreen;
        _dragLayer.ProgressBarClicked += pos => _play?.SeekFromProgressBarGlobalPosition(pos);
        ApplyEditorPageState();
    }

    /// <summary>
    /// 暂停菜单进来的皮肤编辑：把原来那个暂停中的 PlayScreen 直接装进预览容器。
    /// 它已被 Game 冻结（ProcessMode 禁用、暂停层隐藏），这里绝不能创建 Autoplay 或播放音频。
    /// </summary>
    private void AttachPausedPreview(Control holder)
    {
        var play = PausedPreview!;
        PausedPreview = null;
        _play = play;
        _judgeSet = play.JudgeSetRef;
        if (_selected == HudLayout.Element.FastSlow) RebuildProps();

        _parameterPanel?.SetPreviewKeyCount(_play.KeyCount);
        _skinEditor?.SetPreviewKeyCount(_play.KeyCount);
        holder.AddChild(_play);
        _play.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _play.Visible = true;
        _play.ApplyHudConfig(_config);

        _dragLayer = new HudDragLayer();
        Ui.Fill(_dragLayer);
        holder.AddChild(_dragLayer);
        _dragLayer.Setup(_play, _config, _selected);
        _dragLayer.Select(_selected);
        _dragLayer.DragCommitted += () => { HudConfig.Save(_skin!, _config); SetStatus(Ui.T("hud.applied")); };
        _dragLayer.ElementClicked += SelectElement;
        _dragLayer.EmptyAreaClicked += ToggleFullscreen;
        _dragLayer.ProgressBarClicked += pos => _play?.SeekFromProgressBarGlobalPosition(pos);
        ApplyEditorPageState();
    }

    /// <summary>返回暂停中的游玩界面前，把原 PlayScreen 从编辑器预览容器里摘出来（不释放）。</summary>
    public void ReleasePausedPreview()
    {
        if (_play != null && _play.GetParent() != null) _play.GetParent().RemoveChild(_play);
        _play = null;
    }

    private void SetStatus(string message)
    {
        _statusLabel.Text = message;
        _statusTimer = 2.0;
    }

    public override void _Process(double delta)
    {
        if (_statusTimer <= 0) return;
        _statusTimer -= delta;
        if (_statusTimer <= 0) _statusLabel.Text = "";
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        // Esc：全屏时先退出全屏；否则退出编辑器（保存）
        if (key.Keycode == Key.Escape)
        {
            if (_isFullscreen)
            {
                ExitFullscreen();
                AcceptEvent();
                return;
            }
            Apply();
            Back();
            AcceptEvent();
            return;
        }

        // 方向键微调：Step 大步进（Shift = 50px），否则 5px
        float step = key.ShiftPressed ? 50f : 5f;
        float dx = 0, dy = 0;
        switch (key.Keycode)
        {
            case Key.Left: dx = -step; break;
            case Key.Right: dx = step; break;
            case Key.Up: dy = -step; break;
            case Key.Down: dy = step; break;
            default: return;
        }

        bool changed = false;
        switch (_selected)
        {
            case HudLayout.Element.ErrorBar:
                _config.ErrorBarWidth += dx;
                changed = true;
                break;
            case HudLayout.Element.JudgeCounter:
                _config.JudgeCounterRight -= dx;
                _config.JudgeCounterY += dy / 900f;
                changed = true;
                break;
            case HudLayout.Element.JudgeText:
                _config.JudgeTextOffset -= dy;
                changed = true;
                break;
            case HudLayout.Element.Combo:
                _config.ComboY += dy;
                changed = true;
                break;
            case HudLayout.Element.FastSlow:
                _config.FastSlowX += dx;
                _config.FastSlowY += dy;
                changed = true;
                break;
            case HudLayout.Element.Kps:
                _config.KpsX += dx;
                _config.KpsY += dy;
                changed = true;
                break;
            case HudLayout.Element.Text:
                _config.TextX += dx;
                _config.TextY += dy;
                changed = true;
                break;
            case HudLayout.Element.Image:
                _config.ImageX += dx;
                _config.ImageY += dy;
                changed = true;
                break;
        }

        if (changed)
        {
            Apply();
            AcceptEvent();
        }
    }
}
