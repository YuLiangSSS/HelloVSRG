using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 全谱预览覆盖页：把整首谱面「折叠」成左右多列的缩略图。
///
/// 布局思路（对齐 Rizu/DJMAX 那种一屏看完整首的谱面预览）：
/// - 整个时间轴被切成 <c>列数</c> 个时间片，从左到右排成一列列；
/// - 每一列内部，纵向 = 该时间片内的时间（上早下晚），横向 = 该时间片内的各 key 轨道；
/// - 音符画成小色块，长条画成竖向色条（跨片的会长条自动延伸到下一列）。
/// 这样不用滚动就能一眼看全谱面的密度与分布。
/// </summary>
public sealed partial class ChartPreviewScreen : Screen
{
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }

    private ChartInfo _chart = null!;
    private ChartNote[] _notes = Array.Empty<ChartNote>();

    private Label _infoLabel = null!;
    private Control _canvas = null!;

    public Action? OnBack { get; set; }

    public void Setup(ChartInfo chart)
    {
        _chart = chart;
        _notes = chart.Notes;
    }

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(_chart.Title, () => Back(), out var trailing, titleSize: 22);

        var diff = Ui.MakeLabel($"{_chart.Artist}   {_chart.DiffTag}", 14, TextDim);
        diff.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(diff);
        column.AddChild(header);

        // 概览胶囊：判定集 / BPM 未知 / 最佳成绩
        trailing.AddChild(Ui.MakeChip($"{_chart.KeyCount}K", Ui.Accent, 13));
        trailing.AddChild(Ui.MakeChip(Ui.T("preview.odChip", $"{_chart.OverallDifficulty:0.#}"), Ui.AccentDim, 13));

        var best = ScoreStore.BestOverall(_chart.ChartPath);
        if (best != null)
            trailing.AddChild(Ui.MakeChip("★ " + $"{best.Score:0000000}", Ui.Pink, 13));

        var star = ChartDifficulty.For(_chart, new GameMods());
        string starText = ChartDifficulty.FormatStars(star);
        if (starText.Length > 0)
            trailing.AddChild(Ui.MakeChip(starText, Ui.AccentDim, 13));

        if (_chart.HasSv)
            trailing.AddChild(Ui.MakeChip(Ui.T("preview.svChip", _chart.ScrollVelocities.Length), Ui.Pink, 13));

        _infoLabel = Ui.MakeLabel("", 13, TextDim);
        _infoLabel.VerticalAlignment = VerticalAlignment.Center;
        trailing.AddChild(_infoLabel);

        var holder = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        holder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(holder);

        _canvas = new PreviewCanvas(this) { ClipContents = true };
        Ui.Fill(_canvas);
        holder.AddChild(_canvas);

        // 底部密度曲线：一眼看出谱面的高潮段与休息段
        column.AddChild(new NpsGraph
        {
            Notes = _notes,
            TotalMs = TotalMs(),
            CustomMinimumSize = new Vector2(0, 84),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        });

        RefreshInfo();
        _canvas.QueueRedraw();
    }

    private void RefreshInfo()
    {
        double last = 0;
        int holds = 0;
        foreach (var n in _notes) { last = Math.Max(last, n.EndTime); if (n.IsHold) holds++; }

        double seconds = last / 1000.0;
        double nps = seconds > 0.01 ? _notes.Length / seconds : 0;

        _infoLabel.Text = Ui.T("preview.info",
            _notes.Length, holds, _chart.KeyCount, TimeText(seconds))
            + "   ·   " + Ui.T("preview.nps", $"{nps:0.##}");
    }

    private static string TimeText(double seconds)
        => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

    /// <summary>谱面总时长（毫秒）。</summary>
    private double TotalMs()
    {
        double last = 0;
        foreach (var n in _notes) last = Math.Max(last, n.EndTime);
        return Math.Max(1000, last);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            Back();
            AcceptEvent();
        }
    }

    // ---------- 绘制 ----------

    private sealed partial class PreviewCanvas : Control
    {
        private readonly ChartPreviewScreen _owner;

        public PreviewCanvas(ChartPreviewScreen owner)
        {
            _owner = owner;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var size = Size;
            if (size.X < 80 || size.Y < 80) return;

            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.03f, 0.04f, 0.06f, 1f));

            int keys = Math.Max(1, _owner._chart.KeyCount);
            var notes = _owner._notes;
            double totalMs = _owner.TotalMs();

            // 列宽目标 ~ 58px：整个宽度铺满，整首谱面一屏看全，无需滚动
            const float TargetColWidth = 58f;
            int columns = Mathf.Clamp(Mathf.RoundToInt(size.X / TargetColWidth), 4, 96);
            float colW = size.X / columns;
            double sliceMs = totalMs / columns;

            const float padY = 6f;
            float drawH = size.Y - padY * 2;

            // 每列内部的轨道布局
            float laneGap = Mathf.Clamp(colW * 0.12f, 1f, 6f);
            float laneW = (colW - laneGap) / keys;
            float noteW = Mathf.Max(1.5f, laneW - laneGap);
            float noteH = Mathf.Clamp(drawH / 240f, 2.5f, 6f);

            bool holdCap = ColumnColors.HoldCap;

            // 逐列绘制
            for (int c = 0; c < columns; c++)
            {
                double sliceStart = c * sliceMs;
                double sliceEnd = (c + 1) * sliceMs;
                float colX = c * colW;

                // 列背景（交替微差，便于分辨列边界）
                float shade = (c % 2 == 0) ? 0.030f : 0.045f;
                DrawRect(new Rect2(colX, padY, colW - 1, drawH), new Color(1, 1, 1, shade));
            }

            // 音符：逐列扫描。为每列单独遍历（O(列×音符)，一次性静态绘制，可接受）
            for (int c = 0; c < columns; c++)
            {
                double sliceStart = c * sliceMs;
                double sliceEnd = (c + 1) * sliceMs;
                float colX = c * colW;

                foreach (var note in notes)
                {
                    // 长条：取它与本时间片的重叠段；点按：只在本片的头位置画
                    double segStart = note.IsHold ? Math.Max(note.Time, sliceStart) : note.Time;
                    double segEnd = note.IsHold ? Math.Min(note.EndTime, sliceEnd) : note.Time;

                    if (!note.IsHold)
                    {
                        if (note.Time < sliceStart || note.Time >= sliceEnd) continue;
                    }
                    else
                    {
                        // 长条与本片有重叠才画
                        if (note.EndTime < sliceStart || note.Time > sliceEnd) continue;
                    }

                    double t = sliceStart;
                    int lane = Math.Clamp(note.Column, 0, keys - 1);
                    float x = colX + lane * laneW + laneGap * 0.5f;

                    float Y(double timeMs)
                        => padY + (float)((timeMs - t) / sliceMs) * drawH;

                    if (note.IsHold)
                    {
                        float headY = Y(note.Time);
                        float tailY = Y(note.EndTime);
                        float segTop = Y(segStart);
                        float segBottom = Y(segEnd);
                        if (segBottom < segTop) (segTop, segBottom) = (segBottom, segTop);

                        // 面尾 note 开启时，身体两端各外扩半个 note 高，
                        // 使长条色块与同位置的普通 note 上下边缘对齐（头到 note 顶部、尾到 note 底部）
                        var body = ColumnColors.GetBody(keys, lane);
                        float bodyTop = segTop - (holdCap ? noteH * 0.5f : 0f);
                        float bodyBottom = segBottom + (holdCap ? noteH * 0.5f : 0f);
                        bodyTop = Mathf.Max(padY, bodyTop);
                        bodyBottom = Mathf.Min(padY + drawH, bodyBottom);
                        DrawRect(new Rect2(x, bodyTop, noteW, Mathf.Max(1.5f, bodyBottom - bodyTop)), body);

                        // 面尾 note：在头 / 尾所在的那一列各画一个 note 色小方块
                        if (holdCap)
                        {
                            var cap = ColumnColors.Get(keys, lane);
                            if (note.Time >= sliceStart && note.Time < sliceEnd)
                                DrawRect(new Rect2(x, headY - noteH * 0.5f, noteW, noteH), cap);
                            if (note.EndTime >= sliceStart && note.EndTime < sliceEnd)
                                DrawRect(new Rect2(x, tailY - noteH * 0.5f, noteW, noteH), cap);
                        }
                    }
                    else
                    {
                        float center = Y(note.Time);
                        var color = ColumnColors.Get(keys, lane);
                        DrawRect(new Rect2(x, center - noteH * 0.5f, noteW, noteH), color);
                    }
                }
            }

            // 底部提示（带半透明底衬，避免与音符色块糊在一起看不清）
            var font = GetThemeDefaultFont();
            if (font != null)
            {
                string hint = Loc.T("preview.hintFolded");
                DrawRect(new Rect2(0, size.Y - 26, size.X, 26), new Color(0.02f, 0.03f, 0.05f, 0.72f));
                DrawString(font, new Vector2(10, size.Y - 8), hint,
                    HorizontalAlignment.Left, size.X - 20, 12, new Color(1, 1, 1, 0.55f));
            }
        }
    }
}

