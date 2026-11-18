using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// Sunny Star 难度算法（从 sunnyxxy/Star-Rating-Rebirth 的 algorithm.py 移植，纯 C#）。
///
/// 该算法把谱面拆成多个连续段，分别在「单列 jack / 跨列流动 / 交替 / 长条释放」等维度
/// 上做平滑，再按密度加权取分位数得到最终 SR。支持 0~10K（原始实现只提供到 10K 的交叉矩阵）。
///
/// 只用于本地显示。输入音符时间为毫秒，rate 为播放倍率。
/// OD 只影响判定宽容度 x，从而影响许多维度的权重。
/// </summary>
public static class SunnyStarRating
{
    /// <summary>可调参数。</summary>
    public sealed class Options
    {
        /// <summary>用于计算判定宽容度的 OD（0~10）。</summary>
        public double Od = 8.0;

        /// <summary>高分压缩阈值（原始 rescale_high 的 9）。</summary>
        public double HighRescaleThreshold = 9.0;

        /// <summary>高分压缩斜率（原始 1/1.2）。</summary>
        public double HighRescaleFactor = 1.0 / 1.2;

        /// <summary>最终整体系数（原始 0.975）。</summary>
        public double FinalScale = 0.975;

        /// <summary>长度补偿常数（原始 60）。</summary>
        public double LengthBonus = 60.0;
    }

    /// <summary>最大支持键数（cross_matrix 上限）。</summary>
    public const int MaxKeys = 10;

    private readonly struct N
    {
        public readonly int K;
        public readonly double H;
        public readonly double T; // <0 表示普通音符
        public N(int k, double h, double t) { K = k; H = h; T = t; }
    }

