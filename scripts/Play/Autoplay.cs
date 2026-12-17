using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.Play;

/// <summary>
/// 自动回放：按谱面音符时间自动“按键”，并驱动一个可跳转的歌曲时间。
/// HUD 编辑器预览和选歌界面的自动回放共用此逻辑。
/// </summary>
public sealed class Autoplay
{
    private sealed class NoteState
    {
        public ChartNote Data;
        public bool HeadJudged;
        public bool TailJudged;
    }

    private readonly JudgeSet _judgeSet;
    private readonly record struct TimelineEvent(double Time, int NoteIndex, bool IsTail);

    private readonly List<NoteState> _states = new();
    private readonly List<TimelineEvent> _timeline = new();
    private readonly int[] _heldCounts;
    private readonly double[] _tapPressedUntil;
    private readonly bool[] _tapPressedNow;
    private int _eventCursor;

    /// <summary>普通米 note 的模拟按压时长（毫秒）：让按下光效看得到，下一次 Advance 后自动松开。</summary>
    private const double TapPressMs = 80;

    /// <summary>回放歌曲时间（毫秒）。</summary>
    public double Time { get; private set; }

    /// <summary>是否正在播放。</summary>
    public bool Playing;

    /// <summary>回放速率，1.0 为原速。</summary>
    public double Rate = 1.0;

    /// <summary>各档命中计数，供 HUD 使用。</summary>
    public int[] JudgeCounts { get; }

    /// <summary>最近命中的误差，供 HUD 散点条使用。</summary>
    public readonly List<(double Offset, int Judge)> Errors = new();

    /// <summary>最近一次判定档位。</summary>
    public int LastJudge;

    /// <summary>连击数。</summary>
    public int Combo;

    /// <summary>准确率（0~1）。</summary>
    public double Accuracy { get; private set; } = 1.0;

    private double _accSum;
    private int _accCount;
    private int _maxCombo;
    public int MaxCombo => _maxCombo;

    /// <summary>各列按住状态（只读）。</summary>
    public bool IsHeld(int column)
        => column >= 0 && column < _heldCounts.Length && _heldCounts[column] > 0;

    /// <summary>模拟按键是否处于按下状态：长条从面头到面尾，米 note 短按一下。</summary>
    public bool IsPressed(int column)
        => column >= 0 && column < _heldCounts.Length
           && (_heldCounts[column] > 0 || _tapPressedNow[column] || Time < _tapPressedUntil[column]);

    public Autoplay(ChartInfo chart, JudgeSet judgeSet, int keyCount, ChartNote[]? notes = null)
    {
        _judgeSet = judgeSet;
        _heldCounts = new int[Math.Max(1, keyCount)];
        _tapPressedUntil = new double[Math.Max(1, keyCount)];
        _tapPressedNow = new bool[Math.Max(1, keyCount)];
        Array.Fill(_tapPressedUntil, double.NegativeInfinity);
        JudgeCounts = new int[judgeSet.Windows.Count];

        foreach (var note in notes ?? chart.Notes)
            _states.Add(new NoteState { Data = note });

        // Mod 应用可能重排输出。游标事件按时间排序后，可正确推进任意重叠的音符。
        for (int i = 0; i < _states.Count; i++)
        {
            var note = _states[i].Data;
            _timeline.Add(new TimelineEvent(note.Time, i, IsTail: false));
            if (note.IsHold)
                _timeline.Add(new TimelineEvent(Math.Max(note.Time, note.EndTime), i, IsTail: true));
        }

        bool tailFirst = judgeSet.HoldMechanics?.TailPriority == HoldTailPriority.TailFirst;
        _timeline.Sort((a, b) =>
        {
            int byTime = a.Time.CompareTo(b.Time);
            if (byTime != 0) return byTime;
            if (a.IsTail == b.IsTail) return a.NoteIndex.CompareTo(b.NoteIndex);
            return a.IsTail == tailFirst ? -1 : 1;
        });
    }

    /// <summary>
    /// 跳转到指定时间（毫秒）。从头重建 [0, Time] 区间的判定状态，
    /// 使跳转后的统计与从头播放到目标位置一致，并保留目标位置上正在按住的长条。
    /// </summary>
    public void Seek(double timeMs)
    {
        Time = Math.Max(0, timeMs);

        Array.Clear(JudgeCounts, 0, JudgeCounts.Length);
        Errors.Clear();
        LastJudge = -1;
        Combo = 0;
        _maxCombo = 0;
        Accuracy = 1.0;
        _accSum = 0;
        _accCount = 0;
        Array.Clear(_heldCounts, 0, _heldCounts.Length);

        foreach (var state in _states)
        {
            state.HeadJudged = false;
            state.TailJudged = false;
        }

        _eventCursor = 0;
        Array.Fill(_tapPressedUntil, double.NegativeInfinity);
        Array.Clear(_tapPressedNow, 0, _tapPressedNow.Length);
        ProcessEventsThrough(Time);
        Array.Clear(_tapPressedNow, 0, _tapPressedNow.Length);
    }