/// <summary>谱面密度曲线：按秒统计 NPS，画出整首的起伏，方便找高潮段/休息段。</summary>
internal sealed partial class NpsGraph : Control
{
    public ChartNote[] Notes = Array.Empty<ChartNote>();
    public double TotalMs = 1;

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 20 || size.Y < 20 || Notes.Length == 0) return;

        double totalSec = Math.Max(1, TotalMs / 1000.0);
        int buckets = Math.Clamp((int)(size.X / 4), 60, 480);
        var counts = new int[buckets];

        foreach (var n in Notes)
        {
            int b = (int)(n.Time / 1000.0 / totalSec * buckets);
            if (b >= 0 && b < buckets) counts[b]++;
        }

        int max = 1;
        foreach (int c in counts) max = Math.Max(max, c);

        float w = size.X / buckets;
        for (int i = 0; i < buckets; i++)
        {
            float h = counts[i] / (float)max * (size.Y - 18);
            if (h < 0.5f) continue;
            var color = Ui.Accent with { A = 0.55f };
            DrawRect(new Rect2(i * w, size.Y - 14 - h, Math.Max(1f, w - 0.6f), h), color);
        }

        DrawRect(new Rect2(0, size.Y - 14, size.X, 1), new Color(1, 1, 1, 0.12f));

        var font = GetThemeDefaultFont();
        if (font == null) return;
        DrawString(font, new Vector2(2, size.Y - 3),
            Loc.T("preview.npsCurve", $"{Notes.Length / totalSec:0.0}"), HorizontalAlignment.Left,
            size.X - 4, 11, Ui.TextDim);
    }
}