    /// <summary>计算 Sunny Star。notes 为空或键数 &gt;10 返回 0。</summary>
    public static double Compute(ChartNote[] notes, int keyCount, double rate, Options opt)
    {
        if (notes == null || notes.Length == 0) return 0;
        if (keyCount < 1 || keyCount > MaxKeys) return 0;
        if (rate <= 0) rate = 1.0;
        opt ??= new Options();

        var pre = Preprocess(notes, keyCount, rate, opt.Od);
        double x = pre.x;
        int K = pre.K;
        double T = pre.T;
        List<N> noteSeq = pre.noteSeq;
        List<N>[] byColumn = pre.byColumn;
        List<N> lnSeq = pre.lnSeq;
        List<N> tailSeq = pre.tailSeq;
        if (noteSeq.Count == 0) return 0;

        var corners = GetCorners(T, noteSeq);
        double[] allCorners = corners.all;
        double[] baseCorners = corners.baseCorners;
        double[] aCorners = corners.aCorners;
        if (allCorners.Length < 2 || baseCorners.Length < 2) return 0;

        var keyUsage = GetKeyUsage(K, T, noteSeq, baseCorners);
        var activeColumns = new List<int>[baseCorners.Length];
        for (int i = 0; i < baseCorners.Length; i++)
        {
            var list = new List<int>();
            for (int k = 0; k < K; k++) if (keyUsage[k][i]) list.Add(k);
            activeColumns[i] = list;
        }

        var keyUsage400 = GetKeyUsage400(K, T, noteSeq, baseCorners);
        double[] anchor = ComputeAnchor(K, keyUsage400, baseCorners);

        var jb = ComputeJbar(K, x, byColumn, baseCorners);
        double[][] deltaKs = jb.deltaKs;
        double[] Jbar = InterpValues(allCorners, baseCorners, jb.Jbar);

        double[] Xbar = InterpValues(allCorners, baseCorners, ComputeXbar(K, x, byColumn, activeColumns, baseCorners));

        var lnRep = LnBodiesRep(lnSeq, T);
        double[] Pbar = InterpValues(allCorners, baseCorners, ComputePbar(x, noteSeq, lnRep, anchor, baseCorners));

        double[] Abar = InterpValues(allCorners, aCorners, ComputeAbar(K, activeColumns, deltaKs, aCorners, baseCorners));

        double[] Rbar = InterpValues(allCorners, baseCorners, ComputeRbar(x, byColumn, tailSeq, baseCorners));

        var ck = ComputeCAndKs(K, noteSeq, keyUsage, baseCorners);
        double[] CArr = StepInterp(allCorners, baseCorners, ck.C);
        double[] KsArr = StepInterp(allCorners, baseCorners, ck.Ks);

        // ---- 最终难度 D ----
        int len = allCorners.Length;
        var D = new double[len];
        for (int i = 0; i < len; i++)
        {
            double ks = Math.Max(1, KsArr[i]);
            double s = Math.Pow(
                0.4 * Math.Pow(Math.Pow(Abar[i], 3.0 / ks) * Math.Min(Jbar[i], 8 + 0.85 * Jbar[i]), 1.5) +
                0.6 * Math.Pow(Math.Pow(Abar[i], 2.0 / 3.0) * (0.8 * Pbar[i] + Rbar[i] * 35.0 / (CArr[i] + 8)), 1.5),
                2.0 / 3.0);
            double t = Math.Pow(Abar[i], 3.0 / ks) * Xbar[i] / (Xbar[i] + s + 1);
            D[i] = 2.7 * Math.Sqrt(s) * Math.Pow(t, 1.5) + s * 0.27;
        }

        // ---- 以 C 密度 × 时间间隔为权重，取加权分位 ----
        var gaps = new double[len];
        gaps[0] = (allCorners[1] - allCorners[0]) / 2.0;
        gaps[len - 1] = (allCorners[len - 1] - allCorners[len - 2]) / 2.0;
        for (int i = 1; i < len - 1; i++)
            gaps[i] = (allCorners[i + 1] - allCorners[i - 1]) / 2.0;

        var weights = new double[len];
        for (int i = 0; i < len; i++) weights[i] = CArr[i] * gaps[i];

        var idx = new int[len];
        for (int i = 0; i < len; i++) idx[i] = i;
        Array.Sort(idx, (a, b) => D[a].CompareTo(D[b]));

        var dSorted = new double[len];
        var wSorted = new double[len];
        double totalWeight = 0;
        for (int i = 0; i < len; i++)
        {
            dSorted[i] = D[idx[i]];
            wSorted[i] = weights[idx[i]];
            totalWeight += wSorted[i];
        }
        if (totalWeight <= 0 || double.IsNaN(totalWeight)) return 0;

        var cum = new double[len];
        double acc = 0;
        for (int i = 0; i < len; i++) { acc += wSorted[i]; cum[i] = acc; }
        var norm = new double[len];
        for (int i = 0; i < len; i++) norm[i] = cum[i] / totalWeight;

        double[] targets = { 0.945, 0.935, 0.925, 0.915, 0.845, 0.835, 0.825, 0.815 };
        var positions = new int[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            int p = SearchLeft(norm, targets[i]);
            if (p >= len) p = len - 1;
            if (p < 0) p = 0;
            positions[i] = p;
        }

        double p93 = (dSorted[positions[0]] + dSorted[positions[1]] + dSorted[positions[2]] + dSorted[positions[3]]) / 4.0;
        double p83 = (dSorted[positions[4]] + dSorted[positions[5]] + dSorted[positions[6]] + dSorted[positions[7]]) / 4.0;

        double num = 0, den = 0;
        for (int i = 0; i < len; i++)
        {
            num += Math.Pow(dSorted[i], 5) * wSorted[i];
            den += wSorted[i];
        }
        double weightedMean = Math.Pow(num / den, 1.0 / 5.0);

        double sr = (0.88 * p93) * 0.25 + (0.94 * p83) * 0.2 + weightedMean * 0.55;

        double totalNotes = noteSeq.Count;
        foreach (var n in lnSeq) totalNotes += 0.5 * Math.Min(n.T - n.H, 1000) / 200.0;

        sr *= totalNotes / (totalNotes + opt.LengthBonus);
        sr = RescaleHigh(sr, opt.HighRescaleThreshold, opt.HighRescaleFactor);
        sr *= opt.FinalScale;

        if (double.IsNaN(sr) || double.IsInfinity(sr) || sr < 0) return 0;
        return sr;
    }

