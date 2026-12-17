using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>简单的同列重叠查询（语义同 Ez2Lazer ManiaObjectColumnIndex.Overlaps）。</summary>
internal sealed class SimpleColumnIndex
{
    private readonly List<ChartNote>[] _columns;

    public SimpleColumnIndex(int columnCount)
    {
        _columns = new List<ChartNote>[Math.Max(1, columnCount)];
        for (int i = 0; i < _columns.Length; i++) _columns[i] = new List<ChartNote>();
    }

    public void Clear()
    {
        foreach (var col in _columns) col.Clear();
    }

    public void Add(ChartNote note)
    {
        if (note.Column < 0 || note.Column >= _columns.Length) return;
        _columns[note.Column].Add(note);
    }

    public bool Overlaps(int column, double startTime)
    {
        if (column < 0 || column >= _columns.Length) return false;
        foreach (var n in _columns[column])
        {
            if (n.Time == startTime) return true;
            if (ModNoteUtil.IsHold(n) && startTime >= n.Time && startTime <= n.EndTime) return true;
        }
        return false;
    }
}

/// <summary>Nk → Mk 转谱（移植自 ManiaModNtoM，算法保持一致）。</summary>
public sealed class NtoMMod : ModDef
{
    public override string Id => "ntom";
    public override string NameKey => "mods.ntom";
    public override string DescKey => "mods.ntomNote";
    public override ModCategory Category => ModCategory.Convert;
    public override int Order => -10;
    public override string[] Incompatible => new[] { "ntom", "ntom_another", "double_play", "reorder", "extend_keys" };

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("key", "mods.ntom.key", 2, 10, 8),
        ModOption.Int("probability", "mods.ntom.probability", 0, 100, 70, 5),
        ModOption.Text("seed", "mods.seed"),
    };

    public override int OutputKeyCount(int currentKeys, GameMods mods)
    {
        int key = mods.GetInt(Id, "key", 8);
        return currentKeys is > 0 and <= 9 && key > currentKeys ? key : currentKeys;
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        var rng = ctx.Rng;
        int keys = ctx.KeyCount;
        int target = ctx.Int("key", 8);
        int probability = ctx.Int("probability", 70);

        if (keys <= 0 || keys > 9 || target <= keys) return notes;

        var newColumnObjects = new List<ChartNote>();
        var columnIndex = new SimpleColumnIndex(target);
        var fixedColumnObjects = new List<ChartNote>();

        var locations = new List<ChartNote>(notes);
        SortLocations(locations);

        int keyValue = keys + 1;
        bool firstKeyFlag = true;
        int emptyColumn = rng.Next(-1, 1 + keyValue - 2);

        while (keyValue <= target)
        {
            var confirmNull = new bool[target + 1];
            var nullColumnList = new List<int>();

            if (firstKeyFlag)
            {
                foreach (var group in notes.GroupBy(n => n.Column))
                {
                    if (group.Key >= 0 && group.Key < confirmNull.Length) confirmNull[group.Key] = true;
                }
                for (int i = 0; i < target; i++)
                    if (!confirmNull[i]) nullColumnList.Add(i);
                firstKeyFlag = false;
            }

            int atLeast = 5;
            double changeTime = 0;
            bool plus = true, minus = false, next = false;

            for (int i = 0; i < locations.Count; i++)
            {
                bool isLn = ModNoteUtil.IsHold(locations[i]);
                int columnNum = locations[i].Column;
                int minusColumn = nullColumnList.Count(nul => columnNum > nul);
                columnNum -= minusColumn;

                atLeast--;
                bool error = changeTime != locations[i].Time;

                if (keys < 4)
                {
                    columnNum = rng.Next(keyValue);
                }
                else
                {
                    if (error && rng.Next(100) < probability && atLeast < 0)
                    {
                        changeTime = locations[i].Time;
                        atLeast = keys - 2;
                        next = true;
                    }

                    if (next && plus)
                    {
                        next = false;
                        emptyColumn++;
                        if (emptyColumn > keyValue - 2)
                        {
                            plus = !plus;
                            minus = !minus;
                            emptyColumn = keyValue - 2;
                        }
                    }
                    else if (next && minus)
                    {
                        next = false;
                        emptyColumn--;
                        if (emptyColumn < -1)
                        {
                            plus = !plus;
                            minus = !minus;
                            emptyColumn = -1;
                        }
                    }

                    if (columnNum > emptyColumn) columnNum++;
                }

                if (columnIndex.Overlaps(columnNum, locations[i].Time))
                {
                    for (int k = 0; k < keyValue; k++)
                    {
                        if (!columnIndex.Overlaps(columnNum - k, locations[i].Time) && columnNum - k >= 0)
                            columnNum -= k;
                        else if (!columnIndex.Overlaps(columnNum + k, locations[i].Time) && columnNum + k <= keyValue - 1)
                            columnNum += k;
                    }
                }

                var note = isLn
                    ? ModNoteUtil.Hold(locations[i].Time, locations[i].EndTime, Math.Clamp(columnNum, 0, target - 1))
                    : ModNoteUtil.Tap(locations[i].Time, Math.Clamp(columnNum, 0, target - 1));

                newColumnObjects.Add(note);
                columnIndex.Add(note);
            }

            for (int i = 0; i < newColumnObjects.Count; i++)
            {
                if (newColumnObjects[i].Column < 0 || newColumnObjects[i].Column > target - 1)
                {
                    var n = newColumnObjects[i];
                    newColumnObjects[i] = new ChartNote
                    {
                        Time = n.Time, EndTime = n.EndTime, Kind = n.Kind,
                        Column = rng.Next(Math.Max(1, target - 1)), HitSound = n.HitSound,
                    };
                }
            }

            var cleaned = ManiaNoteCleanup.Cleanup(newColumnObjects);
            fixedColumnObjects = cleaned;

            if (keyValue < target)
            {
                keys++;
                keyValue = keys + 1;
                locations = new List<ChartNote>(fixedColumnObjects);
                SortLocations(locations);
                emptyColumn = -1;
                fixedColumnObjects.Clear();
                newColumnObjects.Clear();
                columnIndex = new SimpleColumnIndex(target);
            }
            else break;
        }

        return ModNoteUtil.Sorted(fixedColumnObjects);
    }

    private static void SortLocations(List<ChartNote> locations)
        => locations.Sort((a, b) =>
        {
            int t = a.Time.CompareTo(b.Time);
            if (t != 0) return t;
            int c = a.Column.CompareTo(b.Column);
            if (c != 0) return c;
            // 与原实现一致：同一 (时间, 列) 时 Note 在 HoldNote 之前
            return (ModNoteUtil.IsHold(a) ? 1 : 0).CompareTo(ModNoteUtil.IsHold(b) ? 1 : 0);
        });

    public override string Label(GameMods mods) => "NTM";
}

