using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 皮肤编辑器（核心项版）。参考 YAVSRG 的 Noteskin 编辑页：
/// 左侧参数列表，右侧实时预览，改动即时生效并写回皮肤目录。
///
/// 重点参数是「长条缩尾」（HoldNoteTrim）：单位是列宽比例，
/// 用来把长条的尾巴往回缩，做出各种面条观感。
/// </summary>
public sealed partial class SkinEditorScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    public Action? OnBack { get; set; }

    private SkinInfo? _skin;
    private SkinTuning _tuning = new();
    private VsrgConfig _vsrgConfig = new();

    private VBoxContainer _paramBox = null!;
    private VBoxContainer _laneDirBox = null!;
    private Label? _tailModeNote;
    private int _laneEditKeys = 4;
    private OptionButton? _laneEditKeysOption;
    private HoldPreview? _preview;
    private CoverPreview? _coverPreview;
    private Label? _statusLabel;
    private double _statusTimer;

    /// <summary>嵌入 HUD 编辑器时，皮肤参数变化后回调给外部实时刷新预览。</summary>
    private Action<SkinTuning, VsrgConfig>? _embeddedChanged;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        // 顶栏
        var header = Ui.MakeNavBar(Ui.T("skin.editorTitle"), () => Back(), out var trailing);

        // HUD 编辑器入口（HUD 与音符皮肤同属一个皮肤体系，从这里进更有逻辑）
        var hudBtn = Ui.MakeButton(Ui.T("hud.editorTitle"), () =>
            Game.Instance?.ShowHudEditor(), 15);
        hudBtn.CustomMinimumSize = new Vector2(0, 44);
        trailing.AddChild(hudBtn);

        _statusLabel = Ui.MakeLabel("", 15, Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_statusLabel);
        column.AddChild(header);

        // 主体：左参数 + 右预览
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        column.AddChild(body);

        var leftPanel = Ui.MakePanel();
        leftPanel.CustomMinimumSize = new Vector2(Ui.Px(520), 0);
        leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(leftPanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        leftPanel.AddChild(scroll);

        _paramBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _paramBox.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(_paramBox);

        var rightPanel = Ui.MakePanel();
        rightPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(rightPanel);

        var rightBox = new VBoxContainer();
        rightBox.AddThemeConstantOverride("separation", 8);
        rightPanel.AddChild(rightBox);

        rightBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.preview"), 16));

        _preview = new HoldPreview { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightBox.AddChild(_preview);

        rightBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.coverPreview"), 14));
        _coverPreview = new CoverPreview { CustomMinimumSize = new Vector2(0, 168) };
        rightBox.AddChild(_coverPreview);

        LoadTarget();
    }

    private void LoadTarget()
    {
        _skin = Settings.ResolveSkin();
        _tuning = SkinTuning.Load(_skin);
        _vsrgConfig = VsrgConfig.Load(_skin);
        BuildParams();
        _preview?.SetTuning(_skin, _tuning);
        _coverPreview?.SetTuning(_tuning);
    }

    /// <summary>
    /// 嵌入 HUD 编辑器的左侧面板。只构建参数区，不创建独立预览；
    /// 参数变化时通过 onChanged 让外部游玩预览立即刷新。
    /// </summary>
    public void BuildEmbedded(VBoxContainer host, Action<SkinTuning, VsrgConfig> onChanged)
    {
        _embeddedChanged = onChanged;
        _skin = Settings.ResolveSkin();
        _tuning = SkinTuning.Load(_skin);
        _vsrgConfig = VsrgConfig.Load(_skin);
        _paramBox = host;
        BuildParams();
    }

    /// <summary>进入编辑器时，轨道滚动方向的「编辑键数」默认跟随自动回放实际使用的键数。</summary>
    public void SetPreviewKeyCount(int keyCount)
    {
        if (keyCount < 1 || keyCount > 18) return;
        _laneEditKeys = keyCount;
        if (_laneEditKeysOption != null) _laneEditKeysOption.Selected = keyCount - 1;
        RebuildLaneDirectionRows();
    }

    private void BuildNoSkinNotice()
    {
        foreach (var c in _paramBox.GetChildren()) { _paramBox.RemoveChild(c); c.QueueFree(); }

        var hint = Ui.MakeLabel(Ui.T("skin.noSkin"), 17, TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(hint);
    }

    private void BuildParams()
    {
        foreach (var c in _paramBox.GetChildren()) { _paramBox.RemoveChild(c); c.QueueFree(); }
        _tailModeNote = null;

        var title = Ui.MakeLabel(_skin!.IsDefault ? Ui.T("skin.defaultTitle") : _skin.DisplayName, 20, Colors.White);
        _paramBox.AddChild(title);

        var scope = Ui.MakeLabel(_skin.IsDefault ? Ui.T("skin.defaultScope") : Ui.T("skin.scope"), 13, TextDim);
        scope.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(scope);

        _paramBox.AddChild(Ui.Spacer(6));

        // 长条缩尾（重点参数）
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.holdTrim"),
            -1.0, 3.0, 0.01, _tuning.HoldTrim,
            v => { _tuning.HoldTrim = (float)v; ApplyAndPreview(); }));

        var note = Ui.MakeLabel(Ui.T("skin.holdTrimNote"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(note);

        // 小屏预览和实际游玩窗口尺寸不同，长条缩尾可能看起来有细微差异。
        var previewNote = Ui.MakeLabel(Ui.T("skin.holdTrimPreviewNote"), 14, new Color("a33c3c"));
        previewNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(previewNote);

        _paramBox.AddChild(Ui.Spacer(8));

        // ---- 长条 / 面尾渲染 ----
        _paramBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.tailSection"), 18));
        _paramBox.AddChild(Ui.Spacer(4));

        _paramBox.AddChild(TailModeRow(_tuning.EffectiveTailRenderMode, mode =>
        {
            _tuning.SetTailRenderMode(mode);
            if (_tailModeNote != null) _tailModeNote.Text = TailModeNote(mode);
            ApplyAndPreview();
        }));

        _tailModeNote = Ui.MakeLabel(TailModeNote(_tuning.EffectiveTailRenderMode), 13, TextDim);
        _tailModeNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(_tailModeNote);

        var shortHideToggle = new SignalSwitch
        {
            Text = Ui.T("skin.hideShortHoldTail"),
            ButtonPressed = _tuning.HideShortHoldTail,
        };
        shortHideToggle.Toggled += on => { _tuning.HideShortHoldTail = on; ApplyAndPreview(); };
        _paramBox.AddChild(shortHideToggle);

        var shortHideNote = Ui.MakeLabel(Ui.T("skin.hideShortHoldTailNote"), 13, TextDim);
        shortHideNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(shortHideNote);

        // 对齐微调（只对拼接自动对齐模式有意义）
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.tailOffset"),
            -60.0, 60.0, 1.0, _tuning.HoldTailOffset,
            v => { _tuning.HoldTailOffset = (float)v; ApplyAndPreview(); }));

        var tailOffsetNote = Ui.MakeLabel(Ui.T("skin.tailOffsetNote"), 13, TextDim);
        tailOffsetNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(tailOffsetNote);

        // 贴图留白诊断：把当前面尾图的实际透明边告诉玩家
        var diag = Ui.MakeLabel(TailDiagnosticsText(), 13, TextDim);
        diag.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(diag);

        _paramBox.AddChild(Ui.Spacer(10));

        // 列宽比例
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.columnWidth"),
            0.5, 2.0, 0.05, _tuning.ColumnWidthScale,
            v => { _tuning.ColumnWidthScale = (float)v; ApplyAndPreview(); }));

        // 列间距
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.columnSpacing"),
            0.0, 2.0, 0.05, _tuning.ColumnSpacingScale,
            v => { _tuning.ColumnSpacingScale = (float)v; ApplyAndPreview(); }));

        // 判定线位置
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.judgeLine"),
            0.5, 0.98, 0.01, _tuning.JudgeLineRatio,
            v => { _tuning.JudgeLineRatio = (float)v; ApplyAndPreview(); }));

        // 音符高度
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.noteHeight"),
            0.5, 2.0, 0.05, _tuning.NoteHeightScale,
            v => { _tuning.NoteHeightScale = (float)v; ApplyAndPreview(); }));

        // 断身变暗程度（视觉设置，放在 note 参数区；所有长条机制共用）
        _paramBox.AddChild(SliderRow(
            Ui.T("skin.brokenBodyFade"),
            0.0, 1.0, 0.05, _tuning.BrokenBodyFade,
            v => { _tuning.BrokenBodyFade = (float)v; ApplyAndPreview(); }));

        var brokenBodyNote = Ui.MakeLabel(Ui.T("skin.brokenBodyFadeNote"), 13, TextDim);
        brokenBodyNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(brokenBodyNote);

        _paramBox.AddChild(Ui.Spacer(12));

        // ---- 上隐 / 下隐（视觉设置，不做成 Mod） ----
        _paramBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.coverSection"), 18));

        var coverNote = Ui.MakeLabel(Ui.T("skin.coverNote"), 13, TextDim);
        coverNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(coverNote);

        // 上隐
        var suddenToggle = new SignalSwitch
        {
            Text = Ui.T("skin.sudden"),
            ButtonPressed = _tuning.SuddenEnabled,
        };
        suddenToggle.Toggled += on => { _tuning.SuddenEnabled = on; ApplyAndPreview(); };
        _paramBox.AddChild(suddenToggle);

        _paramBox.AddChild(CoverStyleRow(_tuning.SuddenGradient,
            on => { _tuning.SuddenGradient = on; ApplyAndPreview(); }));

        _paramBox.AddChild(SliderRow(
            Ui.T("skin.suddenHeight"),
            0.0, 0.9, 0.01, _tuning.SuddenHeight,
            v => { _tuning.SuddenHeight = (float)v; ApplyAndPreview(); }));

        var suddenSv = new SignalSwitch
        {
            Text = Ui.T("skin.followSv"),
            ButtonPressed = _tuning.SuddenFollowSv,
        };
        suddenSv.TooltipText = Ui.T("skin.followSvNote");
        suddenSv.Toggled += on => { _tuning.SuddenFollowSv = on; ApplyAndPreview(); };
        _paramBox.AddChild(suddenSv);

        _paramBox.AddChild(Ui.Spacer(8));

        // 下隐
        var hiddenToggle = new SignalSwitch
        {
            Text = Ui.T("skin.hidden"),
            ButtonPressed = _tuning.HiddenEnabled,
        };
        hiddenToggle.Toggled += on => { _tuning.HiddenEnabled = on; ApplyAndPreview(); };
        _paramBox.AddChild(hiddenToggle);

        _paramBox.AddChild(CoverStyleRow(_tuning.HiddenGradient,
            on => { _tuning.HiddenGradient = on; ApplyAndPreview(); }));

        _paramBox.AddChild(SliderRow(
            Ui.T("skin.hiddenHeight"),
            0.0, 0.9, 0.01, _tuning.HiddenHeight,
            v => { _tuning.HiddenHeight = (float)v; ApplyAndPreview(); }));

        var hiddenSv = new SignalSwitch
        {
            Text = Ui.T("skin.followSv"),
            ButtonPressed = _tuning.HiddenFollowSv,
        };
        hiddenSv.TooltipText = Ui.T("skin.followSvNote");
        hiddenSv.Toggled += on => { _tuning.HiddenFollowSv = on; ApplyAndPreview(); };
        _paramBox.AddChild(hiddenSv);

        _paramBox.AddChild(Ui.Spacer(12));

        // ---- 轨道光效（按下时的渐变光） ----
        _paramBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.laneLightSection"), 18));

        var lightNote = Ui.MakeLabel(Ui.T("skin.laneLightNote"), 13, TextDim);
        lightNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(lightNote);

        _paramBox.AddChild(SliderRow(
            Ui.T("skin.laneLightHeight"),
            0.02, 0.8, 0.01, _tuning.LaneLightHeight,
            v => { _tuning.LaneLightHeight = (float)v; ApplyAndPreview(); }));

        _paramBox.AddChild(SliderRow(
            Ui.T("skin.laneLightOpacity"),
            0.0, 1.0, 0.01, _tuning.LaneLightOpacity,
            v => { _tuning.LaneLightOpacity = (float)v; ApplyAndPreview(); }));

        var colorModeRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        colorModeRow.AddThemeConstantOverride("separation", 10);
        var colorModeLabel = Ui.MakeLabel(Ui.T("skin.laneLightColorMode"), 15, Ui.Text);
        colorModeLabel.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        colorModeLabel.VerticalAlignment = VerticalAlignment.Center;
        colorModeRow.AddChild(colorModeLabel);

        var colorModeOption = Ui.MakeOption(15);
        colorModeOption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Ui.FillOption(colorModeOption,
            Ui.T("skin.laneLightColorModeSkin"),
            Ui.T("skin.laneLightColorModeCustom"),
            Ui.T("skin.laneLightColorModeOff"));
        colorModeOption.Selected = (int)_tuning.EffectiveLaneLightColorSource;
        colorModeOption.ItemSelected += index =>
        {
            var source = (LaneLightColorSource)Mathf.Clamp((int)index, 0, 2);
            _tuning.SetLaneLightColorSource(source);
            ApplyAndPreview();
        };
        colorModeRow.AddChild(colorModeOption);
        _paramBox.AddChild(colorModeRow);

        var colorRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        colorRow.AddThemeConstantOverride("separation", 12);
        var colorLabel = Ui.MakeLabel(Ui.T("skin.laneLightColor"), 15, Ui.Text);
        colorLabel.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        colorLabel.VerticalAlignment = VerticalAlignment.Center;
        colorRow.AddChild(colorLabel);

        var colorPicker = new ColorPickerButton
        {
            Color = new Color(_tuning.LaneLightColor),
            CustomMinimumSize = new Vector2(140, 34),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        colorPicker.ColorChanged += c =>
        {
            _tuning.LaneLightColor = c.ToHtml(false);
            _tuning.SetLaneLightColorSource(LaneLightColorSource.Custom);
            colorModeOption.Selected = (int)LaneLightColorSource.Custom;
            ApplyAndPreview();
        };
        colorRow.AddChild(colorPicker);
        colorRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _paramBox.AddChild(colorRow);

        _paramBox.AddChild(Ui.Spacer(12));

        // ---- 音符判定后的消失方式 ----
        _paramBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.disappearSection"), 18));

        var disappearNote = Ui.MakeLabel(Ui.T("skin.disappearNote"), 13, TextDim);
        disappearNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(disappearNote);

        _paramBox.AddChild(DisappearRow(Ui.T("skin.tapDisappear"), _tuning.TapDisappear,
            v => { _tuning.TapDisappear = v; ApplyAndPreview(); }));

        _paramBox.AddChild(DisappearRow(Ui.T("skin.holdTailDisappear"), _tuning.HoldTailDisappear,
            v => { _tuning.HoldTailDisappear = v; ApplyAndPreview(); }));

        _paramBox.AddChild(Ui.Spacer(12));

        BuildLaneDirectionSection();

        _paramBox.AddChild(Ui.Spacer(10));

        var reset = Ui.MakeButton(Ui.T("skin.resetAll"), () =>
        {
            _tuning = new SkinTuning();
            _vsrgConfig = new VsrgConfig();
            SkinTuning.Save(_skin!, _tuning);
            VsrgConfig.Save(_skin!, _vsrgConfig);
            BuildParams();
            _preview?.SetTuning(_skin!, _tuning);
            _coverPreview?.SetTuning(_tuning);
            _embeddedChanged?.Invoke(_tuning, _vsrgConfig);
            SetStatus(Ui.T("skin.saved"));
        }, 16);
        reset.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _paramBox.AddChild(reset);
    }

    // ---------- 轨道滚动方向（本游戏专用，写入 VSRGConfig.json） ----------

    /// <summary>面尾渲染方式下拉。枚举新增模式后，这里会自动多出一项。</summary>
    private Control TailModeRow(HoldTailRenderMode current, Action<HoldTailRenderMode> onChanged)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        row.AddThemeConstantOverride("separation", 10);

        var label = Ui.MakeLabel(Ui.T("skin.tailMode"), 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var option = Ui.MakeOption(15);
        option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var modes = Enum.GetValues<HoldTailRenderMode>();
        var labels = new string[modes.Length];
        for (int i = 0; i < modes.Length; i++) labels[i] = Ui.T(TailModeLabelKey(modes[i]));
        Ui.FillOption(option, labels);

        int selected = Array.IndexOf(modes, current);
        option.Selected = selected >= 0 ? selected : 0;
        option.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, modes.Length - 1);
            onChanged(modes[i]);
        };
        row.AddChild(option);
        return row;
    }

    private static string TailModeLabelKey(HoldTailRenderMode mode) => mode switch
    {
        HoldTailRenderMode.StitchAuto => "skin.tailModeStitch",
        HoldTailRenderMode.OsuNative => "skin.tailModeOsuNative",
        _ => "skin.tailModeOsuNative",
    };

    private static string TailModeNote(HoldTailRenderMode mode) => Ui.T(mode switch
    {
        HoldTailRenderMode.StitchAuto => "skin.tailModeNoteStitch",
        HoldTailRenderMode.OsuNative => "skin.tailModeNoteOsuNative",
        _ => "skin.tailModeNoteOsuNative",
    });

    /// <summary>消失方式下拉（0 = 滚出屏幕，1 = 判定瞬间，2 = 过判定线）。</summary>
    private Control DisappearRow(string title, int value, Action<int> onChanged)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        row.AddThemeConstantOverride("separation", 10);
        var label = Ui.MakeLabel(title, 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var option = Ui.MakeOption(15);
        option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Ui.FillOption(option,
            Ui.T("skin.disappearScroll"),
            Ui.T("skin.disappearInstant"),
            Ui.T("skin.disappearPastLine"));
        option.Selected = Math.Clamp(value, 0, 2);
        option.ItemSelected += index => onChanged((int)index);
        row.AddChild(option);
        return row;
    }

    private void BuildLaneDirectionSection()
    {
        _paramBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.laneDirSection"), 18));

        var note = Ui.MakeLabel(Ui.T("skin.laneDirNote"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _paramBox.AddChild(note);

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        row.AddThemeConstantOverride("separation", 10);
        var label = Ui.MakeLabel(Ui.T("skin.editingKeys"), 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var option = Ui.MakeOption(15);
        option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var items = new string[18];
        for (int i = 0; i < items.Length; i++) items[i] = $"{i + 1}K";
        Ui.FillOption(option, items);
        _laneEditKeys = Math.Clamp(_laneEditKeys, 1, 18);
        option.Selected = _laneEditKeys - 1;
        _laneEditKeysOption = option;
        option.ItemSelected += index =>
        {
            _laneEditKeys = Math.Clamp((int)index + 1, 1, 18);
            RebuildLaneDirectionRows();
        };
        row.AddChild(option);
        _paramBox.AddChild(row);

        var quick = new HBoxContainer();
        quick.AddThemeConstantOverride("separation", 8);
        var allDown = Ui.MakeButton(Ui.T("skin.allDown"), () =>
        {
            _vsrgConfig.SetAll(_laneEditKeys, false);
            SaveVsrgConfig();
            RebuildLaneDirectionRows();
        }, 14);
        var allUp = Ui.MakeButton(Ui.T("skin.allUp"), () =>
        {
            _vsrgConfig.SetAll(_laneEditKeys, true);
            SaveVsrgConfig();
            RebuildLaneDirectionRows();
        }, 14);
        allDown.CustomMinimumSize = new Vector2(0, 34);
        allUp.CustomMinimumSize = new Vector2(0, 34);
        quick.AddChild(allDown);
        quick.AddChild(allUp);
        quick.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _paramBox.AddChild(quick);

        _laneDirBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _laneDirBox.AddThemeConstantOverride("separation", Ui.Px(8));
        _paramBox.AddChild(_laneDirBox);
        RebuildLaneDirectionRows();
    }

    private void RebuildLaneDirectionRows()
    {
        if (_laneDirBox == null) return;
        foreach (var c in _laneDirBox.GetChildren()) { _laneDirBox.RemoveChild(c); c.QueueFree(); }

        var lanes = _vsrgConfig.GetLanes(_laneEditKeys);
        for (int lane = 0; lane < _laneEditKeys; lane++)
        {
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
            row.AddThemeConstantOverride("separation", 10);

            var name = Ui.MakeLabel(Ui.T("skin.laneLabel", $"{lane + 1}"), 14, Ui.Text);
            name.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(name);

            int captured = lane;
            var up = new SignalSwitch
            {
                Text = Ui.T("skin.laneUpScroll"),
                ButtonPressed = lanes[lane],
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, Ui.Px(38)),
            };
            up.AddThemeFontSizeOverride("font_size", 14);
            up.Toggled += on =>
            {
                _vsrgConfig.SetLaneUp(_laneEditKeys, captured, on);
                SaveVsrgConfig();
            };
            row.AddChild(up);
            _laneDirBox.AddChild(row);
        }
    }

    private void SaveVsrgConfig()
    {
        if (_skin == null) return;
        VsrgConfig.Save(_skin, _vsrgConfig);
        _embeddedChanged?.Invoke(_tuning, _vsrgConfig);
        SetStatus(Ui.T("skin.saved"));
    }

    /// <summary>一行参数：标题 + 滑条 + 数值。</summary>
    /// <summary>上隐/下隐形式选择：纯色块（硬切）或 渐变淡入淡出。</summary>
    private Control CoverStyleRow(bool gradient, Action<bool> onChange)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(Ui.T("skin.coverStyle"), 15, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var option = Ui.MakeOption(14);
        Ui.FillOption(option,
            Ui.T("skin.coverStyleHard"),
            Ui.T("skin.coverStyleFade"));
        option.Selected = gradient ? 1 : 0;
        option.ItemSelected += index => onChange(index == 1);
        option.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(option);

        return row;
    }

    private Control SliderRow(string title, double min, double max, double step,
        float initial, Action<double> onChange)    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(44)) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(title, 16, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            CustomMinimumSize = new Vector2(Ui.Px(240), Ui.Px(30)),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        slider.SetValueSilent(initial);
        row.AddChild(slider);

        var value = Ui.MakeLabel($"{initial:0.00}", 15, Accent);
        value.CustomMinimumSize = new Vector2(Ui.Px(64), 0);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(value);

        slider.ValueChanged += v =>
        {
            value.Text = $"{v:0.00}";
            onChange(v);
        };

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    /// <summary>
    /// 面尾贴图的留白诊断：把实际透明边显示出来，
    /// 让玩家知道「拼接自动对齐」模式会自动怎么处理。
    /// </summary>
    private string TailDiagnosticsText()
    {
        if (_skin == null || _skin.IsDefault) return "";

        var assets = ManiaSkinAssets.Build(_skin, 4);
        var tail = assets.NoteTail.Length > 0 ? assets.NoteTail[0] : null;
        if (tail == null) return Ui.T("skin.tailNoImage");

        return Ui.T("skin.tailDiagnostics",
            $"{tail.DisplayWidth:0}x{tail.DisplayHeight:0}",
            $"{tail.OpaqueTop:0.#}", $"{tail.OpaqueBottom:0.#}",
            $"{tail.OpaqueWidth:0.#}", $"{tail.OpaqueHeight:0.#}");
    }

    private void ApplyAndPreview()
    {
        if (_skin == null) return;
        SkinTuning.Save(_skin, _tuning);
        _preview?.SetTuning(_skin, _tuning);
        _coverPreview?.SetTuning(_tuning);
        _embeddedChanged?.Invoke(_tuning, _vsrgConfig);
        SetStatus(Ui.T("skin.saved"));
    }

    private void SetStatus(string message)
    {
        if (_statusLabel == null) return;
        _statusLabel.Text = message;
        _statusTimer = 2.0;
    }

    public override void _Process(double delta)
    {
        if (_statusTimer <= 0) return;
        _statusTimer -= delta;
        if (_statusTimer <= 0) _statusLabel?.Text = "";
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode == Key.Escape)
        {
            Back();
            AcceptEvent();
        }
    }

    // ---------- 预览 ----------

    /// <summary>
    /// 长条预览：并排画「正常 / 缩尾后 / 下滚」三根长条，
    /// 参数一改立刻重绘，能直观看出缩尾效果（对齐 YAVSRG 的三向预览做法）。
    /// </summary>
    private sealed partial class HoldPreview : Control
    {
        private SkinInfo? _skin;
        private SkinTuning _tuning = new();

        public void SetTuning(SkinInfo skin, SkinTuning tuning)
        {
            _skin = skin;
            _tuning = tuning;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.03f, 0.04f, 0.06f, 0.9f));

            float colWidth = size.X / 4f;
            string[] titles =
            {
                Ui.T("skin.previewNone"),
                Ui.T("skin.previewTrim"),
                Ui.T("skin.previewDown"),
                Ui.T("skin.previewTail"),
            };

            for (int i = 0; i < 4; i++)
            {
                float cx = colWidth * (i + 0.5f);
                DrawColumn(cx, size.Y, i, titles[i]);
            }
        }

        private void DrawColumn(float cx, float height, int mode, string title)
        {
            var font = GetThemeDefaultFont();
            float laneWidth = Math.Min(colWidthSafe() * 0.5f, 90f);
            float left = cx - laneWidth * 0.5f;

            // 轨道底
            DrawRect(new Rect2(left, 40, laneWidth, height - 80), new Color(0.06f, 0.07f, 0.09f, 1f));

            // 判定线
            float judgeY = 40 + (height - 80) * _tuning.JudgeLineRatio;
            DrawRect(new Rect2(left, judgeY - 1, laneWidth, 2), new Color(1, 1, 1, 0.7f));

            // 长条：取一个固定长度便于对比
            float noteHeight = 18f * _tuning.NoteHeightScale;
            float holdLength = (height - 80) * 0.42f;

            float trim = laneWidth * _tuning.HoldTrim;
            // 正常 / 缩尾 两种模式都按上滚画；第三种模拟下滚
            float headY = mode == 2 ? judgeY - holdLength : judgeY;
            float tailY = headY - holdLength + (mode == 1 ? trim : 0);

            // 尾巴不能越过头部太多
            if (mode == 1 && tailY > headY - noteHeight) tailY = headY - noteHeight * 0.5f;

            var bodyColor = new Color(0.37f, 0.55f, 0.72f, 0.92f);
            var headColor = new Color(0.58f, 0.73f, 0.86f, 1f);

            float top = Math.Min(tailY, headY);
            float bottom = Math.Max(tailY, headY);

            // 长条体
            if (bottom - top > 1)
                DrawRect(new Rect2(left + laneWidth * 0.12f, top, laneWidth * 0.76f, bottom - top), bodyColor);

            // 头
            DrawRect(new Rect2(left, headY - noteHeight * 0.5f, laneWidth, noteHeight), headColor);

            // 尾
            if (mode == 3)
            {
                // 第 4 列：演示当前面尾渲染方式。
                // 画一条参考线表示尾巴末端，再画贴图矩形。
                float tailTop = tailY - noteHeight * 1.6f;
                bool stitch = _tuning.EffectiveTailRenderMode == HoldTailRenderMode.StitchAuto;

                if (stitch)
                {
                    // 拼接自动对齐：贴图内容紧贴尾巴末端
                    DrawRect(new Rect2(left + laneWidth * 0.1f, tailY - noteHeight,
                        laneWidth * 0.8f, noteHeight), headColor with { A = 0.85f });
                }
                else
                {
                    // osu 原生：整张图以尾巴位置居中，透明留白保留原有作用
                    DrawRect(new Rect2(left + laneWidth * 0.1f, tailTop + noteHeight * 0.3f,
                        laneWidth * 0.8f, noteHeight), headColor with { A = 0.55f });
                }

                // 尾巴末端参考线
                DrawRect(new Rect2(left + laneWidth * 0.04f, tailY - 1, laneWidth * 0.92f, 2),
                    new Color(1f, 0.4f, 0.4f, 0.8f));

                if (font != null)
                {
                    string tag = Ui.T(stitch ? "skin.alignOn" : "skin.alignOff");
                    DrawString(font, new Vector2(left, height - 38), tag,
                        HorizontalAlignment.Center, laneWidth, 12,
                        stitch ? new Color(0.4f, 1f, 0.6f) : new Color(0.55f, 0.78f, 1f));

                    string off = stitch ? $"{_tuning.HoldTailOffset:+0;-0;0}px" : "";
                    if (off.Length > 0)
                        DrawString(font, new Vector2(left, height - 22), off,
                            HorizontalAlignment.Center, laneWidth, 11, new Color(1, 1, 1, 0.45f));
                }

                return;
            }

            // 尾（用一条亮边表示）
            DrawRect(new Rect2(left + laneWidth * 0.06f, tailY - 2, laneWidth * 0.88f, 4),
                new Color(0.75f, 0.88f, 1f, 0.9f));

            if (font != null)
            {
                DrawString(font, new Vector2(left, 26), title,
                    HorizontalAlignment.Center, laneWidth, 14, new Color(1, 1, 1, 0.7f));

                string info = mode == 1 ? $"{_tuning.HoldTrim:+0.00;-0.00;0.00}" : "";
                if (info.Length > 0)
                    DrawString(font, new Vector2(left, height - 20), info,
                        HorizontalAlignment.Center, laneWidth, 13, new Color(1, 1, 1, 0.5f));
            }
        }

        private float colWidthSafe() => Size.X / 4f;
    }

    /// <summary>
    /// 上隐 / 下隐预览：一条迷你轨道 + 若干音符，实时显示遮挡范围和边界。
    /// </summary>
    private sealed partial class CoverPreview : Control
    {
        /// <summary>渐变带高度占黑块高度的比例，与游玩画面一致。</summary>
        private const float CoverFadeRatio = 0.45f;

        private SkinTuning _tuning = new();

        public void SetTuning(SkinTuning tuning)
        {
            _tuning = tuning;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var size = Size;
            if (size.X < 40 || size.Y < 60) return;

            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.03f, 0.04f, 0.06f, 0.95f));

            float pad = 12f;
            float laneW = Math.Min(size.X * 0.34f, 220f);
            float left = (size.X - laneW) * 0.5f;
            float top = pad + 16;
            float bottom = size.Y - pad - 16;
            float judgeY = top + (bottom - top) * 0.84f;

            // 轨道
            DrawRect(new Rect2(left, top, laneW, bottom - top), new Color(0.07f, 0.08f, 0.11f));

            // 音符
            for (int i = 0; i < 6; i++)
            {
                float y = top + (bottom - top) * (0.10f + i * 0.13f);
                DrawRect(new Rect2(left + 6, y - 5, laneW - 12, 10), new Color(0.45f, 0.72f, 0.95f));
            }

            // 轨道光效预览（从判定线向上渐隐）
            var lightSource = _tuning.EffectiveLaneLightColorSource;
            if (lightSource != LaneLightColorSource.Off)
            {
                float glowH = (judgeY - top) * Math.Clamp(_tuning.LaneLightHeight, 0.02f, 0.8f);
                float glowA = Math.Clamp(_tuning.LaneLightOpacity, 0f, 1f);
                Color glowColor = lightSource == LaneLightColorSource.Skin
                    ? new Color(0.45f, 0.72f, 0.95f)
                    : new Color(_tuning.LaneLightColor);

                const int bands = 10;
                float bandH = glowH / bands;
                for (int i = 0; i < bands; i++)
                {
                    float t = i / (float)bands;
                    float a = glowA * (1f - t) * (1f - t);
                    DrawRect(new Rect2(left, judgeY - bandH * (i + 1), laneW, bandH + 0.5f),
                        glowColor with { A = a });
                }
            }

            // 判定线
            DrawRect(new Rect2(left, judgeY - 1, laneW, 2), new Color(1, 1, 1, 0.8f));

            var cover = new Color(0.01f, 0.02f, 0.03f, 0.96f);
            var edge = new Color(1, 1, 1, 0.15f);

            var font = GetThemeDefaultFont();

            if (_tuning.SuddenEnabled)
            {
                // 上隐黑块挡住顶部（进入侧），始终纯色
                float h = (judgeY - top) * Math.Clamp(_tuning.SuddenHeight, 0f, 0.95f);
                DrawRect(new Rect2(left, top, laneW, h), cover);

                if (_tuning.SuddenGradient)
                {
                    // 渐变带贴在黑块下边缘往下（音符下落时先渐暗再没入黑块）
                    float fade = h * CoverFadeRatio;
                    const int bands = 10;
                    float bandH = Math.Max(0.5f, fade / bands);
                    for (int i = 0; i < bands; i++)
                    {
                        float t = (i + 0.5f) / bands;
                        float a = 0.94f * (1f - t) * (1f - t);
                        DrawRect(new Rect2(left, top + h + i * bandH, laneW, bandH + 0.5f), cover with { A = a });
                    }
                }
                else
                {
                    DrawRect(new Rect2(left, top + h - 1, laneW, 1), edge);
                }

                if (font != null)
                    DrawString(font, new Vector2(pad, 14),
                        $"{Ui.T("skin.sudden")}  {_tuning.SuddenHeight * 100:0}%  " +
                        (_tuning.SuddenGradient ? Ui.T("skin.coverStyleFade") : Ui.T("skin.coverStyleHard")) +
                        (_tuning.SuddenFollowSv ? "  SV" : ""),
                        HorizontalAlignment.Left, size.X * 0.5f - pad, 12, new Color(1, 1, 1, 0.6f));
            }

            if (_tuning.HiddenEnabled)
            {
                // 预览是下滚：下隐黑块贴预览底部往上盖（与上隐镜像，会盖过判定线附近）
                float h = (bottom - top) * Math.Clamp(_tuning.HiddenHeight, 0f, 0.95f);
                float blockTop = Math.Max(top, bottom - h);
                DrawRect(new Rect2(left, blockTop, laneW, bottom - blockTop), cover);

                if (_tuning.HiddenGradient)
                {
                    // 渐变带贴在黑块上边缘往上（音符接近黑块时渐隐）
                    float fade = h * CoverFadeRatio;
                    float bandTop = blockTop - fade;
                    const int bands = 10;
                    float bandH = Math.Max(0.5f, fade / bands);
                    for (int i = 0; i < bands; i++)
                    {
                        float t = (i + 0.5f) / bands;
                        float a = 0.94f * t * t;
                        DrawRect(new Rect2(left, bandTop + i * bandH, laneW, bandH + 0.5f), cover with { A = a });
                    }
                }
                else
                {
                    DrawRect(new Rect2(left, blockTop, laneW, 1), edge);
                }

                if (font != null)
                    DrawString(font, new Vector2(size.X * 0.5f + pad, 14),
                        $"{Ui.T("skin.hidden")}  {_tuning.HiddenHeight * 100:0}%  " +
                        (_tuning.HiddenGradient ? Ui.T("skin.coverStyleFade") : Ui.T("skin.coverStyleHard")) +
                        (_tuning.HiddenFollowSv ? "  SV" : ""),
                        HorizontalAlignment.Right, size.X * 0.5f - pad, 12, new Color(1, 1, 1, 0.6f));
            }

            if (!_tuning.SuddenEnabled && !_tuning.HiddenEnabled && font != null)
            {
                DrawString(font, new Vector2(left, size.Y - 4), Ui.T("skin.coverOff"),
                    HorizontalAlignment.Center, laneW, 12, new Color(1, 1, 1, 0.35f));
            }
        }
    }
}