    private static double RescaleHigh(double sr, double threshold, double factor)
        => sr <= threshold ? sr : threshold + (sr - threshold) * factor;

    // ============================ 预处理 ============================

    private static (double x, int K, double T, List<N> noteSeq, List<N>[] byColumn, List<N> lnSeq, List<N> tailSeq)
        Preprocess(ChartNote[] notes, int keyCount, double rate, double od)
    {
        var noteSeq = new List<N>(notes.Length);
        double maxT = 0;
        foreach (var note in notes)
        {
            int k = Math.Clamp(note.Column, 0, keyCount - 1);
            double h = Math.Floor(note.Time / rate);
            double t = -1;
            if (note.IsHold && note.EndTime > note.Time)
                t = Math.Floor(note.EndTime / rate);
            noteSeq.Add(new N(k, h, t));
            maxT = Math.Max(maxT, h);
            if (t >= 0) maxT = Math.Max(maxT, t);
        }

        // 判定宽容度
        double x = 0.3 * Math.Sqrt((64.5 - Math.Ceiling(od * 3)) / 500.0);
        x = Math.Min(x, 0.6 * (x - 0.09) + 0.09);
        if (x <= 0) x = 1e-3;

        noteSeq.Sort((a, b) =>
        {
            int c = a.H.CompareTo(b.H);
            return c != 0 ? c : a.K.CompareTo(b.K);
        });

        var byColumn = new List<N>[keyCount];
        for (int i = 0; i < keyCount; i++) byColumn[i] = new List<N>();
        foreach (var n in noteSeq) byColumn[n.K].Add(n);

        var lnSeq = new List<N>();
        foreach (var n in noteSeq) if (n.T >= 0) lnSeq.Add(n);

        var tailSeq = new List<N>(lnSeq);
        tailSeq.Sort((a, b) => a.T.CompareTo(b.T));

        double T = maxT + 1;
        return (x, keyCount, T, noteSeq, byColumn, lnSeq, tailSeq);
    }

    // ============================ 角点 ============================

    private static (double[] all, double[] baseCorners, double[] aCorners) GetCorners(double T, List<N> noteSeq)
    {
        var baseSet = new HashSet<double>();
        var aSet = new HashSet<double>();
        foreach (var n in noteSeq)
        {
            baseSet.Add(n.H);
            aSet.Add(n.H);
            if (n.T >= 0) { baseSet.Add(n.T); aSet.Add(n.T); }
        }
        foreach (var s in new List<double>(baseSet))
        {
            baseSet.Add(s + 501);
            baseSet.Add(s - 499);
            baseSet.Add(s + 1);
        }
        foreach (var s in new List<double>(aSet))
        {
            aSet.Add(s + 1000);
            aSet.Add(s - 1000);
        }
        baseSet.Add(0); baseSet.Add(T);
        aSet.Add(0); aSet.Add(T);

        double[] bc = ToSortedInRange(baseSet, T);
        double[] aCorners = ToSortedInRange(aSet, T);

        var union = new HashSet<double>();
        foreach (var v in bc) union.Add(v);
        foreach (var v in aCorners) union.Add(v);
        var all = new List<double>(union);
        all.Sort();

        return (all.ToArray(), bc, aCorners);
    }

    private static double[] ToSortedInRange(HashSet<double> set, double T)
    {
        var list = new List<double>();
        foreach (var v in set) if (v >= 0 && v <= T) list.Add(v);
        list.Sort();
        return list.ToArray();
    }

    // ============================ key usage ============================

    private static bool[][] GetKeyUsage(int K, double T, List<N> noteSeq, double[] bc)
    {
        var usage = new bool[K][];
        for (int k = 0; k < K; k++) usage[k] = new bool[bc.Length];

        foreach (var n in noteSeq)
        {
            double startTime = Math.Max(n.H - 150, 0);
            double endTime = n.T < 0 ? n.H + 150 : Math.Min(n.T + 150, T - 1);
            int left = SearchLeft(bc, startTime);
            int right = SearchLeft(bc, endTime);
            for (int i = left; i < right; i++) usage[n.K][i] = true;
        }
        return usage;
    }

