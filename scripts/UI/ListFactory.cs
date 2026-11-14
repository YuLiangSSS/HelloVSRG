using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 给 ItemList 包一层容器：Godot 的 ItemList 项不受 panel 样式内边距影响，
/// 用外层 MarginContainer 提供稳定的内边距，并改用无内边距的 panel 样式。
/// </summary>
public static class ListFactory
{
    /// <summary>创建一个带内边距的列表；返回外层容器（列表本身通过 out 参数给出）。</summary>
    public static PanelContainer Wrap(ItemList list, int padding = Ui.PadList)
    {
        var panel = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        panel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color("10141b"), new Color(1, 1, 1, 0.07f), 1, 10, 0, 0));

        var margin = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        margin.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        margin.AddThemeConstantOverride("margin_left", padding);
        margin.AddThemeConstantOverride("margin_right", padding);
        margin.AddThemeConstantOverride("margin_top", padding - 4);
        margin.AddThemeConstantOverride("margin_bottom", padding - 4);

        panel.AddChild(margin);
        margin.AddChild(list);
        list.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return panel;
    }
}
