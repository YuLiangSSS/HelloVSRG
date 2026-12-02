using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.UI;

/// <summary>
/// 数值滑条。自绘，保证在暗色主题下外观可控（Godot 的 HSlider 主题项不好覆盖）。
///
/// 交互（高精度友好）：
/// - 单击滑条 = 选中它，周边出现高亮边框；只有被选中的滑条才能拖动圆形手柄，避免误触。
/// - 选中后可用鼠标滚轮按「一格 = 一个步长」微调（上滚 +step，下滚 -step）。
/// - 选中后可用方向键微调：↑ / → = +step，↓ / ← = -step。
/// - 再次点击选中滑条并按住即可拖动；点击别处或按 Esc 取消选中。
/// </summary>
public sealed partial class ValueSlider : Control
{
    private double _value;
    private bool _dragging;
    private bool _hover;

    /// <summary>全局唯一「已选中」的滑条（用来互斥选中状态）。</summary>
    private static ValueSlider? _selected;

    public double MinValue { get; set; }
    public double MaxValue { get; set; } = 1.0;
    public double Step { get; set; }
    public string Suffix { get; set; } = "";

    /// <summary>数值变化后触发（拖动过程中连续触发）。</summary>
    public event Action<double>? ValueChanged;

    /// <summary>用户开始/结束拖动时触发（拖动中 = true）。</summary>
    public event Action<bool>? DragEnded;

    /// <summary>本次滚轮/按键调整一次所走的步长；&lt;=0 时自动用 (Max-Min)/100 或 1。</summary>
    public double NudgeStep { get; set; }

    /// <summary>
    /// 组件的默认值。设置后：当当前值 ≠ 默认值时，右上角会显示「恢复默认」旋转提示，
    /// 右键双击（或点该提示）即可恢复默认值。为 null 表示不启用。
    /// </summary>
    public double? DefaultValue { get; set; }

    public bool HasDefault => DefaultValue.HasValue;

    public bool IsAtDefault => HasDefault && Math.Abs(_value - DefaultValue!.Value) < 0.000001;

    /// <summary>最近一次右键按下时刻（用于识别「右键双击」）。</summary>
    private ulong _lastRightClickMs;

    /// <summary>右上角「恢复默认」提示的点击区域。</summary>
    private Rect2 ResetIconRect => new(Size.X - 20, 2, 16, 16);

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

    private const float TrackHeight = 3;
    private const float GrabberRadius = 9;
    private const float FramePad = 4;

    /// <summary>是否处于选中状态（选中后才有边框、可用滚轮/方向键、可拖动）。</summary>
    public bool IsSelected => _selected == this;

    public ValueSlider()
    {
        // 留出边框的绘制空间
        CustomMinimumSize = new Vector2(240, 36);
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.All;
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

    /// <summary>便捷：设置默认值（初始化时按出厂值调用一次）。会自动对齐到步长网格，避免与显示值不一致。</summary>
    public ValueSlider WithDefault(double defaultValue)
    {
        DefaultValue = Step > 0 ? Math.Round(defaultValue / Step) * Step : defaultValue;
        QueueRedraw();
        return this;
    }

    /// <summary>恢复到默认值，并触发一次 ValueChanged（供外部持久化）。</summary>
    public void ResetToDefault()
    {
        if (!HasDefault) return;
        double clamped = Math.Clamp(DefaultValue!.Value, MinValue, MaxValue);
        if (Step > 0) clamped = Math.Round(clamped / Step) * Step;
        if (Math.Abs(clamped - _value) < 0.000001) return;
        _value = clamped;
        QueueRedraw();
        ValueChanged?.Invoke(_value);
    }

    private float TrackLeft => GrabberRadius + FramePad;
    private float TrackRight => Size.X - GrabberRadius - FramePad;
    private float TrackY => Size.Y * 0.5f;

    private double Ratio => MaxValue <= MinValue ? 0 : (_value - MinValue) / (MaxValue - MinValue);

    private float GrabberX => Mathf.Lerp(TrackLeft, TrackRight, (float)Ratio);

    // ---------- 选中状态 ----------

    private void Select()
    {
        if (_disabled) return;
        if (_selected == this) return;

        _selected = this;
        if (!HasFocus()) GrabFocus();
        QueueRedraw();
    }

    private void Deselect()
    {
        if (_selected != this) return;
        _selected = null;
        if (HasFocus()) ReleaseFocus();
        _dragging = false;
        QueueRedraw();
    }

    /// <summary>一次微调的有效步长。</summary>
    private double EffectiveNudge()
    {
        if (NudgeStep > 0) return NudgeStep;
        if (Step > 0) return Step;
        return MaxValue > MinValue ? (MaxValue - MinValue) / 100.0 : 1.0;
    }

    /// <summary>按一个步长增减数值并触发回调。</summary>
    private void Nudge(int sign)
    {
        double step = EffectiveNudge();
        double next = Math.Clamp(_value + sign * step, MinValue, MaxValue);
        if (Step > 0) next = Math.Round(next / Step) * Step;
        next = Math.Clamp(next, MinValue, MaxValue);
        if (Math.Abs(next - _value) < 0.000001) return;
        _value = next;
        QueueRedraw();
        ValueChanged?.Invoke(_value);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (_disabled) return;

        // 方向键：选中状态下按步长微调（↑/→ +，↓/← -）
        if (@event is InputEventKey key && key.Pressed)
        {
            if (!IsSelected) return;
            switch (key.Keycode)
            {
                case Key.Up:
                case Key.Right:
                    Nudge(+1);
                    AcceptEvent();
                    return;
                case Key.Down:
                case Key.Left:
                    Nudge(-1);
                    AcceptEvent();
                    return;
                case Key.Escape:
                    Deselect();
                    AcceptEvent();
                    return;
            }
            return;
        }

        if (@event is InputEventMouseButton mb)
        {
            // 滚轮：仅选中后生效，一格一个步长
            if (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelDown)
            {
                if (!IsSelected) return;
                if (mb.Pressed) Nudge(mb.ButtonIndex == MouseButton.WheelUp ? +1 : -1);
                AcceptEvent();
                return;
            }

            if (mb.ButtonIndex == MouseButton.Right)
            {
                // 右键双击 = 恢复默认值
                if (mb.Pressed && HasDefault && !IsAtDefault)
                {
                    ulong now = Time.GetTicksMsec();
                    if (now - _lastRightClickMs <= 400)
                    {
                        _lastRightClickMs = 0;
                        ResetToDefault();
                    }
                    else _lastRightClickMs = now;
                }
                AcceptEvent();
                return;
            }

            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    // 点击右上角「恢复默认」提示
                    if (HasDefault && !IsAtDefault && ResetIconRect.HasPoint(mb.Position))
                    {
                        ResetToDefault();
                        AcceptEvent();
                        return;
                    }

                    if (!IsSelected)
                    {
                        // 防误触开启时第一次点击只选中；关闭时点击即直接调整。
                        Select();
                        if (Settings.SliderGuard)
                        {
                            AcceptEvent();
                            return;
                        }
                    }

                    // 已选中（或防误触关闭）：开始拖动
                    _dragging = true;
                    DragEnded?.Invoke(true);
                    ApplyFromX(mb.Position.X);
                    AcceptEvent();
                }
                else if (_dragging)
                {
                    _dragging = false;
                    DragEnded?.Invoke(false);
                    AcceptEvent();
                }
                return;
            }
        }