    private static double[][] GetKeyUsage400(int K, double T, List<N> noteSeq, double[] bc)
    {
        var usage = new double[K][];
        for (int k = 0; k < K; k++) usage[k] = new double[bc.Length];

        foreach (var n in noteSeq)
        {
            double startTime = Math.Max(n.H, 0);
            double endTime = n.T < 0 ? n.H : Math.Min(n.T, T - 1);
            int left400 = SearchLeft(bc, startTime - 400);
            int left = SearchLeft(bc, startTime);
            int right = SearchLeft(bc, endTime);
            int right400 = SearchLeft(bc, endTime + 400);

            double core = 3.75 + Math.Min(endTime - startTime, 1500) / 150.0;
            for (int i = left; i < right; i++) usage[n.K][i] += core;
            for (int i = left400; i < left; i++)
            {
                double d = bc[i] - startTime;
                usage[n.K][i] += 3.75 - 3.75 / (400.0 * 400.0) * d * d;
            }
            for (int i = right; i < right400; i++)
            {
                double d = Math.Abs(bc[i] - endTime);
                usage[n.K][i] += 3.75 - 3.75 / (400.0 * 400.0) * d * d;
            }
        }
        return usage;
    }

    private static double[] ComputeAnchor(int K, double[][] keyUsage400, double[] bc)
    {
        var anchor = new double[bc.Length];
        var counts = new double[K];
        for (int i = 0; i < bc.Length; i++)
        {
            for (int k = 0; k < K; k++) counts[k] = keyUsage400[k][i];
            Array.Sort(counts);
            Array.Reverse(counts);
            int nz = 0;
            while (nz < K && counts[nz] != 0) nz++;
            if (nz > 1)
            {
                double walk = 0, maxWalk = 0;
                for (int j = 0; j < nz - 1; j++)
                {
                    double ratio = counts[j + 1] / counts[j];
                    double term = 1 - 4 * (0.5 - ratio) * (0.5 - ratio);
                    walk += counts[j] * term;
                    maxWalk += counts[j];
                }
                anchor[i] = maxWalk > 0 ? walk / maxWalk : 0;
            }
            else anchor[i] = 0;

            double a = anchor[i];
            anchor[i] = 1 + Math.Min(a - 0.18, 5 * Math.Pow(a - 0.22, 3));
        }
        return anchor;
    }

    // ============================ Jbar ============================

    private static (double[][] deltaKs, double[] Jbar) ComputeJbar(int K, double x, List<N>[] byColumn, double[] bc)
    {
        var Jks = new double[K][];
        var deltaKs = new double[K][];
        for (int k = 0; k < K; k++)
        {
            Jks[k] = new double[bc.Length];
            deltaKs[k] = new double[bc.Length];
            for (int i = 0; i < bc.Length; i++) deltaKs[k][i] = 1e9;
        }

        double xq = Math.Pow(x, 0.25);
        for (int k = 0; k < K; k++)
        {
            var notes = byColumn[k];
            for (int i = 0; i < notes.Count - 1; i++)
            {
                double start = notes[i].H;
                double end = notes[i + 1].H;
                int left = SearchLeft(bc, start);
                int right = SearchLeft(bc, end);
                if (right <= left) continue;
                double delta = 0.001 * (end - start);
                if (delta <= 0) delta = 1e-4;
                double val = (1.0 / delta) / (delta + 0.11 * xq);
                double jackNerfer = 1 - 7e-5 * Math.Pow(0.15 + Math.Abs(delta - 0.08), -4);
                double jval = val * jackNerfer;
                for (int i2 = left; i2 < right; i2++)
                {
                    Jks[k][i2] = jval;
                    deltaKs[k][i2] = delta;
                }
            }
        }

        var JbarKs = new double[K][];
        for (int k = 0; k < K; k++) JbarKs[k] = SmoothOnCorners(bc, Jks[k], 500, 0.001, false);

        var Jbar = new double[bc.Length];
        for (int i = 0; i < bc.Length; i++)
        {
            double num = 0, den = 0;
            for (int k = 0; k < K; k++)
            {
                double v = JbarKs[k][i];
                double w = 1.0 / deltaKs[k][i];
                num += Math.Pow(Math.Max(v, 0), 5) * w;
                den += w;
            }
            double val = num / Math.Max(1e-9, den);
            Jbar[i] = Math.Pow(Math.Max(val, 0), 1.0 / 5.0);
        }
        return (deltaKs, Jbar);
    }

