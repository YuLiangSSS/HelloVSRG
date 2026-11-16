using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 独立的 Mod 覆盖层：列出所有 Mod（可多选）、显示每个 Mod 的参数、处理不兼容置灰。
/// 不兼容规则写在每个 <see cref="ModDef.Incompatible"/> 里：选中一个 Mod 后，与它不兼容的 Mod 立即变灰不可选。
/// </summary>
public sealed partial class ModOverlay : Control
{
    private GameMods _mods = new();
    private string _selectedId = "";

    private VBoxContainer _listBox = null!;
    private VBoxContainer _detailBox = null!;
    private Label _detailTitle = null!;
    private Label _detailDesc = null!;
    private ScrollContainer _detailScroll = null!;

    /// <summary>预设下拉框（"不载入" + 各预设名）。</summary>
    private OptionButton _presetOption = null!;

    /// <summary>预设名称输入框。</summary>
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

    private void Build()
    {
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.72f) };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
        };
        AddChild(dim);

        var center = new CenterContainer();
        Ui.Fill(center);
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        var card = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.5f }, 24, 16);
        card.CustomMinimumSize = new Vector2(1180, 820);
        center.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 12);
        card.AddChild(root);

        // 标题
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

        var reset = Ui.MakeButton(Ui.T("mods.resetAll"), () =>
        {
            _mods = new GameMods();
            Persist();
            RefreshAll();
        }, 15);
        reset.CustomMinimumSize = new Vector2(0, 40);
        header.AddChild(reset);

        var close = Ui.MakeButton(Ui.T("help.close"), Close, 15);
        close.CustomMinimumSize = new Vector2(0, 40);
        header.AddChild(close);

        // 预设：把当前整套 Mod 配置（启用的 Mod + 参数 + 速率）保存成命名预设
        var presetRow = new HBoxContainer();
        presetRow.AddThemeConstantOverride("separation", 8);
        root.AddChild(presetRow);

        var presetLabel = Ui.MakeLabel(Ui.T("mods.preset"), 14, Ui.TextDim);
        presetLabel.VerticalAlignment = VerticalAlignment.Center;
        presetRow.AddChild(presetLabel);

        _presetOption = Ui.MakeOption(14);
        _presetOption.CustomMinimumSize = new Vector2(240, 0);
        _presetOption.ItemSelected += i =>
        {
            int idx = (int)i - 1;
            if (_presetName != null && idx >= 0 && idx < ModPresetStore.Items.Count)
                _presetName.Text = ModPresetStore.Items[idx].Name;
        };
        presetRow.AddChild(_presetOption);

        var loadBtn = Ui.MakeButton(Ui.T("mods.preset.load"), LoadSelectedPreset, 14);
        loadBtn.CustomMinimumSize = new Vector2(0, 38);
        presetRow.AddChild(loadBtn);

        var delBtn = Ui.MakeButton(Ui.T("mods.preset.delete"), DeleteSelectedPreset, 14);
        delBtn.CustomMinimumSize = new Vector2(0, 38);
        presetRow.AddChild(delBtn);

        presetRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _presetName = new LineEdit
        {
            PlaceholderText = Ui.T("mods.preset.nameHint"),
            CustomMinimumSize = new Vector2(240, 38),
        };
        presetRow.AddChild(_presetName);

        var savePresetBtn = Ui.MakeButton(Ui.T("mods.preset.save"), SavePresetFromUi, 14);
        savePresetBtn.CustomMinimumSize = new Vector2(0, 38);
        presetRow.AddChild(savePresetBtn);

        // 主体：左列表 + 右参数
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 20);
        root.AddChild(body);

        var leftScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(560, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        body.AddChild(leftScroll);

        _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _listBox.AddThemeConstantOverride("separation", 6);
        leftScroll.AddChild(_listBox);

        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 8);
        body.AddChild(right);

        _detailTitle = Ui.MakeLabel("", 20, Ui.Accent);
        right.AddChild(_detailTitle);

        _detailDesc = Ui.MakeLabel("", 14, Ui.TextDim);
        _detailDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_detailDesc);

        _detailScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        right.AddChild(_detailScroll);

        _detailBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detailBox.AddThemeConstantOverride("separation", 8);
        _detailScroll.AddChild(_detailBox);
    }

    public void Open()
    {
        if (_selectedId.Length == 0)
            _selectedId = ModRegistry.PanelToggles.FirstOrDefault()?.Id ?? "";
        Visible = true;
        RebuildPresetOption();
        RefreshAll();
        Modulate = new Color(1, 1, 1, 0);
        CreateTween().TweenProperty(this, "modulate:a", 1.0f, 0.12f);
    }

    public void Close()
    {
        Visible = false;
        Changed?.Invoke(_mods.Clone());
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Visible) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            Close();
            AcceptEvent();
        }
    }

    private void Persist()
        => Changed?.Invoke(_mods.Clone());

    // ---------- 预设 ----------

    /// <summary>重建预设下拉：第 0 项是「不载入」占位，其余是已保存的预设名。</summary>
    private void RebuildPresetOption()
    {
        if (_presetOption == null) return;

        ModPresetStore.EnsureLoaded();
        _presetOption.Clear();
        _presetOption.AddItem(Ui.T("mods.preset.none"));
        foreach (var p in ModPresetStore.Items) _presetOption.AddItem(p.Name);
        _presetOption.Selected = 0;
    }

    /// <summary>当前下拉选中的预设下标（-1 = 未选）。</summary>
    private int SelectedPresetIndex => _presetOption == null ? -1 : _presetOption.Selected - 1;

    private void LoadSelectedPreset()
    {
        int idx = SelectedPresetIndex;
        if (idx < 0 || idx >= ModPresetStore.Items.Count) return;

        var preset = ModPresetStore.Items[idx];
        var loaded = GameMods.FromStorage(preset.Label);
        loaded.Autoplay = false;
        _mods = loaded;

        _selectedId = ModRegistry.PanelToggles.FirstOrDefault()?.Id ?? _selectedId;
        Persist();
        RefreshAll();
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

    /// <summary>把当前 Mod 状态存成预设；名称为空时沿用选中预设名或自动命名。</summary>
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

    // ---------- 列表 ----------

    private void RefreshAll()
    {
        if (_listBox == null) return;
        RebuildList();
        RebuildDetail();
    }

    private void RebuildList()
    {
        foreach (var child in _listBox.GetChildren()) { _listBox.RemoveChild(child); child.QueueFree(); }

        foreach (var category in ModRegistry.PanelToggles.GroupBy(d => d.Category).OrderBy(g => (int)g.Key))
        {
            var header = Ui.MakeLabel(CategoryName(category.Key), 16, Ui.TextDim);
            _listBox.AddChild(header);

            foreach (var def in category)
                _listBox.AddChild(BuildModRow(def));
        }
    }

    private Control BuildModRow(ModDef def)
    {
        bool active = _mods.IsActive(def.Id);
        bool blocked = IsBlocked(def);

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 44) };
        row.AddThemeConstantOverride("separation", 8);

        var btn = new Button
        {
            ToggleMode = true,
            ButtonPressed = active,
            Disabled = blocked,
            CustomMinimumSize = new Vector2(0, 40),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = HorizontalAlignment.Left,
            Text = (active ? "✓  " : "□  ") + Ui.T(def.NameKey),
        };
        btn.AddThemeFontSizeOverride("font_size", 16);
        btn.AddThemeConstantOverride("alignment", (int)HorizontalAlignment.Left);
        if (active)
        {
            btn.AddThemeStyleboxOverride("normal", Ui.Style(0, Ui.Presets.AccentCardBg, Ui.Accent, 1, 8, 16, 10));
            btn.AddThemeColorOverride("font_color", Ui.Accent);
        }
        btn.AddThemeColorOverride("font_disabled_color", new Color(0.45f, 0.48f, 0.55f));
        btn.Toggled += on =>
        {
            if (on && blocked) { btn.SetPressedNoSignal(false); return; }
            _mods.SetActive(def.Id, on);
            if (on) DisableIncompatible(def);
            _selectedId = def.Id;
            Persist();
            RefreshAll();
        };
        btn.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                _selectedId = def.Id;
                RebuildDetail();
            }
        };
        row.AddChild(btn);

        var detailBtn = new Button
        {
            Text = "›",
            CustomMinimumSize = new Vector2(36, 40),
            Disabled = false,
        };
        detailBtn.AddThemeFontSizeOverride("font_size", 18);
        detailBtn.Pressed += () =>
        {
            _selectedId = def.Id;
            RebuildDetail();
        };
        row.AddChild(detailBtn);

        if (blocked)
        {
            var why = Ui.MakeLabel(Ui.T("mods.blocked"), 12, Ui.Danger);
            why.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(why);
        }
        else if (def.Incompatible.Length > 0)
        {
            var others = def.Incompatible.Where(x => !string.Equals(x, def.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (others.Length > 0)
            {
                var why = Ui.MakeLabel(Ui.T("mods.incompatibleHint", string.Join(" / ", others.Select(ModRegistry.NameOf))), 12, Ui.TextDim);
                why.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(why);
            }
        }

        return row;
    }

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
                _mods.SetActive(other.Id, false);
        }
    }

    // ---------- 参数 ----------

    private void RebuildDetail()
    {
        if (_detailBox == null) return;
        foreach (var child in _detailBox.GetChildren()) { _detailBox.RemoveChild(child); child.QueueFree(); }

        var def = ModRegistry.Find(_selectedId);
        if (def == null)
        {
            _detailTitle.Text = "";
            _detailDesc.Text = "";
            return;
        }

        _detailTitle.Text = Ui.T(def.NameKey);
        _detailDesc.Text = Ui.T(def.DescKey);

        _detailBox.AddChild(ToggleRow(def, "mods.enable", _mods.IsActive(def.Id), on =>
        {
            if (on && IsBlocked(def)) { RefreshAll(); return; }
            _mods.SetActive(def.Id, on);
            if (on) DisableIncompatible(def);
            Persist();
            RefreshAll();
        }));

        if (def.Incompatible.Length > 0)
        {
            var others = def.Incompatible.Where(x => !string.Equals(x, def.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (others.Length > 0)
            {
                var note = Ui.MakeLabel(Ui.T("mods.incompatibleWith",
                    string.Join(" / ", others.Select(ModRegistry.NameOf))), 13, Ui.Danger);
                note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _detailBox.AddChild(note);
            }
        }

        foreach (var opt in def.Options)
            _detailBox.AddChild(BuildOptionRow(def, opt));

        if (def.Options.Count == 0)
            _detailBox.AddChild(Ui.MakeLabel(Ui.T("mods.noOptions"), 13, Ui.TextDim));
    }

    private Control BuildOptionRow(ModDef def, ModOption opt)
    {
        switch (opt.Type)
        {
            case ModOptionType.Toggle:
                return ToggleRow(def, opt.LabelKey, _mods.GetBool(def.Id, opt.Id, opt.DefaultText == "1"), on =>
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
                label.CustomMinimumSize = new Vector2(150, 0);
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
                label.CustomMinimumSize = new Vector2(150, 0);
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
                label.CustomMinimumSize = new Vector2(150, 0);
                label.VerticalAlignment = VerticalAlignment.Center;
                row.AddChild(label);

                bool isInt = opt.Type == ModOptionType.Int;
                var slider = new ValueSlider
                {
                    MinValue = opt.Min,
                    MaxValue = opt.Max,
                    Step = opt.Step <= 0 ? 1 : opt.Step,
                    CustomMinimumSize = new Vector2(220, 28),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                };
                double current = isInt ? _mods.GetInt(def.Id, opt.Id, int.Parse(opt.DefaultText))
                                       : _mods.GetFloat(def.Id, opt.Id, double.Parse(opt.DefaultText, System.Globalization.CultureInfo.InvariantCulture));
                slider.SetValueSilent(current);
                row.AddChild(slider);

                var value = Ui.MakeLabel(isInt ? $"{current:0}" : $"{current:0.###}", 14, Ui.Accent);
                value.CustomMinimumSize = new Vector2(70, 0);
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

                row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                return row;
            }
        }
    }

    private static Control ToggleRow(ModDef def, string labelKey, bool value, Action<bool> onChange)
    {
        var box = new CheckBox { Text = Ui.T(labelKey), ButtonPressed = value };
        box.AddThemeFontSizeOverride("font_size", 15);
        box.Toggled += on => onChange(on);
        return box;
    }

    /// <summary>把 #rrggbb 文本解析成颜色（用于颜色参数控件）。</summary>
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
}