    /// <summary>推进回放，delta 为真实秒数。</summary>
    public void Advance(double delta)
    {
        if (!Playing) return;

        Array.Clear(_tapPressedNow, 0, _tapPressedNow.Length);
        double target = Time + delta * 1000.0 * Rate;
        ProcessEventsThrough(target);
        Time = target;
    }

    private void ProcessEventsThrough(double target)
    {
        while (_eventCursor < _timeline.Count && _timeline[_eventCursor].Time <= target)
        {
            var ev = _timeline[_eventCursor++];
            var state = _states[ev.NoteIndex];

            if (ev.IsTail)
            {
                // 零长度或异常长条在同一时刻结束时，确保先模拟按下再模拟松开。
                if (!state.HeadJudged) ProcessHead(state);
                ProcessTail(state);
            }
            else
            {
                ProcessHead(state);
            }
        }
    }

    private void ProcessHead(NoteState state)
    {
        if (state.HeadJudged) return;
        state.HeadJudged = true;

        if (!state.Data.IsHold)
        {
            if (state.Data.Column >= 0 && state.Data.Column < _tapPressedUntil.Length)
            {
                _tapPressedUntil[state.Data.Column] = state.Data.Time + TapPressMs;
                _tapPressedNow[state.Data.Column] = true;
            }
            RegisterJudge(0, 0, new NoteVerdict { Judge = 0, Hit = true });
            return;
        }

        if (state.Data.Column >= 0 && state.Data.Column < _heldCounts.Length)
            _heldCounts[state.Data.Column]++;

        var kind = HoldKind;
        if (kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
            RegisterJudge(0, 0, CreateHoldVerdict(separateHead: true));
    }

    private void ProcessTail(NoteState state)
    {
        if (state.TailJudged || !state.Data.IsHold) return;

        state.TailJudged = true;
        if (state.Data.Column >= 0 && state.Data.Column < _heldCounts.Length)
            _heldCounts[state.Data.Column] = Math.Max(0, _heldCounts[state.Data.Column] - 1);

        var kind = HoldKind;
        if (kind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody)
            RegisterJudge(0, 0, CreateHoldVerdict(separateTail: true));
        else if (kind is HoldMechanicKind.Combined or HoldMechanicKind.DoubleCombined
            or HoldMechanicKind.NoTailCombo or HoldMechanicKind.BodyNoCombo or HoldMechanicKind.HeadOnly)
            RegisterJudge(0, 0, CreateHoldVerdict());
    }

    private HoldMechanicKind HoldKind
        => _judgeSet.HoldMechanics?.Kind ?? HoldMechanicKind.DoubleCombined;

    private NoteVerdict CreateHoldVerdict(bool separateHead = false, bool separateTail = false)
    {
        bool separate = HoldKind is HoldMechanicKind.Separate or HoldMechanicKind.BreakBody;
        bool headOnly = HoldKind is HoldMechanicKind.NoTailCombo or HoldMechanicKind.BodyNoCombo or HoldMechanicKind.HeadOnly;
        return new NoteVerdict
        {
            Hold = true,
            Hit = true,
            SeparateHead = separate && separateHead,
            SeparateTail = separate && separateTail,
            CombinedMean = !separate && !headOnly,
            Judge = 0,
        };
    }

    private void RegisterJudge(int judge, double offset, NoteVerdict verdict)
    {
        if (judge < 0 || judge >= JudgeCounts.Length) return;

        JudgeCounts[judge]++;
        LastJudge = judge;
        Errors.Add((offset, judge));
        if (Errors.Count > 256) Errors.RemoveAt(0);

        var window = _judgeSet.Windows[judge];
        _accSum += window.Weight;
        _accCount++;
        Accuracy = _accSum / _accCount;

        int comboDelta = ScoreRecalc.ComboDelta(_judgeSet, verdict, judge);
        if (comboDelta < 0) Combo = 0;
        else if (comboDelta > 0) Combo++;
        _maxCombo = Math.Max(_maxCombo, Combo);
    }
}
