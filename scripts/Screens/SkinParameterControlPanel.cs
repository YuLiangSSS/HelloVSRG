using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 皮肤编辑器左侧的「参数控制」页：选择皮肤文件夹格式和 Key 数后，
/// 直接显示并修改该 [Mania] 段的 skin.ini 参数。
/// </summary>
public sealed partial class SkinParameterControlPanel : VBoxContainer
{
    private SkinInfo _skin = null!;
    private SkinIni _ini = new();
    private SkinElementConfig _formatConfig = null!;
    private OptionButton _formatOption = null!;
    private OptionButton _keyOption = null!;
    private VBoxContainer _fieldsBox = null!;
    private List<int> _keyCounts = new();
    private int _keyCount = 4;
    private Action? _onChanged;

    public void Build(SkinInfo skin, Action? onChanged = null)
    {
        _skin = skin;
        _onChanged = onChanged;
        _ini = ReadIni();
        _formatConfig = SkinElementConfig.Ensure(skin);
        if (string.IsNullOrEmpty(_formatConfig.Format)) _formatConfig.Format = SkinElementCatalog.OsuFormat;

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 8);

        // 皮肤文件夹格式
        var formatRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        formatRow.AddThemeConstantOverride("separation", 10);
        var formatLabel = Ui.MakeLabel(Ui.T("skin.elementFormat"), 15, Ui.Text);
        formatLabel.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        formatLabel.VerticalAlignment = VerticalAlignment.Center;
        formatRow.AddChild(formatLabel);

        _formatOption = Ui.MakeOption(15);
        var formatLabels = new string[SkinElementCatalog.FormatIds.Length];
        for (int i = 0; i < formatLabels.Length; i++)
            formatLabels[i] = Ui.T(SkinElementCatalog.FormatDisplayKey(SkinElementCatalog.FormatIds[i]));
        Ui.FillOption(_formatOption, formatLabels);
        int formatIndex = Array.IndexOf(SkinElementCatalog.FormatIds, _formatConfig.Format);
        _formatOption.Selected = formatIndex >= 0 ? formatIndex : 0;
        _formatOption.ItemSelected += index => OnFormatSelected((int)index);
        formatRow.AddChild(_formatOption);
        AddChild(formatRow);

        // 要修改的 Key 数
        var keyRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        keyRow.AddThemeConstantOverride("separation", 10);
        var keyLabel = Ui.MakeLabel(Ui.T("skin.param.keyCount"), 15, Ui.Text);
        keyLabel.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        keyLabel.VerticalAlignment = VerticalAlignment.Center;
        keyRow.AddChild(keyLabel);

        _keyOption = Ui.MakeOption(15);
        _keyCounts = AvailableKeyCounts();
        var keyLabels = new string[_keyCounts.Count];
        for (int i = 0; i < _keyCounts.Count; i++) keyLabels[i] = $"{_keyCounts[i]}K";
        Ui.FillOption(_keyOption, keyLabels);
        int keyIndex = _keyCounts.IndexOf(_keyCount);
        if (keyIndex < 0 && _keyCounts.Count > 0) { _keyCount = _keyCounts[0]; keyIndex = 0; }
        _keyOption.Selected = Math.Max(0, keyIndex);
        _keyOption.ItemSelected += index =>
        {
            if (index < 0 || index >= _keyCounts.Count) return;
            _keyCount = _keyCounts[(int)index];
            RebuildFields();
        };
        keyRow.AddChild(_keyOption);
        AddChild(keyRow);

        var note = Ui.MakeLabel(Ui.T("skin.param.note"), 13, Ui.TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(note);

        _fieldsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _fieldsBox.AddThemeConstantOverride("separation", 4);
        AddChild(_fieldsBox);

        RebuildFields();
    }

    /// <summary>元素控制页改了格式后，切到本页时同步过来的格式选择。</summary>
    public void RefreshFormatFromConfig()
    {
        var cfg = SkinElementConfig.Load(_skin);
        if (string.IsNullOrEmpty(cfg.Format) || cfg.Format == _formatConfig.Format) return;
        _formatConfig.Format = cfg.Format;
        int idx = Array.IndexOf(SkinElementCatalog.FormatIds, cfg.Format);
        if (idx >= 0) _formatOption.Selected = idx;
        RebuildFields();
    }

