using Godot;

using System;

using HelloVSRG.UI;

namespace HelloVSRG.UI;

/// <summary>数值滑条。自绘，保证在暗色主题下外观可控（Godot 的 HSlider 主题项不好覆盖）。</summary>
public sealed partial class ValueSlider : Control
{
    private double _value;
    private bool _dragging;
    private bool _hover;

    public double MinValue { get; set; }
    public double MaxValue { get; set; } = 1.0;
    public double Step { get; set; }
    public string Suffix { get; set; } = "";

    /// <summary>数值变化后触发（拖动过程中连续触发）。</summary>
    public event Action<double>? ValueChanged;

    /// <summary>用户开始/结束拖动时触发（拖动中 = true）。</summary>
    public event Action<bool>? DragEnded;

    private bool _disabled;

    /// <summary>禁用后不响应输入，绘制也变暗。</summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            _disabled = value;
            QueueRedraw();
        }
    }

    /// <summary>设置面板里可能用 Enabled 语义，两者等价。</summary>
    public bool Enabled
    {
        get => !_disabled;
        set => Disabled = !value;
    }

    private const float TrackHeight = 8;
    private const float GrabberRadius = 9;

    public ValueSlider()
    {
        CustomMinimumSize = new Vector2(240, 32);
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.None;
    }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, MinValue, MaxValue);
            if (Step > 0) clamped = Math.Round(clamped / Step) * Step;
            if (Math.Abs(clamped - _value) < 0.000001) return;
            _value = clamped;
            QueueRedraw();
        }
    }

    /// <summary>只改显示，不触发 ValueChanged。</summary>
    public void SetValueSilent(double value)
    {
        double clamped = Math.Clamp(value, MinValue, MaxValue);
        if (Step > 0) clamped = Math.Round(clamped / Step) * Step;
        _value = clamped;
        QueueRedraw();
    }

    private float TrackLeft => GrabberRadius;
    private float TrackRight => Size.X - GrabberRadius;
    private float TrackY => Size.Y * 0.5f;

    private double Ratio => MaxValue <= MinValue ? 0 : (_value - MinValue) / (MaxValue - MinValue);

    private float GrabberX => Mathf.Lerp(TrackLeft, TrackRight, (float)Ratio);

    public override void _GuiInput(InputEvent @event)
    {
        if (_disabled) return;

        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                _dragging = true;
                DragEnded?.Invoke(true);
                ApplyFromX(mb.Position.X);
                AcceptEvent();
            }
            else
            {
                _dragging = false;
                DragEnded?.Invoke(false);
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseMotion mm)
        {
            if (_dragging) ApplyFromX(mm.Position.X);
            else
            {
                bool hover = Math.Abs(mm.Position.Y - TrackY) < 16;
                if (hover != _hover) { _hover = hover; QueueRedraw(); }
            }
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit)
        {
            _hover = false;
            QueueRedraw();
        }
    }

    private void ApplyFromX(float x)
    {
        float ratio = Size.X <= 1 ? 0 : Mathf.Clamp((x - TrackLeft) / Mathf.Max(1, TrackRight - TrackLeft), 0, 1);
        double raw = MinValue + ratio * (MaxValue - MinValue);
        if (Step > 0) raw = Math.Round(raw / Step) * Step;
        raw = Math.Clamp(raw, MinValue, MaxValue);

        if (Math.Abs(raw - _value) < 0.000001)
        {
            QueueRedraw();
            return;
        }

        _value = raw;
        QueueRedraw();
        ValueChanged?.Invoke(_value);
    }

    public override void _Draw()
    {
        var dim = _disabled ? 0.4f : 1f;
        float y = TrackY;
        float left = TrackLeft;
        float right = TrackRight;
        float gx = GrabberX;

        // 槽
        DrawRect(new Rect2(left, y - TrackHeight / 2, right - left, TrackHeight), new Color("39465a") with { A = dim });

        // 已填充部分
        if (gx > left)
            DrawRect(new Rect2(left, y - TrackHeight / 2, gx - left, TrackHeight), Ui.AccentDim);

        // 手柄
        DrawCircle(new Vector2(gx, y), GrabberRadius, _hover || _dragging ? Colors.White : Ui.Accent);
        DrawCircle(new Vector2(gx, y), GrabberRadius - 3, Ui.Bg);

        // 两端小刻度，让范围更直观
        DrawRect(new Rect2(left - 1, y - 4, 2, 8), new Color(1, 1, 1, 0.25f));
        DrawRect(new Rect2(right - 1, y - 4, 2, 8), new Color(1, 1, 1, 0.25f));
    }
}
