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
/// 全部自绘，位置/大小/透明度由 HudConfig 控制，判定集变了自动跟着变。
/// </summary>
public sealed partial class JudgeOverlay : Control
{
    private JudgeSet _set = JudgeDefaults.OsuMania(8);
    private HudConfig _config = new();

    /// <summary>各档位的命中计数。</summary>
    private int[] _counts = Array.Empty<int>();

    /// <summary>最近命中的时间误差记录。</summary>
    private readonly List<Entry> _entries = new();

    /// <summary>累计误差统计（用于实时平均值 / 不稳定度 UR）。</summary>
    private double _sumOffset;
    private double _sumSqOffset;
    private int _offsetCount;

    /// <summary>散点动画不需要跟随 165Hz 刷新，限制到 30Hz 降低绘制开销。</summary>
    private double _redrawTimer;

    /// <summary>单条散点的存活时间（秒）。</summary>
    private const double EntryLife = 4.0;

    private struct Entry
    {
        public double Offset;
        public int Judge;
        public double Age;
    }

    public void Configure(JudgeSet set, int[] counts, HudConfig? config = null)
    {
        _set = set;
        _counts = counts;
        _config = config ?? new HudConfig();
        QueueRedraw();
    }

    /// <summary>记录一次命中，用于散点条。</summary>
    public void Push(double offsetMs, int judge)
    {
        _entries.Add(new Entry { Offset = offsetMs, Judge = judge, Age = 0 });
        if (_entries.Count > 400) _entries.RemoveAt(0);

        _sumOffset += offsetMs;
        _sumSqOffset += offsetMs * offsetMs;
        _offsetCount++;

        QueueRedraw();
    }

    /// <summary>清空散点（回放 seek 时用）。</summary>
    public void ClearEntries()
    {
        _entries.Clear();
        _sumOffset = 0;
        _sumSqOffset = 0;
        _offsetCount = 0;
    }

    /// <summary>实时平均偏差（毫秒，正 = 偏晚）。</summary>
    public double MeanOffset => _offsetCount == 0 ? 0 : _sumOffset / _offsetCount;