    /// <summary>进入编辑器时，Key 数默认显示自动回放实际使用的键数（含转谱 Mod 后的结果）。</summary>
    public void SetPreviewKeyCount(int keyCount)
    {
        if (keyCount < 1 || keyCount > 18) return;
        if (!_keyCounts.Contains(keyCount))
        {
            _keyCounts.Add(keyCount);
            _keyCounts.Sort();
            var labels = new string[_keyCounts.Count];
            for (int i = 0; i < _keyCounts.Count; i++) labels[i] = $"{_keyCounts[i]}K";
            Ui.FillOption(_keyOption, labels);
        }
        _keyCount = keyCount;
        _keyOption.Selected = _keyCounts.IndexOf(keyCount);
        RebuildFields();
    }

    private SkinIni ReadIni()
    {
        try
        {
            if (_skin.IsDefault || _skin.FolderPath.Length == 0) return new SkinIni();
            string path = Path.Combine(_skin.FolderPath, "skin.ini");
            if (!File.Exists(path)) return new SkinIni();
            var names = new List<string>();
            foreach (string f in Directory.GetFiles(_skin.FolderPath, "*", SearchOption.AllDirectories))
                names.Add(Path.GetRelativePath(_skin.FolderPath, f).Replace('\\', '/'));
            return SkinIni.Parse(File.ReadAllText(path), names);
        }
        catch (Exception e)
        {
            GD.PushWarning($"skin.ini 读取失败：{e.Message}");
            return new SkinIni();
        }
    }

    private List<int> AvailableKeyCounts()
    {
        var keys = new List<int>();
        foreach (int k in _ini.Mania.Keys) keys.Add(k);
        keys.Sort();
        if (keys.Count == 0) keys.Add(4);
        return keys;
    }

    private void OnFormatSelected(int index)
    {
        if (index < 0 || index >= SkinElementCatalog.FormatIds.Length) return;
        _formatConfig.Format = SkinElementCatalog.FormatIds[index];
        SkinElementConfig.Save(_skin, _formatConfig);
        RebuildFields();
    }

