using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>LN 系 Mod 的公共参数。</summary>
internal static class LnModOptions
{
    public static void AddCommon(List<ModOption> list)
    {
        list.Add(ModOption.Int("divisor", "mods.ln.divisor", 1, 16, 4));
        list.Add(ModOption.Int("percentage", "mods.ln.percentage", 5, 100, 100, 5));
        list.Add(ModOption.Toggle("originalLn", "mods.ln.originalLn"));
        list.Add(ModOption.Int("columnNum", "mods.ln.columnNum", 1, 20, 10));
        list.Add(ModOption.Int("gap", "mods.ln.gap", 0, 20, 12));
        list.Add(ModOption.Int("lineSpacing", "mods.ln.lineSpacing", 0, 20, 0));
        list.Add(ModOption.Toggle("invertLineSpacing", "mods.ln.invertLineSpacing"));
        list.Add(ModOption.Float("durationLimit", "mods.ln.durationLimit", 0, 15, 5, 0.5));
        list.Add(ModOption.Text("seed", "mods.seed"));
    }

    public static (int divisor, int percentage, bool originalLn, int columnNum, int gap, int lineSpacing,
        bool invertLineSpacing, double durationLimit) Read(ModContext ctx)
    {
        return (Math.Max(1, ctx.Int("divisor", 4)), ctx.Int("percentage", 100), ctx.Bool("originalLn"),
            ctx.Int("columnNum", 10), ctx.Int("gap", 12), ctx.Int("lineSpacing", 0),
            ctx.Bool("invertLineSpacing"), ctx.Float("durationLimit", 5));
    }
}

/// <summary>LN Transformer（移植自 ManiaModLNTransformer，算法完全一致）。</summary>
public sealed class LNTransformerMod : ModDef
{
    public override string Id => "ln_transformer";
    public override string NameKey => "mods.lnTransformer";
    public override string DescKey => "mods.lnTransformerNote";
    public override ModCategory Category => ModCategory.LN;
    public override int Order => 60;
    public override string[] Incompatible => new[] { "ln_transformer", "ln_long_short", "ln_simplify", "ln_double_distribution" };

    private const double Error = 2;

    public override IReadOnlyList<ModOption> Options
    {
        get
        {
            var list = new List<ModOption>
            {
                ModOption.Int("level", "mods.ln.level", -3, 10, 3),
                ModOption.Int("cleanDivisor", "mods.ln.cleanDivisor", 0, 16, 0),
            };
            LnModOptions.AddCommon(list);
            return list;
        }
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        int keys = ctx.KeyCount;
        var rng = ctx.Rng;
        var common = LnModOptions.Read(ctx);
        int level = ctx.Int("level", 3);

        var newObjects = new List<ChartNote>();
        var originalLn = new List<ChartNote>();

        if (level == -3)
        {
            int transformColumnNum = Math.Min(common.columnNum, keys);
            var randomColumns = new List<int>();
            LnModHelpers.SelectRandomColumns(rng, keys, transformColumnNum == 0 ? keys : transformColumnNum, randomColumns);
            int gap = common.gap;

            foreach (var group in notes.GroupBy(n => n.Time).OrderBy(g => g.Key))
            {
                foreach (var note in group)
                {
                    if (randomColumns.Contains(note.Column) && rng.Next(100) < common.percentage)
                        newObjects.Add(ModNoteUtil.Tap(note.Time, note.Column));
                    else
                        newObjects.Add(note);
                }

                gap--;
                if (gap <= 0)
                {
                    LnModHelpers.SelectRandomColumns(rng, keys, transformColumnNum, randomColumns);
                    gap = common.gap;
                }
            }
            return newObjects.OrderBy(n => n.Time).ToList().ToArray();
        }

        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var col = column.OrderBy(n => n.Time).ToList();
            double mu;
            double sigmaDiv;
            switch (level)
            {
                case -2:
                    originalLn = TrueRandom(ctx, newObjects, col);
                    break;
                case -1:
                    originalLn = LnModHelpers.Transform(rng, -1, 1, common.divisor, common.percentage, Error, common.originalLn, newObjects, col, ctx.BeatLengthAt);
                    break;
                case 0:
                    originalLn = LnModHelpers.Transform(rng, 1, 100, common.divisor, common.percentage, Error, common.originalLn, newObjects, col, ctx.BeatLengthAt);
                    break;
                case 10:
                    originalLn = Invert(ctx, newObjects, col);
                    break;
                default:
                    mu = level * 11;
                    sigmaDiv = level switch { 8 => 0.9, 9 => 1, _ => 0.85 };
                    originalLn = LnModHelpers.Transform(rng, mu, sigmaDiv, common.divisor, common.percentage, Error, common.originalLn, newObjects, col, ctx.BeatLengthAt);
                    break;
            }
        }