    /// <summary>不稳定度 UR = 标准差 × 10（越小越稳，osu 同款指标）。</summary>
    public double UnstableRate
    {
        get
        {
            if (_offsetCount < 2) return 0;
            double mean = _sumOffset / _offsetCount;
            double variance = Math.Max(0, _sumSqOffset / _offsetCount - mean * mean);
            return Math.Sqrt(variance) * 10.0;
        }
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

        _redrawTimer += delta;
        if (changed || _redrawTimer >= 1.0 / 30.0)
        {
            _redrawTimer = 0;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (_set.Windows.Count == 0) return;

        var viewport = Size;
        if (viewport.X < 200 || viewport.Y < 200) return;

        if (_config.ShowJudgeCounter) DrawCounter(viewport);
        if (_config.ShowErrorBar) DrawErrorBar(viewport);
    }

    // ---------- 逐档计数条 ----------

    private void DrawCounter(Vector2 viewport)
    {
        int rows = _set.Windows.Count;
        float rowHeight = HudConfig.ScaleY(this, _config.JudgeCounterRowHeight);
        float width = HudConfig.ScaleY(this, _config.JudgeCounterWidth);
        float height = rows * rowHeight;
        float right = HudConfig.ScaleX(this, _config.JudgeCounterRight);
        float left = viewport.X - width - right;
        float top = (viewport.Y - height) * _config.JudgeCounterY;

        int total = 0;
        foreach (var c in _counts) total += c;

        var font = Ui.MonoFont ?? GetThemeDefaultFont();
        int fontSize = 14;
        float alpha = Mathf.Clamp(_config.JudgeCounterOpacity, 0f, 1f);
        if (alpha <= 0.01f) return;

        for (int i = 0; i < rows; i++)
        {
            float y = top + i * rowHeight;
            var color = _set.ColorOf(i);
            int count = i < _counts.Length ? _counts[i] : 0;

            DrawRect(new Rect2(left, y, width, rowHeight - 3),
                new Color("0d0b08") with { A = 0.78f * alpha });

            if (total > 0 && count > 0)
            {
                float ratio = count / (float)total;
                DrawRect(new Rect2(left, y, width * ratio, rowHeight - 3),
                    color with { A = 0.55f * alpha });
            }

            DrawRect(new Rect2(left, y, 3, rowHeight - 3), color with { A = alpha });

            if (font == null) continue;

            DrawString(font, new Vector2(left + 10, y + rowHeight - 7),
                _set.NameOf(i), HorizontalAlignment.Left, width - 80, fontSize,
                color with { A = 0.95f * alpha });

            string text = count.ToString();
            DrawString(font, new Vector2(left + 8, y + rowHeight - 7),
                text, HorizontalAlignment.Right, width - 16, fontSize,
                Colors.White with { A = 0.9f * alpha });
        }
    }

    // ---------- 误差散点条 ----------

    private void DrawErrorBar(Vector2 viewport)
    {
        float width = HudConfig.ScaleX(this, _config.ErrorBarWidth);
        float height = HudConfig.ScaleY(this, _config.ErrorBarHeight);
        float bottom = HudConfig.ScaleY(this, _config.ErrorBarBottom);
        float left = (viewport.X - width) * 0.5f;
        float top = viewport.Y - height - bottom;

        float alpha = Mathf.Clamp(_config.ErrorBarOpacity, 0f, 1f);
        if (alpha <= 0.01f) return;

        DrawRect(new Rect2(left, top, width, height),
            new Color("0d0b08") with { A = 0.7f * alpha });

        float maxWindow = (float)Math.Max(1, _set.MaxWindow);
        float centerX = left + width * 0.5f;
        float halfWidth = width * 0.5f;

        for (int i = _set.Windows.Count - 1; i >= 0; i--)
        {
            var w = _set.Windows[i];
            float fromX = centerX + (float)w.Early / maxWindow * halfWidth;
            float toX = centerX + (float)w.Late / maxWindow * halfWidth;
            DrawRect(new Rect2(fromX, top, Math.Max(1, toX - fromX), height),
                _set.ColorOf(i) with { A = 0.16f * alpha });
        }

        DrawRect(new Rect2(centerX - 1, top, 2, height), new Color(1, 1, 1, 0.45f * alpha));

        // 实时平均偏差标记（让玩家立刻看出自己整体偏早还是偏晚）
        if (_offsetCount >= 3)
        {
            float meanX = centerX + (float)(MeanOffset / maxWindow) * halfWidth;
            meanX = Mathf.Clamp(meanX, left + 1, left + width - 2);
            DrawRect(new Rect2(meanX - 1, top, 2, height), Ui.Pink with { A = 0.95f * alpha });
        }

        foreach (var e in _entries)
        {
            float x = centerX + (float)(e.Offset / maxWindow) * halfWidth;
            x = Mathf.Clamp(x, left, left + width - 1);

            float a = Mathf.Clamp(1f - (float)(e.Age / EntryLife), 0f, 1f);
            var color = _set.ColorOf(e.Judge) with { A = (0.15f + a * 0.85f) * alpha };
            DrawRect(new Rect2(x - 1, top + 4, 2, height - 8), color);
        }

        var font = GetThemeDefaultFont();
        if (font == null) return;

        DrawString(font, new Vector2(left + 6, top + height - 6),
            $"-{maxWindow:0}ms", HorizontalAlignment.Left, 70, 13,
            new Color(1, 1, 1, 0.45f * alpha));
        DrawString(font, new Vector2(left + width - 76, top + height - 6),
            $"+{maxWindow:0}ms", HorizontalAlignment.Right, 70, 13,
            new Color(1, 1, 1, 0.45f * alpha));

        if (_offsetCount >= 3)
        {
            string stats = $"AVG {MeanOffset:+0.0;-0.0;0.0}ms   UR {UnstableRate:0}";
            DrawString(font, new Vector2(left + 6, top - 6), stats,
                HorizontalAlignment.Left, width - 12, 13, Ui.Pink with { A = 0.85f * alpha });
        }
    }
}
