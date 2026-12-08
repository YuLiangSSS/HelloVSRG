using Godot;

using System;
using System.Globalization;

namespace HelloVSRG.UI;

/// <summary>选歌界面的双手柄难度区间滑条。</summary>
public sealed partial class DifficultyRangeSlider : Control
{
    private const double Maximum = 20.0;
    private const double Step = 0.1;
    private const double MinimumGap = 0.1;
    private const int HandleRadius = 8;

    private double _minimum;
    private double _maximum = Maximum;
    private int _draggedHandle = -1;
    private int _focusedHandle;
    private bool _hover;

    public event Action<double, double>? RangeChanged;

    public double Minimum
    {
        get => _minimum;
        set => SetRange(value, _maximum, false);
    }

    public double UpperBound
    {
        get => _maximum;
        set => SetRange(_minimum, value, false);
    }

    public DifficultyRangeSlider()
    {
        CustomMinimumSize = new Vector2(260, 60);
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.All;
        MouseDefaultCursorShape = CursorShape.Hsize;
    }

    public void SetRange(double minimum, double maximum, bool notify = false)
    {
        double nextMinimum = Math.Clamp(Math.Round(minimum / Step) * Step, 0, Maximum - MinimumGap);
        double nextMaximum = Math.Clamp(Math.Round(maximum / Step) * Step,
            nextMinimum + MinimumGap, Maximum);
        bool changed = Math.Abs(nextMinimum - _minimum) > 0.000001
            || Math.Abs(nextMaximum - _maximum) > 0.000001;
        _minimum = nextMinimum;
        _maximum = nextMaximum;
        QueueRedraw();
        if (notify && changed) RangeChanged?.Invoke(_minimum, _maximum);
    }

    private float TrackLeft => Ui.Px(28);
    private float TrackRight => Size.X - Ui.Px(28);
    private float TrackY => Size.Y - Ui.Px(14);

    private float PositionFor(double value)
    {
        float width = Math.Max(1, TrackRight - TrackLeft);
        return TrackLeft + (float)(value / Maximum) * width;
    }

