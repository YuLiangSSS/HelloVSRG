using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 判定集编辑器。参考 YAVSRG 的 Ruleset 编辑页：
/// 左侧选判定集，右侧逐档编辑（名字、早/晚窗口、权重、断连、颜色），支持增删档位。
///
/// 档位数量不设上限，因此能做出 osu 的 6 档、DJMAX 的 10+ 档等任意体系。
/// </summary>
public sealed partial class JudgeEditorScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    public Action? OnBack { get; set; }

    private ItemList _setList = null!;
    private VBoxContainer _detail = null!;
    private HBoxContainer _pageTabs = null!;
    private Button _judgeTab = null!;
    private Button _ratingTab = null!;
    private bool _ratingPage;
    private readonly List<JudgeSet> _sets = new();

    /// <summary>记住上次编辑的判定集：从别的界面回来时仍停在同一份设置上。</summary>
    private static string _lastEditSetId = "";

    /// <summary>上次打开编辑器时全局选中的判定集，用来判断用户是否在选歌页换了判定。</summary>
    private static string _lastGlobalJudgeSetId = "";

    /// <summary>当前详情页里所有数值输入框（用于归一化后同步显示）。</summary>
    private readonly List<(LineEdit Edit, Func<double> Value, int Decimals)> _numberEdits = new();

    /// <summary>判定表头：按首行控件的实际中心定位，避免主题 padding / UI 缩放导致列宽猜错。</summary>
    private Control? _judgeHeader;
    private readonly List<(Label Label, Control Target)> _judgeHeaderTargets = new();
    private bool _judgeHeaderDirty;

    /// <summary>正在批量化刷新数值框文本，避免 TextChanged 递归。</summary>
    private bool _refreshingNumbers;

    /// <summary>正在修正固定 BPM 输入框文本，避免 TextChanged 递归。</summary>
    private bool _refreshingFixedBpm;

    /// <summary>详情页重建中，避免数值框失焦回调再次触发重建。</summary>
    private bool _rebuilding;

    /// <summary>本次打开编辑器后是否有过改动（离屏兜底保存只在改过时写盘）。</summary>
    private bool _dirty;

    private Label? _summaryLabel;

    private JudgeSet? _editing;

    /// <summary>通用调色板浮层；颜色选择不绑定具体档位，方便以后复用到渐变 stop。</summary>
    private ColorPaletteOverlay _paletteOverlay = null!;

    private JudgeSet? _paletteSet;
    private int _paletteWindowIndex = -1;

    /// <summary>新建判定集时选择的类型（0 = 绝对，1 = BPM 关联）。</summary>
    private OptionButton _newType = null!;

    /// <summary>新建判定集时选择的模板（0 = 空白，1 = osu!mania ScoreV2）。</summary>
    private OptionButton _newTemplate = null!;

    /// <summary>ScoreV2 模板的 OD 选择行。</summary>
    private Control _newOdRow = null!;

    /// <summary>ScoreV2 模板的 OD 值（0.00 ~ 10.00）。</summary>
    private double _newOd = 8.0;

    /// <summary>当前选中的谱面（用于按歌曲 BPM 预览判定窗口）；可为空。</summary>
    public ChartInfo? Chart;

    /// <summary>BPM-关联判定预览选中的 BPM（&lt;=0 表示用主 BPM）。</summary>
    private double _previewBpm = -1;

    /// <summary>当前歌曲的 BPM 分析缓存（避免每次改参数都重新解析谱面）。</summary>
    private ChartBpmInfo? _bpmInfo;

    private Label _statusLabel = null!;
    private double _statusTimer;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        // 顶栏
        var header = Ui.MakeNavBar(Ui.T("judge.editorTitle"), () => Back(), out var trailing);

        var autoHint = Ui.MakeLabel(Ui.T("judge.autoSaveHint"), 13, TextDim);
        autoHint.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(autoHint);

        _statusLabel = Ui.MakeLabel("", 15, Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_statusLabel);
        column.AddChild(header);

        // 主体：左列表 + 右详情
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        column.AddChild(body);

        var left = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        left.AddThemeConstantOverride("separation", 8);
        body.AddChild(left);

        left.AddChild(Ui.MakeLabel(Ui.T("judge.sets"), 16, TextDim));

        // 模板：空白（两个判定）或 osu!mania ScoreV2（六个判定 + OD 滑条）。
        var templateRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
        templateRow.AddThemeConstantOverride("separation", 8);
        var templateLabel = Ui.MakeLabel(Ui.T("judge.template"), 14, TextDim);
        templateLabel.CustomMinimumSize = new Vector2(42, 0);
        templateLabel.VerticalAlignment = VerticalAlignment.Center;
        templateRow.AddChild(templateLabel);
        _newTemplate = Ui.MakeOption(14);
        _newTemplate.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Ui.FillOption(_newTemplate,
            Ui.T("judge.templateBlank"),
            Ui.T("judge.templateScoreV2"));
        _newTemplate.Selected = 0;
        templateRow.AddChild(_newTemplate);
        left.AddChild(templateRow);

        // OD 滑条：0.00 ~ 10.00，步进 0.01。
        _newOdRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 34), Visible = false };
        _newOdRow.AddThemeConstantOverride("separation", 8);
        var odLabel = Ui.MakeLabel(Ui.T("judge.od"), 14, TextDim);
        odLabel.CustomMinimumSize = new Vector2(42, 0);
        odLabel.VerticalAlignment = VerticalAlignment.Center;
        _newOdRow.AddChild(odLabel);
        var odSlider = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 10,
            Step = 0.01,
            CustomMinimumSize = new Vector2(190, 26),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        odSlider.SetValueSilent(_newOd);
        _newOdRow.AddChild(odSlider);
        var odValue = Ui.MakeLabel($"{_newOd:0.00}", 14, Accent);
        odValue.CustomMinimumSize = new Vector2(52, 0);
        odValue.VerticalAlignment = VerticalAlignment.Center;
        _newOdRow.AddChild(odValue);
        odSlider.ValueChanged += v =>
        {
            _newOd = Math.Clamp(v, 0, 10);
            odValue.Text = $"{_newOd:0.00}";
        };
        left.AddChild(_newOdRow);

        _newTemplate.ItemSelected += index =>
        {
            bool scoreV2 = index == 1;
            _newOdRow.Visible = scoreV2;
            if (_newType != null)
            {
                _newType.Selected = scoreV2 ? 0 : _newType.Selected;
                _newType.Disabled = scoreV2;
            }
        };

        // 新建：先选类型（绝对 / BPM 关联）再创建，避免两种判定混用。
        // 放在列表上方，下拉框有足够空间向下展开，不会顶出屏幕。
        var newRow = new HBoxContainer();
        newRow.AddThemeConstantOverride("separation", 8);
        left.AddChild(newRow);

        _newType = Ui.MakeOption(14);
        _newType.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Ui.FillOption(_newType, Ui.T("judge.typeAbsolute"), Ui.T("judge.typeBpm"));
        _newType.Selected = 0;
        newRow.AddChild(_newType);

        var create = Ui.MakeButton(Ui.T("judge.new"), () =>
        {
            var set = _newTemplate.Selected == 1
                ? JudgeSets.CreateScoreV2(_newOd)
                : JudgeSets.CreateEmpty(_newType.Selected == 1);
            ReloadSets(set.Id);
            SetStatus(Ui.T("judge.created", set.Name));
        }, 15);
        create.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        newRow.AddChild(create);

        left.AddChild(Ui.Spacer(2));

        _setList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AutoHeight = false,
        };
        _setList.ItemSelected += _ => OnSetSelected();
        left.AddChild(ListFactory.Wrap(_setList, 12));

        var leftButtons = new HBoxContainer();
        leftButtons.AddThemeConstantOverride("separation", 8);
        left.AddChild(leftButtons);

        var dup = Ui.MakeButton(Ui.T("judge.duplicate"), () =>
        {
            if (_editing == null) return;
            var copy = JudgeSets.Duplicate(_editing);
            ReloadSets(copy.Id);
            SetStatus(Ui.T("judge.duplicated", copy.Name));
        }, 15);
        dup.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftButtons.AddChild(dup);

        var del = Ui.MakeButton(Ui.T("judge.delete"), () =>
        {
            if (_editing == null || _editing.IsBuiltin) return;
            string name = _editing.Name;
            JudgeSets.Remove(_editing);
            ReloadSets("");
            SetStatus(Ui.T("judge.deleted", name));
        }, 15);
        del.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftButtons.AddChild(del);

        // 右侧详情
        var rightPanel = Ui.MakePanel();
        rightPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(rightPanel);

        var rightColumn = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightColumn.AddThemeConstantOverride("separation", 8);
        rightPanel.AddChild(rightColumn);

        _pageTabs = new HBoxContainer { CustomMinimumSize = new Vector2(0, 38) };
        _pageTabs.AddThemeConstantOverride("separation", 8);
        rightColumn.AddChild(_pageTabs);

        _judgeTab = MakePageTab(Ui.T("judge.pageJudge"), false);
        _ratingTab = MakePageTab(Ui.T("judge.pageRating"), true);
        _pageTabs.AddChild(_judgeTab);
        _pageTabs.AddChild(_ratingTab);
        _pageTabs.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rightColumn.AddChild(scroll);

        _detail = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detail.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_detail);

        // 窗口尺寸 / UI 缩放 / 主题变化后，列位置可能变化，下一帧重新把表头贴回输入框中心。
        Resized += () => _judgeHeaderDirty = true;
        ThemeChanged += () => _judgeHeaderDirty = true;

        // 若用户刚在选歌页换了判定，以全局选择为准；否则回到上次编辑的那一份
        string preferred = Settings.JudgeSetId;
        if (preferred == _lastGlobalJudgeSetId && _lastEditSetId.Length > 0)
            preferred = _lastEditSetId;
        _lastGlobalJudgeSetId = Settings.JudgeSetId;
        ReloadSets(preferred);
        RefreshPageTabs();

        _paletteOverlay = new ColorPaletteOverlay();
        _paletteOverlay.ColorPicked += OnPaletteColorPicked;
        AddChild(_paletteOverlay);
    }

    /// <summary>重建左侧列表并选中指定判定集。</summary>
    private void ReloadSets(string selectId)
    {
        _sets.Clear();
        _sets.AddRange(JudgeSets.All());

        _setList.Clear();
        foreach (var set in _sets)
        {
            string line = set.Id.Length == 0
                ? set.Name
                : $"{set.Name}  ({set.Windows.Count})";
            _setList.AddItem(line);
        }

        int index = _sets.FindIndex(s => s.Id == selectId && s.Id.Length > 0);
        if (index < 0)
        {
            // 没有明确指定时，优先回到上次编辑过的那份（别每次都跳回第一份）
            index = _sets.FindIndex(s => s.Id == _lastEditSetId && s.Id.Length > 0);
        }
        if (index < 0)
        {
            // 没指定或指定的是「跟随谱面」时，优先落到可编辑的自定义集
            index = _sets.FindIndex(s => !s.IsBuiltin);
            if (index < 0) index = _sets.FindIndex(s => s.Id.Length > 0);
            if (index < 0) index = 0;
        }
        if (_sets.Count > 0) _setList.Select(index);

        OnSetSelected();
    }

    private void OnSetSelected()
    {
        var selected = _setList.GetSelectedItems();
        if (selected.Length == 0 || _sets.Count == 0) return;

        int index = Math.Clamp(selected[0], 0, _sets.Count - 1);
        _editing = _sets[index];
        if (_editing.Id.Length > 0) _lastEditSetId = _editing.Id;
        _previewBpm = -1;

        // 跟随谱面这一项没有可编辑的档位，直接提示
        RebuildDetail();
    }

    private void RefreshPageTabs()
    {
        if (_pageTabs == null) return;
        StylePageTab(_judgeTab, !_ratingPage);
        StylePageTab(_ratingTab, _ratingPage);
    }

    private Button MakePageTab(string text, bool rating)
    {
        var button = new Button
        {
            Text = text,
            ToggleMode = true,
            CustomMinimumSize = new Vector2(Ui.Px(150), Ui.Px(36)),
            FocusMode = FocusModeEnum.All,
        };
        button.AddThemeFontSizeOverride("font_size", Ui.Fs(15));
        button.Pressed += () => SwitchPage(rating);
        return button;
    }

    /// <summary>与 HUD / 皮肤编辑器的页签一致：选中只换配色（主色描边 + 强调底），不改变按钮尺寸。</summary>
    private static void StylePageTab(Button button, bool selected)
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

    private void SwitchPage(bool rating)
    {
        if (_ratingPage == rating)
        {
            // ToggleMode 会把当前页签的按下态翻掉，重新刷回选中样式。
            RefreshPageTabs();
            return;
        }
        _ratingPage = rating;
        RefreshPageTabs();
        RebuildDetail();
    }

    private void RebuildDetail()
    {
        if (_rebuilding) return;
        _rebuilding = true;
        try
        {
            RebuildDetailCore();
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private void RebuildDetailCore()
    {
        _numberEdits.Clear();
        _judgeHeader = null;
        _judgeHeaderTargets.Clear();
        _judgeHeaderDirty = false;
        _summaryLabel = null;

        foreach (var child in _detail.GetChildren())
        {
            _detail.RemoveChild(child);
            child.QueueFree();
        }

        if (_editing == null) return;

        if (_ratingPage)
        {
            BuildRatingPage(_editing);
            return;
        }

        // 名称
        var nameRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        nameRow.AddThemeConstantOverride("separation", 12);
        _detail.AddChild(nameRow);

        var nameLabel = Ui.MakeLabel(Ui.T("judge.setName"), 16, Ui.Text);
        nameLabel.CustomMinimumSize = new Vector2(120, 0);
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameRow.AddChild(nameLabel);

        var nameEdit = new LineEdit
        {
            Text = _editing.Name,
            CustomMinimumSize = new Vector2(420, 40),
            Editable = !_editing.IsBuiltin,
        };
        nameEdit.TextChanged += text =>
        {
            if (_editing == null || _editing.IsBuiltin) return;
            _editing.Name = text;
            SaveEdits();
            RefreshListLabels();
        };
        nameRow.AddChild(nameEdit);

        // 跟随谱面时不可编辑
        if (_editing.Id.Length == 0)
        {
            var hint = Ui.MakeLabel(Ui.T("judge.followHint"), 15, TextDim);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(hint);
            return;
        }

        if (_editing.IsBuiltin)
        {
            var hint = Ui.MakeLabel(Ui.T("judge.builtinHint"), 15, TextDim);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(hint);
        }

        _detail.AddChild(Ui.Spacer(4));

        // 判定类型（创建时确定，绝对 / BPM 关联不可混用）
        _detail.AddChild(Ui.MakeLabel(
            _editing.BpmLinked ? Ui.T("judge.typeBpmDesc") : Ui.T("judge.typeAbsoluteDesc"),
            14, _editing.BpmLinked ? Accent : TextDim));

        _detail.AddChild(MakePriorityRow(_editing));

        if (_editing.BpmLinked)
        {
            var minRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            minRow.AddThemeConstantOverride("separation", 10);
            var minLabel = Ui.MakeLabel(Ui.T("judge.minBpm"), 16, Ui.Text);
            minLabel.CustomMinimumSize = new Vector2(160, 0);
            minLabel.VerticalAlignment = VerticalAlignment.Center;
            minRow.AddChild(minLabel);
            minRow.AddChild(NumberField(_editing.MinBpm, !_editing.IsBuiltin, v =>
            {
                _editing.MinBpm = Math.Clamp(v, 1, 100000);
                return _editing.MinBpm;
            }, RebuildDetail));
            _detail.AddChild(minRow);

            var maxRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            maxRow.AddThemeConstantOverride("separation", 10);
            var maxLabel = Ui.MakeLabel(Ui.T("judge.maxBpm"), 16, Ui.Text);
            maxLabel.CustomMinimumSize = new Vector2(160, 0);
            maxLabel.VerticalAlignment = VerticalAlignment.Center;
            maxRow.AddChild(maxLabel);
            maxRow.AddChild(NumberField(_editing.MaxBpm, !_editing.IsBuiltin, v =>
            {
                _editing.MaxBpm = Math.Clamp(v, 1, 100000);
                return _editing.MaxBpm;
            }, RebuildDetail));
            _detail.AddChild(maxRow);

            var fixedRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            fixedRow.AddThemeConstantOverride("separation", 10);
            var fixedLabel = Ui.MakeLabel(Ui.T("judge.fixedBpm"), 16, Ui.Text);
            fixedLabel.CustomMinimumSize = new Vector2(160, 0);
            fixedLabel.VerticalAlignment = VerticalAlignment.Center;
            fixedRow.AddChild(fixedLabel);

            var fixedEdit = new LineEdit
            {
                Text = _editing.FixedBpm > 0 ? $"{_editing.FixedBpm:0}" : "",
                PlaceholderText = Ui.T("judge.fixedBpmPlaceholder"),
                CustomMinimumSize = new Vector2(160, 34),
                MaxLength = 6,
                Editable = !_editing.IsBuiltin,
                Alignment = HorizontalAlignment.Center,
            };
            fixedEdit.TextChanged += text => ApplyFixedBpmText(_editing, fixedEdit, text, rebuild: false);
            fixedEdit.FocusExited += () =>
            {
                if (!IsInstanceValid(fixedEdit)) return;
                ApplyFixedBpmText(_editing, fixedEdit, fixedEdit.Text, rebuild: true);
            };
            fixedEdit.TextSubmitted += text =>
            {
                if (!IsInstanceValid(fixedEdit)) return;
                ApplyFixedBpmText(_editing, fixedEdit, text, rebuild: true);
            };
            fixedRow.AddChild(fixedEdit);
            fixedRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _detail.AddChild(fixedRow);

            var fixedHint = Ui.MakeLabel(Ui.T("judge.fixedBpmHint"), 13, TextDim);
            fixedHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(fixedHint);

            if (_editing.FixedBpm <= 0)
            {
                var bpmHint = Ui.MakeLabel(Ui.T("judge.bpmHint", $"{_editing.ReferenceBpm:0}"), 13, TextDim);
                bpmHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _detail.AddChild(bpmHint);
            }

            _detail.AddChild(Ui.Spacer(4));
            _detail.AddChild(BuildBpmPreview(_editing));
        }

        _detail.AddChild(Ui.Spacer(6));

        // 断连上限：选中的档位及更差档命中即断连（如选 200 → 200/100/0 出现即断连）。
        // 最好档不能作为断连上限（否则连击永远无法累计），最差档（Miss）永远断连。
        if (_editing.Windows.Count > 1)
        {
            int capWorst = _editing.Windows.Count - 1;
            var capRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            capRow.AddThemeConstantOverride("separation", 12);
            _detail.AddChild(capRow);

            var capLabel = Ui.MakeLabel(Ui.T("judge.comboBreakCap"), 16, Ui.Text);
            capLabel.CustomMinimumSize = new Vector2(120, 0);
            capLabel.VerticalAlignment = VerticalAlignment.Center;
            capRow.AddChild(capLabel);

            var capOption = Ui.MakeOption(15);
            capOption.CustomMinimumSize = new Vector2(320, 36);
            capOption.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            for (int i = 1; i <= capWorst; i++)
                capOption.AddItem(Ui.T("judge.comboBreakCapItem", _editing.NameOf(i)));
            capOption.Selected = Math.Clamp(_editing.ComboBreakCapIndex, 1, capWorst) - 1;
            capOption.Disabled = _editing.IsBuiltin;
            capOption.ItemSelected += index =>
            {
                if (_editing == null) return;
                _editing.SetComboBreakCap((int)index + 1);
                SaveEdits();
            };
            capRow.AddChild(capOption);
            capRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

            var capNote = Ui.MakeLabel(Ui.T("judge.comboBreakCapNote"), 13, TextDim);
            capNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detail.AddChild(capNote);
        }

        // 表头不再手写列宽：建完首行后按控件的实际几何中心定位，
        // 主题 padding、UI 缩放、不同字体宽度都不会让表头漂移。
        var head = new Control { CustomMinimumSize = new Vector2(0, 40) };
        _detail.AddChild(head);
        _judgeHeader = head;

        var nameHead = HeaderLabel(Ui.T("judge.colName"));
        var earlyHead = HeaderLabel(Ui.T(_editing.BpmLinked ? "judge.colEarlyCoef" : "judge.colEarly"));
        var lateHead = HeaderLabel(Ui.T(_editing.BpmLinked ? "judge.colLateCoef" : "judge.colLate"));
        var weightHead = HeaderLabel(Ui.T("judge.colWeight"));
        head.AddChild(nameHead);
        head.AddChild(earlyHead);
        head.AddChild(lateHead);
        head.AddChild(weightHead);

        // 逐档行
        for (int i = 0; i < _editing.Windows.Count; i++)
        {
            var row = MakeWindowRow(_editing, i);
            _detail.AddChild(row);

            // 以第一行作为对齐基准：名称输入框、三个数值组。
            if (i == 0)
            {
                var cells = row.GetChildren();
                TrackHeader(nameHead, cells[1]);
                TrackHeader(earlyHead, cells[2]);
                TrackHeader(lateHead, cells[3]);
                TrackHeader(weightHead, cells[4]);
            }
        }
        _judgeHeaderDirty = true;
        CallDeferred(nameof(AlignJudgeHeader));

        _detail.AddChild(Ui.Spacer(8));

        // 增删档位
        var actions = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        actions.AddThemeConstantOverride("separation", 10);
        _detail.AddChild(actions);

        var add = Ui.MakeButton(Ui.T("judge.addWindow"), () =>
        {
            if (_editing == null) return;
            JudgeSets.InsertWindow(_editing, _editing.Windows.Count - 1);
            SaveEdits();
            RebuildDetail();
            RefreshListLabels();
            SetStatus(Ui.T("judge.added"));
        }, 15);
        add.CustomMinimumSize = new Vector2(0, 40);
        actions.AddChild(add);

        var autoSort = Ui.MakeButton(Ui.T("judge.autoSort"), () =>
        {
            if (_editing == null) return;
            JudgeSets.AutoSort(_editing);
            SaveEdits();
            RebuildDetail();
            RefreshListLabels();
            SetStatus(Ui.T("judge.sorted"));
        }, 15);
        autoSort.CustomMinimumSize = new Vector2(0, 40);
        actions.AddChild(autoSort);

        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _summaryLabel = Ui.MakeLabel(JudgeSets.DescribeSummary(_editing), 14, TextDim);
        _summaryLabel.VerticalAlignment = VerticalAlignment.Center;
        actions.AddChild(_summaryLabel);

        // 数值输入支持分数（如 2/3 = 0.66667），给个明示
        var fracHint = Ui.MakeLabel(Ui.T("judge.fractionHint"), 12, TextDim);
        fracHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.AddChild(fracHint);

        // ---- 可判定范围（偏早 / 偏晚） ----
        _detail.AddChild(Ui.Spacer(12));
        _detail.AddChild(Ui.MakeLabel(Ui.T("range.section"), 21, Accent));
        _detail.AddChild(MakeJudgeRangePanel(_editing));

        // ---- 长条判定机制（每个判定集各有一份）----
        _detail.AddChild(Ui.Spacer(12));
        _detail.AddChild(Ui.MakeLabel(Ui.T("hold.section"), 21, Accent));
        _detail.AddChild(MakeHoldMechanicsPanel(_editing));
    }

    /// <summary>判定优先级：重叠判定区中哪个 note 先被按键命中。</summary>
    private Control MakePriorityRow(JudgeSet set)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row.AddThemeConstantOverride("separation", 12);
        var label = Ui.MakeLabel(Ui.T("judge.priority"), 16, Ui.Text);
        label.CustomMinimumSize = new Vector2(150, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var option = Ui.MakeOption(15);
        option.CustomMinimumSize = new Vector2(340, 28);
        option.AddItem(Ui.T("judge.priorityCombo"));
        option.AddItem(Ui.T("judge.priorityDuration"));
        option.AddItem(Ui.T("judge.priorityEarliest"));
        option.Selected = set.Priority switch
        {
            NotePriority.Combo => 0,
            NotePriority.Duration => 1,
            _ => 2,
        };
        option.Disabled = set.IsBuiltin;
        option.ItemSelected += index =>
        {
            set.Priority = (int)index switch
            {
                0 => NotePriority.Combo,
                1 => NotePriority.Duration,
                _ => NotePriority.Earliest,
            };
            SaveEdits();
        };
        row.AddChild(option);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(row);

        var note = Ui.MakeLabel(Ui.T("judge.priorityNote"), 12, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(note);
        return box;
    }

    // ---------- 评级编辑页 ----------

    private void BuildRatingPage(JudgeSet set)
    {
        _detail.AddChild(Ui.MakeLabel(Ui.T("judge.ratingPageTitle"), 21, Accent));

        var hint = Ui.MakeLabel(Ui.T("judge.ratingPageHint"), 13, TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.AddChild(hint);
        _detail.AddChild(Ui.Spacer(8));

        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        head.AddThemeConstantOverride("separation", 8);
        _detail.AddChild(head);
        head.AddChild(HeaderCell("", 44));
        head.AddChild(HeaderCell(Ui.T("judge.gradeName"), 160));
        head.AddChild(HeaderCell(Ui.T("judge.gradeMinAcc"), 138));
        head.AddChild(HeaderCell(Ui.T("judge.gradeFullCombo"), 80));
        head.AddChild(HeaderCell("", 128));

        for (int i = 0; i < set.Grades.Rules.Count; i++)
            _detail.AddChild(MakeGradeRow(set, i));

        _detail.AddChild(Ui.Spacer(8));

        var actions = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        actions.AddThemeConstantOverride("separation", 10);
        _detail.AddChild(actions);

        var add = Ui.MakeButton(Ui.T("judge.addGrade"), () =>
        {
            if (_editing == null || _editing.IsBuiltin) return;
            _editing.Grades.Rules.Add(new GradeRule
            {
                Name = Ui.T("judge.newGradeName"),
                MinAccuracy = 0,
                ColorHex = "#f2ede3",
            });
            _editing.Grades.Normalize();
            SaveEdits();
            RebuildDetail();
        }, 15);
        add.CustomMinimumSize = new Vector2(0, 40);
        add.Disabled = set.IsBuiltin;
        actions.AddChild(add);

        var reset = Ui.MakeGhostButton(Ui.T("judge.resetGrades"), () =>
        {
            if (_editing == null || _editing.IsBuiltin) return;
            _editing.Grades = GradeSet.Default();
            SaveEdits();
            RebuildDetail();
        }, 15);
        reset.CustomMinimumSize = new Vector2(0, 40);
        reset.Disabled = set.IsBuiltin;
        actions.AddChild(reset);

        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
    }

    private Control MakeGradeRow(JudgeSet set, int index)
    {
        var rule = set.Grades.Rules[index];
        bool editable = !set.IsBuiltin;

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row.AddThemeConstantOverride("separation", 8);

        var color = new ColorPickerButton
        {
            Color = rule.Color,
            CustomMinimumSize = new Vector2(44, 34),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Disabled = !editable,
            TooltipText = Ui.T("judge.gradeColor"),
        };
        color.ColorChanged += c =>
        {
            rule.ColorHex = c.ToHtml(false);
            SaveEdits();
        };
        row.AddChild(color);

        var name = new LineEdit
        {
            Text = rule.Name,
            CustomMinimumSize = new Vector2(160, 34),
            Editable = editable,
        };
        name.TextChanged += text => { rule.Name = text; SaveEdits(); };
        row.AddChild(name);

        row.AddChild(NumberField(rule.MinAccuracy, editable, v =>
        {
            // 准确率允许超过 100%（例如 CHUNITHM 风格的 101% 满准确率），
            // 也允许负数：负权重判定会让总准确率低于 0，可用于设置兜底评级。
            rule.MinAccuracy = v;
            return rule.MinAccuracy;
        }, () =>
        {
            set.Grades.Normalize();
            RebuildDetail();
        }, decimals: 2));

        var fullCombo = new SignalSwitch
        {
            Text = Ui.T("judge.gradeFullComboShort"),
            ButtonPressed = rule.RequiresFullCombo,
            CustomMinimumSize = new Vector2(80, 34),
            Disabled = !editable,
        };
        fullCombo.Toggled += on => { rule.RequiresFullCombo = on; SaveEdits(); };
        row.AddChild(fullCombo);

        var remove = Ui.MakeButton(Ui.T("judge.remove"), () =>
        {
            if (set.Grades.Rules.Count <= 1) return;
            set.Grades.Rules.RemoveAt(index);
            set.Grades.Normalize();
            SaveEdits();
            RebuildDetail();
        }, 13);
        remove.CustomMinimumSize = new Vector2(56, 34);
        remove.Disabled = !editable || set.Grades.Rules.Count <= 1;
        row.AddChild(remove);

        var up = new Button
        {
            Text = "↑",
            CustomMinimumSize = new Vector2(28, 34),
            TooltipText = Ui.T("judge.moveUp"),
            Disabled = !editable || index <= 0,
        };
        ApplyCompactButtonStyle(up);
        up.Pressed += () => MoveGrade(set, index, -1);
        row.AddChild(up);

        var down = new Button
        {
            Text = "↓",
            CustomMinimumSize = new Vector2(28, 34),
            TooltipText = Ui.T("judge.moveDown"),
            Disabled = !editable || index >= set.Grades.Rules.Count - 1,
        };
        ApplyCompactButtonStyle(down);
        down.Pressed += () => MoveGrade(set, index, 1);
        row.AddChild(down);

        return row;
    }

    private void MoveGrade(JudgeSet set, int from, int delta)
    {
        int to = from + delta;
        if (from < 0 || from >= set.Grades.Rules.Count || to < 0 || to >= set.Grades.Rules.Count)
            return;
        var rule = set.Grades.Rules[from];
        set.Grades.Rules.RemoveAt(from);
        set.Grades.Rules.Insert(to, rule);
        SaveEdits();
        RebuildDetail();
    }

    /// <summary>
    /// BPM 关联判定的实时窗口预览：按当前选中歌曲的 BPM 显示每档实际 ms 窗口。
    /// 多 BPM 歌曲：默认显示「主 BPM」（占用时间最多），并可下拉切换查看其它 BPM；另有各 BPM 概览。
    /// 没有歌曲上下文时按参考 BPM 显示。
    /// </summary>
    private Control BuildBpmPreview(JudgeSet set)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        box.AddChild(Ui.MakeSectionTitle(Ui.T("judge.bpmPreview"), 16));

        var info = _bpmInfo ??= ChartBpm.Analyze(Chart);
        double effBpm;

        if (set.FixedBpm > 0)
        {
            effBpm = set.FixedBpm;
            var fixedLabel = Ui.MakeLabel(
                Ui.T("judge.fixedBpmActive", $"{effBpm:0}"), 12, Accent);
            fixedLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(fixedLabel);
        }
        else if (!info.HasChart)
        {
            effBpm = set.ReferenceBpm > 0 ? set.ReferenceBpm : 120;
            var hint = Ui.MakeLabel(Ui.T("judge.noChartBpm", $"{effBpm:0}"), 12, TextDim);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(hint);
        }
        else
        {
            var bpms = new List<double>();
            foreach (var sh in info.Shares) bpms.Add(sh.Bpm);
            if (_previewBpm > 0 && !bpms.Contains(_previewBpm)) bpms.Add(_previewBpm);

            effBpm = _previewBpm > 0 ? _previewBpm : info.DominantBpm;

            var infoLabel = Ui.MakeLabel(
                Ui.T("judge.songBpm", $"{info.DominantBpm:0.0}", info.DistinctCount, $"{info.MinBpm:0.0}", $"{info.MaxBpm:0.0}"),
                12, TextDim);
            infoLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(infoLabel);

            if (bpms.Count > 1)
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
                row.AddThemeConstantOverride("separation", 10);
                var lbl = Ui.MakeLabel(Ui.T("judge.previewBpm"), 14, Ui.Text);
                lbl.CustomMinimumSize = new Vector2(120, 0);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(lbl);

                var opt = Ui.MakeOption(14);
                opt.CustomMinimumSize = new Vector2(240, 34);
                opt.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                int sel = 0;
                for (int i = 0; i < bpms.Count; i++)
                {
                    double bpm = bpms[i];
                    opt.AddItem($"{bpm:0.0} BPM" + (Math.Abs(bpm - info.DominantBpm) < 0.01 ? "（主）" : ""));
                    if (Math.Abs(bpm - effBpm) < 0.01) sel = i;
                }
                opt.Selected = sel;
                opt.ItemSelected += idx =>
                {
                    _previewBpm = bpms[(int)Mathf.Clamp((int)idx, 0, bpms.Count - 1)];
                    RebuildDetail();
                };
                row.AddChild(opt);
                row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                box.AddChild(row);
            }
        }

        // 指定 BPM 下每档的实际 ms 窗口
        var resolved = set.ResolveForBpm(effBpm);
        box.AddChild(Ui.MakeLabel(Ui.T("judge.winAtBpm", $"{effBpm:0.0}"), 13, Accent));

        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 28);
        grid.AddThemeConstantOverride("v_separation", 2);
        box.AddChild(grid);
        for (int i = 0; i < resolved.Windows.Count; i++)
        {
            var w = resolved.Windows[i];
            grid.AddChild(Ui.MakeLabel(set.NameOf(i), 13, set.ColorOf(i)));
            grid.AddChild(Ui.MakeLabel($"-{Math.Abs(w.Early):0.#} / +{w.Late:0.#} ms", 13, TextDim));
            grid.AddChild(Ui.MakeLabel($"×{w.Weight:0.#####}", 12, TextDim));
        }

        // 多 BPM：各 BPM 概览（最好档窗口 / Miss 窗口）；固定 BPM 时不需要。
        if (set.FixedBpm <= 0 && info.HasChart && info.DistinctCount > 1)
        {
            box.AddChild(Ui.Spacer(4));
            box.AddChild(Ui.MakeLabel(Ui.T("judge.bpmOverview"), 13, Ui.AccentDim));
            int shown = 0;
            foreach (var sh in info.Shares)
            {
                if (shown >= 8)
                {
                    box.AddChild(Ui.MakeLabel(Ui.T("judge.bpmMore", info.DistinctCount - 8), 12, TextDim));
                    break;
                }
                shown++;
                var r = set.ResolveForBpm(sh.Bpm);
                double bestSpan = r.Windows.Count > 0 ? Math.Max(Math.Abs(r.Windows[0].Early), r.Windows[0].Late) : 0;
                double missSpan = r.MaxWindow;
                bool dom = Math.Abs(sh.Bpm - info.DominantBpm) < 0.01;
                var line = Ui.MakeLabel(
                    Ui.T("judge.bpmOverviewLine", $"{sh.Bpm:0.0}", $"{sh.Fraction * 100:0}", $"{bestSpan:0.#}", $"{missSpan:0.#}"),
                    12, dom ? Accent : TextDim);
                box.AddChild(line);
            }
        }

        return box;
    }

    /// <summary>判定表头文字：不参与容器排版，由 AlignJudgeHeader 按首行输入框中心定位。</summary>
    private static Label HeaderLabel(string text)
    {
        var label = Ui.MakeLabel(text, 13, TextDim);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.MouseFilter = MouseFilterEnum.Ignore;
        return label;
    }

    private void TrackHeader(Label label, Node target)
    {
        if (target is Control control) _judgeHeaderTargets.Add((label, control));
    }

    /// <summary>把四个表头分别摆到对应输入控件（数值组含 ± 按钮，中心与文本框一致）的正上方中心。</summary>
    private void AlignJudgeHeader()
    {
        _judgeHeaderDirty = false;
        if (_judgeHeader == null || !IsInstanceValid(_judgeHeader)) return;
        if (_judgeHeaderTargets.Count == 0) return;

        float originX = _judgeHeader.GlobalPosition.X;
        float height = _judgeHeader.Size.Y > 1 ? _judgeHeader.Size.Y : 40;
        foreach (var (label, target) in _judgeHeaderTargets)
        {
            if (!IsInstanceValid(label) || !IsInstanceValid(target)) continue;
            var min = label.GetMinimumSize();
            float centerX = target.GetGlobalRect().GetCenter().X;
            label.Size = new Vector2(min.X, height);
            label.Position = new Vector2(centerX - originX - min.X * 0.5f, 0);
        }
    }

    private static Label HeaderCell(string text, float width)
    {
        var l = Ui.MakeLabel(text, 13, TextDim);
        l.CustomMinimumSize = new Vector2(width, 0);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        l.VerticalAlignment = VerticalAlignment.Center;
        return l;
    }

    private void OpenPalette(JudgeSet set, int index)
    {
        if (index < 0 || index >= set.Windows.Count || set.IsBuiltin) return;
        _paletteSet = set;
        _paletteWindowIndex = index;
        _paletteOverlay.Open(set.Windows[index].ColorStyle.Primary);
    }

    private void OnPaletteColorPicked(Color color)
    {
        if (_paletteSet == null || _paletteWindowIndex < 0
            || _paletteWindowIndex >= _paletteSet.Windows.Count)
            return;

        var window = _paletteSet.Windows[_paletteWindowIndex];
        // 只改主色；渐变相关字段保留，后续增加第二个色标时不会互相覆盖。
        window.ColorStyle.PrimaryHex = "#" + color.ToHtml(color.A < 0.999f);
        _dirty = true;
        SaveEdits();
        CallDeferred(nameof(RebuildDetail));
    }

    /// <summary>一档一行：名字、早/晚窗口、权重、断连、删除。</summary>
    private Control MakeWindowRow(JudgeSet set, int index)
    {
        var w = set.Windows[index];
        bool editable = !set.IsBuiltin;

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row.AddThemeConstantOverride("separation", 8);

        // 颜色小块：点击打开通用调色板（大量 HSV 预设 + 自定义 Hex），不再循环固定色号。
        var colorBtn = new Button
        {
            CustomMinimumSize = new Vector2(30, 30),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Disabled = !editable,
            TooltipText = Ui.T("judge.colColor"),
        };
        var swatch = w.ColorStyle.Primary;
        colorBtn.AddThemeStyleboxOverride("normal", Ui.Style(0, swatch, Ui.TextDim, 1, 5, 0, 0));
        colorBtn.AddThemeStyleboxOverride("hover", Ui.Style(0, swatch, Colors.White, 2, 5, 0, 0));
        colorBtn.AddThemeStyleboxOverride("pressed", Ui.Style(0, swatch, Colors.White, 2, 5, 0, 0));
        colorBtn.Pressed += () => OpenPalette(set, index);
        colorBtn.Name = $"judge_color_{index}";
        row.AddChild(colorBtn);

        var nameEdit = new LineEdit
        {
            Text = w.Name,
            CustomMinimumSize = new Vector2(160, 34),
            Editable = editable,
        };
        nameEdit.TextChanged += text => { w.Name = text; SaveEdits(); RefreshListLabels(); };
        row.AddChild(nameEdit);

        if (set.BpmLinked)
        {
            // BPM 关联：编辑「系数」（大数），实际窗口(ms) = 系数 / BPM
            row.AddChild(NumberField(w.EarlyCoef, editable, v =>
            {
                w.EarlyCoef = Math.Max(v, 0);
                set.Normalize();
                return w.EarlyCoef;
            }, RebuildDetail));

            row.AddChild(NumberField(w.LateCoef, editable, v =>
            {
                w.LateCoef = Math.Max(v, 0);
                set.Normalize();
                return w.LateCoef;
            }, RebuildDetail));
        }
        else
        {
            row.AddChild(NumberField(w.Early, editable, v =>
            {
                w.Early = Math.Min(v, 0);
                set.Normalize();
                return w.Early;
            }));

            row.AddChild(NumberField(w.Late, editable, v =>
            {
                w.Late = Math.Max(v, 0);
                set.Normalize();
                return w.Late;
            }));
        }

        row.AddChild(NumberField(w.Weight, editable, v =>
        {
            // 允许权重超过 1，以便自定义出 100% 以上的准确率（如 101%）。
            // 只保留负值下限，避免误输入无限大的负数。
            w.Weight = Math.Max(v, -10);
            return w.Weight;
        }, decimals: 5));

        var remove = Ui.MakeButton(Ui.T("judge.remove"), () =>
        {
            JudgeSets.RemoveWindow(set, w);
            SaveEdits();
            RebuildDetail();
            RefreshListLabels();
            SetStatus(Ui.T("judge.removed"));
        }, 13);
        remove.CustomMinimumSize = new Vector2(56, 34);
        remove.Disabled = !editable || set.Windows.Count <= 1;
        row.AddChild(remove);

        var up = new Button
        {
            Text = "↑",
            CustomMinimumSize = new Vector2(28, 34),
            TooltipText = Ui.T("judge.moveUp"),
            Disabled = !editable || index <= 0,
        };
        ApplyCompactButtonStyle(up);
        up.Pressed += () =>
        {
            if (!JudgeSets.MoveWindow(set, index, -1)) return;
            SaveEdits();
            RebuildDetail();
            RefreshListLabels();
        };
        row.AddChild(up);

        var down = new Button
        {
            Text = "↓",
            CustomMinimumSize = new Vector2(28, 34),
            TooltipText = Ui.T("judge.moveDown"),
            Disabled = !editable || index >= set.Windows.Count - 1,
        };
        ApplyCompactButtonStyle(down);
        down.Pressed += () =>
        {
            if (!JudgeSets.MoveWindow(set, index, 1)) return;
            SaveEdits();
            RebuildDetail();
            RefreshListLabels();
        };
        row.AddChild(down);

        return row;
    }

    /// <summary>可判定范围配置面板：普通 note / 面头一组，长条面尾单独一组。</summary>
    private Control MakeJudgeRangePanel(JudgeSet set)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        bool editable = !set.IsBuiltin;
        int worst = set.Windows.Count - 1;

        var hint = Ui.MakeLabel(Ui.T("range.hint"), 12, TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);
        box.AddChild(MakeJudgeRangeSide(set, set.Range, true, editable, worst, false));
        box.AddChild(MakeJudgeRangeSide(set, set.Range, false, editable, worst, false));

        var explain = Ui.MakeLabel(BuildRangeExplain(set), 13, TextDim);
        explain.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(explain);

        // 面尾单独一组：面头 / 普通 note 的偏早偏晚截止不应直接套到长条松手。
        box.AddChild(Ui.MakeDivider());
        box.AddChild(Ui.MakeSectionTitle(Ui.T("range.tailSection"), 15));
        var tailHint = Ui.MakeLabel(Ui.T("range.tailHint"), 12, TextDim);
        tailHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tailHint);
        box.AddChild(MakeJudgeRangeSide(set, set.TailRange, true, editable, worst, true));
        box.AddChild(MakeJudgeRangeSide(set, set.TailRange, false, editable, worst, true));

        var tailExplain = Ui.MakeLabel(BuildTailRangeExplain(set), 13, TextDim);
        tailExplain.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tailExplain);
        return box;
    }

    private Control MakeJudgeRangeSide(JudgeSet set, JudgeRange range, bool early, bool editable, int worst, bool tail)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);

        int cutoff = early ? range.EarlyCutoffTier : range.LateCutoffTier;
        int fallback = early ? range.EarlyFallbackTier : range.LateFallbackTier;

        var cutoffRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        cutoffRow.AddThemeConstantOverride("separation", 12);
        string cutoffKey = tail
            ? (early ? "range.tailEarlyCutoff" : "range.tailLateCutoff")
            : (early ? "range.earlyCutoff" : "range.lateCutoff");
        var cutoffLabel = Ui.MakeLabel(Ui.T(cutoffKey), 16, Ui.Text);
        cutoffLabel.CustomMinimumSize = new Vector2(150, 0);
        cutoffLabel.VerticalAlignment = VerticalAlignment.Center;
        cutoffRow.AddChild(cutoffLabel);

        var cutoffOption = Ui.MakeOption(15);
        cutoffOption.Name = (tail ? "tail_" : "") + (early ? "range_early_cutoff" : "range_late_cutoff");
        cutoffOption.CustomMinimumSize = new Vector2(340, 28);
        cutoffOption.AddItem(Ui.T("range.off"));
        for (int i = 0; i <= worst; i++)
            cutoffOption.AddItem(Ui.T(early ? "range.earlyItem" : "range.cutoffItem", set.NameOf(i)));
        cutoffOption.Selected = cutoff >= 0 && cutoff < set.Windows.Count ? cutoff + 1 : 0;
        cutoffOption.Disabled = !editable;
        cutoffOption.ItemSelected += index =>
        {
            int value = (int)index - 1;
            if (early) range.EarlyCutoffTier = value;
            else range.LateCutoffTier = value;

            int currentFallback = early ? range.EarlyFallbackTier : range.LateFallbackTier;
            if (value < 0)
            {
                if (early) range.EarlyFallbackTier = -1;
                else range.LateFallbackTier = -1;
            }
            else
            {
                // 落判不能好于截止档位；-1 代表 Miss，保持最差档即可。
                int normalized = currentFallback < 0
                    ? worst
                    : Math.Clamp(currentFallback, value, worst);
                if (early) range.EarlyFallbackTier = normalized;
                else range.LateFallbackTier = normalized;
            }

            SaveEdits();
            RebuildDetail();
        };
        cutoffRow.AddChild(cutoffOption);
        cutoffRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(cutoffRow);

        var fallbackRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        fallbackRow.AddThemeConstantOverride("separation", 12);
        string fallbackKey = tail
            ? (early ? "range.tailEarlyFallback" : "range.tailLateFallback")
            : (early ? "range.earlyFallback" : "range.lateFallback");
        var fallbackLabel = Ui.MakeLabel(Ui.T(fallbackKey), 16, Ui.Text);
        fallbackLabel.CustomMinimumSize = new Vector2(150, 0);
        fallbackLabel.VerticalAlignment = VerticalAlignment.Center;
        fallbackRow.AddChild(fallbackLabel);

        var fallbackOption = Ui.MakeOption(15);
        fallbackOption.Name = (tail ? "tail_" : "") + (early ? "range_early_fallback" : "range_late_fallback");
        fallbackOption.CustomMinimumSize = new Vector2(340, 28);
        if (cutoff < 0 || cutoff >= set.Windows.Count)
        {
            fallbackOption.AddItem("—");
            fallbackOption.Selected = 0;
            fallbackOption.Disabled = true;
        }
        else
        {
            for (int i = cutoff; i <= worst; i++)
                fallbackOption.AddItem(Ui.T("range.fallbackItem", set.NameOf(i)));
            int effective = fallback < 0 ? worst : Math.Clamp(fallback, cutoff, worst);
            fallbackOption.Selected = effective - cutoff;
            fallbackOption.Disabled = !editable;
        }
        fallbackOption.ItemSelected += index =>
        {
            if (cutoff < 0 || cutoff >= set.Windows.Count) return;
            int value = cutoff + (int)index;
            if (early) range.EarlyFallbackTier = value;
            else range.LateFallbackTier = value;
            SaveEdits();
            RebuildDetail();
        };
        fallbackRow.AddChild(fallbackOption);
        fallbackRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(fallbackRow);

        return box;
    }

    private static string BuildRangeExplain(JudgeSet set)
    {
        var range = set.Range;
        string early = range.EarlyEnabled
            ? Ui.T("range.explainEarly", set.NameOf(range.EarlyCutoffTier),
                set.NameOf(range.EarlyFallbackIndex(set.WorstIndex)))
            : Ui.T("range.explainEarlyOff");
        string late = range.LateEnabled
            ? Ui.T("range.explainLate", set.NameOf(range.LateCutoffTier),
                set.NameOf(range.LateFallbackIndex(set.WorstIndex)))
            : Ui.T("range.explainLateOff");
        return early + "\n" + late + "\n" + Ui.T("range.explainHold");
    }

    private static string BuildTailRangeExplain(JudgeSet set)
    {
        var range = set.TailRange;
        string early = range.EarlyEnabled
            ? Ui.T("range.tailExplainEarly", set.NameOf(range.EarlyCutoffTier),
                set.NameOf(range.EarlyFallbackIndex(set.WorstIndex)))
            : Ui.T("range.tailExplainEarlyOff");
        string late = range.LateEnabled
            ? Ui.T("range.tailExplainLate", set.NameOf(range.LateCutoffTier),
                set.NameOf(range.LateFallbackIndex(set.WorstIndex)))
            : Ui.T("range.tailExplainLateOff");
        return early + "\n" + late;
    }

    /// <summary>长条判定机制配置面板 + 下方说明文字。</summary>
    private Control MakeHoldMechanicsPanel(JudgeSet set)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);

        var mech = set.HoldMechanics;
        bool editable = !set.IsBuiltin;

        // 机制选择（不叫 V1/V2，只说头尾结合 / 分开）
        var kindRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
        kindRow.AddThemeConstantOverride("separation", 12);

        var kindLabel = Ui.MakeLabel(Ui.T("hold.mechanic"), 16, Ui.Text);
        kindLabel.CustomMinimumSize = new Vector2(150, 0);
        kindLabel.VerticalAlignment = VerticalAlignment.Center;
        kindRow.AddChild(kindLabel);

        var kindOption = Ui.MakeOption(15);
        kindOption.CustomMinimumSize = new Vector2(340, 36);
        // 旧的「头尾结合」已并入新的头尾双重结合，统一显示为「头尾结合」。
        // 0 号项 = 头尾结合（DoubleCombined），其余按 enum 值 1..5 排列。
        Ui.FillOption(kindOption,
            Ui.T("hold.doubleCombined"),
            Ui.T("hold.separate"),
            Ui.T("hold.noTailCombo"),
            Ui.T("hold.bodyNoCombo"),
            Ui.T("hold.headOnly"),
            Ui.T("hold.breakBody"));
        kindOption.Selected = mech.Kind is HoldMechanicKind.DoubleCombined or HoldMechanicKind.Combined
            ? 0
            : (int)mech.Kind;
        kindOption.Disabled = !editable;
        kindOption.ItemSelected += index =>
        {
            int selected = (int)index;
            mech.Kind = selected == 0
                ? HoldMechanicKind.DoubleCombined
                : (HoldMechanicKind)Math.Clamp(selected, 1, 5);
            mech.EnsureLayerEnabled();
            SaveEdits();
            RebuildDetail();   // 切换机制后说明文字要变
        };
        kindRow.AddChild(kindOption);
        kindRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(kindRow);

        // 面尾判定优先级：旧长条续接 vs 同列新 note。
        var priorityRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
        priorityRow.AddThemeConstantOverride("separation", 12);
        var priorityLabel = Ui.MakeLabel(Ui.T("hold.tailPriority"), 16, Ui.Text);
        priorityLabel.CustomMinimumSize = new Vector2(150, 0);
        priorityLabel.VerticalAlignment = VerticalAlignment.Center;
        priorityRow.AddChild(priorityLabel);

        var priorityOption = Ui.MakeOption(15);
        priorityOption.Name = "tail_priority";
        priorityOption.CustomMinimumSize = new Vector2(340, 36);
        Ui.FillOption(priorityOption,
            Ui.T("hold.tailPriorityTailFirst"),
            Ui.T("hold.tailPriorityNoteFirst"));
        priorityOption.Selected = (int)mech.TailPriority;
        priorityOption.Disabled = !editable;
        priorityOption.ItemSelected += index =>
        {
            mech.TailPriority = index == 0 ? HoldTailPriority.TailFirst : HoldTailPriority.NoteFirst;
            SaveEdits();
            UpdateExplain(set, mech.TailWindowMultiplier, null);
        };
        priorityRow.AddChild(priorityOption);
        priorityRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        box.AddChild(priorityRow);

        // 头尾双重结合：三条机制分别开关 + 各自乘数
        if (mech.Kind == HoldMechanicKind.DoubleCombined)
        {
            var layerHint = Ui.MakeLabel(Ui.T("hold.layerHint"), 12, TextDim);
            layerHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(layerHint);

            var layerHead = new SignalSwitch
            {
                Text = Ui.T("hold.layerHead"),
                ButtonPressed = mech.LayerHeadEnabled,
                TooltipText = Ui.T("hold.layerHeadNote"),
                Disabled = !editable,
            };
            layerHead.Toggled += on =>
            {
                if (!on && !mech.LayerTailEnabled && !mech.LayerCombinedEnabled)
                {
                    layerHead.SetPressedNoSignal(true);
                    return;
                }
                mech.LayerHeadEnabled = on;
                SaveEdits();
                RebuildDetail();
            };
            box.AddChild(layerHead);
            box.AddChild(MakeMechanicSlider(Ui.T("hold.headMultiplier"), 0.5, 4.0, 0.05,
                mech.HeadWindowMultiplier, editable,
                v =>
                {
                    mech.HeadWindowMultiplier = v;
                    SaveEdits();
                    UpdateExplain(set, mech.TailWindowMultiplier, null);
                }, mech.LayerHeadEnabled));

            var layerTail = new SignalSwitch
            {
                Text = Ui.T("hold.layerTail"),
                ButtonPressed = mech.LayerTailEnabled,
                TooltipText = Ui.T("hold.layerTailNote"),
                Disabled = !editable,
            };
            layerTail.Toggled += on =>
            {
                if (!on && !mech.LayerHeadEnabled && !mech.LayerCombinedEnabled)
                {
                    layerTail.SetPressedNoSignal(true);
                    return;
                }
                mech.LayerTailEnabled = on;
                SaveEdits();
                RebuildDetail();
            };
            box.AddChild(layerTail);
            box.AddChild(MakeMechanicSlider(Ui.T("hold.tailMultiplier"), 0.5, 4.0, 0.05,
                mech.TailWindowMultiplier, editable,
                v =>
                {
                    mech.TailWindowMultiplier = v;
                    SaveEdits();
                    UpdateExplain(set, v, null);
                }, mech.LayerTailEnabled));

            var layerCombined = new SignalSwitch
            {
                Text = Ui.T("hold.layerCombined"),
                ButtonPressed = mech.LayerCombinedEnabled,
                TooltipText = Ui.T("hold.layerCombinedNote"),
                Disabled = !editable,
            };
            layerCombined.Toggled += on =>
            {
                if (!on && !mech.LayerHeadEnabled && !mech.LayerTailEnabled)
                {
                    layerCombined.SetPressedNoSignal(true);
                    return;
                }
                mech.LayerCombinedEnabled = on;
                SaveEdits();
                RebuildDetail();
            };
            box.AddChild(layerCombined);
            box.AddChild(MakeMechanicSlider(Ui.T("hold.combinedMultiplier"), 0.5, 4.0, 0.05,
                mech.CombinedWindowMultiplier, editable,
                v =>
                {
                    mech.CombinedWindowMultiplier = v;
                    SaveEdits();
                    UpdateExplain(set, mech.TailWindowMultiplier, null);
                }, mech.LayerCombinedEnabled));
        }

        // 面尾乘数（头尾结合 / 头尾分开 / 断面身用得上；只判面头类机制与它无关）
        if (mech.Kind is HoldMechanicKind.Combined or HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
        {
            box.AddChild(MakeMechanicSlider(Ui.T("hold.tailMultiplier"), 0.5, 4.0, 0.05,
                mech.TailWindowMultiplier, editable,
                v =>
                {
                    mech.TailWindowMultiplier = v;
                    SaveEdits();
                    UpdateExplain(set, v, null);
                }));
        }

        // 按住不松：阈值（选判定窗口或手动 ms）+ 判定上限
        if (mech.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
            or HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
        {
            int worst = set.Windows.Count - 1;
            var thresholdBox = new VBoxContainer();
            thresholdBox.AddThemeConstantOverride("separation", 4);

            var thresholdRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            thresholdRow.AddThemeConstantOverride("separation", 12);
            var thresholdLabel = Ui.MakeLabel(Ui.T("hold.overholdMiss"), 16, Ui.Text);
            thresholdLabel.CustomMinimumSize = new Vector2(150, 0);
            thresholdLabel.VerticalAlignment = VerticalAlignment.Center;
            thresholdRow.AddChild(thresholdLabel);

            var thresholdOption = Ui.MakeOption(15);
            thresholdOption.Name = "overhold_threshold";
            thresholdOption.CustomMinimumSize = new Vector2(280, 28);
            double thresholdMultiplier = Math.Max(0.01, mech.TailWindowMultiplier);
            for (int i = 0; i <= worst; i++)
                thresholdOption.AddItem(Ui.T("hold.overholdThresholdItem", set.NameOf(i),
                    $"{Math.Max(0, set.Windows[i].Late * thresholdMultiplier):0.#}"));
            int manualIndex = worst + 1;
            thresholdOption.AddItem(Ui.T("hold.overholdThresholdManual"));
            bool thresholdIsManual = mech.OverholdThresholdTier < 0 || mech.OverholdThresholdTier > worst;
            thresholdOption.Selected = thresholdIsManual
                ? manualIndex
                : Math.Clamp(mech.OverholdThresholdTier, 0, worst);
            thresholdOption.Disabled = !editable;

            Control? manualRow = null;
            thresholdOption.ItemSelected += index =>
            {
                int selected = (int)index;
                if (selected >= manualIndex)
                {
                    mech.OverholdThresholdTier = -1;
                    if (manualRow != null) manualRow.Visible = true;
                }
                else
                {
                    mech.OverholdThresholdTier = Math.Clamp(selected, 0, worst);
                    mech.OverholdMissMs = Math.Max(0, set.Windows[mech.OverholdThresholdTier].Late * thresholdMultiplier);
                    if (manualRow != null) manualRow.Visible = false;
                }
                SaveEdits();
                UpdateExplain(set, mech.TailWindowMultiplier, null);
            };
            thresholdRow.AddChild(thresholdOption);
            thresholdRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            thresholdBox.AddChild(thresholdRow);

            manualRow = MakeMechanicSlider(Ui.T("hold.overholdManual"), 0, 2000, 10,
                mech.OverholdMissMs, editable,
                v =>
                {
                    mech.OverholdMissMs = v;
                    mech.OverholdThresholdTier = -1;
                    SaveEdits();
                    UpdateExplain(set, mech.TailWindowMultiplier, null);
                });
            manualRow.Visible = thresholdIsManual;
            thresholdBox.AddChild(manualRow);
            box.AddChild(thresholdBox);

            // 按住不松判定：列出每一档（含 MISS），超过阈值后直接给这一档。
            var overholdRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            overholdRow.AddThemeConstantOverride("separation", 12);
            var overholdLabel = Ui.MakeLabel(Ui.T("hold.overholdJudge"), 16, Ui.Text);
            overholdLabel.CustomMinimumSize = new Vector2(150, 0);
            overholdLabel.VerticalAlignment = VerticalAlignment.Center;
            overholdRow.AddChild(overholdLabel);

            var overholdOption = Ui.MakeOption(15);
            overholdOption.Name = "overhold_judge";
            overholdOption.CustomMinimumSize = new Vector2(280, 28);
            for (int i = 0; i <= worst; i++)
                overholdOption.AddItem(Ui.T("hold.overholdJudgeItem", set.NameOf(i)));
            overholdOption.Selected = mech.OverholdJudge < 0
                ? worst
                : Math.Clamp(mech.OverholdJudge, 0, worst);
            overholdOption.Disabled = !editable;
            overholdOption.ItemSelected += index =>
            {
                // 选最差档（MISS）时存 -1；其它档存直接结算到的档位。
                mech.OverholdJudge = (int)index >= worst ? -1 : (int)index;
                SaveEdits();
                UpdateExplain(set, mech.TailWindowMultiplier, null);
            };
            overholdRow.AddChild(overholdOption);
            overholdRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            box.AddChild(overholdRow);
        }

        // 头尾结合 / 头尾双重结合 / 头尾分开 / 断面身：面尾续接上限（选择具体判定档位）
        if (mech.Kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
            or HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
        {
            int worst = set.Windows.Count - 1;
            var reboundRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
            reboundRow.AddThemeConstantOverride("separation", 12);
            var reboundLabel = Ui.MakeLabel(Ui.T("hold.reboundTier"), 16, Ui.Text);
            reboundLabel.CustomMinimumSize = new Vector2(150, 0);
            reboundLabel.VerticalAlignment = VerticalAlignment.Center;
            reboundRow.AddChild(reboundLabel);

            var reboundOption = Ui.MakeOption(15);
            reboundOption.Name = "rebound_tier";
            reboundOption.CustomMinimumSize = new Vector2(280, 28);
            for (int i = 0; i <= worst; i++)
                reboundOption.AddItem(Ui.T("hold.reboundTierItem", set.NameOf(i)));
            reboundOption.Selected = Math.Clamp(mech.ReboundMaxTier, 0, worst);
            reboundOption.Disabled = !editable;
            reboundOption.ItemSelected += index =>
            {
                mech.ReboundMaxTier = Math.Clamp((int)index, 0, worst);
                SaveEdits();
                UpdateExplain(set, mech.TailWindowMultiplier, null);
            };
            reboundRow.AddChild(reboundOption);
            reboundRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            box.AddChild(reboundRow);

            // 面身松开的两个独立开关：是否断连 / 是否影响尾判上限
            var bodyBreakCombo = new SignalSwitch
            {
                Text = Ui.T("hold.bodyBreakCombo"),
                ButtonPressed = mech.BodyBreakBreaksCombo,
                TooltipText = Ui.T("hold.bodyBreakComboNote"),
                Disabled = !editable,
            };
            bodyBreakCombo.Toggled += on =>
            {
                mech.BodyBreakBreaksCombo = on;
                SaveEdits();
                UpdateExplain(set, mech.TailWindowMultiplier, null);
            };
            box.AddChild(bodyBreakCombo);

            var reboundCapTail = new SignalSwitch
            {
                Text = Ui.T("hold.reboundCapTail"),
                ButtonPressed = mech.ReboundCapsTail,
                TooltipText = Ui.T("hold.reboundCapTailNote"),
                Disabled = !editable,
            };
            reboundCapTail.Toggled += on =>
            {
                mech.ReboundCapsTail = on;
                SaveEdits();
                UpdateExplain(set, mech.TailWindowMultiplier, null);
            };
            box.AddChild(reboundCapTail);
        }

        if (mech.Kind == HoldMechanicKind.BreakBody)
        {
            var forceMiss = new SignalSwitch
            {
                Text = Ui.T("hold.breakForceMiss"),
                ButtonPressed = mech.BreakForceMiss,
                TooltipText = Ui.T("hold.breakForceMissNote"),
            };
            forceMiss.Toggled += on => { mech.BreakForceMiss = on; SaveEdits(); };
            box.AddChild(forceMiss);
        }

        // 说明区：把当前参数下「实际怎么算」讲清楚
        _explainLabel = Ui.MakeLabel(BuildExplain(set), 13, TextDim);
        _explainLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_explainLabel);

        return box;
    }

    private Label? _explainLabel;
    private double _lastShownMultiplier = -1;

    private void UpdateExplain(JudgeSet set, double multiplier, object? _)
    {
        if (_explainLabel == null) return;
        _lastShownMultiplier = multiplier;
        _explainLabel.Text = BuildExplain(set);
    }

    /// <summary>按当前机制与参数生成一段可读的说明。</summary>
    private static string BuildExplain(JudgeSet set)
    {
        var m = set.HoldMechanics;
        int best = 0;
        double bestWindow = set.Windows.Count > 0 ? set.Windows[best].Late : 0;

        if (m.Kind == HoldMechanicKind.Combined)
        {
            // 举一个具体例子：头完美、尾偏 x，算出合成均值落在哪档
            double exampleTail = 40;
            double scaled = m.ScaleTailErrorForCombined(exampleTail);
            double mean = (0 + Math.Abs(scaled)) * 0.5;

            int tier = set.Judge(mean);
            string tierName = set.NameOf(tier);
            string capText = ReboundCapPhrase(set);

            return Ui.T("hold.explainCombined",
                $"{m.TailWindowMultiplier:0.00}",
                $"{exampleTail:0}",
                $"{scaled:0.0}",
                $"{mean:0.0}",
                tierName,
                $"{bestWindow:0.#}",
                capText,
                m.BodyBreakBreaksCombo ? Ui.T("hold.switchOn") : Ui.T("hold.switchOff"),
                OverholdThresholdText(set),
                OverholdJudgeText(set),
                $"{bestWindow:0.#}",
                $"{bestWindow * m.TailWindowMultiplier:0.#}");
        }

        if (m.Kind == HoldMechanicKind.DoubleCombined)
        {
            return Ui.T("hold.explainDoubleCombined",
                m.LayerHeadEnabled ? Ui.T("hold.switchOn") : Ui.T("hold.switchOff"),
                $"{m.HeadWindowMultiplier:0.00}",
                m.LayerTailEnabled ? Ui.T("hold.switchOn") : Ui.T("hold.switchOff"),
                $"{m.TailWindowMultiplier:0.00}",
                m.LayerCombinedEnabled ? Ui.T("hold.switchOn") : Ui.T("hold.switchOff"),
                $"{m.CombinedWindowMultiplier:0.00}");
        }

        if (m.Kind == HoldMechanicKind.NoTailCombo)
            return Ui.T("hold.explainNoTailCombo", $"{bestWindow:0.#}");

        if (m.Kind == HoldMechanicKind.BodyNoCombo)
            return Ui.T("hold.explainBodyNoCombo", $"{bestWindow:0.#}");

        if (m.Kind == HoldMechanicKind.HeadOnly)
            return Ui.T("hold.explainHeadOnly", $"{bestWindow:0.#}");

        if (m.Kind == HoldMechanicKind.BreakBody)
        {
            return Ui.T("hold.explainBreakBody",
                $"{m.TailWindowMultiplier:0.00}",
                $"{bestWindow:0.#}",
                $"{bestWindow * m.TailWindowMultiplier:0.#}",
                ReboundCapPhrase(set),
                OverholdThresholdText(set),
                OverholdJudgeText(set));
        }

        return Ui.T("hold.explainSeparate",
            $"{m.TailWindowMultiplier:0.00}",
            $"{bestWindow:0.#}",
            $"{bestWindow * m.TailWindowMultiplier:0.#}",
            OverholdThresholdText(set),
            ReboundCapPhrase(set),
            OverholdJudgeText(set));
    }

    private static string OverholdThresholdText(JudgeSet set)
    {
        var m = set.HoldMechanics;
        if (m.OverholdThresholdTier >= 0 && m.OverholdThresholdTier < set.Windows.Count)
            return Ui.T("hold.overholdThresholdItem", set.NameOf(m.OverholdThresholdTier),
                $"{Math.Max(0, set.Windows[m.OverholdThresholdTier].Late):0.#}");
        return Ui.T("hold.overholdManualValue", $"{m.OverholdMissMs:0.#}");
    }

    private static string OverholdJudgeText(JudgeSet set)
    {
        int worst = Math.Max(0, set.Windows.Count - 1);
        int index = set.HoldMechanics.OverholdJudge < 0
            ? worst
            : Math.Clamp(set.HoldMechanics.OverholdJudge, 0, worst);
        return set.NameOf(index);
    }

    private static string ReboundCapText(JudgeSet set)
    {
        int worst = Math.Max(0, set.Windows.Count - 1);
        return set.NameOf(Math.Clamp(set.HoldMechanics.ReboundMaxTier, 0, worst));
    }

    /// <summary>续接上限的完整说法：开启时是「最高某档」，关闭时是「不限制」。</summary>
    private static string ReboundCapPhrase(JudgeSet set)
        => set.HoldMechanics.ReboundCapsTail
            ? Ui.T("hold.reboundCapPhrase", ReboundCapText(set))
            : Ui.T("hold.reboundCapNone");

    /// <summary>一行滑条（带数值），用于机制参数。</summary>
    private Control MakeMechanicSlider(string title, double min, double max, double step,
        double value, bool editable, Action<double> onChange, bool enabled = true)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row.AddThemeConstantOverride("separation", 12);

        var label = Ui.MakeLabel(title, 16, Ui.Text);
        label.CustomMinimumSize = new Vector2(150, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);

        var slider = new ValueSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            CustomMinimumSize = new Vector2(280, 28),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Disabled = !editable || !enabled,
        };
        slider.SetValueSilent(value);
        row.AddChild(slider);

        var valueLabel = Ui.MakeLabel($"{value:0.##}", 15, Ui.Accent);
        valueLabel.CustomMinimumSize = new Vector2(64, 0);
        valueLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(valueLabel);

        slider.ValueChanged += v =>
        {
            valueLabel.Text = $"{v:0.##}";
            onChange(v);
        };

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        return row;
    }

    /// <summary>小尺寸 − / + / ↑ / ↓ 按钮：覆盖全局按钮的大内边距，避免把判定表撑出屏幕。</summary>
    private static void ApplyCompactButtonStyle(Button button)
    {
        button.AddThemeFontSizeOverride("font_size", 16);
        button.AddThemeStyleboxOverride("normal", Ui.Style(0, new Color("17140f"), new Color("3a3329"), 1, 0, 4, 0));
        button.AddThemeStyleboxOverride("hover", Ui.Style(0, new Color("211c15"), Ui.Accent, 1, 0, 4, 0));
        button.AddThemeStyleboxOverride("pressed", Ui.Style(0, new Color("0f0d0a"), Ui.Accent, 1, Ui.Px(3), Ui.Px(4), 0));
        // 禁用态也必须用同样的小内边距；否则会回退到全局 Button 的 26px 左右内边距，
        // 导致首尾行被禁用的 ↑ / ↓ 按钮明显比可用的按钮大一圈。
        button.AddThemeStyleboxOverride("disabled", Ui.Style(0, new Color("100e0b"), new Color("2b261f"), 1, Ui.Px(3), Ui.Px(4), 0));
        button.AddThemeColorOverride("font_disabled_color", Ui.TextDim);
    }

    /// <summary>
    /// 带步进按钮的数值输入。改成「边输入边保存」：
    /// - TextChanged 就写入模型并落盘，不再要求按回车；
    /// - 失去焦点时按模型值回写显示（规范化可能改动数值）；
    /// - +/− 以当前输入值为基准，不会永远从打开页面时的旧值算起；
    /// - 支持分数输入「a/b」（如 2/3 = 0.66667），中间态不实时应用，失焦/回车才换算；
    /// - decimals 控制显示的小数位上限（权重用 5 位）。
    /// </summary>
    private Control NumberField(double value, bool editable, Func<double, double> onChanged, Action? onCommit = null, int decimals = 3)
    {
        var box = new HBoxContainer { CustomMinimumSize = new Vector2(96, 34) };
        box.AddThemeConstantOverride("separation", 2);

        var minus = new Button { Text = "−", CustomMinimumSize = new Vector2(24, 30), Disabled = !editable };
        ApplyCompactButtonStyle(minus);
        double current = value;
        var edit = new LineEdit
        {
            Text = FormatNumber(value, decimals),
            CustomMinimumSize = new Vector2(46, 34),
            Editable = editable,
            Alignment = HorizontalAlignment.Center,
        };
        var plus = new Button { Text = "+", CustomMinimumSize = new Vector2(24, 30), Disabled = !editable };
        ApplyCompactButtonStyle(plus);

        void ApplyText(string text)
        {
            if (TryParseFlexible(text, out double v))
                current = onChanged(v);
        }

        void CommitDisplay()
        {
            _refreshingNumbers = true;
            edit.Text = FormatNumber(current, decimals);
            _refreshingNumbers = false;

            RefreshNumberFields();
            onCommit?.Invoke();
        }

        edit.TextChanged += text =>
        {
            if (_refreshingNumbers || !IsInstanceValid(edit)) return;
            // 分数输入的中间态（还没填完分母）不实时应用，避免把 2/3 先落盘成 2
            if (text.Contains('/')) return;
            if (TryParseFlexible(text, out double v))
            {
                current = onChanged(v);
                RefreshNumberFields();
                SaveEdits();
            }
        };
        edit.FocusExited += () =>
        {
            if (!IsInstanceValid(edit)) return;
            ApplyText(edit.Text);
            CommitDisplay();
            SaveEdits();
        };
        edit.TextSubmitted += text =>
        {
            if (!IsInstanceValid(edit)) return;
            ApplyText(text);
            CommitDisplay();
            SaveEdits();
        };

        minus.Pressed += () => { current = onChanged(current - 1); CommitDisplay(); SaveEdits(); };
        plus.Pressed += () => { current = onChanged(current + 1); CommitDisplay(); SaveEdits(); };

        _numberEdits.Add((edit, () => current, decimals));

        box.AddChild(minus);
        box.AddChild(edit);
        box.AddChild(plus);
        return box;
    }

    /// <summary>固定 BPM 输入只保留 0~9，并去掉前导 0；空串表示自动按谱面 BPM。</summary>
    private void ApplyFixedBpmText(JudgeSet set, LineEdit edit, string text, bool rebuild)
    {
        if (_refreshingFixedBpm || !IsInstanceValid(edit)) return;

        string digits = NormalizeFixedBpmText(text);
        if (!string.Equals(digits, text, StringComparison.Ordinal))
        {
            _refreshingFixedBpm = true;
            edit.Text = digits;
            edit.CaretColumn = digits.Length;
            _refreshingFixedBpm = false;
        }

        if (digits.Length == 0)
            set.FixedBpm = 0;
        else if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bpm))
            set.FixedBpm = Math.Clamp(bpm, 1, 1000000);

        SaveEdits();
        if (rebuild) RebuildDetail();
    }

    private static string NormalizeFixedBpmText(string text)
    {
        var digits = new char[text.Length];
        int count = 0;
        foreach (char c in text)
            if (c is >= '0' and <= '9') digits[count++] = c;

        int start = 0;
        while (start < count && digits[start] == '0') start++;
        return new string(digits, start, count - start);
    }

    /// <summary>把规范化后的模型值同步回所有数值输入框（跳过正在输入的那个）。</summary>
    private void RefreshNumberFields()
    {
        if (_refreshingNumbers) return;
        _refreshingNumbers = true;
        try
        {
            foreach (var (edit, value, decimals) in _numberEdits)
            {
                if (IsInstanceValid(edit) && !edit.HasFocus())
                    edit.Text = FormatNumber(value(), decimals);
            }
        }
        finally
        {
            _refreshingNumbers = false;
        }

        if (_editing != null && _summaryLabel != null && IsInstanceValid(_summaryLabel))
            _summaryLabel.Text = JudgeSets.DescribeSummary(_editing);
    }

    /// <summary>
    /// 灵活数值解析：普通小数之外还支持「a/b」分数（自动换算成小数），
    /// 方便权重直接填 2/3 = 0.66667 这类值。分子分母都可以带负号，全角斜杠也兼容。
    /// </summary>
    private static bool TryParseFlexible(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim().Replace('／', '/').Replace('\u2044', '/');

        int slash = s.IndexOf('/');
        if (slash > 0 && slash < s.Length - 1)
        {
            string left = s[..slash].Trim();
            string right = s[(slash + 1)..].Trim();
            if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
                && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out double b)
                && Math.Abs(b) > 1e-12)
            {
                value = a / b;
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            return false;
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>数值显示格式：最多保留 decimals 位小数（权重 5 位，其余 3 位）。</summary>
    private static string FormatNumber(double value, int decimals = 3)
        => value.ToString(decimals > 0 ? "0." + new string('#', decimals) : "0", CultureInfo.InvariantCulture);

    private void SaveEdits()
    {
        _dirty = true;
        JudgeSets.Save();
        SetStatus(Ui.T("judge.autoSaved"), 1.2);
    }

    private void RefreshListLabels()
    {
        // 名字改了要同步左侧列表
        int selected = _setList.GetSelectedItems().Length > 0 ? _setList.GetSelectedItems()[0] : 0;
        _setList.Clear();
        foreach (var set in _sets)
        {
            string line = set.Id.Length == 0 ? set.Name : $"{set.Name}  ({set.Windows.Count})";
            _setList.AddItem(line);
        }
        if (_sets.Count > 0) _setList.Select(Math.Clamp(selected, 0, _sets.Count - 1));
    }

    private void SetStatus(string message, double seconds = 3.0)
    {
        if (_statusLabel == null || !IsInstanceValid(_statusLabel)) return;
        _statusLabel.Text = message;
        _statusTimer = seconds;
    }

    public override void _Process(double delta)
    {
        if (_judgeHeaderDirty) AlignJudgeHeader();

        if (_statusTimer <= 0) return;
        _statusTimer -= delta;
        if (_statusTimer <= 0 && _statusLabel != null && IsInstanceValid(_statusLabel))
            _statusLabel.Text = "";
    }

    public override void _ExitTree()
    {
        // 离开编辑器时兜底落盘一次，任何还没来得及触发的改动也不会丢
        if (_dirty) JudgeSets.Save();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode == Key.Escape)
        {
            if (_paletteOverlay != null && _paletteOverlay.Visible)
                _paletteOverlay.Close();
            else
                Back();
            AcceptEvent();
        }
    }
}
