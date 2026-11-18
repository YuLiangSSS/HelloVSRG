using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 右上角「恢复默认」小提示（圆形箭头）。当关联组件的值不是默认值时显示，
/// 点击即可恢复默认。风格参考 osu!lazer 设置项旁的旋转小图标。
/// </summary>
public sealed partial class DefaultResetBadge : Control
{
    /// <summary>返回关联组件当前是否「非默认」。每帧轮询，用于控制显隐。</summary>
    public Func<bool>? IsDirty;

    /// <summary>点击时触发。</summary>
    public event Action? Reset;

    private Color _color = Ui.Accent;

    public DefaultResetBadge()
    {
        CustomMinimumSize = new Vector2(16, 16);
        Size = new Vector2(16, 16);
        MouseFilter = MouseFilterEnum.Stop;
        TooltipText = Loc.T("ui.resetDefault");
    }

    public void SetColor(Color color)
    {
        _color = color;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        bool dirty = IsDirty?.Invoke() ?? false;
        if (Visible != dirty) Visible = dirty;
        if (dirty) QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && mb.Pressed)
        {
            Reset?.Invoke();
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        Vector2 center = Size * 0.5f;
        float radius = Size.X * 0.30f;
        DrawCircle(center, Size.X * 0.5f, new Color(Ui.Bg.R, Ui.Bg.G, Ui.Bg.B, 0.85f));
        DrawArc(center, radius, Mathf.DegToRad(-55), Mathf.DegToRad(235), 20, _color, 1.8f, true);

        float endRad = Mathf.DegToRad(-55);
        Vector2 tip = center + new Vector2(Mathf.Cos(endRad) * radius, Mathf.Sin(endRad) * radius);
        DrawLine(tip + new Vector2(-3, 0), tip + new Vector2(2.5f, -3.5f), _color, 1.8f, true);
        DrawLine(tip + new Vector2(-3, 0), tip + new Vector2(1.5f, 3.5f), _color, 1.8f, true);
    }
}

/// <summary>
/// 给任意 Control（例如 LineEdit / OptionButton）挂上「恢复默认」提示：
/// - 值非默认时右上角出现旋转图标，点击恢复；
/// - 组件上右键双击也恢复。
/// </summary>
public static class ResetHints
{
    public static DefaultResetBadge Attach(Control target, Func<bool> isDirty, Action reset)
    {
        var badge = new DefaultResetBadge { IsDirty = isDirty, Visible = false };
        badge.Reset += reset;
        target.AddChild(badge);

        void Reposition()
        {
            badge.Position = new Vector2(Math.Max(0, target.Size.X - badge.Size.X - 2), 2);
        }

        target.Resized += Reposition;
        Reposition();
        Callable.From(Reposition).CallDeferred();

        // 右键双击恢复默认
        ulong last = 0;
        target.GuiInput += evt =>
        {
            if (evt is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Right && mb.Pressed && isDirty())
            {
                ulong now = Time.GetTicksMsec();
                if (now - last <= 400) { last = 0; reset(); }
                else last = now;
            }
        };

        return badge;
    }
}