        if (@event is InputEventMouseMotion mm)
        {
            if (_dragging && IsSelected) ApplyFromX(mm.Position.X);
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
        else if (what == NotificationFocusExit)
        {
            // 失焦（点到别处）就取消选中，边框消失、不再响应滚轮/方向键
            if (_selected == this)
            {
                _selected = null;
                _dragging = false;
                QueueRedraw();
            }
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

        // 选中边框：整个滑条外圈一圈高亮
        if (IsSelected)
        {
            var frame = new Rect2(1, 1, Size.X - 2, Size.Y - 2);
            DrawRect(frame, new Color(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B, 0.10f));
            DrawRect(frame, Ui.Accent, false, 2f);
        }

        // SIGNAL 滑条：细线轨道 + 竖向切角手柄，而不是圆点 + 粗槽。
        DrawRect(new Rect2(left, y - TrackHeight / 2, right - left, TrackHeight),
            new Color("4a4033") with { A = dim });

        if (gx > left)
            DrawRect(new Rect2(left, y - TrackHeight / 2, gx - left, TrackHeight), Ui.Accent);

        bool active = IsSelected || _dragging || _hover;
        var handle = new Rect2(gx - 4, y - 9, 8, 18);
        DrawRect(handle.Grow(2), Ui.Bg with { A = dim });
        DrawRect(handle, active ? Colors.White : Ui.Accent);
        DrawRect(new Rect2(handle.Position.X + 3, handle.Position.Y + 5, 2, 8), Ui.Bg);

        // 两端短刻度，让范围更直观。
        DrawRect(new Rect2(left - 2, y - 5, 1, 10), new Color(1, 0.95f, 0.86f, 0.28f));
        DrawRect(new Rect2(right + 1, y - 5, 1, 10), new Color(1, 0.95f, 0.86f, 0.28f));

        // 右上角「恢复默认」旋转提示：仅当值 ≠ 默认值时显示
        if (HasDefault && !IsAtDefault)
        {
            Rect2 r = ResetIconRect;
            Vector2 center = r.Position + new Vector2(r.Size.X * 0.5f, r.Size.Y * 0.5f);
            Color color = Ui.Accent;
            DrawCircle(center, r.Size.X * 0.5f, new Color(Ui.Bg.R, Ui.Bg.G, Ui.Bg.B, 0.85f));

            float radius = r.Size.X * 0.30f;
            DrawArc(center, radius, Mathf.DegToRad(-55), Mathf.DegToRad(235), 20, color, 1.8f, true);

            float endRad = Mathf.DegToRad(-55);
            Vector2 tip = center + new Vector2(Mathf.Cos(endRad) * radius, Mathf.Sin(endRad) * radius);
            DrawLine(tip + new Vector2(-3, 0), tip + new Vector2(2.5f, -3.5f), color, 1.8f, true);
            DrawLine(tip + new Vector2(-3, 0), tip + new Vector2(1.5f, 3.5f), color, 1.8f, true);
        }
    }
}
