using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 谱面技巧分析：左右两个 6 轴雷达（RC / LN）+ 下方综合评分与技巧标签。
/// 布局参考 Ez2Lazer 的“Skill Dual”雷达分析面板。
/// </summary>
public sealed partial class ChartAnalysisScreen : Screen
{
    private ChartInfo _chart = null!;
    private GameMods _mods = new();
    private ChartSkillset.Result _result = null!;

    public void Setup(ChartInfo chart, GameMods mods)
    {
        _chart = chart;
        _mods = mods ?? new GameMods();
    }

    protected override void Build()
    {
        _result = ChartSkillset.Compute(_chart, _mods);

        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("analysis.title"), () => Game.Instance?.GoBack(), out var trailing, Ui.T("select.title"));
        column.AddChild(header);

        trailing.AddChild(Ui.MakeChip(_chart.DiffTag, Ui.Accent, 14));
        var hstar = ChartDifficulty.For(_chart, _mods);
        StarChips.AddTo(trailing, hstar, 14);
        if (Settings.ShowPp)
        {
            double pp = hstar.FullPp > 0
                ? hstar.FullPp
                : ManiaPerformance.Pp(hstar.Osu, hstar.NoteCount > 0 ? hstar.NoteCount : _chart.Notes.Length, 1.0);
            trailing.AddChild(Ui.MakeChip(ManiaPerformance.Format(pp), new Color("ffe066"), 14));
        }

        // 两个雷达
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 18);
        column.AddChild(body);

        body.AddChild(MakeRadarCard("analysis.rc", _result.Rc, ChartSkillset.RcAxisKeys, new Color("ff9f6b")));
        body.AddChild(MakeRadarCard("analysis.ln", _result.Ln, ChartSkillset.LnAxisKeys, new Color("6fb2ff")));

        // 评分与标签
        column.AddChild(MakeRatingPanel());

        var note = Ui.MakeLabel(Ui.T("analysis.note"), 13, TextDim, true);
        column.AddChild(note);
    }

    private PanelContainer MakeRadarCard(string titleKey, double[] values, string[] axisKeys, Color accent)
    {
        var card = Ui.MakeCard(new Color(0, 0, 0, 0), new Color(1, 1, 1, 0.08f), 16, 14);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        card.AddChild(box);

        box.AddChild(Ui.MakeSectionTitle(Ui.T(titleKey), 20));

        var radar = new RadarChart
        {
            Accent = accent,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 320),
        };

        var labels = new string[axisKeys.Length];
        for (int i = 0; i < axisKeys.Length; i++) labels[i] = Ui.T(axisKeys[i]);
        radar.SetData(labels, values, Math.Max(10.0, Settings.AnalysisRadarMax));
        box.AddChild(radar);

        return card;
    }

    private PanelContainer MakeRatingPanel()
    {
        var panel = Ui.MakePanel();
        var box = new HBoxContainer { CustomMinimumSize = new Vector2(0, 64) };
        box.AddThemeConstantOverride("separation", 24);
        panel.AddChild(box);

        // Rating 数值
        var ratingBox = new VBoxContainer();
        ratingBox.AddThemeConstantOverride("separation", 0);
        ratingBox.CustomMinimumSize = new Vector2(200, 0);
        box.AddChild(ratingBox);
        ratingBox.AddChild(Ui.MakeLabel(Ui.T("analysis.rating"), 15, TextDim));
        double rating = _result.Valid ? _result.Rating : 0;
        ratingBox.AddChild(Ui.MakeLabel(rating.ToString("0.00"), 40, Accent));

        // RC / LN 技巧标签
        box.AddChild(MakeTagColumn("analysis.rc", _result.Rc, ChartSkillset.RcAxisKeys, new Color("ff9f6b")));
        box.AddChild(MakeTagColumn("analysis.ln", _result.Ln, ChartSkillset.LnAxisKeys, new Color("6fb2ff")));

        box.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        // 辅助信息
        var info = new VBoxContainer();
        info.AddThemeConstantOverride("separation", 2);
        info.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        box.AddChild(info);
        info.AddChild(Ui.MakeLabel(Ui.T("analysis.info", _result.Keys, _result.Nps, _result.NoteCount), 13, TextDim));

        return panel;
    }

    private static VBoxContainer MakeTagColumn(string titleKey, double[] values, string[] axisKeys, Color color)
    {
        var col = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        col.AddThemeConstantOverride("separation", 4);
        col.AddChild(Ui.MakeLabel(Ui.T(titleKey), 14, color));

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        if (values.Length >= 6)
        {
            var (a, b) = ChartSkillset.TopTwo(values, axisKeys);
            row.AddChild(Ui.MakeChip(Ui.T(a), color, 13));
            row.AddChild(Ui.MakeChip(Ui.T(b), color, 13));
        }
        col.AddChild(row);
        return col;
    }
}