    // ============================ Xbar ============================

    private static readonly double[][] CrossMatrix =
    {
        new double[] { -1 },
        new double[] { 0.075, 0.075 },
        new double[] { 0.125, 0.05, 0.125 },
        new double[] { 0.125, 0.125, 0.125, 0.125 },
        new double[] { 0.175, 0.25, 0.05, 0.25, 0.175 },
        new double[] { 0.175, 0.25, 0.175, 0.175, 0.25, 0.175 },
        new double[] { 0.225, 0.35, 0.25, 0.05, 0.25, 0.35, 0.225 },
        new double[] { 0.225, 0.35, 0.25, 0.225, 0.225, 0.25, 0.35, 0.225 },
        new double[] { 0.275, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.275 },
        new double[] { 0.275, 0.45, 0.35, 0.25, 0.275, 0.275, 0.25, 0.35, 0.45, 0.275 },
        new double[] { 0.325, 0.55, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.55, 0.325 },
    };

    private static double[] ComputeXbar(int K, double x, List<N>[] byColumn, List<int>[] activeColumns, double[] bc)
    {
        int len = bc.Length;
        var Xks = new double[K + 1][];
        var fastCross = new double[K + 1][];
        for (int k = 0; k <= K; k++) { Xks[k] = new double[len]; fastCross[k] = new double[len]; }

        double[] crossCoeff = CrossMatrix[K];

        for (int k = 0; k <= K; k++)
        {
            List<N> notesInPair;
            if (k == 0) notesInPair = byColumn[0];
            else if (k == K) notesInPair = byColumn[K - 1];
            else notesInPair = Merge(byColumn[k - 1], byColumn[k]);

            for (int i = 1; i < notesInPair.Count; i++)
            {
                double start = notesInPair[i - 1].H;
                double end = notesInPair[i].H;
                int iStart = SearchLeft(bc, start);
                int iEnd = SearchLeft(bc, end);
                if (iEnd <= iStart) continue;
                double delta = 0.001 * (end - start);
                double val = 0.16 * Math.Pow(Math.Max(x, delta), -2);

                bool prevNotActive = !ActiveContains(activeColumns[iStart], k - 1) && !ActiveContains(activeColumns[iEnd], k - 1);
                bool curNotActive = !ActiveContains(activeColumns[iStart], k) && !ActiveContains(activeColumns[iEnd], k);
                if (prevNotActive || curNotActive)
                    val *= 1 - crossCoeff[k];

                double fast = Math.Max(0, 0.4 * Math.Pow(Math.Max(Math.Max(delta, 0.06), 0.75 * x), -2) - 80);
                for (int i2 = iStart; i2 < iEnd; i2++)
                {
                    Xks[k][i2] = val;
                    fastCross[k][i2] = fast;
                }
            }
        }

        var Xbase = new double[len];
        for (int i = 0; i < len; i++)
        {
            double sum = 0;
            for (int k = 0; k <= K; k++) sum += Xks[k][i] * crossCoeff[k];
            for (int k = 0; k < K; k++)
                sum += Math.Sqrt(fastCross[k][i] * crossCoeff[k] * fastCross[k + 1][i] * crossCoeff[k + 1]);
            Xbase[i] = sum;
        }

        return SmoothOnCorners(bc, Xbase, 500, 0.001, false);
    }

    private static List<N> Merge(List<N> a, List<N> b)
    {
        var result = new List<N>(a.Count + b.Count);
        int i = 0, j = 0;
        while (i < a.Count && j < b.Count)
        {
            if (a[i].H <= b[j].H) result.Add(a[i++]);
            else result.Add(b[j++]);
        }
        while (i < a.Count) result.Add(a[i++]);
        while (j < b.Count) result.Add(b[j++]);
        return result;
    }

