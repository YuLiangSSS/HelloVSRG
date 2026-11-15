using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 轨道配色编辑：按键数选择，逐列调色。
/// 调色方式（按需求）：RGB 三个滑块 + 透明度滑块 + 十六进制输入框（支持 RGBA，自动吞掉 #）。
/// 实时预览在右侧画布上。
/// </summary>
public sealed partial class ColorEditorScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    public Action? OnBack { get; set; }

    private int _keyMode = 4;
    private int _column;

    /// <summary>当前编辑对象：普通 note 色，还是长条身体色。</summary>
    private enum EditTarget { Note, Body }
    private EditTarget _target = EditTarget.Note;

    private OptionButton _modeOption = null!;
    private VBoxContainer _slotList = null!;
    private VBoxContainer _picker = null!;
    private ColorSwatch _preview = null!;

    private Color _current = Colors.White;

    // RGB / A 滑块与输入框引用（重建时刷新）
    private readonly List<ValueSlider> _rgbSliders = new();
    private readonly List<SpinBox> _rgbBoxes = new();
    private ValueSlider _alphaSlider = null!;
    private SpinBox _alphaBox = null!;
    private LineEdit _hexBox = null!;

    private bool _updatingUi;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        // 顶栏
        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 48) };
        header.AddThemeConstantOverride("separation", 12);
        column.AddChild(header);

        var back = Ui.MakeButton(Ui.T("common.back"), () => Back(), 16);
        back.CustomMinimumSize = new Vector2(120, 42);
        header.AddChild(back);

        header.AddChild(Ui.MakeLabel(Ui.T("colors.title"), 26, Colors.White));

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _modeOption = Ui.MakeOption(15);
        _modeOption.CustomMinimumSize = new Vector2(120, 42);
        var modes = new List<string>();
        foreach (int k in KeyBindings.KeyModes) modes.Add($"{k}K");
        Ui.FillOption(_modeOption, modes.ToArray());
        _modeOption.Selected = 3; // 默认 4K
        _modeOption.ItemSelected += index =>
        {
            _keyMode = KeyBindings.KeyModes[Mathf.Clamp((int)index, 0, KeyBindings.KeyModes.Length - 1)];
            _column = 0;
            RebuildAll();
        };
        header.AddChild(_modeOption);

        var resetAll = Ui.MakeButton(Ui.T("colors.resetMode"), () =>
        {
            ColumnColors.ClearKeyMode(_keyMode);
            ColumnColors.Save();
            RebuildAll();
            Game.Instance?.Notify(Ui.T("colors.resetDone"), "success");
        }, 15);
        resetAll.CustomMinimumSize = new Vector2(0, 42);
        header.AddChild(resetAll);

        // 主体：左轨道列表 + 右调色器
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        column.AddChild(body);

        // 左：各列色块
        var leftPanel = Ui.MakePanel();
        leftPanel.CustomMinimumSize = new Vector2(300, 0);
        leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(leftPanel);

        var leftScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        leftPanel.AddChild(leftScroll);

        _slotList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _slotList.AddThemeConstantOverride("separation", 6);
        leftScroll.AddChild(_slotList);

        // 右：调色器
        var rightColumn = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rightColumn.AddThemeConstantOverride("separation", 10);
        body.AddChild(rightColumn);

        // 编辑对象：普通 note / 长条身体
        var targetRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        targetRow.AddThemeConstantOverride("separation", 10);
        var targetLabel = Ui.MakeLabel(Ui.T("colors.editTarget"), 16, Ui.Text);
        targetLabel.CustomMinimumSize = new Vector2(120, 0);
        targetLabel.VerticalAlignment = VerticalAlignment.Center;
        targetRow.AddChild(targetLabel);

        var targetOption = Ui.MakeOption(15);
        Ui.FillOption(targetOption, Ui.T("colors.targetNote"), Ui.T("colors.targetBody"));
        targetOption.Selected = 0;
        targetOption.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        targetOption.CustomMinimumSize = new Vector2(180, 40);
        targetOption.ItemSelected += index =>
        {
            _target = index == 1 ? EditTarget.Body : EditTarget.Note;
            LoadCurrent();
        };
        targetRow.AddChild(targetOption);
        targetRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        rightColumn.AddChild(targetRow);

        // 长条面尾 note 开关（单独一行，避免挤到右边缘）
        var capToggle = new CheckBox
        {
            Text = Ui.T("colors.holdCap"),
            ButtonPressed = ColumnColors.HoldCap,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        capToggle.Toggled += on => ColumnColors.HoldCap = on;
        rightColumn.AddChild(capToggle);

        _preview = new ColorSwatch { CustomMinimumSize = new Vector2(0, 64) };
        rightColumn.AddChild(_preview);

        var pickerPanel = Ui.MakePanel();
        pickerPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightColumn.AddChild(pickerPanel);

        var pickerScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        pickerPanel.AddChild(pickerScroll);

        _picker = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _picker.AddThemeConstantOverride("separation", 8);
        pickerScroll.AddChild(_picker);

        BuildPicker();
        RebuildAll();
    }

    /// <summary>构建右侧调色器（RGB 三滑块 + 透明度 + hex）。</summary>
    private void BuildPicker()
    {
        string[] names = { "R", "G", "B" };

        for (int i = 0; i < 3; i++)
        {
            int channel = i;
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
            row.AddThemeConstantOverride("separation", 10);

            var label = Ui.MakeLabel(names[i], 17, Ui.Text);
            label.CustomMinimumSize = new Vector2(28, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);

            var slider = new ValueSlider
            {
                MinValue = 0,
                MaxValue = 255,
                Step = 1,
                CustomMinimumSize = new Vector2(300, 30),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            row.AddChild(slider);
            _rgbSliders.Add(slider);

            var box = new SpinBox
            {
                MinValue = 0,
                MaxValue = 255,
                Step = 1,
                CustomMinimumSize = new Vector2(90, 36),
            };
            row.AddChild(box);
            _rgbBoxes.Add(box);

            slider.ValueChanged += v =>
            {
                if (_updatingUi) return;
                box.Value = v;
                SetChannel(channel, (int)v);
            };
            box.ValueChanged += v =>
            {
                if (_updatingUi) return;
                slider.SetValueSilent(v);
                SetChannel(channel, (int)v);
            };

            _picker.AddChild(row);
        }

        // 透明度
        var alphaRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
        alphaRow.AddThemeConstantOverride("separation", 10);

        var alphaLabel = Ui.MakeLabel("A", 17, Ui.Text);
        alphaLabel.CustomMinimumSize = new Vector2(28, 0);
        alphaLabel.VerticalAlignment = VerticalAlignment.Center;
        alphaRow.AddChild(alphaLabel);

        _alphaSlider = new ValueSlider
        {
            MinValue = 0,
            MaxValue = 255,
            Step = 1,
            CustomMinimumSize = new Vector2(300, 30),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        alphaRow.AddChild(_alphaSlider);

        _alphaBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 255,
            Step = 1,
            CustomMinimumSize = new Vector2(90, 36),
        };
        alphaRow.AddChild(_alphaBox);

        _alphaSlider.ValueChanged += v =>
        {
            if (_updatingUi) return;
            _alphaBox.Value = v;
            SetAlpha((int)v);
        };
        _alphaBox.ValueChanged += v =>
        {
            if (_updatingUi) return;
            _alphaSlider.SetValueSilent(v);
            SetAlpha((int)v);
        };

        _picker.AddChild(alphaRow);

        // 十六进制输入（不用手输 #，粘贴带 # 会自动吞掉）
        var hexRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        hexRow.AddThemeConstantOverride("separation", 10);

        var hexLabel = Ui.MakeLabel("#", 17, Ui.Text);
        hexLabel.CustomMinimumSize = new Vector2(28, 0);
        hexLabel.VerticalAlignment = VerticalAlignment.Center;
        hexRow.AddChild(hexLabel);

        _hexBox = new LineEdit
        {
            CustomMinimumSize = new Vector2(260, 38),
            PlaceholderText = "RRGGBB 或 RRGGBBAA",
            MaxLength = 12,
        };
        hexRow.AddChild(_hexBox);

        var apply = Ui.MakeButton(Ui.T("colors.applyHex"), OnApplyHex, 15);
        apply.CustomMinimumSize = new Vector2(0, 38);
        hexRow.AddChild(apply);

        _hexBox.TextSubmitted += _ => OnApplyHex();

        _picker.AddChild(hexRow);

        var note = Ui.MakeLabel(Ui.T("colors.hexNote"), 13, TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _picker.AddChild(note);
    }

    private void OnApplyHex()
    {
        var parsed = ColumnColors.ParseHex(_hexBox.Text);
        if (parsed == null)
        {
            Game.Instance?.Notify(Ui.T("colors.badHex"), "error");
            return;
        }

        _current = parsed.Value;
        Commit();
        SyncUi();
    }

    private void SetChannel(int channel, int value)
    {
        float v = Mathf.Clamp(value, 0, 255) / 255f;
        var c = _current;
        switch (channel)
        {
            case 0: c.R = v; break;
            case 1: c.G = v; break;
            case 2: c.B = v; break;
        }
        _current = c;
        Commit();
        SyncUi(skipSliders: true);
    }

    private void SetAlpha(int value)
    {
        var c = _current;
        c.A = Mathf.Clamp(value, 0, 255) / 255f;
        _current = c;
        Commit();
        SyncUi(skipSliders: true);
    }

    private void Commit()
    {
        if (_target == EditTarget.Body)
            ColumnColors.SetBody(_keyMode, _column, _current);
        else
            ColumnColors.Set(_keyMode, _column, _current);
        ColumnColors.Save();
        _preview.Color = _current;
        _preview.QueueRedraw();
        RefreshSlotButtons();
    }

    /// <summary>把 _current 同步到 UI 控件。</summary>
    private void SyncUi(bool skipSliders = false)
    {
        _updatingUi = true;

        if (!skipSliders)
        {
            _rgbSliders[0].SetValueSilent(Math.Round(_current.R * 255));
            _rgbSliders[1].SetValueSilent(Math.Round(_current.G * 255));
            _rgbSliders[2].SetValueSilent(Math.Round(_current.B * 255));
            _alphaSlider.SetValueSilent(Math.Round(_current.A * 255));
        }

        _rgbBoxes[0].Value = Math.Round(_current.R * 255);
        _rgbBoxes[1].Value = Math.Round(_current.G * 255);
        _rgbBoxes[2].Value = Math.Round(_current.B * 255);
        _alphaBox.Value = Math.Round(_current.A * 255);

        // hex 框显示时不带 #（玩家不用手输）
        _hexBox.Text = ColumnColors.ToHex(_current).TrimStart('#');

        _updatingUi = false;
    }

    private void RebuildAll()
    {
        BuildSlots();
        LoadCurrent();
    }

    /// <summary>左侧：当前键数的每一列一个色块按钮。</summary>
    private void BuildSlots()
    {
        foreach (var c in _slotList.GetChildren())
        {
            _slotList.RemoveChild(c);
            c.QueueFree();
        }

        _slotList.AddChild(Ui.MakeLabel(Ui.T("colors.slots", _keyMode), 15, TextDim));

        for (int i = 0; i < _keyMode; i++)
        {
            int col = i;
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 42) };
            row.AddThemeConstantOverride("separation", 10);

            var btn = new Button
            {
                CustomMinimumSize = new Vector2(0, 38),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Name = $"slot_{col}",
            };

            var color = ColumnColors.Get(_keyMode, col);
            btn.AddThemeStyleboxOverride("normal", Ui.Style(0, color, Ui.TextDim, 1, 6, 12, 6));
            btn.AddThemeStyleboxOverride("hover", Ui.Style(0, color, Colors.White, 2, 6, 12, 6));
            btn.Pressed += () =>
            {
                _column = col;
                LoadCurrent();
            };

            row.AddChild(btn);

            var reset = Ui.MakeButton(Ui.T("colors.resetOne"), () =>
            {
                ColumnColors.Clear(_keyMode, col);
                ColumnColors.Save();
                if (_column == col) LoadCurrent();
                else RefreshSlotButtons();
            }, 13);
            reset.CustomMinimumSize = new Vector2(0, 38);
            row.AddChild(reset);

            _slotList.AddChild(row);
        }

        RefreshSlotButtons();
    }

    /// <summary>刷新左侧色块文字与颜色（显示列号 + 是否自定义）。</summary>
    private void RefreshSlotButtons()
    {
        var rows = _slotList.GetChildren();
        int slotIndex = 0;

        foreach (var node in rows)
        {
            if (node is not HBoxContainer row) continue;
            if (row.GetChildCount() == 0) continue;
            if (row.GetChild(0) is not Button btn) continue;
            if (!btn.Name.ToString().StartsWith("slot_")) continue;

            int col = slotIndex++;
            var color = ColumnColors.Get(_keyMode, col);
            bool custom = ColumnColors.IsCustom(_keyMode, col);
            bool selected = col == _column;

            btn.Text = Ui.T("colors.slotLabel", col + 1) + (custom ? " *" : "");
            btn.AddThemeColorOverride("font_color", TextContrast(color));
            btn.AddThemeStyleboxOverride("normal",
                Ui.Style(0, color, selected ? Colors.White : Ui.TextDim, selected ? 2 : 1, 6, 12, 6));
            btn.AddThemeStyleboxOverride("hover",
                Ui.Style(0, color, Colors.White, 2, 6, 12, 6));
        }
    }

    /// <summary>根据背景亮度选黑/白文字。</summary>
    private static Color TextContrast(Color bg)
        => (bg.R * 0.299f + bg.G * 0.587f + bg.B * 0.114f) > 0.55f ? Colors.Black : Colors.White;

    private void LoadCurrent()
    {
        _current = _target == EditTarget.Body
            ? ColumnColors.GetBody(_keyMode, _column)
            : ColumnColors.Get(_keyMode, _column);
        SyncUi();
        _preview.Color = _current;
        _preview.QueueRedraw();
        RefreshSlotButtons();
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

    /// <summary>大色块预览（带棋盘格底，能看出透明度）。</summary>
    private sealed partial class ColorSwatch : Control
    {
        public Color Color = Colors.White;

        public override void _Draw()
        {
            var size = Size;

            // 棋盘格底（表示透明度）
            const float cell = 12f;
            for (int y = 0; y * cell < size.Y; y++)
            {
                for (int x = 0; x * cell < size.X; x++)
                {
                    bool dark = (x + y) % 2 == 0;
                    var c = dark ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.28f, 0.28f, 0.28f);
                    DrawRect(new Rect2(x * cell, y * cell,
                        Mathf.Min(cell, size.X - x * cell), Mathf.Min(cell, size.Y - y * cell)), c);
                }
            }

            DrawRect(new Rect2(Vector2.Zero, size), Color);
            DrawRect(new Rect2(Vector2.Zero, size), new Color(1, 1, 1, 0.15f), filled: false, 1f);
        }
    }
}