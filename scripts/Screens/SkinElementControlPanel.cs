using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 皮肤编辑器左侧的「元素控制」页：
/// 顶部选择皮肤文件夹格式，下面按该格式列出皮肤元素，每个元素可选
/// 皮肤内元素 / 游戏默认 / 不使用。
/// </summary>
public sealed partial class SkinElementControlPanel : VBoxContainer
{
    private SkinInfo _skin = null!;
    private SkinElementConfig _config = null!;
    private OptionButton _formatOption = null!;
    private VBoxContainer _rowsBox = null!;
    private Action? _onChanged;

    public void Build(SkinInfo skin, Action? onChanged = null)
    {
        _skin = skin;
        _onChanged = onChanged;
        _config = SkinElementConfig.Ensure(skin);
        if (string.IsNullOrEmpty(_config.Format)) _config.Format = SkinElementCatalog.OsuFormat;
        SkinElementConfig.Save(skin, _config);

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 8);

        // 最顶上：皮肤文件夹格式 ComboBox
        var formatRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        formatRow.AddThemeConstantOverride("separation", 10);
        var formatLabel = Ui.MakeLabel(Ui.T("skin.elementFormat"), 15, Ui.Text);
        formatLabel.CustomMinimumSize = new Vector2(Ui.Px(150), 0);
        formatLabel.VerticalAlignment = VerticalAlignment.Center;
        formatRow.AddChild(formatLabel);

        _formatOption = Ui.MakeOption(15);
        var labels = new string[SkinElementCatalog.FormatIds.Length];
        for (int i = 0; i < labels.Length; i++)
            labels[i] = Ui.T(SkinElementCatalog.FormatDisplayKey(SkinElementCatalog.FormatIds[i]));
        Ui.FillOption(_formatOption, labels);
        int formatIndex = Array.IndexOf(SkinElementCatalog.FormatIds, _config.Format);
        _formatOption.Selected = formatIndex >= 0 ? formatIndex : 0;
        _formatOption.ItemSelected += index => OnFormatSelected((int)index);
        formatRow.AddChild(_formatOption);
        AddChild(formatRow);

        var formatNote = Ui.MakeLabel(Ui.T("skin.elementFormatNote"), 13, Ui.TextDim);
        formatNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(formatNote);

        AddChild(Ui.Spacer(8));
        _rowsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rowsBox.AddThemeConstantOverride("separation", 4);
        AddChild(_rowsBox);

        RebuildRows();
    }

    private void OnFormatSelected(int index)
    {
        if (index < 0 || index >= SkinElementCatalog.FormatIds.Length) return;
        _config.Format = SkinElementCatalog.FormatIds[index];
        foreach (var def in SkinElementCatalog.ForFormat(_config.Format))
        {
            if (!_config.Modes.ContainsKey(def.Id))
                _config.Modes[def.Id] = (int)(SkinElementCatalog.HasElement(_skin, def.Id)
                    ? SkinElementUse.Skin
                    : SkinElementUse.Off);
        }
        SkinElementConfig.Save(_skin, _config);
        RebuildRows();
        _onChanged?.Invoke();
    }

    private void RebuildRows()
    {
        foreach (var child in _rowsBox.GetChildren())
        {
            _rowsBox.RemoveChild(child);
            child.QueueFree();
        }

        if (_config.Format == SkinElementCatalog.MalodyFormat)
        {
            var msg = Ui.MakeLabel(Ui.T("skin.elementFormatMalody"), 14, Ui.TextDim);
            msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _rowsBox.AddChild(msg);
            return;
        }

        var elements = SkinElementCatalog.ForFormat(_config.Format);
        if (elements.Count == 0)
        {
            var msg = Ui.MakeLabel(Ui.T("skin.elementFormatUnknown"), 14, Ui.TextDim);
            msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _rowsBox.AddChild(msg);
            return;
        }

        string lastGroup = "";
        foreach (var def in elements)
        {
            if (def.Group != lastGroup)
            {
                lastGroup = def.Group;
                _rowsBox.AddChild(Ui.MakeSectionTitle(Ui.T(SkinElementCatalog.GroupDisplayKey(def.Group)), 15));
            }
            _rowsBox.AddChild(MakeRow(def));
        }
    }

    private Control MakeRow(SkinElementDefinition def)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        row.AddThemeConstantOverride("separation", 10);

        var name = Ui.MakeLabel(def.Id + "：", 15, Ui.Text);
        name.CustomMinimumSize = new Vector2(Ui.Px(190), 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(name);

        var option = Ui.MakeOption(14);
        bool has = SkinElementCatalog.HasElement(_skin, def.Id);
        Ui.FillOption(option,
            Ui.T(has ? "skin.element.skin" : "skin.element.missing"),
            Ui.T("skin.element.gameDefault"),
            Ui.T("skin.element.off"));
        option.Selected = (int)_config.GetUse(_skin, def.Id);
        option.ItemSelected += index =>
        {
            _config.SetUse(def.Id, (SkinElementUse)Math.Clamp((int)index, 0, 2));
            SkinElementConfig.Save(_skin, _config);
            _onChanged?.Invoke();
        };
        row.AddChild(option);
        return row;
    }
}