    private static bool ActiveContains(List<int> list, int col) => col >= 0 && list.Contains(col);

    // ============================ Pbar ============================

    private static double[] ComputePbar(double x, List<N> noteSeq, (double[] points, double[] cumsum, double[] values) lnRep, double[] anchor, double[] bc)
    {
        int len = bc.Length;
        var pStep = new double[len];

        for (int i = 0; i < noteSeq.Count - 1; i++)
        {
            double hL = noteSeq[i].H;
            double hR = noteSeq[i + 1].H;
            double deltaTime = hR - hL;

            if (deltaTime < 1e-9)
            {
                double spike = 1000 * Math.Pow(0.02 * (4.0 / x - 24), 0.25);
                int l = SearchLeft(bc, hL);
                int r = SearchRight(bc, hL);
                for (int i2 = l; i2 < r; i2++) pStep[i2] += spike;
                continue;
            }

            int left = SearchLeft(bc, hL);
            int right = SearchLeft(bc, hR);
            if (right <= left) continue;

            double delta = 0.001 * deltaTime;
            double v = 1 + 6 * 0.001 * LnSum(hL, hR, lnRep);
            double bVal = StreamBooster(delta);

            double inc;
            if (delta < 2 * x / 3)
            {
                double inner = 0.08 / x * (1 - 24 / x * Math.Pow(delta - x / 2, 2));
                inc = 1.0 / delta * Math.Pow(Math.Max(inner, 1e-9), 0.25) * Math.Max(bVal, v);
            }
            else
            {
                double inner = 0.08 / x * (1 - 24 / x * Math.Pow(x / 6, 2));
                inc = 1.0 / delta * Math.Pow(Math.Max(inner, 1e-9), 0.25) * Math.Max(bVal, v);
            }

            for (int i2 = left; i2 < right; i2++)
            {
                double a = anchor[Math.Min(i2, anchor.Length - 1)];
                pStep[i2] += Math.Min(inc * a, Math.Max(inc, inc * 2 - 10));
            }
        }

        return SmoothOnCorners(bc, pStep, 500, 0.001, false);
    }

    private static double StreamBooster(double delta)
    {
        double r = 7.5 / delta;
        if (r > 160 && r < 360)
            return 1 + 1.7e-7 * (r - 160) * (r - 360) * (r - 360);
        return 1;
    }

    // ============================ Abar ============================

    private static double[] ComputeAbar(int K, List<int>[] activeColumns, double[][] deltaKs, double[] aCorners, double[] bc)
    {
        int len = bc.Length;
        var dks = new double[K - 1][];
        for (int k = 0; k < K - 1; k++) dks[k] = new double[len];

        for (int i = 0; i < len; i++)
        {
            var cols = activeColumns[i];
            for (int j = 0; j < cols.Count - 1; j++)
            {
                int k0 = cols[j], k1 = cols[j + 1];
                if (k0 >= K - 1) continue;
                double dk0 = deltaKs[k0][i];
                double dk1 = deltaKs[k1][i];
                dks[k0][i] = Math.Abs(dk0 - dk1) + 0.4 * Math.Max(0, Math.Max(dk0, dk1) - 0.11);
            }
        }

        var aStep = new double[aCorners.Length];
        for (int i = 0; i < aCorners.Length; i++) aStep[i] = 1;

        for (int i = 0; i < aCorners.Length; i++)
        {
            int idx = SearchLeft(bc, aCorners[i]);
            if (idx >= len) idx = len - 1;
            if (idx < 0) idx = 0;
            var cols = activeColumns[idx];
            for (int j = 0; j < cols.Count - 1; j++)
            {
                int k0 = cols[j], k1 = cols[j + 1];
                if (k0 >= K - 1) continue;
                double dVal = dks[k0][idx];
                double mx = Math.Max(deltaKs[k0][idx], deltaKs[k1][idx]);
                if (dVal < 0.02)
                    aStep[i] *= Math.Min(0.75 + 0.5 * mx, 1);
                else if (dVal < 0.07)
                    aStep[i] *= Math.Min(0.65 + 5 * dVal + 0.5 * mx, 1);
            }
        }

        return SmoothOnCorners(aCorners, aStep, 250, 1.0, true);
    }

