using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.UI;

/// <summary>
/// 用来绑定按键的按钮：点击后进入「等待按键」状态，按下任意键即绑定。
/// 支持全局动作，或某个键数某一列的某个槽位（一列可绑定多个键）。
/// 轨道按键按 Esc 会清空当前槽位；全局动作按 Esc 只是取消录入。
/// </summary>
public sealed partial class KeyBindButton : Button
{
    private bool _waiting;

    /// <summary>
    /// 当前正在录入的格子。同一时间只允许一个：点击别的格子时，
    /// 旧格子会立刻取消并恢复它原来的按键。
    /// </summary>
    private static KeyBindButton? _listening;

    /// <summary>绑定全局动作时使用。</summary>
    public BindAction? Action { get; set; }

    /// <summary>绑定轨道按键时使用：键数。</summary>
    public int KeyMode { get; set; }

    /// <summary>绑定轨道按键时使用：列序号（0 起）。</summary>
    public int Lane { get; set; } = -1;

    /// <summary>绑定轨道按键时使用：该列的槽位（0 起）。</summary>
    public int LaneSlot { get; set; }

    /// <summary>绑定成功后触发（用来刷新其它按钮的文字、自动跳到下一格）。</summary>
    public event Action? Bound;

    /// <summary>发生冲突时给出提示文案。</summary>
    public event Action<string>? Conflict;

    /// <summary>轨道按键按 Esc 清空当前槽位后触发（不自动跳到下一格）。</summary>
    public event Action? Canceled;

    public KeyBindButton()
    {
        CustomMinimumSize = new Vector2(200, 46);
        AddThemeFontSizeOverride("font_size", 18);
        FocusMode = FocusModeEnum.All;
        Pressed += OnPressed;
    }

    public override void _Ready() => Refresh();

    public override void _ExitTree()
    {
        if (_listening == this) _listening = null;
    }

    public bool IsWaiting => _waiting;

    private bool IsLane => Lane >= 0;

    public void Refresh()
    {
        if (_waiting) return;
        if (IsLane)
        {
            Disabled = false;
            var key = KeyBindings.GetLaneKey(KeyMode, Lane, LaneSlot);
            Text = key == Key.None ? "" : KeyBindings.KeyName(key);
            TooltipText = KeyBindings.LaneKeysName(KeyMode, Lane);
            return;
        }

        var action = Action ?? BindAction.Pause;
        Disabled = !KeyBindings.IsEnabled(action);
        Text = KeyBindings.GetCombo(action).DisplayName();
    }

    /// <summary>进入等待按键状态（设置页自动跳到下一格时复用）。</summary>
    public void BeginListening()
    {
        if (_waiting) return;

        // 点另一格时，旧格立刻退出录入态并恢复它原来的按键文字；
        // 从新点的这一格继续按顺序自动跳转。
        if (_listening != null && _listening != this && GodotObject.IsInstanceValid(_listening))
            _listening.Cancel();
        _listening = this;

        _waiting = true;
        Text = Loc.T("bind.waiting");
        // 抓走焦点，避免 Space 被上方的 OptionButton / 普通按钮消费。
        GrabFocus();
        SetProcessInput(true);
    }

    private void OnPressed() => BeginListening();

    /// <summary>退出录入态并清掉全局的单活动引用。</summary>
    private void EndListening()
    {
        if (_listening == this) _listening = null;
        _waiting = false;
        SetProcessInput(false);
        ReleaseFocus();
    }

    public override void _Input(InputEvent @event)
    {
        if (!_waiting) return;
        if (@event is not InputEventKey key) return;

        // 在 GUI 之前截获键盘事件：Space / Enter / 字母键都不会再触发
        // OptionButton 弹窗、按钮按下或全局快捷键。
        GetViewport().SetInputAsHandled();

        if (!key.Pressed || key.Echo) return;

        if (key.Keycode == Key.Escape)
        {
            if (IsLane)
            {
                // 轨道按键：Esc = 清空这个位置，框中留空。
                KeyBindings.ClearLaneKey(KeyMode, Lane, LaneSlot);
                EndListening();
                Refresh();
                Canceled?.Invoke();
            }
            else
            {
                Cancel();
            }
            return;
        }

        // 只按修饰键时继续等主键，这样能录到 Ctrl+Alt+Shift+S 这类组合键
        if (key.Keycode is Key.Shift or Key.Ctrl or Key.Alt or Key.Meta)
            return;

        bool conflict;
        string with;

        if (IsLane)
        {
            // 轨道按键不支持组合键（打歌时按组合键不现实）
            conflict = KeyBindings.SetLaneKey(KeyMode, Lane, LaneSlot, key.Keycode, out with);
            if (conflict) with = Loc.T("bind.conflict", with);
        }
        else
        {
            var combo = KeyCombo.FromEvent(key);
            conflict = KeyBindings.Set(Action ?? BindAction.Pause, combo, out with);
            if (conflict) with = Loc.T("bind.conflict", with);
        }

        if (conflict)
        {
            Conflict?.Invoke(with);
            Cancel();
            return;
        }

        EndListening();
        Refresh();
        Bound?.Invoke();
    }

    private void Cancel()
    {
        EndListening();
        Refresh();
    }
}
