using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>移植 Mod 时复用的音符工具（不改变任何转换算法，只是语法层面的辅助）。</summary>
public static class ModNoteUtil
{
    public static bool IsHold(in ChartNote n) => n.Kind == NoteKind.Hold && n.EndTime > n.Time + 0.001;

    public static ChartNote Tap(double time, int column)
        => new() { Time = time, EndTime = time, Column = column, Kind = NoteKind.Tap };

    public static ChartNote Hold(double time, double endTime, int column)
        => new() { Time = time, EndTime = Math.Max(time, endTime), Column = column, Kind = NoteKind.Hold };

    public static double EndTime(in ChartNote n) => IsHold(n) ? n.EndTime : n.Time;

    public static void Add(List<ChartNote> list, double time, double endTime, int column)
    {
        if (endTime > time + 0.001) list.Add(Hold(time, endTime, column));
        else list.Add(Tap(time, column));
    }

    /// <summary>按 (Time, Column) 稳定排序（与 osu 的 OrderBy(startTime).ThenBy(column) 一致）。</summary>
    public static ChartNote[] Sorted(IEnumerable<ChartNote> notes)
        => notes.OrderBy(n => n.Time).ThenBy(n => n.Column).ToArray();

    /// <summary>按列分组，每组按时间升序。</summary>
    public static List<IGrouping<int, ChartNote>> ByColumn(IEnumerable<ChartNote> notes)
        => notes.GroupBy(n => n.Column).ToList();

    public static List<ChartNote> ColumnSorted(IGrouping<int, ChartNote> column)
        => column.OrderBy(n => n.Time).ToList();

    public static int MaxColumn(IEnumerable<ChartNote> notes)
    {
        int max = -1;
        foreach (var n in notes) if (n.Column > max) max = n.Column;
        return max;
    }
}
