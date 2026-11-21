using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>自绘歌曲列表的一行：标题行或歌曲行，可包含多段不同颜色的文字。</summary>
public sealed class SongListRow
{
    public bool IsHeader;
    public int VisibleIndex = -1; // 歌曲行的 _visible 下标；标题行为 -1
    public string RawText = "";
    public readonly List<(string Text, Color Color)> Segments = new();
}

/// <summary>
/// 自绘歌曲列表：一个 CanvasItem 用 DrawString 逐段上色绘制所有行（星星数字也能分色），
/// 逐行只用 DrawRect/DrawString，不创建任何 StyleBox，滚动只移动绘制偏移，开销极低。
/// 自身带裁剪、滚轮与右侧滚动条（自绘）。
/// </summary>
public sealed partial class SongListView : Control
{
    private readonly List<SongListRow> _rows = new();
    private Func<int, SongListRow>? _rowProvider;
    private int _providerCount;
    private float _scrollY;
    private int _hover = -1;
    private int _selected = -1;
    private bool _draggingThumb;
    private float _dragGrab;

    private ulong _lastClickMs;
    private int _lastClickRow = -1;

    public event Action<int>? RowSelected;
    public event Action<int>? RowActivated;

    /// <summary>在某行上按下右键（用于弹出右键菜单；不改当前选中）。</summary>
    public event Action<int>? RowRightClicked;

    public float RowHeight { get; set; } = 42f;
    public int RowFontSize { get; set; } = 18;

    public int RowCount => _rowProvider != null ? _providerCount : _rows.Count;
    public int SelectedIndex => _selected;
    public SongListRow GetRow(int i)
    {
        if (i < 0 || i >= RowCount) return new SongListRow();
        return _rowProvider != null ? _rowProvider(i) : _rows[i];
    }

    public string GetText(int i) => i >= 0 && i < RowCount ? GetRow(i).RawText : "";

    private static readonly Color BgCol = new("10141b");
    private static readonly Color SelCol = new("1b3442");
    private static readonly Color HoverCol = new("18222d");
    private static readonly Color HeaderCol = new("7f8ea6");
    private static readonly Color TrackCol = new(1, 1, 1, 0.06f);
    private static readonly Color ThumbCol = new(1, 1, 1, 0.22f);

    private const float PadX = 12f;
    private const float ScrollbarW = 10f;

