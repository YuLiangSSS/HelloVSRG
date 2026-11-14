using Godot;

using System;
using System.Collections.Generic;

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
    public Action? OnBack { get; set; }

    private ItemList _setList = null!;
    private VBoxContainer _detail = null!;
    private readonly List<JudgeSet> _sets = new();

    private JudgeSet? _editing;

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
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        header.AddThemeConstantOverride("separation", 14);
        column.AddChild(header);

        var back = Ui.MakeButton(Ui.T("common.back"), () => OnBack?.Invoke(), 17);
        back.CustomMinimumSize = new Vector2(130, 46);
        header.AddChild(back);

        header.AddChild(Ui.MakeLabel(Ui.T("judge.editorTitle"), 28, Colors.White));

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _statusLabel = Ui.MakeLabel("", 15, Accent);
        _statusLabel.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(_statusLabel);

        // 主体：左列表 + 右详情
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        column.AddChild(body);

        var left = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        left.AddThemeConstantOverride("separation", 8);
        body.AddChild(left);

        left.AddChild(Ui.MakeLabel(Ui.T("judge.sets"), 16, TextDim));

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

        var create = Ui.MakeButton(Ui.T("judge.new"), () =>
        {
            var set = JudgeSets.CreateEmpty();
            ReloadSets(set.Id);
            SetStatus(Ui.T("judge.created", set.Name));
        }, 15);
        create.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftButtons.AddChild(create);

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

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rightPanel.AddChild(scroll);

        _detail = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detail.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_detail);

        ReloadSets(Settings.JudgeSetId);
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

        // 跟随谱面这一项没有可编辑的档位，直接提示
        RebuildDetail();
    }

    private void RebuildDetail()
    {
        foreach (var child in _detail.GetChildren())
        {
            _detail.RemoveChild(child);
            child.QueueFree();
        }

        if (_editing == null) return;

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
            CustomMinimumSize = new Vector2(320, 40),
            Editable = !_editing.IsBuiltin,
        };
        nameEdit.TextChanged += text =>
        {
            if (_editing == null || _editing.IsBuiltin) return;
            _editing.Name = text;
            JudgeSets.Save();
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

        // 表头
        var head = new HBoxContainer { CustomMinimumSize = new Vector2(0, 30) };
        head.AddThemeConstantOverride("separation", 8);
        _detail.AddChild(head);
        head.AddChild(HeaderCell(Ui.T("judge.colName"), 120));
        head.AddChild(HeaderCell(Ui.T("judge.colEarly"), 96));
        head.AddChild(HeaderCell(Ui.T("judge.colLate"), 96));
        head.AddChild(HeaderCell(Ui.T("judge.colWeight"), 96));
        head.AddChild(HeaderCell(Ui.T("judge.colCombo"), 76));
        head.AddChild(HeaderCell("", 60));

        // 逐档行
        for (int i = 0; i < _editing.Windows.Count; i++)
        {
            _detail.AddChild(MakeWindowRow(_editing, i));
        }

        _detail.AddChild(Ui.Spacer(8));

        // 增删档位
        var actions = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        actions.AddThemeConstantOverride("separation", 10);
        _detail.AddChild(actions);

        var add = Ui.MakeButton(Ui.T("judge.addWindow"), () =>
        {
            if (_editing == null) return;
            JudgeSets.InsertWindow(_editing, _editing.Windows.Count - 1);
            JudgeSets.Save();
            RebuildDetail();
            RefreshListLabels();
            SetStatus(Ui.T("judge.added"));
        }, 15);
        add.CustomMinimumSize = new Vector2(0, 40);
        actions.AddChild(add);

        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var summary = Ui.MakeLabel(JudgeSets.DescribeSummary(_editing), 14, TextDim);
        summary.VerticalAlignment = VerticalAlignment.Center;
        actions.AddChild(summary);
    }

    private static Label HeaderCell(string text, float width)
    {
        var l = Ui.MakeLabel(text, 13, TextDim);
        l.CustomMinimumSize = new Vector2(width, 0);
        return l;
    }

    /// <summary>一档一行：名字、早/晚窗口、权重、断连、删除。</summary>
    private Control MakeWindowRow(JudgeSet set, int index)
    {
        var w = set.Windows[index];
        bool editable = !set.IsBuiltin;

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        row.AddThemeConstantOverride("separation", 8);

        // 颜色小块 + 名字
        var colorBtn = new Button
        {
            CustomMinimumSize = new Vector2(18, 18),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Disabled = !editable,
            TooltipText = Ui.T("judge.colColor"),
        };
        colorBtn.AddThemeStyleboxOverride("normal", Ui.Style(0, w.Color, Ui.TextDim, 1, 4, 0, 0));
        colorBtn.AddThemeStyleboxOverride("hover", Ui.Style(0, w.Color, Colors.White, 1, 4, 0, 0));
        colorBtn.Pressed += () =>
        {
            // 点一下颜色就在预设色板里轮换（简化实现，避免引入取色器）
            string[] palette =
            {
                "#7fe7ff", "#9dff9d", "#ffd166", "#ff9f6b", "#c78bff",
                "#ff6b6b", "#8ee8f5", "#b6ff9d", "#ffc266", "#d8a8ff",
            };
            int cur = Array.IndexOf(palette, w.ColorHex);
            w.ColorHex = palette[(cur + 1) % palette.Length];
            JudgeSets.Save();
            RebuildDetail();
        };
        row.AddChild(colorBtn);

        var nameEdit = new LineEdit
        {
            Text = w.Name,
            CustomMinimumSize = new Vector2(96, 34),
            Editable = editable,
        };
        nameEdit.TextChanged += text => { w.Name = text; JudgeSets.Save(); RefreshListLabels(); };
        row.AddChild(nameEdit);

        row.AddChild(NumberField(w.Early, editable, v =>
        {
            w.Early = Math.Min(v, 0);
            set.Normalize();
            JudgeSets.Save();
            RebuildDetail();
        }));

        row.AddChild(NumberField(w.Late, editable, v =>
        {
            w.Late = Math.Max(v, 0);
            set.Normalize();
            JudgeSets.Save();
            RebuildDetail();
        }));

        row.AddChild(NumberField(w.Weight, editable, v =>
        {
            w.Weight = Math.Clamp(v, -10, 1);
            JudgeSets.Save();
        }));

        var combo = new CheckBox { ButtonPressed = w.BreaksCombo, Disabled = !editable };
        combo.Toggled += on => { w.BreaksCombo = on; JudgeSets.Save(); };
        row.AddChild(combo);

        var remove = Ui.MakeButton(Ui.T("judge.remove"), () =>
        {
            JudgeSets.RemoveWindow(set, w);
            JudgeSets.Save();
            RebuildDetail();
            RefreshListLabels();
            SetStatus(Ui.T("judge.removed"));
        }, 13);
        remove.CustomMinimumSize = new Vector2(56, 34);
        remove.Disabled = !editable || set.Windows.Count <= 1;
        row.AddChild(remove);

        return row;
    }

    /// <summary>带步进按钮的数值输入（避免引入额外控件依赖）。</summary>
    private static Control NumberField(double value, bool editable, Action<double> onChanged)
    {
        var box = new HBoxContainer { CustomMinimumSize = new Vector2(96, 34) };
        box.AddThemeConstantOverride("separation", 2);

        var minus = new Button { Text = "−", CustomMinimumSize = new Vector2(24, 30), Disabled = !editable };
        var edit = new LineEdit
        {
            Text = $"{value:0.#}",
            CustomMinimumSize = new Vector2(46, 34),
            Editable = editable,
            Alignment = HorizontalAlignment.Center,
        };
        var plus = new Button { Text = "+", CustomMinimumSize = new Vector2(24, 30), Disabled = !editable };

        minus.Pressed += () => onChanged(value - 1);
        plus.Pressed += () => onChanged(value + 1);
        edit.TextSubmitted += text =>
        {
            if (double.TryParse(text, out double v)) onChanged(v);
        };

        box.AddChild(minus);
        box.AddChild(edit);
        box.AddChild(plus);
        return box;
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

    private void SetStatus(string message)
    {
        _statusLabel.Text = message;
        _statusTimer = 3.0;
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
        if (key.Keycode == Key.Escape)
        {
            OnBack?.Invoke();
            AcceptEvent();
        }
    }
}