    // ============================ Rbar ============================

    private static double[] ComputeRbar(double x, List<N>[] byColumn, List<N> tailSeq, double[] bc)
    {
        int len = bc.Length;
        var rStep = new double[len];

        var timesByColumn = new double[byColumn.Length][];
        for (int k = 0; k < byColumn.Length; k++)
        {
            var times = new double[byColumn[k].Count];
            for (int i = 0; i < times.Length; i++) times[i] = byColumn[k][i].H;
            timesByColumn[k] = times;
        }

        var iList = new double[tailSeq.Count];
        for (int i = 0; i < tailSeq.Count; i++)
        {
            var n = tailSeq[i];
            double hJ = FindNextHead(n, timesByColumn[n.K], byColumn[n.K]);
            double iH = 0.001 * Math.Abs(n.T - n.H - 80) / x;
            double iT = 0.001 * Math.Abs(hJ - n.T - 80) / x;
            iList[i] = 2.0 / (2 + Math.Exp(-5 * (iH - 0.75)) + Math.Exp(-5 * (iT - 0.75)));
        }

        for (int i = 0; i < tailSeq.Count - 1; i++)
        {
            double tStart = tailSeq[i].T;
            double tEnd = tailSeq[i + 1].T;
            int left = SearchLeft(bc, tStart);
            int right = SearchLeft(bc, tEnd);
            if (right <= left) continue;
            double deltaR = 0.001 * (tailSeq[i + 1].T - tailSeq[i].T);
            if (deltaR <= 0) deltaR = 1e-4;
            double step = 0.08 * Math.Pow(deltaR, -0.5) / x * (1 + 0.8 * (iList[i] + iList[i + 1]));
            for (int i2 = left; i2 < right; i2++) rStep[i2] = step;
        }

        return SmoothOnCorners(bc, rStep, 500, 0.001, false);
    }

    private static double FindNextHead(N note, double[] times, List<N> columnNotes)
    {
        int idx = SearchLeft(times, note.H);
        return idx + 1 < columnNotes.Count ? columnNotes[idx + 1].H : 1e9;
    }

    // ============================ C / Ks ============================

    private static (double[] C, double[] Ks) ComputeCAndKs(int K, List<N> noteSeq, bool[][] keyUsage, double[] bc)
    {
        var hitTimes = new double[noteSeq.Count];
        for (int i = 0; i < noteSeq.Count; i++) hitTimes[i] = noteSeq[i].H;
        Array.Sort(hitTimes);

        var cStep = new double[bc.Length];
        var ksStep = new double[bc.Length];
        for (int i = 0; i < bc.Length; i++)
        {
            double s = bc[i];
            cStep[i] = SearchLeft(hitTimes, s + 500) - SearchLeft(hitTimes, s - 500);
            int active = 0;
            for (int k = 0; k < K; k++) if (keyUsage[k][i]) active++;
            ksStep[i] = Math.Max(active, 1);
        }
        return (cStep, ksStep);
    }

    // ============================ 长条体稀疏表示 ============================

    private static (double[] points, double[] cumsum, double[] values) LnBodiesRep(List<N> lnSeq, double T)
    {
        var diff = new SortedDictionary<double, double>();
        void Add(double key, double val)
        {
            diff.TryGetValue(key, out var cur);
            diff[key] = cur + val;
        }

        foreach (var n in lnSeq)
        {
            double t0 = Math.Min(n.H + 60, n.T);
            double t1 = Math.Min(n.H + 120, n.T);
            Add(t0, 1.3);
            Add(t1, -1.3 + 1);
            Add(n.T, -1);
        }

        var pointSet = new SortedSet<double> { 0, T };
        foreach (var key in diff.Keys) pointSet.Add(key);
        var points = new double[pointSet.Count];
        pointSet.CopyTo(points);

        var values = new List<double>(points.Length);
        var cumsum = new List<double>(points.Length) { 0 };
        double curr = 0;
        for (int i = 0; i < points.Length - 1; i++)
        {
            double t = points[i];
            if (diff.TryGetValue(t, out var delta)) curr += delta;
            double v = Math.Min(curr, 2.5 + 0.5 * curr);
            values.Add(v);
            double seg = points[i + 1] - points[i];
            cumsum.Add(cumsum[^1] + seg * v);
        }
        return (points, cumsum.ToArray(), values.ToArray());
    }

