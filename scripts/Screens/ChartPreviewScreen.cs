using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 全谱预览覆盖页：把整首谱面的所有轨道一次性画成缩略图，
/// 用来一眼看清谱面密度分布（对齐 osu!/Rizu 的谱面预览）。
///
/// 交互：滚轮缩放、拖动平移、点击关闭。
/// </summary>
public sealed partial class ChartPreviewScreen : Screen
{

    /// <summary>有自定义返回回调就用它，否则走导航栈。</summary>
    protected override void Back()
    {
        if (OnBack != null) { OnBack(); return; }
        base.Back();
    }
    private ChartInfo _chart = null!;
    private ChartNote[] _notes = Array.Empty<ChartNote>();

    /// <summary>每秒对应多少像素高度（缩放）。</summary>
    private float _pixelsPerSecond = 260f;

    /// <summary>垂直滚动偏移（像素）。</summary>
    private float _scrollY;

    private Label _infoLabel = null!;
    private Control _canvas = null!;

    private bool _dragging;
    private Vector2 _dragStartMouse;
    private float _dragStartScroll;

    public Action? OnBack { get; set; }

    public void Setup(ChartInfo chart)
    {
        _chart = chart;
        _notes = chart.Notes;
    }

    protected override void Build()
    {
        // 顶栏
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 46) };
        header.AddThemeConstantOverride("separation", 12);
        column.AddChild(header);

        var back = Ui.MakeButton(Ui.T("common.back"), () => Back(), 16);
        back.CustomMinimumSize = new Vector2(120, 42);
        header.AddChild(back);

        header.AddChild(Ui.MakeLabel(_chart.Title, 22, Colors.White));

        var diff = Ui.MakeLabel($"{_chart.Artist}   {_chart.DiffTag}", 14, TextDim);
        diff.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(diff);

        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _infoLabel = Ui.MakeLabel("", 13, TextDim);
        _infoLabel.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(_infoLabel);

        // 预览画布
        var holder = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        holder.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(holder);

        _canvas = new PreviewCanvas(this) { ClipContents = true };
        Ui.Fill(_canvas);
        holder.AddChild(_canvas);

        RefreshInfo();
        _canvas.QueueRedraw();
    }

    private void RefreshInfo()
    {
        double last = _notes.Length > 0 ? _notes[^1].EndTime : 0;
        int holds = 0;
        foreach (var n in _notes) if (n.IsHold) holds++;

        _infoLabel.Text = Ui.T("preview.info",
            _notes.Length, holds, _chart.KeyCount, TimeText(last / 1000.0),
            $"{_pixelsPerSecond:0}");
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
            return;
        }

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            {
                Zoom(1.15f, mb.Position);
                AcceptEvent();
            }
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
            {
                Zoom(1f / 1.15f, mb.Position);
                AcceptEvent();
            }
            else if (mb.ButtonIndex == MouseButton.Left)
            {
                _dragging = mb.Pressed;
                _dragStartMouse = mb.Position;
                _dragStartScroll = _scrollY;
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseMotion mm && _dragging)
        {
            _scrollY = _dragStartScroll - (mm.Position.Y - _dragStartMouse.Y);
            ClampScroll();
            _canvas.QueueRedraw();
        }
    }

    private void Zoom(float factor, Vector2 anchor)
    {
        float before = _pixelsPerSecond;
        _pixelsPerSecond = Mathf.Clamp(_pixelsPerSecond * factor, 8f, 2000f);

        // 以鼠标位置为中心缩放
        float localY = anchor.Y - _canvas.Position.Y;
        float focusMs = (localY + _scrollY) / before * 1000f;
        _scrollY = focusMs / 1000f * _pixelsPerSecond - localY;

        ClampScroll();
        RefreshInfo();
        _canvas.QueueRedraw();
    }

    private void ClampScroll()
    {
        float total = (float)(TotalMs() / 1000.0) * _pixelsPerSecond;
        _scrollY = Mathf.Clamp(_scrollY, -_canvas.Size.Y * 0.2f, Mathf.Max(0, total - _canvas.Size.Y * 0.4f));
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
            if (size.X < 50 || size.Y < 50) return;

            DrawRect(new Rect2(Vector2.Zero, size), new Color(0.03f, 0.04f, 0.06f, 1f));

            int keys = Math.Max(1, _owner._chart.KeyCount);

            // 轨道之间留出明显空隙，让每一列能分开看
            float padding = size.X * 0.03f;
            float laneSpan = (size.X - padding * 2) / keys;
            // 空隙占列宽的 22%（至少 2px，至多 10px）
            float gap = Mathf.Clamp(laneSpan * 0.22f, 2f, 10f);
            float noteW = Mathf.Max(1f, laneSpan - gap);

            // 先画轨道底（每列一条竖向色带，列间能看出分隔）
            for (int i = 0; i < keys; i++)
            {
                float x = padding + i * laneSpan + gap * 0.5f;
                DrawRect(new Rect2(x, 0, noteW, size.Y), new Color(1, 1, 1, 0.04f));
            }

            // 音符：时间 → Y
            float pps = _owner._pixelsPerSecond;
            float scroll = _owner._scrollY;
            double totalMs = _owner.TotalMs();

            // 视野内的时间区间（多留一点缓冲）
            double viewStartMs = scroll / pps * 1000.0;
            double viewEndMs = (scroll + size.Y) / pps * 1000.0;

            var notes = _owner._notes;
            int drawn = 0;

            foreach (var note in notes)
            {
                if (note.EndTime < viewStartMs) continue;
                if (note.Time > viewEndMs) break;   // 已按时间排序，可以提前结束

                float y = (float)(note.Time / 1000.0 * pps - scroll);
                float x = padding + note.Column * laneSpan + gap * 0.5f;
                var color = ColumnColors.Get(keys, note.Column);

                if (note.IsHold)
                {
                    float endY = (float)(note.EndTime / 1000.0 * pps - scroll);
                    float top = Math.Min(y, endY);
                    float height = Math.Max(1.5f, Math.Abs(endY - y));

                    // 长条体：半透明填充（比音符淡，便于区分）
                    DrawRect(new Rect2(x + noteW * 0.15f, top, noteW * 0.7f, height),
                        color with { A = 0.35f });
                    // 头与尾：不透明细条，标出长条边界
                    DrawRect(new Rect2(x, y - 1.5f, noteW, 3f), color);
                    DrawRect(new Rect2(x, endY - 1.5f, noteW, 3f), color with { A = 0.9f });
                }
                else
                {
                    // 音符高度跟着缩放走，但压得更扁一些，避免糊成一片
                    float h = Mathf.Clamp(pps * 0.006f, 2f, 7f);
                    DrawRect(new Rect2(x, y - h * 0.5f, noteW, h), color);
                }

                drawn++;
            }

            // 底部信息
            var font = GetThemeDefaultFont();
            if (font != null)
            {
                string hint = Loc.T("preview.hint");
                DrawString(font, new Vector2(padding, size.Y - 12), hint,
                    HorizontalAlignment.Left, size.X - padding * 2, 13, new Color(1, 1, 1, 0.35f));

                DrawString(font, new Vector2(size.X - padding - 200, size.Y - 12),
                    TimeText(viewStartMs / 1000.0),
                    HorizontalAlignment.Right, 200, 13, new Color(1, 1, 1, 0.45f));

                _ = totalMs;
            }
        }
    }
}