    private void RebuildFields()
    {
        foreach (var child in _fieldsBox.GetChildren())
        {
            _fieldsBox.RemoveChild(child);
            child.QueueFree();
        }

        if (_skin.IsDefault)
        {
            var noSkin = Ui.MakeLabel(Ui.T("skin.noSkin"), 14, Ui.TextDim);
            noSkin.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _fieldsBox.AddChild(noSkin);
            return;
        }

        if (_formatConfig.Format == SkinElementCatalog.MalodyFormat)
        {
            var msg = Ui.MakeLabel(Ui.T("skin.elementFormatMalody"), 14, Ui.TextDim);
            msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _fieldsBox.AddChild(msg);
            return;
        }

        _ini = ReadIni();
        var cfg = _ini.ForKeys(_keyCount);

        // ---- 基础 ----
        _fieldsBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.param.section.basic"), 16));
        AddNumberRow("ColumnStart", cfg.ColumnStart);
        AddNumberRow("ColumnRight", cfg.ColumnRight);
        AddNumberRow("HitPosition", cfg.HitPosition);
        AddNumberRow("BarlineHeight", cfg.BarlineHeight);
        AddNumberRow("LightPosition", cfg.LightPosition);
        AddNumberRow("ComboPosition", cfg.ComboPosition);
        AddNumberRow("ScorePosition", cfg.ScorePosition);
        AddNumberRow("WidthForNoteHeightScale", cfg.WidthForNoteHeightScale);
        AddIntRow("LightFramePerSecond", cfg.LightFramePerSecond);
        AddNumberRow("StageSeparation", cfg.StageSeparation);
        AddEnumRow("SpecialStyle", cfg.SpecialStyle, new[] { 0, 1, 2 },
            new[] { "0", "1", "2" });
        AddEnumRow("ComboBurstStyle", cfg.ComboBurstStyle, new[] { 0, 1, 2 },
            new[] { "0", "1", "2" });
        int noteBodyStyle = cfg.HasNoteBodyStyle ? cfg.NoteBodyStyle : (_ini.Version >= 2.5f ? 3 : 0);
        AddEnumRow("NoteBodyStyle", noteBodyStyle, new[] { 0, 2, 3, 4 },
            new[] { "0", "2", "3", "4" });
        AddBoolRow("JudgementLine", cfg.JudgementLine);
        AddBoolRow("KeysUnderNotes", cfg.KeysUnderNotes);
        AddBoolRow("UpsideDown", cfg.UpsideDown);
        AddBoolRow("SeparateScore", cfg.SeparateScore);
        AddBoolRow("SplitStages", cfg.SplitStages);
        AddBoolRow("KeyFlipWhenUpsideDown", cfg.KeyFlipWhenUpsideDown);
        AddBoolRow("NoteFlipWhenUpsideDown", cfg.NoteFlipWhenUpsideDown);

        // ---- 列相关数组（数量随 Key 数变化）----
        _fieldsBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.param.section.columns"), 16));
        AddArrayRow("ColumnWidth", cfg.ColumnWidth, _keyCount);
        AddArrayRow("ColumnSpacing", cfg.ColumnSpacing, Math.Max(0, _keyCount - 1));
        AddArrayRow("ColumnLineWidth", cfg.ColumnLineWidth, _keyCount + 1);
        AddArrayRow("LightingNWidth", cfg.LightingNWidth, _keyCount);
        AddArrayRow("LightingLWidth", cfg.LightingLWidth, _keyCount);

        // ---- 颜色 ----
        _fieldsBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.param.section.colors"), 16));
        for (int i = 1; i <= _keyCount; i++)
        {
            AddColorRow($"Colour{i}", cfg.Colour.TryGetValue(i, out var c) ? c : new Color(0, 0, 0, 1));
            AddColorRow($"ColourLight{i}", cfg.ColourLight.TryGetValue(i, out var cl) ? cl : new Color(55, 255, 255, 1));
        }
        AddColorRow("ColourColumnLine", NamedColor(cfg, "ColourColumnLine", new Color(1, 1, 1, 1)));
        AddColorRow("ColourBarline", NamedColor(cfg, "ColourBarline", new Color(1, 1, 1, 1)));
        AddColorRow("ColourJudgementLine", NamedColor(cfg, "ColourJudgementLine", new Color(1, 1, 1, 1)));
        AddColorRow("ColourKeyWarning", NamedColor(cfg, "ColourKeyWarning", new Color(0, 0, 0, 1)));
        AddColorRow("ColourHold", NamedColor(cfg, "ColourHold", new Color(255, 191, 51, 255)));
        AddColorRow("ColourBreak", NamedColor(cfg, "ColourBreak", new Color(1, 0, 0, 1)));

        // ---- 图片名 ----
        _fieldsBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.param.section.images"), 16));
        AddTextRow("StageLeft", cfg.StageLeft);
        AddTextRow("StageRight", cfg.StageRight);
        AddTextRow("StageBottom", cfg.StageBottom);
        AddTextRow("StageHint", cfg.StageHint);
        AddTextRow("StageLight", cfg.StageLight);
        AddTextRow("LightingN", cfg.LightingN);
        AddTextRow("LightingL", cfg.LightingL);
        AddTextRow("WarningArrow", cfg.WarningArrow);
        AddTextRow("Hit0", Dict(cfg.HitImages, "0"));
        AddTextRow("Hit50", Dict(cfg.HitImages, "50"));
        AddTextRow("Hit100", Dict(cfg.HitImages, "100"));
        AddTextRow("Hit200", Dict(cfg.HitImages, "200"));
        AddTextRow("Hit300", Dict(cfg.HitImages, "300"));
        AddTextRow("Hit300g", Dict(cfg.HitImages, "300g"));
        for (int i = 0; i < _keyCount; i++)
        {
            AddTextRow($"NoteImage{i}", Dict(cfg.NoteImage, i));
            AddTextRow($"NoteImage{i}H", Dict(cfg.NoteImageH, i));
            AddTextRow($"NoteImage{i}L", Dict(cfg.NoteImageL, i));
            AddTextRow($"NoteImage{i}T", Dict(cfg.NoteImageT, i));
            AddTextRow($"KeyImage{i}", Dict(cfg.KeyImage, i));
            AddTextRow($"KeyImage{i}D", Dict(cfg.KeyImageD, i));
        }

        // ---- 逐列翻转设置 + 文件里已有的其它翻转设置 ----
        _fieldsBox.AddChild(Ui.MakeSectionTitle(Ui.T("skin.param.section.flip"), 16));
        var generated = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _keyCount; i++)
        {
            AddFlipRow(generated, $"KeyFlipWhenUpsideDown{i}", cfg, cfg.KeyFlipWhenUpsideDown);
            AddFlipRow(generated, $"KeyFlipWhenUpsideDown{i}D", cfg, cfg.KeyFlipWhenUpsideDown);
            AddFlipRow(generated, $"NoteFlipWhenUpsideDown{i}", cfg, cfg.NoteFlipWhenUpsideDown);
            AddFlipRow(generated, $"NoteFlipWhenUpsideDown{i}H", cfg, cfg.NoteFlipWhenUpsideDown);
            AddFlipRow(generated, $"NoteFlipWhenUpsideDown{i}L", cfg, cfg.NoteFlipWhenUpsideDown);
            AddFlipRow(generated, $"NoteFlipWhenUpsideDown{i}T", cfg, cfg.NoteFlipWhenUpsideDown);
        }
        foreach (var kv in cfg.FlipSettings)
            if (!generated.Contains(kv.Key)) AddBoolRow(kv.Key, kv.Value);
    }

    private void AddFlipRow(HashSet<string> generated, string key, ManiaSkinConfig cfg, bool fallback)
    {
        generated.Add(key);
        AddBoolRow(key, FlipValue(cfg, key, fallback));
    }

    private static bool FlipValue(ManiaSkinConfig cfg, string key, bool fallback)
        => cfg.FlipSettings.TryGetValue(key, out var value) ? value : fallback;

    private static Color NamedColor(ManiaSkinConfig cfg, string key, Color fallback)
        => cfg.NamedColour.TryGetValue(key, out var c) ? c : fallback;

    private static string Dict(Dictionary<int, string> d, int i)
        => d.TryGetValue(i, out var v) ? v : "";

    private static string Dict(Dictionary<string, string> d, string i)
        => d.TryGetValue(i, out var v) ? v : "";

    private void ApplyValue(string key, string? value)
    {
        if (_skin.IsDefault) return;
        if (!SkinIniFile.SetManiaValue(Path.Combine(_skin.FolderPath, "skin.ini"), _keyCount, key, value))
            return;
        _ini = ReadIni();
        SkinLibrary.InvalidateScanCache();
        _onChanged?.Invoke();
    }

    private HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        row.AddThemeConstantOverride("separation", 10);
        var label = Ui.MakeLabel(labelText, 14, Ui.Text);
        label.CustomMinimumSize = new Vector2(Ui.Px(190), 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(editor);
        return row;
    }

    private void AddNumberRow(string key, float value)
    {
        var edit = new LineEdit
        {
            Text = FormatNumber(value),
            CustomMinimumSize = new Vector2(0, 32),
        };
        edit.TextChanged += text =>
        {
            if (string.IsNullOrWhiteSpace(text)) { ApplyValue(key, null); return; }
            if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                ApplyValue(key, text.Trim());
        };
        _fieldsBox.AddChild(MakeRow(key, edit));
    }

    private void AddIntRow(string key, int value)
    {
        var edit = new LineEdit
        {
            Text = value.ToString(CultureInfo.InvariantCulture),
            CustomMinimumSize = new Vector2(0, 32),
        };
        edit.TextChanged += text =>
        {
            if (string.IsNullOrWhiteSpace(text)) { ApplyValue(key, null); return; }
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                ApplyValue(key, text.Trim());
        };
        _fieldsBox.AddChild(MakeRow(key, edit));
    }

    private void AddBoolRow(string key, bool value)
    {
        var option = Ui.MakeOption(14);
        Ui.FillOption(option, Ui.T("skin.param.valueFalse"), Ui.T("skin.param.valueTrue"));
        option.Selected = value ? 1 : 0;
        option.ItemSelected += index => ApplyValue(key, index == 1 ? "1" : "0");
        _fieldsBox.AddChild(MakeRow(key, option));
    }

    private void AddEnumRow(string key, int value, int[] values, string[] labels)
    {
        var option = Ui.MakeOption(14);
        Ui.FillOption(option, labels);
        int selected = Array.IndexOf(values, value);
        option.Selected = selected >= 0 ? selected : 0;
        option.ItemSelected += index =>
        {
            int i = Mathf.Clamp((int)index, 0, values.Length - 1);
            ApplyValue(key, values[i].ToString(CultureInfo.InvariantCulture));
        };
        _fieldsBox.AddChild(MakeRow(key, option));
    }

    private void AddArrayRow(string key, float[] values, int count)
    {
        var edit = new LineEdit
        {
            Text = ArrayText(values),
            PlaceholderText = Ui.T("skin.param.arrayHint", count),
            CustomMinimumSize = new Vector2(0, 32),
        };
        edit.TextChanged += text =>
        {
            if (string.IsNullOrWhiteSpace(text)) { ApplyValue(key, null); return; }
            if (TryParseArray(text, out _)) ApplyValue(key, text.Trim());
        };
        var row = MakeRow(key, edit);
        row.TooltipText = Ui.T("skin.param.arrayHint", count);
        _fieldsBox.AddChild(row);
    }

    private void AddColorRow(string key, Color color)
    {
        var edit = new LineEdit
        {
            Text = ColorText(color),
            PlaceholderText = "R,G,B[,A]",
            CustomMinimumSize = new Vector2(0, 32),
        };
        edit.TextChanged += text =>
        {
            if (string.IsNullOrWhiteSpace(text)) { ApplyValue(key, null); return; }
            if (TryParseColor(text, out _)) ApplyValue(key, text.Trim());
        };
        _fieldsBox.AddChild(MakeRow(key, edit));
    }

    private void AddTextRow(string key, string value)
    {
        var edit = new LineEdit
        {
            Text = value,
            PlaceholderText = Ui.T("skin.param.imagePlaceholder"),
            CustomMinimumSize = new Vector2(0, 32),
        };
        edit.TextChanged += text => ApplyValue(key, string.IsNullOrWhiteSpace(text) ? null : text.Trim());
        _fieldsBox.AddChild(MakeRow(key, edit));
    }

    private static string FormatNumber(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string ArrayText(float[] values)
    {
        if (values.Length == 0) return "";
        var parts = new string[values.Length];
        for (int i = 0; i < values.Length; i++) parts[i] = FormatNumber(values[i]);
        return string.Join(",", parts);
    }

    private static bool TryParseArray(string text, out float[] values)
    {
        var parts = text.Split(',');
        values = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                return false;
        }
        return parts.Length > 0;
    }

    private static string ColorText(Color c)
        => $"{Mathf.RoundToInt(c.R * 255)},{Mathf.RoundToInt(c.G * 255)},{Mathf.RoundToInt(c.B * 255)},{Mathf.RoundToInt(c.A * 255)}";

    private static bool TryParseColor(string text, out Color color)
    {
        color = Colors.White;
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        if (!int.TryParse(parts[0].Trim(), out int r) || r < 0 || r > 255) return false;
        if (!int.TryParse(parts[1].Trim(), out int g) || g < 0 || g > 255) return false;
        if (!int.TryParse(parts[2].Trim(), out int b) || b < 0 || b > 255) return false;
        int a = 255;
        if (parts.Length >= 4 && (!int.TryParse(parts[3].Trim(), out a) || a < 0 || a > 255)) return false;
        color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        return true;
    }
}