    private void SetFromX(float x)
    {
        float ratio = Mathf.Clamp((x - TrackLeft) / Math.Max(1, TrackRight - TrackLeft), 0, 1);
        double next = Math.Round(ratio * Maximum / Step) * Step;
        if (_draggedHandle == 0)
            SetRange(Math.Min(next, _maximum - MinimumGap), _maximum, true);
        else if (_draggedHandle == 1)
            SetRange(_minimum, Math.Max(next, _minimum + MinimumGap), true);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true } key)
        {
            if (key.Keycode is Key.Left or Key.Down)
            {
                NudgeFocusedHandle(-1);
                AcceptEvent();
            }
            else if (key.Keycode is Key.Right or Key.Up)
            {
                NudgeFocusedHandle(1);
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            if (mouse.Pressed)
            {
                float minDistance = Math.Abs(mouse.Position.X - PositionFor(_minimum));
                float maxDistance = Math.Abs(mouse.Position.X - PositionFor(_maximum));
                _draggedHandle = minDistance <= maxDistance ? 0 : 1;
                _focusedHandle = _draggedHandle;
                GrabFocus();
                SetFromX(mouse.Position.X);
                AcceptEvent();
            }
            else if (_draggedHandle >= 0)
            {
                _draggedHandle = -1;
                QueueRedraw();
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseMotion motion)
        {
            if (_draggedHandle >= 0)
                SetFromX(motion.Position.X);
            else
            {
                bool hover = new Rect2(Vector2.Zero, Size).HasPoint(motion.Position);
                if (hover != _hover)
                {
                    _hover = hover;
                    QueueRedraw();
                }
            }
            if (_draggedHandle >= 0) AcceptEvent();
        }
    }

    private void NudgeFocusedHandle(int direction)
    {
        if (_focusedHandle == 0)
            SetRange(_minimum + direction * Step, _maximum, true);
        else
            SetRange(_minimum, _maximum + direction * Step, true);
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseButton
            { Pressed: false, ButtonIndex: MouseButton.Left }
            && _draggedHandle >= 0)
        {
            _draggedHandle = -1;
            QueueRedraw();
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
            _draggedHandle = -1;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        float trackY = TrackY;
        float left = TrackLeft;
        float right = TrackRight;
        float minX = PositionFor(_minimum);
        float maxX = PositionFor(_maximum);
        float trackHeight = Ui.Px(4);
        float minLabelX = minX;
        float maxLabelX = maxX;

        float minHalfWidth = ValueBadgeHalfWidth(_minimum, false);
        float maxHalfWidth = ValueBadgeHalfWidth(_maximum, true);
        if (maxX - minX < minHalfWidth + maxHalfWidth + Ui.Px(8))
        {
            minLabelX = Mathf.Clamp(minX - minHalfWidth - Ui.Px(4),
                minHalfWidth, Size.X - minHalfWidth);
            maxLabelX = Mathf.Clamp(maxX + maxHalfWidth + Ui.Px(4),
                maxHalfWidth, Size.X - maxHalfWidth);
        }

        DrawRect(new Rect2(left, trackY - trackHeight * 0.5f, right - left, trackHeight),
            new Color("494238"));
        DrawRect(new Rect2(minX, trackY - trackHeight * 0.5f, maxX - minX, trackHeight),
            Ui.Accent);

        DrawValue(_minimum, minLabelX, false);
        DrawValue(_maximum, maxLabelX, true);
        if (Math.Abs(minLabelX - minX) > 1)
            DrawLine(new Vector2(minLabelX, Ui.Px(23)),
                new Vector2(minX, TrackY - Ui.Px(HandleRadius)), Ui.Accent with { A = 0.7f }, 1f);
        if (Math.Abs(maxLabelX - maxX) > 1)
            DrawLine(new Vector2(maxLabelX, Ui.Px(23)),
                new Vector2(maxX, TrackY - Ui.Px(HandleRadius)), Ui.Accent with { A = 0.7f }, 1f);
        DrawHandle(minX, _draggedHandle == 0, false);
        DrawHandle(maxX, _draggedHandle == 1, true);

        if (_hover || _draggedHandle >= 0 || HasFocus())
            DrawRect(new Rect2(1, 1, Size.X - 2, Size.Y - 2),
                Ui.Accent with { A = 0.16f }, false, 1.5f);
    }

    private void DrawValue(double value, float centerX, bool upper)
    {
        Font? font = Ui.MonoFont ?? Ui.BodyFont;
        if (font == null) return;

        string text = upper && value >= Maximum - 0.0001
            ? "∞"
            : value.ToString("0.0", CultureInfo.InvariantCulture);
        int fontSize = Ui.Fs(12);
        Vector2 textSize = font.GetStringSize(text, fontSize: fontSize);
        float halfWidth = ValueBadgeHalfWidth(value, upper);
        float badgeY = Ui.Px(2);
        var badge = new Rect2(centerX - halfWidth, badgeY, halfWidth * 2, Ui.Px(21));
        DrawRect(badge, Ui.PanelLight);
        DrawRect(badge, Ui.Accent with { A = 0.75f }, false, 1f);
        DrawString(font, new Vector2(centerX - textSize.X * 0.5f,
            badgeY + textSize.Y + Ui.Px(1)), text,
            HorizontalAlignment.Left, -1, fontSize, Ui.Text);
    }

    private float ValueBadgeHalfWidth(double value, bool upper)
    {
        Font? font = Ui.MonoFont ?? Ui.BodyFont;
        if (font == null) return Ui.Px(18);

        string text = upper && value >= Maximum - 0.0001
            ? "∞"
            : value.ToString("0.0", CultureInfo.InvariantCulture);
        return font.GetStringSize(text, fontSize: Ui.Fs(12)).X * 0.5f + Ui.Px(6);
    }

    private void DrawHandle(float x, bool active, bool upper)
    {
        var center = new Vector2(x, TrackY);
        float radius = Ui.Px(HandleRadius);
        DrawCircle(center, radius + Ui.Px(2), Ui.Bg);
        DrawCircle(center, radius, active || _hover ? Colors.White : Ui.Text);
        DrawRect(new Rect2(center.X - Ui.Px(1), center.Y - Ui.Px(5), Ui.Px(2), Ui.Px(10)),
            Ui.Accent);
        float labelOffset = upper ? Ui.Px(2) : -Ui.Px(2);
        DrawLine(new Vector2(x, center.Y - radius),
            new Vector2(x + labelOffset, Ui.Px(23)), Ui.Accent with { A = 0.75f }, 1f);
    }
}