        var after = LnModHelpers.AfterTransform(newObjects, originalLn, rng, common.originalLn, common.gap,
            common.columnNum, common.durationLimit, common.lineSpacing, common.invertLineSpacing, keys);

        int cleanDivisor = ctx.Int("cleanDivisor", 0);
        if (cleanDivisor > 0) after = CleanLn(ctx, after, cleanDivisor, rng);

        return after.OrderBy(n => n.Time).ToList().ToArray();
    }

    private static List<ChartNote> TrueRandom(ModContext ctx, List<ChartNote> newObjects, List<ChartNote> column)
    {
        var rng = ctx.Rng;
        bool originalLn = ctx.Bool("originalLn");
        int percentage = ctx.Int("percentage", 100);
        var result = new List<ChartNote>();
        var original = new List<ChartNote>();

        for (int i = 0; i < column.Count - 1; i++)
        {
            double fullDuration = column[i + 1].Time - column[i].Time;
            double duration = rng.Next((int)fullDuration) + rng.NextDouble();
            while (duration > fullDuration) duration--;

            if (originalLn && ModNoteUtil.IsHold(column[i]))
            {
                newObjects.Add(column[i]);
                original.Add(column[i]);
            }
            else if (rng.Next(100) < percentage)
                newObjects.Add(ModNoteUtil.Hold(column[i].Time, column[i].Time + duration, column[i].Column));
            else
                newObjects.Add(ModNoteUtil.Tap(column[i].Time, column[i].Column));
        }
        return original;
    }

    private static List<ChartNote> Invert(ModContext ctx, List<ChartNote> newObjects, List<ChartNote> column)
    {
        var rng = ctx.Rng;
        int divisor = Math.Max(1, ctx.Int("divisor", 4));
        bool originalLn = ctx.Bool("originalLn");
        int percentage = ctx.Int("percentage", 100);
        var result = new List<ChartNote>();

        for (int i = 0; i < column.Count - 1; i++)
        {
            double fullDuration = column[i + 1].Time - column[i].Time;
            double beatLength = ctx.BeatLengthAt(column[i + 1].Time);
            bool flag = true;
            double duration = fullDuration - beatLength / divisor;

            if (duration < 0) flag = false;
            if (duration < beatLength / divisor) duration = beatLength / divisor;
            if (duration > fullDuration - Error) flag = false;

            if (originalLn && ModNoteUtil.IsHold(column[i]) && flag)
            {
                newObjects.Add(column[i]);
                result.Add(column[i]);
            }
            else if (rng.Next(100) < percentage && flag)
                newObjects.Add(ModNoteUtil.Hold(column[i].Time, column[i].Time + duration, column[i].Column));
            else
                newObjects.Add(ModNoteUtil.Tap(column[i].Time, column[i].Column));
        }

        var last = column[^1];
        if (originalLn && ModNoteUtil.IsHold(last))
        {
            newObjects.Add(last);
            result.Add(last);
        }
        else
            newObjects.Add(ModNoteUtil.Tap(last.Time, last.Column));

        return result;
    }

    private static List<ChartNote> CleanLn(ModContext ctx, List<ChartNote> notes, int cleanDivisor, Random rng)
    {
        var result = new List<ChartNote>();
        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var list = column.OrderBy(n => n.Time).ToList();
            for (int i = 0; i < list.Count - 1; i++)
            {
                if (!ModNoteUtil.IsHold(list[i])) { result.Add(list[i]); continue; }

                double fullDuration = list[i + 1].Time - list[i].Time;
                double beatLength = ctx.BeatLengthAt(list[i + 1].Time);
                double duration = list[i].EndTime - list[i].Time;
                double gap = fullDuration - duration;
                bool flag = true;

                if (gap < beatLength / cleanDivisor - Error)
                {
                    duration = duration - (beatLength / cleanDivisor - gap);
                    gap = fullDuration - duration;
                }
                if (duration < Error) flag = false;

                result.Add(flag ? ModNoteUtil.Hold(list[i].Time, list[i].Time + duration, list[i].Column)
                                : ModNoteUtil.Tap(list[i].Time, list[i].Column));
            }
            if (list.Count > 0) result.Add(list[^1]);
        }
        return result;
    }

    public override string Label(GameMods mods) => "LT";
}

