using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩时的判定覆盖层，参考 YAVSRG 的 JudgementCounter + ErrorBar 设计：
///
/// 1. 右侧逐档计数条：每个判定档一行，行宽按该档占比，颜色取自判定集。
/// 2. 下方误差散点条：每次命中的时间误差画一根竖条，背景是各档窗口色带，
///    能直观看出自己整体偏早还是偏晚。
///
/// 全部自绘，判定集变了自动跟着变，不依赖皮肤素材。
/// </summary>
public sealed partial class JudgeOverlay : Control
{
    private const float CounterWidth = 200f;
    private const float CounterRowHeight = 22f;
    private const float ErrorBarHeight = 64f;

    private JudgeSet _set = JudgeDefaults.OsuMania(8);

    /// <summary>各档位的命中计数。</summary>
    private int[] _counts = Array.Empty<int>();

    /// <summary>最近命中的时间误差记录。</summary>
    private readonly List<Entry> _entries = new();

    /// <summary>单条散点的存活时间（秒）。</summary>
    private const double EntryLife = 4.0;

    private struct Entry
    {
        public double Offset;
        public int Judge;
        public double Age;
    }

    public void Configure(JudgeSet set, int[] counts)
    {
        _set = set;
        _counts = counts;
        QueueRedraw();
    }

    /// <summary>记录一次命中，用于散点条。</summary>
    public void Push(double offsetMs, int judge)
    {
        _entries.Add(new Entry { Offset = offsetMs, Judge = judge, Age = 0 });
        if (_entries.Count > 400) _entries.RemoveAt(0);
        QueueRedraw();
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta)
    {
        if (_entries.Count == 0) return;

        bool changed = false;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            e.Age += delta;
            if (e.Age >= EntryLife)
            {
                _entries.RemoveAt(i);
                changed = true;
            }
            else
            {
                _entries[i] = e;
            }
        }

        if (changed || _entries.Count > 0) QueueRedraw();
    }

    public override void _Draw()
    {
        if (_set.Windows.Count == 0) return;

        var viewport = Size;
        if (viewport.X < 200 || viewport.Y < 200) return;

        DrawCounter(viewport);
        DrawErrorBar(viewport);
    }

    // ---------- 逐档计数条 ----------

    private void DrawCounter(Vector2 viewport)
    {
        int rows = _set.Windows.Count;
        float height = rows * CounterRowHeight;
        float left = viewport.X - CounterWidth - 56;
        float top = viewport.Y * 0.24f;

        // 总命中数（用于算占比）
        int total = 0;
        foreach (var c in _counts) total += c;

        var font = GetThemeDefaultFont();
        int fontSize = 15;

        for (int i = 0; i < rows; i++)
        {
            float y = top + i * CounterRowHeight;
            var color = _set.ColorOf(i);
            int count = i < _counts.Length ? _counts[i] : 0;

            // 行底色
            DrawRect(new Rect2(left, y, CounterWidth, CounterRowHeight - 3),
                new Color(0.05f, 0.06f, 0.08f, 0.72f));

            // 占比条：宽度随该档命中的比例增长
            if (total > 0 && count > 0)
            {
                float ratio = count / (float)total;
                DrawRect(new Rect2(left, y, CounterWidth * ratio, CounterRowHeight - 3),
                    color with { A = 0.55f });
            }

            // 左侧色条
            DrawRect(new Rect2(left, y, 3, CounterRowHeight - 3), color);

            if (font == null) continue;

            // 档位名
            DrawString(font, new Vector2(left + 10, y + CounterRowHeight - 7),
                _set.NameOf(i), HorizontalAlignment.Left, CounterWidth - 80, fontSize,
                color with { A = 0.95f });

            // 计数
            string text = count.ToString();
            DrawString(font, new Vector2(left + 8, y + CounterRowHeight - 7),
                text, HorizontalAlignment.Right, CounterWidth - 16, fontSize, Colors.White with { A = 0.9f });
        }
    }

    // ---------- 误差散点条 ----------

    private void DrawErrorBar(Vector2 viewport)
    {
        float width = Math.Min(viewport.X * 0.5f, 720f);
        float left = (viewport.X - width) * 0.5f;
        float top = viewport.Y - ErrorBarHeight - 28f;

        DrawRect(new Rect2(left, top, width, ErrorBarHeight),
            new Color(0.04f, 0.05f, 0.07f, 0.6f));

        // 窗口色带：从最好档到最差档，一层层往外铺
        float maxWindow = (float)Math.Max(1, _set.MaxWindow);
        float centerX = left + width * 0.5f;
        float halfWidth = width * 0.5f;

        for (int i = _set.Windows.Count - 1; i >= 0; i--)
        {
            var w = _set.Windows[i];
            float fromX = centerX + (float)w.Early / maxWindow * halfWidth;
            float toX = centerX + (float)w.Late / maxWindow * halfWidth;
            DrawRect(new Rect2(fromX, top, Math.Max(1, toX - fromX), ErrorBarHeight),
                _set.ColorOf(i) with { A = 0.16f });
        }

        // 中线（0ms）
        DrawRect(new Rect2(centerX - 1, top, 2, ErrorBarHeight), new Color(1, 1, 1, 0.45f));

        // 散点：每根竖条代表一次命中，越新越不透明
        foreach (var e in _entries)
        {
            float x = centerX + (float)(e.Offset / maxWindow) * halfWidth;
            x = Mathf.Clamp(x, left, left + width - 1);

            float alpha = Mathf.Clamp(1f - (float)(e.Age / EntryLife), 0f, 1f);
            var color = _set.ColorOf(e.Judge) with { A = 0.15f + alpha * 0.85f };
            DrawRect(new Rect2(x - 1, top + 4, 2, ErrorBarHeight - 8), color);
        }

        // 刻度文字
        var font = GetThemeDefaultFont();
        if (font == null) return;

        DrawString(font, new Vector2(left + 6, top + ErrorBarHeight - 6),
            $"-{maxWindow:0}ms", HorizontalAlignment.Left, 70, 13,
            new Color(1, 1, 1, 0.45f));
        DrawString(font, new Vector2(left + width - 76, top + ErrorBarHeight - 6),
            $"+{maxWindow:0}ms", HorizontalAlignment.Right, 70, 13,
            new Color(1, 1, 1, 0.45f));
    }
}
