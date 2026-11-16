using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// ManiaNoteCleanupTool 的移植版（固定使用其默认参数：重叠单点必删、
/// LN 体内单点截断并延续、16ms 过密删偶数项、LN 过密开缝）。
/// 供 NtoM 转谱使用。
/// </summary>
public static class ManiaNoteCleanup
{
    private const double GapMs = 16;
    private const double Error = 2;

    public static List<ChartNote> Cleanup(IEnumerable<ChartNote> objects)
    {
        var source = objects.ToList();
        if (source.Count == 0) return source;

        int columnCount = Math.Max(1, ModNoteUtil.MaxColumn(source) + 1);

        var resolved = new List<ChartNote>(source.Count);
        foreach (var group in source.GroupBy(n => n.Column).OrderBy(g => g.Key))
            resolved.AddRange(ResolveColumn(group.OrderBy(n => n.Time).ToList()));

        var thinned = new List<ChartNote>(resolved.Count);
        foreach (var group in resolved.GroupBy(n => n.Column).OrderBy(g => g.Key))
            thinned.AddRange(ThinColumn(group.OrderBy(n => n.Time).ToList()));

        var opened = new List<ChartNote>(thinned.Count);
        foreach (var group in thinned.GroupBy(n => n.Column).OrderBy(g => g.Key))
            opened.AddRange(OpenColumn(group.OrderBy(n => n.Time).ToList()));

        return opened.OrderBy(n => n.Time).ThenBy(n => n.Column).ToList();
    }

    private static List<ChartNote> ResolveColumn(List<ChartNote> column)
    {
        var kept = new List<ChartNote>(column.Count);

        for (int index = 0; index < column.Count; index++)
        {
            var incoming = column[index];

            if (kept.Count > 0 && !ModNoteUtil.IsHold(incoming) && incoming.Time == kept[^1].Time)
                continue; // 重叠单点：保留先到的（Older）

            if (kept.Count > 0 && !ModNoteUtil.IsHold(kept[^1]) && ModNoteUtil.IsHold(incoming)
                && incoming.Time == kept[^1].Time)
            {
                kept.RemoveAt(kept.Count - 1);
            }

            if (kept.Count > 0 && ModNoteUtil.IsHold(kept[^1]) && !ModNoteUtil.IsHold(incoming)
                && incoming.Time > kept[^1].Time && incoming.Time < ModNoteUtil.EndTime(kept[^1]))
            {
                // LN 体内单点：截断 LN，并在剩余足够时把单点延续成 LN
                var hold = kept[^1];
                double originalEnd = hold.EndTime;
                double newEnd = incoming.Time - GapMs;

                if (newEnd - hold.Time < GapMs) kept[^1] = ModNoteUtil.Tap(hold.Time, hold.Column);
                else if (newEnd < hold.EndTime) kept[^1] = ModNoteUtil.Hold(hold.Time, newEnd, hold.Column);

                if (originalEnd - incoming.Time >= GapMs)
                    incoming = ModNoteUtil.Hold(incoming.Time, originalEnd, incoming.Column);
            }
            else if (kept.Count > 0 && ModNoteUtil.IsHold(kept[^1]) && ModNoteUtil.IsHold(incoming))
            {
                var prev = kept[^1];
                if (incoming.Time == prev.Time)
                {
                    if (ModNoteUtil.EndTime(incoming) > ModNoteUtil.EndTime(prev)) kept[^1] = incoming;
                    continue;
                }
                if (incoming.Time < ModNoteUtil.EndTime(prev))
                {
                    double newEnd = incoming.Time - GapMs;
                    if (newEnd - prev.Time < GapMs) kept[^1] = ModNoteUtil.Tap(prev.Time, prev.Column);
                    else kept[^1] = ModNoteUtil.Hold(prev.Time, newEnd, prev.Column);
                }
            }

            kept.Add(incoming);
        }

        return kept;
    }

    private static List<ChartNote> ThinColumn(List<ChartNote> notes)
    {
        var result = new List<ChartNote>(notes.Count);
        int i = 0;

        while (i < notes.Count)
        {
            if (i == notes.Count - 1 || GapBetween(notes[i], notes[i + 1]) >= GapMs || InvolvesHold(notes[i], notes[i + 1]))
            {
                result.Add(notes[i]);
                i++;
                continue;
            }

            int j = i + 1;
            while (j < notes.Count && GapBetween(notes[j - 1], notes[j]) < GapMs && !InvolvesHold(notes[j - 1], notes[j]))
                j++;

            bool stoppedBeforeHold = j < notes.Count && InvolvesHold(notes[j - 1], notes[j]);

            if (stoppedBeforeHold)
            {
                int lastTap = j - 1;
                for (int k = i; k <= lastTap; k++)
                {
                    bool terminator = k == lastTap;
                    bool dropEven = !terminator && (k - i) % 2 == 1;
                    if (!dropEven) result.Add(notes[k]);
                }
                i = j;
                continue;
            }

            int term = j < notes.Count ? j : notes.Count - 1;
            for (int k = i; k <= term; k++)
            {
                bool isTerm = k == term;
                bool dropEven = !isTerm && (k - i) % 2 == 1;
                if (!dropEven) result.Add(notes[k]);
            }
            i = term + 1;
        }

        return result;
    }

    private static List<ChartNote> OpenColumn(List<ChartNote> notes)
    {
        var result = new List<ChartNote>(notes.Count);

        for (int i = 0; i < notes.Count; i++)
        {
            if (i == notes.Count - 1) { result.Add(notes[i]); break; }

            var prev = notes[i];
            var next = notes[i + 1];
            double required = GapMs;

            if (GapBetween(prev, next) >= required || !InvolvesHold(prev, next))
            {
                result.Add(prev);
                continue;
            }

            if (ModNoteUtil.IsHold(prev))
            {
                double newEnd = next.Time - required;
                if (newEnd - prev.Time < required) result.Add(ModNoteUtil.Tap(prev.Time, prev.Column));
                else result.Add(ModNoteUtil.Hold(prev.Time, newEnd, prev.Column));
                continue;
            }

            result.Add(prev);
            double end = ModNoteUtil.EndTime(next);
            double newStart = ModNoteUtil.EndTime(prev) + required;

            if (end - newStart < required)
                notes[i + 1] = ModNoteUtil.Tap(next.Time, next.Column);
            else
                notes[i + 1] = ModNoteUtil.Hold(newStart, end, next.Column);
        }

        return result;
    }

    private static double GapBetween(ChartNote prev, ChartNote next)
        => next.Time - ModNoteUtil.EndTime(prev);

    private static bool InvolvesHold(ChartNote a, ChartNote b)
        => ModNoteUtil.IsHold(a) || ModNoteUtil.IsHold(b);
}