    public SongListView()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.All;
        CustomMinimumSize = new Vector2(0, 40);
        Resized += OnResized;
    }

    private void OnResized()
    {
        _scrollY = Math.Clamp(_scrollY, 0, MaxScroll);
        QueueRedraw();
    }

    private float ContentHeight => RowCount * RowHeight;
    private float MaxScroll => Mathf.Max(0, ContentHeight - Size.Y);

    // ---------- 数据 ----------

    public void Clear()
    {
        _rows.Clear();
        _rowProvider = null;
        _providerCount = 0;
        _selected = -1;
        _hover = -1;
        _scrollY = 0;
        QueueRedraw();
    }

    /// <summary>
    /// 数据源模式：列表只保存行数，滚动/绘制时按需生成可见行。
    /// 大曲库（数万首）下不再一次性创建几万个字符串对象。
    /// </summary>
    public void SetProvider(int count, Func<int, SongListRow> provider)
    {
        _rows.Clear();
        _rowProvider = provider;
        _providerCount = Math.Max(0, count);
        _selected = -1;
        _hover = -1;
        _scrollY = 0;
        QueueRedraw();
    }

    /// <summary>让当前可见行按最新状态重绘（预计算完成后用）。</summary>
    public void RefreshRows() => QueueRedraw();

    public int AddRow(SongListRow row)
    {
        _rows.Add(row);
        _scrollY = Math.Clamp(_scrollY, 0, MaxScroll);
        QueueRedraw();
        return _rows.Count - 1;
    }

    public void SetRow(int i, SongListRow row)
    {
        if (_rowProvider != null || i < 0 || i >= _rows.Count) return;
        _rows[i] = row;
        QueueRedraw();
    }

    public void SelectRow(int i, bool ensureVisible)
    {
        _selected = i;
        if (ensureVisible) EnsureRowVisible(i);
        QueueRedraw();
    }

    public void EnsureRowVisible(int i)
    {
        if (i < 0 || i >= RowCount) return;
        float top = i * RowHeight;
        float bottom = top + RowHeight;
        if (top < _scrollY) _scrollY = top;
        else if (bottom > _scrollY + Size.Y) _scrollY = bottom - Size.Y;
        _scrollY = Math.Clamp(_scrollY, 0, MaxScroll);
        QueueRedraw();
    }

    private int RowAt(float yLocal)
    {
        if (RowCount == 0) return -1;
        int i = (int)Math.Floor((yLocal + _scrollY) / RowHeight);
        return i >= 0 && i < RowCount ? i : -1;
    }

    private bool InScrollbar(Vector2 p) => MaxScroll > 0 && p.X >= Size.X - ScrollbarW;

    private Rect2 ThumbRect()
    {
        float trackH = Size.Y;
        float thumbH = Mathf.Max(28f, trackH * (trackH / Mathf.Max(1f, ContentHeight)));
        float maxThumbY = trackH - thumbH;
        float y = MaxScroll <= 0 ? 0 : (_scrollY / MaxScroll) * maxThumbY;
        return new Rect2(Size.X - ScrollbarW + 2, y, ScrollbarW - 4, thumbH);
    }

    // ---------- 输入 ----------

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelDown)
            {
                if (MaxScroll > 0)
                {
                    _scrollY = Math.Clamp(_scrollY + (mb.ButtonIndex == MouseButton.WheelUp ? -RowHeight * 3 : RowHeight * 3),
                        0, MaxScroll);
                    QueueRedraw();
                }
                AcceptEvent();
                return;
            }

            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.Pressed)
                {
                    int row = RowAt(mb.Position.Y);
                    if (row >= 0)
                    {
                        // 右键不改变当前选中（osu 同款），只把行号交给外层弹菜单
                        _lastClickMs = 0;
                        _lastClickRow = -1;
                        RowRightClicked?.Invoke(row);
                    }
                    AcceptEvent();
                }
                return;
            }

            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    if (InScrollbar(mb.Position))
                    {
                        var thumb = ThumbRect();
                        if (thumb.HasPoint(mb.Position))
                        {
                            _draggingThumb = true;
                            _dragGrab = mb.Position.Y - thumb.Position.Y;
                        }
                        else
                        {
                            // 点空白滚动条 → 跳到对应位置
                            _scrollY = Mathf.Clamp((mb.Position.Y / Mathf.Max(1f, Size.Y)) * ContentHeight - Size.Y * 0.5f, 0, MaxScroll);
                            QueueRedraw();
                        }
                        AcceptEvent();
                        return;
                    }

                    int row = RowAt(mb.Position.Y);
                    if (row >= 0)
                    {
                        ulong now = Time.GetTicksMsec();
                        bool dbl = (now - _lastClickMs <= 380) && _lastClickRow == row;
                        _lastClickMs = now;
                        _lastClickRow = row;

                        _selected = row;
                        QueueRedraw();
                        RowSelected?.Invoke(row);
                        if (dbl) RowActivated?.Invoke(row);
                    }
                    AcceptEvent();
                }
                else
                {
                    _draggingThumb = false;
                }
                return;
            }
        }

        if (@event is InputEventMouseMotion mm)
        {
            if (_draggingThumb)
            {
                float trackH = Size.Y;
                float thumbH = ThumbRect().Size.Y;
                float maxThumbY = Mathf.Max(1f, trackH - thumbH);
                float y = Mathf.Clamp(mm.Position.Y - _dragGrab, 0, maxThumbY);
                _scrollY = (y / maxThumbY) * MaxScroll;
                QueueRedraw();
                return;
            }

            int row = RowAt(mm.Position.Y);
            if (row != _hover)
            {
                _hover = row;
                QueueRedraw();
            }
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hover != -1)
        {
            _hover = -1;
            QueueRedraw();
        }
    }

    // ---------- 绘制 ----------

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 4 || size.Y < 4) return;

        DrawRect(new Rect2(Vector2.Zero, size), BgCol);

        var font = GetThemeDefaultFont();
        if (font == null || RowCount == 0)
        {
            DrawScrollbar();
            return;
        }

        float viewW = size.X - (MaxScroll > 0 ? ScrollbarW : 0);
        int fs = RowFontSize;
        int first = Mathf.Clamp((int)Math.Floor(_scrollY / RowHeight), 0, RowCount - 1);
        int last = Mathf.Clamp((int)Math.Floor((_scrollY + size.Y) / RowHeight), 0, RowCount - 1);

        float ascent = font.GetAscent(fs);
        float descent = font.GetDescent(fs);

        for (int i = first; i <= last; i++)
        {
            float top = i * RowHeight - _scrollY;
            var rect = new Rect2(0, top, viewW, RowHeight);

            if (i == _selected) DrawRect(rect, SelCol);
            else if (i == _hover) DrawRect(rect, HoverCol);

            var row = GetRow(i);
            float baseline = top + (RowHeight - (ascent + descent)) * 0.5f + ascent;

            if (row.IsHeader)
            {
                DrawString(font, new Vector2(PadX, baseline), row.RawText,
                    HorizontalAlignment.Left, viewW - PadX * 2, fs, HeaderCol);
                continue;
            }

            if (row.Segments.Count == 0)
            {
                DrawString(font, new Vector2(PadX, baseline), row.RawText,
                    HorizontalAlignment.Left, viewW - PadX * 2, fs, Ui.Text);
                continue;
            }

            float x = PadX;
            foreach (var (text, color) in row.Segments)
            {
                if (text.Length == 0) continue;
                DrawString(font, new Vector2(x, baseline), text, HorizontalAlignment.Left, -1, fs, color);
                x += font.GetStringSize(text, HorizontalAlignment.Left, -1, fs).X;
                if (x > viewW) break;
            }
        }

        DrawScrollbar();
    }

    private void DrawScrollbar()
    {
        if (MaxScroll <= 0) return;
        DrawRect(new Rect2(Size.X - ScrollbarW + 2, 0, ScrollbarW - 4, Size.Y), TrackCol);
        DrawRect(ThumbRect(), ThumbCol);
    }
}
