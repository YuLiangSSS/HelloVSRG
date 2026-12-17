using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// Extend Keys（移植自 Ez2Lazer 的 ManiaModExtendKeys）：
/// 在谱面中插入新列，并按「插入位置附近的原列密度」镜像生成音符。
///
/// 与原版的差别只有「插入位置」：原版只会在左右最外侧加列；
/// 这里支持四种布局：左右两侧 / 全部左侧 / 全部右侧 / 全部中间。
/// 插入位置不同 → 跟随的源列密度不同 → 生成出的 note 也不同。
/// </summary>
public sealed class ExtendKeysMod : ModDef
{
    private const double SuppressedNoteBonus = 0.5;

    public override string Id => "extend_keys";
    public override string NameKey => "mods.extendKeys";
    public override string DescKey => "mods.extendKeysNote";
    public override ModCategory Category => ModCategory.Convert;
    public override int Order => 100;
    public override string[] Incompatible => new[] { "extend_keys", "ntom", "ntom_another", "double_play", "reorder" };

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("targetKeys", "mods.extend.targetKeys", 2, 10, 8),
        ModOption.Choice("placement", "mods.extend.placement", "both",
            new ModOptionChoice("both", "mods.extend.placeBoth"),
            new ModOptionChoice("left", "mods.extend.placeLeft"),
            new ModOptionChoice("right", "mods.extend.placeRight"),
            new ModOptionChoice("middle", "mods.extend.placeMiddle")),
        ModOption.Float("maxJack", "mods.extend.maxJack", 0, 500, 200, 1),
        ModOption.Float("minGap", "mods.extend.minGap", 1, 500, 200.0 / 3.0, 1),
        ModOption.Text("seed", "mods.seed"),
    };

    public override int OutputKeyCount(int currentKeys, GameMods mods)
    {
        int target = mods.GetInt(Id, "targetKeys", 8);
        return currentKeys <= 0 || currentKeys >= target ? currentKeys : target;
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        int current = ctx.KeyCount;
        int target = ctx.Int("targetKeys", 8);
        int added = target - current;
        if (current <= 0 || added <= 0 || notes.Length == 0) return notes;

        var hitObjects = notes.ToList();
        var (matrix, timeAxis) = BuildMatrix(hitObjects, current);
        if (matrix.GetLength(0) == 0) return notes;

        var rowByTime = new Dictionary<int, int>(timeAxis.Count);
        for (int i = 0; i < timeAxis.Count; i++) rowByTime[timeAxis[i]] = i;

        double[] rowTimes = ResolveRowTimes(hitObjects, rowByTime, matrix.GetLength(0));
        var extension = new List<ChartNote>();

        var builder = new ColumnBuilder(matrix, hitObjects, rowTimes, extension,
            LnGaps.Resolve(hitObjects), ctx.Float("maxJack", 200), ctx.Float("minGap", 200.0 / 3.0), ctx.Rng);

        string placement = ctx.Text("placement", "both");
        var inserted = BuildInsertionPlan(current, added, placement, out int[] originalMap, out bool[] hasMap);
        _ = hasMap;

        foreach (var (targetCol, gap) in inserted)
        {
            var range = SourceRangeForGap(current, gap);
            var density = BuildDensity(matrix, hitObjects, range);
            var jack = BuildJackMap(matrix, rowTimes, range);
            builder.AppendColumn(targetCol, range, density, jack);
        }

        var result = new List<ChartNote>(hitObjects.Count + extension.Count);
        foreach (var note in hitObjects)
        {
            int col = note.Column;
            if (col >= 0 && col < originalMap.Length) col = originalMap[col];
            result.Add(new ChartNote { Time = note.Time, EndTime = note.EndTime, Column = col, Kind = note.Kind, HitSound = note.HitSound });
        }
        result.AddRange(extension);
        return ModNoteUtil.Sorted(result);
    }

    // ---------- 插入位置规划 ----------

    private static List<(int TargetCol, int Gap)> BuildInsertionPlan(int current, int added, string placement,
        out int[] originalMap, out bool[] hasMap)
    {
        var gaps = new List<int>(added);
        switch (placement)
        {
            case "left":
                for (int i = 0; i < added; i++) gaps.Add(0);
                break;
            case "right":
                for (int i = 0; i < added; i++) gaps.Add(current);
                break;
            case "middle":
                for (int i = 0; i < added; i++) gaps.Add(current / 2);
                break;
            default: // both
                int left = (added + 1) / 2;
                int right = added / 2;
                for (int i = 0; i < left; i++) gaps.Add(0);
                for (int i = 0; i < right; i++) gaps.Add(current);
                break;
        }

        var countByGap = new Dictionary<int, int>();
        foreach (int gap in gaps)
            countByGap[gap] = countByGap.TryGetValue(gap, out int c) ? c + 1 : 1;

        var inserted = new List<(int, int)>(added);
        originalMap = new int[current];
        hasMap = new bool[current];
        int cursor = 0;

        for (int gap = 0; gap <= current; gap++)
        {
            if (countByGap.TryGetValue(gap, out int count))
            {
                for (int i = 0; i < count; i++)
                    inserted.Add((cursor++, gap));
            }
            if (gap < current)
            {
                originalMap[gap] = cursor++;
                hasMap[gap] = true;
            }
        }

        return inserted;
    }

    /// <summary>某插入位置要跟随的源列范围：外侧用半边，中间用相邻两列。</summary>
    private static SideRange SourceRangeForGap(int current, int gap)
    {
        if (gap <= 0)
            return new SideRange(0, Math.Max(1, (current + 1) / 2));

        if (gap >= current)
        {
            int start = current / 2;
            return new SideRange(start, Math.Max(1, current - start));
        }

        int s = Math.Max(0, gap - 1);
        int len = Math.Min(2, current - s);
        return new SideRange(s, Math.Max(1, len));
    }

    // ---------- 矩阵 / 密度（对应 KrrN2NcConverter / ManiaModExtendKeys） ----------

    private const int Empty = -1;
    private const int HoldBody = -7;

    private static (int[,] matrix, List<int> timeAxis) BuildMatrix(List<ChartNote> notes, int cols)
    {
        var keys = new HashSet<int>();
        foreach (var n in notes)
        {
            keys.Add(ToTimeKey(n.Time));
            if (ModNoteUtil.IsHold(n)) keys.Add(ToTimeKey(n.EndTime));
        }

        var timeAxis = keys.OrderBy(x => x).ToList();
        var matrix = new int[timeAxis.Count, Math.Max(1, cols)];
        for (int r = 0; r < timeAxis.Count; r++)
            for (int c = 0; c < matrix.GetLength(1); c++)
                matrix[r, c] = Empty;

        var indexByKey = new Dictionary<int, int>(timeAxis.Count);
        for (int i = 0; i < timeAxis.Count; i++) indexByKey[timeAxis[i]] = i;

        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            int row = indexByKey[ToTimeKey(n.Time)];
            matrix[row, Math.Clamp(n.Column, 0, cols - 1)] = i;
        }

        foreach (var n in notes)
        {
            if (!ModNoteUtil.IsHold(n)) continue;
            int start = indexByKey[ToTimeKey(n.Time)];
            int end = indexByKey[ToTimeKey(n.EndTime)];
            int col = Math.Clamp(n.Column, 0, cols - 1);
            for (int r = start + 1; r <= end; r++)
                if (matrix[r, col] == Empty) matrix[r, col] = HoldBody;
        }

        return (matrix, timeAxis);
    }

    private static double[] ResolveRowTimes(List<ChartNote> notes, Dictionary<int, int> rowByTime, int rows)
    {
        var times = new double[rows];
        var assigned = new bool[rows];

        foreach (var n in notes)
        {
            if (!rowByTime.TryGetValue(ToTimeKey(n.Time), out int row) || assigned[row]) continue;
            times[row] = n.Time;
            assigned[row] = true;
        }

        foreach (var n in notes)
        {
            if (!ModNoteUtil.IsHold(n) || n.EndTime <= n.Time) continue;
            if (!rowByTime.TryGetValue(ToTimeKey(n.EndTime), out int row) || assigned[row]) continue;
            times[row] = n.EndTime;
            assigned[row] = true;
        }

        return times;
    }

    private static int ToTimeKey(double time) => (int)Math.Round(time);

    private static RowDensity BuildDensity(int[,] matrix, List<ChartNote> hitObjects, SideRange side)
    {
        int rows = matrix.GetLength(0);
        var density = new RowDensity(rows);

        for (int row = 0; row < rows; row++)
        {
            for (int column = side.Start; column < side.Start + side.Length && column < matrix.GetLength(1); column++)
            {
                int cell = matrix[row, column];
                if (cell < 0) continue;
                if (ModNoteUtil.IsHold(hitObjects[cell])) density.Head[row]++;
                else density.Note[row]++;
            }
        }

        for (int row = 0; row < rows; row++)
            density.Probability[row] = Math.Min(1, (density.Note[row] + density.Head[row]) / (double)Math.Max(1, side.Length));

        return density;
    }

    private static double[] BuildJackMap(int[,] matrix, double[] rowTimes, SideRange side)
    {
        int rows = matrix.GetLength(0);
        var jackMap = new double[rows];
        for (int i = 0; i < rows; i++) jackMap[i] = double.PositiveInfinity;

        var lastPress = new double[side.Length];
        for (int i = 0; i < lastPress.Length; i++) lastPress[i] = double.NegativeInfinity;

        for (int row = 0; row < rows; row++)
        {
            for (int i = 0; i < side.Length; i++)
            {
                int col = side.Start + i;
                if (col >= matrix.GetLength(1)) continue;
                if (matrix[row, col] < 0) continue;

                double gap = rowTimes[row] - lastPress[i];
                if (gap < jackMap[row]) jackMap[row] = gap;
                lastPress[i] = rowTimes[row];
            }
        }

        return jackMap;
    }

    private readonly struct SideRange
    {
        public readonly int Start;
        public readonly int Length;

        public SideRange(int start, int length)
        {
            Start = start;
            Length = length;
        }
    }

    private sealed class RowDensity
    {
        public readonly int[] Note;
        public readonly int[] Head;
        public readonly double[] Probability;

        public RowDensity(int rows)
        {
            Note = new int[rows];
            Head = new int[rows];
            Probability = new double[rows];
        }
    }

    private readonly struct LnGaps
    {
        public readonly double Min;
        public readonly double Median;
        public readonly bool Uniform;

        private LnGaps(double min, double median, bool uniform)
        {
            Min = min;
            Median = median;
            Uniform = uniform;
        }

        public static LnGaps Resolve(List<ChartNote> notes)
        {
            int columns = 0;
            foreach (var n in notes) columns = Math.Max(columns, n.Column + 1);
            if (columns == 0) return new LnGaps(0, 0, false);

            var starts = new List<double>[columns];
            var tails = new List<double>[columns];
            for (int i = 0; i < columns; i++) { starts[i] = new List<double>(); tails[i] = new List<double>(); }

            foreach (var n in notes)
            {
                if (n.Column < 0 || n.Column >= columns) continue;
                starts[n.Column].Add(n.Time);
                if (ModNoteUtil.IsHold(n) && n.EndTime > n.Time) tails[n.Column].Add(n.EndTime);
            }

            var gaps = new List<double>();
            for (int c = 0; c < columns; c++)
            {
                var cs = starts[c];
                var ct = tails[c];
                if (ct.Count == 0) continue;
                cs.Sort(); ct.Sort();

                int index = 0;
                foreach (double tail in ct)
                {
                    while (index < cs.Count && cs[index] < tail) index++;
                    if (index == cs.Count) break;
                    gaps.Add(cs[index] - tail);
                }
            }

            if (gaps.Count == 0) return new LnGaps(0, 0, false);
            gaps.Sort();
            double min = Percentile(gaps, 0.2);
            double max = Percentile(gaps, 0.8);
            return new LnGaps(min, Percentile(gaps, 0.5), max - min <= Math.Max(16, min * 0.25));
        }

        private static double Percentile(List<double> sorted, double q)
            => sorted[(int)Math.Round((sorted.Count - 1) * q)];
    }

    private sealed class ColumnBuilder
    {
        private readonly int[,] _matrix;
        private readonly List<ChartNote> _hitObjects;
        private readonly double[] _rowTimes;
        private readonly List<ChartNote> _extension;
        private readonly LnGaps _lnGaps;
        private readonly double _maxJackInterval;
        private readonly double _minGap;
        private readonly Random _rng;

        private readonly List<double>[] _tailTimes;

        public ColumnBuilder(int[,] matrix, List<ChartNote> hitObjects, double[] rowTimes,
            List<ChartNote> extension, LnGaps lnGaps, double maxJackInterval, double minGap, Random rng)
        {
            _matrix = matrix;
            _hitObjects = hitObjects;
            _rowTimes = rowTimes;
            _extension = extension;
            _lnGaps = lnGaps;
            _maxJackInterval = maxJackInterval;
            _minGap = minGap;
            _rng = rng;

            _tailTimes = new List<double>[matrix.GetLength(1)];
            for (int i = 0; i < _tailTimes.Length; i++) _tailTimes[i] = new List<double>();

            foreach (var n in hitObjects)
                if (ModNoteUtil.IsHold(n) && n.EndTime > n.Time && n.Column >= 0 && n.Column < _tailTimes.Length)
                    _tailTimes[n.Column].Add(n.EndTime);

            foreach (var list in _tailTimes) list.Sort();
        }

        public void AppendColumn(int targetColumn, SideRange side, RowDensity density, double[] jackMap)
        {
            bool[] selected = SelectRows(density, jackMap);
            int[] nextSelected = BuildNextSelected(selected);
            double openEnd = double.NegativeInfinity;

            for (int row = 0; row < _matrix.GetLength(0); row++)
            {
                double rowTime = _rowTimes[row];
                if (rowTime < openEnd) continue;
                if (!selected[row]) continue;

                int noteCount = density.Note[row];
                int headCount = density.Head[row];

                if (headCount > 0 && ShouldStartHold(noteCount, headCount)
                    && TryCreateHold(targetColumn, side, row, rowTime, nextSelected[row], out double closeTime))
                {
                    _extension.Add(ModNoteUtil.Hold(rowTime, closeTime, targetColumn));
                    openEnd = closeTime;
                    continue;
                }

                _extension.Add(ModNoteUtil.Tap(rowTime, targetColumn));
            }
        }

        private int[] BuildNextSelected(bool[] selected)
        {
            int rows = selected.Length;
            var next = new int[rows];
            int upcoming = -1;
            for (int row = rows - 1; row >= 0; row--)
            {
                next[row] = upcoming;
                if (selected[row]) upcoming = row;
            }
            return next;
        }

        private bool[] SelectRows(RowDensity density, double[] jackMap)
        {
            int rows = density.Note.Length;
            var selected = new bool[rows];
            double lastPress = double.NegativeInfinity;
            int suppressed = 0;

            for (int row = 0; row < rows; row++)
            {
                if (density.Probability[row] <= 0) continue;

                if (_rowTimes[row] - lastPress < Math.Min(jackMap[row], _maxJackInterval))
                {
                    suppressed++;
                    continue;
                }

                double probability = Math.Min(1, density.Probability[row] * (1 + suppressed * SuppressedNoteBonus));
                if (_rng.NextDouble() >= probability) continue;

                selected[row] = true;
                lastPress = _rowTimes[row];
                suppressed = 0;
            }

            return selected;
        }

        private bool ShouldStartHold(int noteCount, int headCount)
            => noteCount == 0 || _rng.NextDouble() * (noteCount + headCount) >= noteCount;

        private bool TryCreateHold(int targetColumn, SideRange side, int row, double rowTime, int nextRow, out double closeTime)
        {
            closeTime = 0;
            var candidates = new List<int>();

            for (int column = side.Start; column < side.Start + side.Length && column < _matrix.GetLength(1); column++)
            {
                int cell = _matrix[row, column];
                if (cell >= 0 && ModNoteUtil.IsHold(_hitObjects[cell])) candidates.Add(cell);
            }

            if (candidates.Count == 0) return false;

            var origin = _hitObjects[candidates[_rng.Next(candidates.Count)]];
            double close = ResolveClose(side, origin.Column, rowTime, rowTime + (origin.EndTime - origin.Time), nextRow);
            if (double.IsNaN(close) || close - rowTime <= 0) return false;

            closeTime = close;
            return true;
        }

        private double ResolveClose(SideRange side, int originColumn, double headTime, double sourceTail, int nextRow)
        {
            if (nextRow < 0) return sourceTail;

            double gap = Math.Max(_lnGaps.Min, _minGap);
            double nextTime = _rowTimes[nextRow];
            double earliest = headTime + gap;
            double latest = nextTime - gap;
            if (latest <= earliest) return double.NaN;

            if (_lnGaps.Uniform)
                return Math.Clamp(nextTime - _lnGaps.Median, earliest, latest);

            if (_rng.NextDouble() < 0.5)
                return Math.Clamp(sourceTail, earliest, latest);

            var tailCandidates = new List<double>();
            for (int column = side.Start; column < side.Start + side.Length && column < _tailTimes.Length; column++)
            {
                if (column == originColumn) continue;
                var times = _tailTimes[column];
                for (int i = FirstAtLeast(times, earliest); i < times.Count && times[i] <= latest; i++)
                    tailCandidates.Add(times[i]);
            }
            tailCandidates.Add(latest);
            return tailCandidates[_rng.Next(tailCandidates.Count)];
        }

        private static int FirstAtLeast(List<double> values, double threshold)
        {
            int index = values.BinarySearch(threshold);
            return index < 0 ? ~index : index;
        }
    }

    public override string Label(GameMods mods) => "EXT";
}