/// <summary>LN Long & Short（移植自 ManiaModLNLongShortAddition）。</summary>
public sealed class LNLongShortMod : ModDef
{
    public override string Id => "ln_long_short";
    public override string NameKey => "mods.lnLongShort";
    public override string DescKey => "mods.lnLongShortNote";
    public override ModCategory Category => ModCategory.LN;
    public override int Order => 60;
    public override string[] Incompatible => new[] { "ln_transformer", "ln_long_short", "ln_simplify", "ln_double_distribution" };

    public override IReadOnlyList<ModOption> Options
    {
        get
        {
            var list = new List<ModOption> { ModOption.Int("longShort", "mods.ln.longShort", 0, 100, 40, 5) };
            LnModOptions.AddCommon(list);
            return list;
        }
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        var rng = ctx.Rng;
        var common = LnModOptions.Read(ctx);
        int longShort = ctx.Int("longShort", 40);
        var newObjects = new List<ChartNote>();
        var originalLn = new List<ChartNote>();

        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var locs = column.OrderBy(n => n.Time).ToList();
            var colOut = new List<ChartNote>();

            for (int i = 0; i < locs.Count - 1; i++)
            {
                double fullDuration = locs[i + 1].Time - locs[i].Time;
                double beatLength = ctx.BeatLengthAt(locs[i + 1].Time);
                double timeDivide = beatLength / common.divisor;
                double duration = rng.Next(100) < longShort ? fullDuration - timeDivide : timeDivide;
                bool flag = true;

                if (duration < timeDivide) duration = timeDivide;
                if (duration >= fullDuration - 2) flag = false;

                if (common.originalLn && ModNoteUtil.IsHold(locs[i]))
                {
                    colOut.Add(locs[i]);
                    originalLn.Add(locs[i]);
                }
                else if (rng.Next(100) < common.percentage && flag)
                    colOut.Add(ModNoteUtil.Hold(locs[i].Time, locs[i].Time + duration, locs[i].Column));
                else
                    colOut.Add(ModNoteUtil.Tap(locs[i].Time, locs[i].Column));
            }

            var last = locs[^1];
            if (Math.Abs(last.Time - ModNoteUtil.EndTime(last)) <= 2 || rng.Next(100) >= common.percentage)
                colOut.Add(ModNoteUtil.Tap(last.Time, last.Column));
            else
                colOut.Add(ModNoteUtil.Hold(last.Time, ModNoteUtil.EndTime(last), last.Column));

            newObjects.AddRange(colOut);
        }

        var after = LnModHelpers.AfterTransform(newObjects, originalLn, rng, common.originalLn, common.gap,
            common.columnNum, common.durationLimit, common.lineSpacing, common.invertLineSpacing, ctx.KeyCount);
        return after.OrderBy(n => n.Time).ToList().ToArray();
    }

    public override string Label(GameMods mods) => "LS";
}

/// <summary>LN Simplify（移植自 ManiaModLNSimplify）。</summary>
public sealed class LNSimplifyMod : ModDef
{
    public override string Id => "ln_simplify";
    public override string NameKey => "mods.lnSimplify";
    public override string DescKey => "mods.lnSimplifyNote";
    public override ModCategory Category => ModCategory.LN;
    public override int Order => 60;
    public override string[] Incompatible => new[] { "ln_transformer", "ln_long_short", "ln_simplify", "ln_double_distribution" };

