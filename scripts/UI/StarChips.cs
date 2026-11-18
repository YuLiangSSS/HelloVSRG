using Godot;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 双难度星级的彩色胶囊：☀️ Sunny 用暖金，🌙 osu 用冷蓝，方便一眼区分两套算法。
/// 放在非 ItemList 的区域（结算 / 统计 / 预览 / 选歌标题栏）。
/// </summary>
public static class StarChips
{
    public static readonly Color SunnyColor = new("ffcf5c");
    public static readonly Color OsuColor = new("9db4ff");

    /// <summary>把两个算法的星级胶囊追加到 parent。</summary>
    public static void AddTo(Container parent, ChartStar star, int fontSize = 13)
    {
        if (star == null) return;

        if (star.HasSunny && Settings.ShowSunnyStar)
            parent.AddChild(Ui.MakeChip($"{star.Sunny:0.00}☀️", SunnyColor, fontSize));

        if (Settings.ShowOsuStar)
            parent.AddChild(Ui.MakeChip($"{star.Osu:0.00}🌙", OsuColor, fontSize));
    }

    /// <summary>新建一个横排容器并填入星级胶囊。</summary>
    public static HBoxContainer Build(ChartStar star, int fontSize = 13)
    {
        var row = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        row.AddThemeConstantOverride("separation", 6);
        AddTo(row, star, fontSize);
        return row;
    }
}