/// <summary>Nk → Mk 转谱 Another（移植自 ManiaModNtoMAnother，算法保持一致）。</summary>
public sealed class NtoMAnotherMod : ModDef
{
    public override string Id => "ntom_another";
    public override string NameKey => "mods.ntomAnother";
    public override string DescKey => "mods.ntomAnotherNote";
    public override ModCategory Category => ModCategory.Convert;
    public override int Order => -10;
    public override string[] Incompatible => new[] { "ntom", "ntom_another", "double_play", "reorder", "extend_keys" };

    private const double Interval = 50;
    private const double LnInterval = 10;
    private const double Error = 1.5;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("key", "mods.ntoma.key", 2, 10, 8),
        ModOption.Int("blank", "mods.ntoma.blank", 0, 10, 0),
        ModOption.Int("gap", "mods.ntoma.gap", 0, 20, 10),
        ModOption.Toggle("clean", "mods.ntoma.clean", true),
        ModOption.Int("cleanDivide", "mods.ntoma.cleanDivide", 0, 16, 4),
        ModOption.Toggle("adjust4Jack", "mods.ntoma.adjust4Jack"),
        ModOption.Toggle("adjust4Speed", "mods.ntoma.adjust4Speed"),
        ModOption.Text("seed", "mods.seed"),
    };

    public override int OutputKeyCount(int currentKeys, GameMods mods)
    {
        int key = mods.GetInt(Id, "key", 8);
        return currentKeys is > 0 and <= 9 && key > currentKeys ? key : currentKeys;
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        var rng = ctx.Rng;
        int keys = ctx.KeyCount;
        int target = ctx.Int("key", 8);
        if (keys <= 0 || keys > 9 || target <= keys) return notes;

        int blank = Math.Min(ctx.Int("blank", 0), target - keys);
        var locations = new List<ChartNote>(notes);
        locations.Sort((a, b) =>
        {
            int t = a.Time.CompareTo(b.Time);
            return t != 0 ? t : a.Column.CompareTo(b.Column);
        });
        if (locations.Count == 0) return notes;

        var confirmNull = new bool[target + 1];
        var nullColumns = new List<int>();
        foreach (var group in notes.GroupBy(n => n.Column))
        {
            if (group.Key < 0 || group.Key > target) continue;
            confirmNull[group.Key] = true;
        }
        for (int i = 0; i < target; i++)
            if (!confirmNull[i]) nullColumns.Add(i);

        for (int i = 0; i < locations.Count; i++)
        {
            int minus = nullColumns.Count(nul => locations[i].Column > nul);
            var n = locations[i];
            n.Column -= minus;
            locations[i] = n;
        }

        var area = new List<ChartNote>();
        var checkList = new List<ChartNote>();
        var newObjects = new List<ChartNote>();
        double areaGap = ctx.Int("gap", 10) == 0
            ? double.MaxValue
            : 29998.8584 * Math.Pow(Math.E, -0.3176 * ctx.Int("gap", 10)) + 347.7248;

        double sumTime = 0, lastTime = 0;
        int index = 0;
        while (index < locations.Count)
        {
            double timingPoint = locations[index].Time;
            int runEnd = index + 1;
            while (runEnd < locations.Count && locations[runEnd].Time.Equals(timingPoint)) runEnd++;
            for (int j = index; j < runEnd; j++) area.Add(locations[j]);

            sumTime += timingPoint - lastTime;
            lastTime = timingPoint;
            index = runEnd;

            if (sumTime >= areaGap)
            {
                sumTime = 0;
                var (processed, newCheck) = ProcessArea(ctx, area, keys, target, blank, CleanDivide(ctx), checkList);
                newObjects.AddRange(processed);
                area.Clear();
                checkList = newCheck;
            }
        }

        if (area.Count > 0)
        {
            var (processed, _) = ProcessArea(ctx, area, keys, target, blank, CleanDivide(ctx), checkList);
            newObjects.AddRange(processed);
        }

        newObjects = newObjects.OrderBy(n => n.Time).ToList();

        // 清理阶段（与原实现一致）
        var cleanObjects = new List<ChartNote>();
        foreach (var column in newObjects.GroupBy(n => n.Column))
        {
            var cleanLocations = column.OrderBy(n => n.Time).ToList();
            if (cleanLocations.Count == 0) continue;

            double lastStart = cleanLocations[0].Time;
            double lastEnd = ModNoteUtil.EndTime(cleanLocations[0]);

            for (int i = 1; i < cleanLocations.Count; i++)
            {
                if (cleanLocations[i].Time >= lastStart && cleanLocations[i].Time <= lastEnd) continue;
                if (Math.Abs(cleanLocations[i].Time - lastStart) <= Interval)
                {
                    lastStart = cleanLocations[i].Time; lastEnd = ModNoteUtil.EndTime(cleanLocations[i]); continue;
                }
                if (Math.Abs(cleanLocations[i].Time - lastEnd) <= LnInterval)
                {
                    lastStart = cleanLocations[i].Time; lastEnd = ModNoteUtil.EndTime(cleanLocations[i]); continue;
                }

                ModNoteUtil.Add(cleanObjects, lastStart, lastEnd, column.Key);
                lastStart = cleanLocations[i].Time;
                lastEnd = ModNoteUtil.EndTime(cleanLocations[i]);
            }
            ModNoteUtil.Add(cleanObjects, lastStart, lastEnd, column.Key);
        }

        var final = ctx.Bool("clean", true) ? cleanObjects : newObjects;
        return final.OrderBy(n => n.Time).ToList().ToArray();
    }

    private int CleanDivide(ModContext ctx)
    {
        int d = ctx.Int("cleanDivide", 4);
        if (ctx.Bool("adjust4Jack")) d *= 2;
        if (ctx.Bool("adjust4Speed")) d /= 2;
        return d;
    }

    // 该方法完整实现见下方 ApplyNotesRewrite —— 为保持可读性保留独立方法
    private (List<ChartNote> result, List<ChartNote> checkList) ProcessArea(ModContext ctx, List<ChartNote> hitObjects,
        int fromKeys, int toKeys, int blankNum, int clean, List<ChartNote> checkList)
    {
        var rng = ctx.Rng;
        var newObjects = new List<ChartNote>();
        var copyColumn = new List<(int column, bool isBlank)>();
        var insertColumn = new List<int>();
        var checkColumn = new List<ChartNote>();
        bool isFirst = true;

        // 每个新增的非空列尽量来自不同的原列；1K 这类 fromKeys 很小的谱面
        // 没有足够的唯一原列可分配，剩余列改为复用原列，避免 num 永远减不到 0。
        var copyCandidates = new List<int>(fromKeys);
        for (int i = 0; i < fromKeys; i++) copyCandidates.Add(i);

        int num = toKeys - fromKeys - blankNum;
        while (num > 0)
        {
            int copy;
            if (copyCandidates.Count > 0)
            {
                int pick = rng.Next(copyCandidates.Count);
                copy = copyCandidates[pick];
                copyCandidates.RemoveAt(pick);
            }
            else
            {
                copy = rng.Next(fromKeys);
            }

            copyColumn.Add((copy, false));
            num--;
        }
        num = blankNum;
        while (num > 0) { copyColumn.Add((-1, true)); num--; }
        num = toKeys - fromKeys;
        while (num > 0)
        {
            int insert = rng.Next(toKeys);
            if (!insertColumn.Contains(insert)) { insertColumn.Add(insert); num--; }
        }
        insertColumn = insertColumn.OrderBy(c => c).ToList();

        foreach (var group in hitObjects.GroupBy(n => n.Time).OrderBy(g => g.Key))
        {
            var locations = group.OrderBy(n => n.Column).Select(n => new ChartNote { Time = n.Time, EndTime = n.EndTime, Kind = n.Kind, Column = n.Column, HitSound = n.HitSound }).ToList();
            var temp = new List<ChartNote>();
            int length = copyColumn.Count;

            for (int i = 0; i < locations.Count; i++)
            {
                int column = locations[i].Column;
                for (int j = 0; j < length; j++)
                {
                    if (column == copyColumn[j].column && !copyColumn[j].isBlank)
                    {
                        int clamped = Math.Clamp(insertColumn[j], 0, toKeys - 1);
                        ModNoteUtil.Add(temp, locations[i].Time, ModNoteUtil.EndTime(locations[i]), clamped);
                    }
                    if (locations[i].Column >= insertColumn[j]) locations[i] = Shift(locations[i], +1);
                }
                int finalColumn = Math.Clamp(locations[i].Column, 0, toKeys - 1);
                ModNoteUtil.Add(temp, locations[i].Time, ModNoteUtil.EndTime(locations[i]), finalColumn);
            }

            if (isFirst && checkList.Count > 0 && clean > 0)
            {
                var checkC = checkList.Select(h => h.Column).ToList();
                var checkS = checkList.Select(h => h.Time).ToList();
                for (int i = 0; i < temp.Count; i++)
                {
                    if (checkC.Contains(temp[i].Column))
                    {
                        double beatLength = ctx.BeatLengthAt(temp[i].Time);
                        double timeDivide = beatLength / clean;
                        int idx = checkC.IndexOf(temp[i].Column);
                        if (temp[i].Time - checkS[idx] < timeDivide + Error) { temp.RemoveAt(i); i--; }
                    }
                }
                isFirst = false;
            }

            checkColumn = new List<ChartNote>(temp);
            newObjects.AddRange(temp);
        }

        return (newObjects, checkColumn);
    }

    private static ChartNote Shift(ChartNote n, int delta) => new()
    {
        Time = n.Time, EndTime = n.EndTime, Kind = n.Kind, Column = n.Column + delta, HitSound = n.HitSound,
    };

    public override string Label(GameMods mods) => "NTMA";
}
