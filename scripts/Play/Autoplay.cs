using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.Play;

/// <summary>
/// 自动回放：按谱面音符时间自动"按键"，并驱动一个可跳转的歌曲时间。
///
/// 用途：
/// 1. HUD 编辑器的实时背景（编辑时能看到真实游玩画面在动）
/// 2. 选歌界面点「自动回放」直接观看谱面
///
/// 时间由本类主动推进（可 seek），音频跟随时间播放，
/// 判定完全按当前判定集计算，因此 HUD 上的判定/连击/准确率都是真实的。
/// </summary>
public sealed class Autoplay
{
    private readonly ChartInfo _chart;
    private readonly JudgeSet _judgeSet;

    /// <summary>各列的按住状态（供渲染层读）。</summary>
    private readonly bool[] _held;

    /// <summary>每个音符的回放状态。</summary>
    private sealed class NoteState
    {
        public ChartNote Data;
        public bool HeadJudged;
        public bool HeadPerfect;
        public bool TailJudged;
        public bool Holding;
        public bool Done;
    }

    private readonly List<NoteState> _states = new();
    private int _cursor;

    /// <summary>回放歌曲时间（毫秒）。</summary>
    public double Time { get; private set; }

    /// <summary>是否正在播放。</summary>
    public bool Playing;

    /// <summary>回放速率（1.0 = 原速）。</summary>
    public double Rate = 1.0;

    /// <summary>各档命中计数（HUD 用）。</summary>
    public int[] JudgeCounts { get; }

    /// <summary>最近命中的误差（HUD 散点条用）。</summary>
    public readonly List<(double Offset, int Judge)> Errors = new();

    /// <summary>最近一次判定档位。</summary>
    public int LastJudge;

    /// <summary>连击数。</summary>
    public int Combo;

    /// <summary>分数。</summary>
    public int Score;

    /// <summary>准确率（0~1）。</summary>
    public double Accuracy { get; private set; } = 1.0;

    private double _accSum;
    private int _accCount;
    private int _maxCombo;
    public int MaxCombo => _maxCombo;

    /// <summary>各列按住状态（只读）。</summary>
    public bool IsHeld(int column)
        => column >= 0 && column < _held.Length && _held[column];

    public Autoplay(ChartInfo chart, JudgeSet judgeSet, int keyCount, ChartNote[]? notes = null)
    {
        _chart = chart;
        _judgeSet = judgeSet;
        _held = new bool[keyCount];
        JudgeCounts = new int[judgeSet.Windows.Count];

        foreach (var n in notes ?? chart.Notes)
        {
            _states.Add(new NoteState { Data = n });
        }
    }

    /// <summary>
    /// 跳转到指定时间（毫秒）。从零开始按顺序重放 [0, Time] 区间的判定，
    /// 保证跳转后的分数/连击/准确率/各档计数与「从头一路播过来」完全一致，
    /// 回滚时长条也不会被误判为断开——处于中间的长条会被重建为「正在按住」。
    /// </summary>
    public void Seek(double timeMs)
    {
        Time = Math.Max(0, timeMs);

        // 1. 清空所有累计统计，准备从头重放
        Array.Clear(JudgeCounts, 0, JudgeCounts.Length);
        Errors.Clear();
        LastJudge = -1;
        Combo = 0;
        _maxCombo = 0;
        Score = 0;
        Accuracy = 1.0;
        _accSum = 0;
        _accCount = 0;
        // 2. 重置每颗音符的状态，再从头重放一遍到 Time 为止。
        //    这里把所有音符都遍历一遍（不靠 _cursor 提前跳出），
        //    避免被「正在按住的长条」卡住而漏算其后的重叠音符。
        _held.AsSpan().Fill(false);
        foreach (var s in _states)
        {
            s.HeadJudged = false;
            s.TailJudged = false;
            s.Holding = false;
            s.Done = false;
        }

        int firstUnfinished = _states.Count;
        for (int i = 0; i < _states.Count; i++)
        {
            var s = _states[i];
            if (s.Data.Time > Time) { if (firstUnfinished == _states.Count) firstUnfinished = i; break; }

            // 头已到：判定
            s.HeadJudged = true;
            RegisterJudge(0, 0);

            if (!s.Data.IsHold)
            {
                s.Done = true;
                continue;
            }

            if (s.Data.EndTime <= Time)
            {
                // 长条尾也越过：结算尾巴
                s.TailJudged = true;
                RegisterJudge(0, 0);
                s.Done = true;
                continue;
            }

            // 长条正被按住：保持 holding（回滚不断条），并把光标停在这颗上，
            // 让 Advance 之后继续推进它的尾巴。
            s.Holding = true;
            _held[s.Data.Column] = true;
            if (i < firstUnfinished) firstUnfinished = i;
        }

        _cursor = firstUnfinished;
    }

    /// <summary>推进回放。delta 为真实秒数。</summary>
    public void Advance(double delta)
    {
        if (!Playing) return;

        double advanceMs = delta * 1000.0 * Rate;
        double target = Time + advanceMs;

        // 逐音符检查这段时间内该发生什么
        while (_cursor < _states.Count)
        {
            var s = _states[_cursor];

            // 已结算完的音符（跳转重放时可能提前结算过重叠音符）直接跳过
            if (s.Done) { _cursor++; continue; }

            // 头：时间到了就"按下"
            if (!s.HeadJudged && s.Data.Time <= target)
            {
                s.HeadJudged = true;
                s.Holding = s.Data.IsHold;
                _held[s.Data.Column] = s.Data.IsHold;

                // 回放采用"完美判定"（这是自动回放的常见做法）
                int judge = 0;
                RegisterJudge(judge, 0);

                if (!s.Data.IsHold)
                {
                    s.Done = true;
                    _held[s.Data.Column] = false;
                    _cursor++;
                    continue;
                }
            }

            // 尾：松开
            if (s.Data.IsHold && s.HeadJudged && !s.TailJudged && s.Data.EndTime <= target)
            {
                s.TailJudged = true;
                s.Holding = false;
                _held[s.Data.Column] = false;
                RegisterJudge(0, 0);
                s.Done = true;
                _cursor++;
                continue;
            }

            // 这个音符还没到时间
            break;
        }

        Time = target;
    }

    private void RegisterJudge(int judge, double offset)
    {
        if (judge < 0 || judge >= JudgeCounts.Length) return;

        JudgeCounts[judge]++;
        LastJudge = judge;
        Errors.Add((offset, judge));
        if (Errors.Count > 256) Errors.RemoveAt(0);

        var w = _judgeSet.Windows[judge];
        _accSum += w.Weight;
        _accCount++;
        Accuracy = _accCount == 0 ? 1.0 : _accSum / _accCount;

        if (_judgeSet.BreaksCombo(judge)) Combo = 0;
        else Combo++;
        _maxCombo = Math.Max(_maxCombo, Combo);
        Score += (int)Math.Round(w.Weight * _judgeSet.MaxScorePerNote);
    }
}