    private const double Error = 1.5;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("limitDivide", "mods.ln.limitDivide", 1, 16, 4),
        ModOption.Int("easierDivide", "mods.ln.easierDivide", 1, 16, 4),
        ModOption.Toggle("longest", "mods.ln.longest", true),
        ModOption.Toggle("shortest", "mods.ln.shortest", true),
    };

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        int limit = Math.Max(1, ctx.Int("limitDivide", 4));
        int easier = Math.Max(1, ctx.Int("easierDivide", 4));
        bool longest = ctx.Bool("longest", true);
        bool shortest = ctx.Bool("shortest", true);

        var newObjects = new List<ChartNote>();
        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var locs = column.OrderBy(n => n.Time).ToList();
            var colOut = new List<ChartNote>();

            for (int i = 0; i < locs.Count - 1; i++)
            {
                if (!ModNoteUtil.IsHold(locs[i]))
                {
                    colOut.Add(ModNoteUtil.Tap(locs[i].Time, locs[i].Column));
                    continue;
                }

                double beatLength = ctx.BeatLengthAt(locs[i].Time);
                double gap = locs[i + 1].Time - locs[i].EndTime;
                double timeDivide = beatLength / limit;
                double easierDivide = beatLength / easier;
                double duration = locs[i].EndTime - locs[i].Time;

                if (duration < timeDivide + Error && shortest)
                {
                    duration = easierDivide;
                    gap = locs[i + 1].Time - (locs[i].Time + duration);
                    if (gap < timeDivide + Error)
                        duration = locs[i + 1].Time - locs[i].Time - easierDivide;
                }

                if (gap < timeDivide + Error && longest)
                    duration = locs[i + 1].Time - locs[i].Time - easierDivide;

                if (duration < easierDivide - Error) duration = 0;

                if (duration > 0)
                    colOut.Add(ModNoteUtil.Hold(locs[i].Time, locs[i].Time + duration, locs[i].Column));
                else
                    colOut.Add(ModNoteUtil.Tap(locs[i].Time, locs[i].Column));
            }

            var last = locs[^1];
            colOut.Add(ModNoteUtil.IsHold(last) ? last : ModNoteUtil.Tap(last.Time, last.Column));
            newObjects.AddRange(colOut);
        }

        return newObjects.OrderBy(n => n.Time).ToList().ToArray();
    }

    public override string Label(GameMods mods) => "SP";
}

/// <summary>LN Double Distribution（移植自 ManiaModLNDoubleDistribution）。</summary>
public sealed class LNDoubleDistributionMod : ModDef
{
    public override string Id => "ln_double_distribution";
    public override string NameKey => "mods.lnDoubleDistribution";
    public override string DescKey => "mods.lnDoubleDistributionNote";
    public override ModCategory Category => ModCategory.LN;
    public override int Order => 60;
    public override string[] Incompatible => new[] { "ln_transformer", "ln_long_short", "ln_simplify", "ln_double_distribution" };

    private const double Error = 2;

    public override IReadOnlyList<ModOption> Options
    {
        get
        {
            var list = new List<ModOption>
            {
                ModOption.Int("divide1", "mods.ln.divide1", 1, 16, 4),
                ModOption.Int("divide2", "mods.ln.divide2", 1, 16, 4),
                ModOption.Int("mu1", "mods.ln.mu1", -1, 100, 20),
                ModOption.Int("mu2", "mods.ln.mu2", -1, 100, 70),
                ModOption.Int("muRatio", "mods.ln.muRatio", 0, 100, 50),
                ModOption.Int("sigmaInt", "mods.ln.sigmaInt", 0, 20, 0),
                ModOption.Float("sigmaDouble", "mods.ln.sigmaDouble", 0.01, 0.99, 0.85, 0.01),
            };
            LnModOptions.AddCommon(list);
            return list;
        }
    }

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        var rng = ctx.Rng;
        var common = LnModOptions.Read(ctx);
        var newObjects = new List<ChartNote>();
        var originalLn = new List<ChartNote>();

        foreach (var column in notes.GroupBy(n => n.Column))
        {
            var col = column.OrderBy(n => n.Time).ToList();
            originalLn = LnModHelpers.Transform(rng, ctx.Int("mu1", 20),
                ctx.Float("sigmaDouble", 0.85) + ctx.Int("sigmaInt", 0),
                Math.Max(1, ctx.Int("divide1", 4)), common.percentage, Error, common.originalLn,
                newObjects, col, ctx.BeatLengthAt,
                Math.Max(1, ctx.Int("divide2", 4)), ctx.Int("mu2", 70), ctx.Int("muRatio", 50));
        }

        var after = LnModHelpers.AfterTransform(newObjects, originalLn, rng, common.originalLn, common.gap,
            common.columnNum, common.durationLimit, common.lineSpacing, common.invertLineSpacing, ctx.KeyCount);
        return after.OrderBy(n => n.Time).ToList().ToArray();
    }

    public override string Label(GameMods mods) => "DD";
}