    private static double LnSum(double a, double b, (double[] points, double[] cumsum, double[] values) rep)
    {
        var (points, cumsum, values) = rep;
        if (points.Length < 2) return 0;
        int i = SearchRight(points, a) - 1;
        int j = SearchRight(points, b) - 1;
        i = Math.Clamp(i, 0, values.Length - 1);
        j = Math.Clamp(j, 0, values.Length - 1);

        double total = 0;
        if (i == j)
        {
            total = (b - a) * values[i];
        }
        else
        {
            total += (points[i + 1] - a) * values[i];
            total += cumsum[Math.Min(j, cumsum.Length - 1)] - cumsum[Math.Min(i + 1, cumsum.Length - 1)];
            total += (b - points[j]) * values[j];
        }
        return total;
    }

    // ============================ 数值工具 ============================

    private static int SearchLeft(double[] a, double v)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (a[mid] < v) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static int SearchRight(double[] a, double v)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (a[mid] <= v) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static double[] CumulativeSum(double[] x, double[] f)
    {
        var F = new double[x.Length];
        for (int i = 1; i < x.Length; i++) F[i] = F[i - 1] + f[i - 1] * (x[i] - x[i - 1]);
        return F;
    }

    private static double QueryCum(double q, double[] x, double[] F, double[] f)
    {
        if (q <= x[0]) return 0;
        if (q >= x[^1]) return F[^1];
        int i = SearchLeft(x, q) - 1;
        if (i < 0) i = 0;
        return F[i] + f[i] * (q - x[i]);
    }

    private static double[] SmoothOnCorners(double[] x, double[] f, double window, double scale, bool avg)
    {
        var F = CumulativeSum(x, f);
        var g = new double[f.Length];
        for (int i = 0; i < x.Length; i++)
        {
            double s = x[i];
            double a = Math.Max(s - window, x[0]);
            double b = Math.Min(s + window, x[^1]);
            double val = QueryCum(b, x, F, f) - QueryCum(a, x, F, f);
            if (avg) g[i] = (b - a) > 0 ? val / (b - a) : 0;
            else g[i] = scale * val;
        }
        return g;
    }

    private static double[] InterpValues(double[] newX, double[] oldX, double[] oldV)
    {
        var result = new double[newX.Length];
        if (oldX.Length == 0) return result;
        if (oldX.Length == 1)
        {
            for (int i = 0; i < result.Length; i++) result[i] = oldV[0];
            return result;
        }
        int lo = 0;
        for (int i = 0; i < newX.Length; i++)
        {
            double q = newX[i];
            if (q <= oldX[0]) { result[i] = oldV[0]; continue; }
            if (q >= oldX[^1]) { result[i] = oldV[^1]; continue; }
            while (lo < oldX.Length - 1 && oldX[lo + 1] < q) lo++;
            while (lo > 0 && oldX[lo] > q) lo--;
            int hi = Math.Min(lo + 1, oldX.Length - 1);
            double t = (q - oldX[lo]) / (oldX[hi] - oldX[lo]);
            result[i] = oldV[lo] + t * (oldV[hi] - oldV[lo]);
        }
        return result;
    }

    private static double[] StepInterp(double[] newX, double[] oldX, double[] oldV)
    {
        var result = new double[newX.Length];
        for (int i = 0; i < newX.Length; i++)
        {
            int idx = SearchRight(oldX, newX[i]) - 1;
            idx = Math.Clamp(idx, 0, oldV.Length - 1);
            result[i] = oldV[idx];
        }
        return result;
    }
}
