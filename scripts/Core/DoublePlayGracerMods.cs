using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// Double Play：4K 支持 8 种双打样式（移植自 ManiaModDoublePlay）；
/// 另外支持 1~5K 直接复制成 2/4/6/8/10K（每列复制到左右两半）。
/// </summary>
public sealed class DoublePlayMod : ModDef
{
    public override string Id => "double_play";
    public override string NameKey => "mods.doublePlay";
    public override string DescKey => "mods.doublePlayNote";
    public override ModCategory Category => ModCategory.Convert;
    public override int Order => -20;
    public override string[] Incompatible => new[] { "ntom", "ntom_another", "double_play", "reorder", "extend_keys" };

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("style", "mods.doublePlay.style", 1, 8, 1),
    };

    public override int OutputKeyCount(int currentKeys, GameMods mods)
        => currentKeys is >= 1 and <= 5 ? currentKeys * 2 : currentKeys;

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        int keys = ctx.KeyCount;
        int style = ctx.Int("style", 1);
        if (keys < 1 || keys > 5) return notes;

        var result = new List<ChartNote>();
        var sorted = notes.OrderBy(n => n.Time).ThenBy(n => n.Column).ToList();

        if (keys != 4)
        {
            // 1/2/3/5K：每列复制到 c 与 c+keys
            foreach (var n in sorted)
            {
                ModNoteUtil.Add(result, n.Time, ModNoteUtil.EndTime(n), n.Column);
                ModNoteUtil.Add(result, n.Time, ModNoteUtil.EndTime(n), n.Column + keys);
            }
            return ModNoteUtil.Sorted(result);
        }

        foreach (var n in sorted)
        {
            bool isLn = ModNoteUtil.IsHold(n);
            int columnIndex = n.Column * 2 + 1; // 原实现假设 4K 位于 8K 中间列 1,3,5,7

            switch (columnIndex)
            {
                case 1: columnIndex = 0; break;
                case 3: columnIndex = 1; break;
                case 5:
                    columnIndex = 2;
                    if (style is >= 5 and <= 8) columnIndex = 4;
                    break;
                case 7:
                    columnIndex = 3;
                    if (style is >= 5 and <= 8) columnIndex = 5;
                    break;
            }

            if (isLn)
            {
                double end = n.EndTime;
                switch (style)
                {
                    case 1:
                        Add(result, n, columnIndex, end);
                        Add(result, n, 4 + columnIndex, end);
                        break;
                    case 2:
                        Add(result, n, 3 - columnIndex, end);
                        Add(result, n, 7 - columnIndex, end);
                        break;
                    case 3:
                        Add(result, n, columnIndex, end);
                        Add(result, n, 7 - columnIndex, end);
                        break;
                    case 4:
                        Add(result, n, 3 - columnIndex, end);
                        Add(result, n, 4 + columnIndex, end);
                        break;
                    case 5:
                        Add(result, n, columnIndex, end);
                        Add(result, n, 2 + columnIndex, end);
                        break;
                    case 6:
                        if (columnIndex <= 1) columnIndex = 3 - columnIndex;
                        if (columnIndex >= 4) columnIndex = 7 - columnIndex + 4;
                        Add(result, n, columnIndex, end);
                        Add(result, n, columnIndex - 2, end);
                        break;
                    case 7:
                    case 8:
                        if (style == 8)
                        {
                            if (columnIndex == 0 || columnIndex == 4) columnIndex++;
                            else if (columnIndex == 1 || columnIndex == 5) columnIndex--;
                        }
                        if (columnIndex < 4)
                        {
                            Add(result, n, columnIndex, end);
                            Add(result, n, 3 - columnIndex, end);
                        }
                        if (columnIndex > 3)
                        {
                            Add(result, n, columnIndex, end);
                            Add(result, n, 7 - (columnIndex - 4), end);
                        }
                        break;
                }
            }
            else
            {
                switch (style)
                {
                    case 1:
                        Add(result, n, columnIndex, n.Time);
                        Add(result, n, columnIndex + 4, n.Time);
                        break;
                    case 2:
                        Add(result, n, 3 - columnIndex, n.Time);
                        Add(result, n, 7 - columnIndex, n.Time);
                        break;
                    case 3:
                        Add(result, n, columnIndex, n.Time);
                        Add(result, n, 7 - columnIndex, n.Time);
                        break;
                    case 4:
                        Add(result, n, 3 - columnIndex, n.Time);
                        Add(result, n, 4 + columnIndex, n.Time);
                        break;
                    case 5:
                        Add(result, n, columnIndex, n.Time);
                        Add(result, n, 2 + columnIndex, n.Time);
                        break;
                    case 6:
                        if (columnIndex <= 1) columnIndex = 3 - columnIndex;
                        if (columnIndex >= 4) columnIndex = 7 - columnIndex + 4;
                        Add(result, n, columnIndex, n.Time);
                        Add(result, n, columnIndex - 2, n.Time);
                        break;
                    case 7:
                    case 8:
                        if (style == 8)
                        {
                            if (columnIndex == 0 || columnIndex == 4) columnIndex++;
                            else if (columnIndex == 1 || columnIndex == 5) columnIndex--;
                        }
                        if (columnIndex < 4)
                        {
                            Add(result, n, columnIndex, n.Time);
                            Add(result, n, 3 - columnIndex, n.Time);
                        }
                        if (columnIndex > 3)
                        {
                            Add(result, n, columnIndex, n.Time);
                            Add(result, n, 7 - (columnIndex - 4), n.Time);
                        }
                        break;
                }
            }
        }

        return ModNoteUtil.Sorted(result);
    }

    private static void Add(List<ChartNote> list, ChartNote src, int column, double endTime)
        => ModNoteUtil.Add(list, src.Time, endTime, Math.Clamp(column, 0, 7));

    public override string Label(GameMods mods) => "DP";
}

