using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>一个评级档位：例如 SS / S / A / B / C / D。</summary>
public sealed class GradeRule
{
    /// <summary>显示名称（SS、S、A、D…）。</summary>
    public string Name = "";

    /// <summary>最低准确率（百分比，可低于 0；负权重判定可能产生负准确率），低于此值不进入该档。</summary>
    public double MinAccuracy;

    /// <summary>是否要求全连（例如 SS）。</summary>
    public bool RequiresFullCombo;

    /// <summary>徽章颜色。</summary>
    public string ColorHex = "#f2ede3";

    public Color Color => JudgeColorStyle.Solid(ColorHex).Primary;

    public GradeRule Clone() => new()
    {
        Name = Name,
        MinAccuracy = MinAccuracy,
        RequiresFullCombo = RequiresFullCombo,
        ColorHex = ColorHex,
    };
}

/// <summary>一套结算评级规则。按准确率从高到低匹配。</summary>
public sealed class GradeSet
{
    public List<GradeRule> Rules = new();

    public static GradeSet Default()
    {
        var set = new GradeSet();
        set.Rules.Add(new GradeRule { Name = "SS", MinAccuracy = 99.5, RequiresFullCombo = true, ColorHex = "#ffe066" });
        set.Rules.Add(new GradeRule { Name = "S", MinAccuracy = 95.0, ColorHex = "#ff5838" });
        set.Rules.Add(new GradeRule { Name = "A", MinAccuracy = 90.0, ColorHex = "#9dff9d" });
        set.Rules.Add(new GradeRule { Name = "B", MinAccuracy = 80.0, ColorHex = "#ffd166" });
        set.Rules.Add(new GradeRule { Name = "C", MinAccuracy = 70.0, ColorHex = "#ff9f6b" });
        set.Rules.Add(new GradeRule { Name = "D", MinAccuracy = 0.0, ColorHex = "#ff6b6b" });
        return set;
    }

    public GradeSet Clone() => new()
    {
        Rules = Rules.ConvertAll(r => r.Clone()),
    };

    /// <summary>按准确率（百分比）和是否全连匹配评级；没有命中时回退到最低档。</summary>
    public GradeRule Resolve(double accuracyPercent, bool fullCombo)
    {
        foreach (var rule in Rules)
        {
            if (accuracyPercent + 1e-9 >= rule.MinAccuracy
                && (!rule.RequiresFullCombo || fullCombo))
                return rule;
        }

        return Rules.Count > 0 ? Rules[^1] : new GradeRule { Name = "D", ColorHex = "#ff6b6b" };
    }

    /// <summary>按最低准确率从高到低排序；保证至少有一个档位。</summary>
    public void Normalize()
    {
        if (Rules.Count == 0) Rules.AddRange(Default().Rules);
        Rules.Sort((a, b) =>
        {
            int byAcc = b.MinAccuracy.CompareTo(a.MinAccuracy);
            return byAcc != 0 ? byAcc : string.CompareOrdinal(a.Name, b.Name);
        });
    }
}
