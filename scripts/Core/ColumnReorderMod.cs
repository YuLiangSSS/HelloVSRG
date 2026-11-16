using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// 列重排（移植自 Ez2Lazer 的 ManiaModCleanColumn，仅保留「自定义列重排」规则与操作符）：
/// - 数字：新列使用对应原列（1~9，10k 用 0；12k+ 左侧 1~9 / 右侧 a~i 对称）
/// - '-'：该新列清空
/// - '|'：该新列放一个贯穿全谱的长条
/// - '?'：该新列随机取原谱一列（可切换「按行随机」）
/// 规则字符串长度 = 转谱后的键数。
/// </summary>
public sealed class ColumnReorderMod : ModDef
{
    public override string Id => "reorder";
    public override string NameKey => "mods.reorder";
    public override string DescKey => "mods.reorderNote";
    public override ModCategory Category => ModCategory.Convert;
    public override int Order => 100;
    public override string[] Incompatible => new[] { "ntom", "ntom_another", "double_play", "reorder", "extend_keys" };

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Text("rule", "mods.reorderRule"),
        ModOption.Toggle("rowRandom", "mods.reorderRowRandom"),
        ModOption.Text("seed", "mods.seed"),
    };

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        string rule = ctx.Text("rule", "").Trim();
        if (rule.Length == 0 || notes.Length == 0) return notes;

        int sourceColumns = ModNoteUtil.MaxColumn(notes) + 1;
        if (sourceColumns <= 0) sourceColumns = Math.Max(1, ctx.KeyCount);

        var mapping = new Dictionary<int, int>();      // 目标列 -> 源列
        var clear = new HashSet<int>();
        var hold = new HashSet<int>();
        var rowRandom = new HashSet<int>();
        bool useRowRandom = ctx.Bool("rowRandom");
        var rng = ctx.Rng;

        for (int target = 0; target < rule.Length; target++)
        {
            char c = rule[target];
            if (c == '-') clear.Add(target);
            else if (c == '|') hold.Add(target);
            else if (c == '?')
            {
                if (useRowRandom) rowRandom.Add(target);
                else mapping[target] = sourceColumns > 0 ? rng.Next(sourceColumns) : 0;
            }
            else if (TryParseColumnToken(c, sourceColumns, out int src))
            {
                mapping[target] = src;
            }
        }

        if (mapping.Count == 0 && clear.Count == 0 && hold.Count == 0 && rowRandom.Count == 0)
            return notes;

        double minTime = notes.Min(n => n.Time);
        double maxTime = notes.Max(n => ModNoteUtil.EndTime(n));

        // 反向映射：源列 -> 目标列列表
        var reverse = new Dictionary<int, List<int>>();
        foreach (var kv in mapping)
        {
            if (!reverse.TryGetValue(kv.Value, out var list))
                reverse[kv.Value] = list = new List<int>();
            list.Add(kv.Key);
        }

        var result = new List<ChartNote>(notes.Length);

        // 按时间重建（含长条）
        var locations = notes.OrderBy(n => n.Time).ThenBy(n => n.Column).ToList();
        foreach (var note in locations)
        {
            if (reverse.TryGetValue(note.Column, out var targets))
            {
                foreach (int target in targets)
                    AddLoc(result, note, target);
            }
        }

        // ? 按行随机
        if (rowRandom.Count > 0)
        {
            int rowStart = 0;
            while (rowStart < locations.Count)
            {
                double rowTime = locations[rowStart].Time;
                int rowEnd = rowStart + 1;
                while (rowEnd < locations.Count && locations[rowEnd].Time == rowTime) rowEnd++;
                int rowCount = rowEnd - rowStart;

                foreach (int target in rowRandom)
                {
                    int pick = rng.Next(0, rowCount + 1);
                    if (pick == rowCount) continue;   // 本行该列留空
                    AddLoc(result, locations[rowStart + pick], target);
                }
                rowStart = rowEnd;
            }
        }

        // | 贯穿长条
        foreach (int hc in hold)
            result.Add(ModNoteUtil.Hold(minTime, maxTime, hc));

        return ModNoteUtil.Sorted(result);
    }

    public override int OutputKeyCount(int currentKeys, GameMods mods)
    {
        string rule = mods.GetText(Id, "rule", "").Trim();
        if (rule.Length == 0) return currentKeys;
        return RuleHasAnyOperation(rule, currentKeys) ? rule.Length : currentKeys;
    }

    private static void AddLoc(List<ChartNote> result, ChartNote note, int target)
        => ModNoteUtil.Add(result, note.Time, ModNoteUtil.EndTime(note), target);

    private static bool RuleHasAnyOperation(string rule, int totalColumns)
    {
        foreach (char c in rule)
        {
            if (c is '-' or '|' or '?') return true;
            if (TryParseColumnToken(c, totalColumns, out _)) return true;
        }
        return false;
    }

    /// <summary>与原实现完全一致的列标记解析（10k 以下 1~0；12k+ 左 1~9 / 右 a~i 对称）。</summary>
    private static bool TryParseColumnToken(char token, int totalColumns, out int column)
    {
        column = -1;
        if (totalColumns <= 0) return false;

        if (totalColumns <= 10)
        {
            if (token is >= '1' and <= '9')
            {
                int index = token - '1';
                if (index < totalColumns) { column = index; return true; }
            }
            else if (token == '0' && totalColumns >= 10)
            {
                column = 9;
                return true;
            }
            return false;
        }

        if (totalColumns >= 12)
        {
            int sideCount = Math.Min(9, totalColumns / 2);
            char rightToken = char.ToLowerInvariant(token);

            if (token is >= '1' and <= '9')
            {
                int sideIndex = token - '1';
                if (sideIndex < sideCount) { column = sideIndex; return true; }
            }
            else if (rightToken is >= 'a' and <= 'i')
            {
                int sideIndex = rightToken - 'a';
                if (sideIndex < sideCount) { column = totalColumns - 1 - sideIndex; return true; }
            }
        }

        return false;
    }

    public override string Label(GameMods mods) => "REO";
}