/// <summary>Gracer（移植自 ManiaModGracer）：给音符加入随机偏差并避免过密。</summary>
public sealed class GracerMod : ModDef
{
    public override string Id => "gracer";
    public override string NameKey => "mods.gracer";
    public override string DescKey => "mods.gracerNote";
    public override ModCategory Category => ModCategory.Convert;

    private const double MinInterval = 10;
    private const double PlusInterval = 2.2;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("bias", "mods.gracer.bias", 1, 50, 16),
        ModOption.Float("interval", "mods.gracer.interval", 1, 50, 20, 1),
        ModOption.Int("probability", "mods.gracer.probability", 0, 100, 100, 5),
        ModOption.Text("seed", "mods.seed"),
    };

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        var rng = ctx.Rng;
        int bias = ctx.Int("bias", 16);
        double interval = ctx.Float("interval", 20);
        int probability = ctx.Int("probability", 100);

        var result = new List<ChartNote>();

        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var locs = column.OrderBy(n => n.Time).ToList();
            bool hasLast = false;
            double lastStart = 0, lastEnd = 0;
            bool lastIsLn = false;

            foreach (var note in locs)
            {
                bool isLn = ModNoteUtil.IsHold(note);
                double startTime = note.Time + rng.Next(-bias, bias) + rng.NextDouble();
                double endTime = ModNoteUtil.EndTime(note) + rng.Next(-bias, bias) + rng.NextDouble();

                if (hasLast)
                {
                    if (lastIsLn)
                    {
                        while (startTime >= lastStart && startTime <= lastEnd + interval) startTime += PlusInterval;
                        while (endTime <= startTime) endTime += PlusInterval;
                    }
                    else
                    {
                        while (startTime <= lastStart + interval) startTime += PlusInterval;
                        while (endTime <= startTime) endTime += PlusInterval;
                    }
                }

                if (rng.Next(100) < probability)
                {
                    ModNoteUtil.Add(result, startTime, isLn ? endTime : startTime, note.Column);
                }
                else
                {
                    ModNoteUtil.Add(result, note.Time, ModNoteUtil.EndTime(note), note.Column);
                }

                lastStart = startTime;
                lastEnd = endTime;
                lastIsLn = isLn;
                hasLast = true;
            }
        }

        return ModNoteUtil.Sorted(result);
    }

    public override string Label(GameMods mods) => "GR";
}
