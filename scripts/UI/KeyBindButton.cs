using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.UI;

/// <summary>
/// 用来绑定按键的按钮：点击后进入「等待按键」状态，按下任意键即绑定，Esc 取消。
/// 支持两种目标：全局动作（BindAction）或某个键数的某一列（KeyMode + Lane）。
/// </summary>
public sealed partial class KeyBindButton : Button
{
    private bool _waiting;

    /// <summary>绑定全局动作时使用。</summary>
    public BindAction? Action { get; set; }

    /// <summary>绑定轨道按键时使用：键数。</summary>
    public int KeyMode { get; set; }

    /// <summary>绑定轨道按键时使用：列序号（0 起）。</summary>
    public int Lane { get; set; } = -1;

    /// <summary>绑定成功后触发（用来刷新其它按钮的文字）。</summary>
    public event Action? Bound;

    /// <summary>发生冲突时给出提示文案。</summary>
    public event Action<string>? Conflict;

    public KeyBindButton()
    {
        CustomMinimumSize = new Vector2(200, 46);
        AddThemeFontSizeOverride("font_size", 18);
        FocusMode = FocusModeEnum.None;
        Pressed += OnPressed;
    }

    public override void _Ready() => Refresh();

    private bool IsLane => Lane >= 0;

    public void Refresh()
    {
        if (_waiting) return;
        if (IsLane)
        {
            Disabled = false;
            Text = KeyBindings.KeyName(KeyBindings.GetLane(KeyMode, Lane));
            return;
        }

        var action = Action ?? BindAction.Pause;
        Disabled = !KeyBindings.IsEnabled(action);
        Text = KeyBindings.GetCombo(action).DisplayName();
    }

    private void OnPressed()
    {
        _waiting = true;
        Text = Loc.T("bind.waiting");
        GrabFocus();
        SetProcessUnhandledKeyInput(true);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_waiting) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

        AcceptEvent();

        if (key.Keycode == Key.Escape)
        {
            Cancel();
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
            conflict = KeyBindings.SetLane(KeyMode, Lane, key.Keycode, out with);
            if (conflict)
                with = Loc.T("bind.conflict", with);
        }
        else
        {
            var combo = KeyCombo.FromEvent(key);
            conflict = KeyBindings.Set(Action ?? BindAction.Pause, combo, out with);
            if (conflict)
                with = Loc.T("bind.conflict", with);
        }

        if (conflict)
        {
            Conflict?.Invoke(with);
            Cancel();
            return;
        }

        _waiting = false;
        SetProcessUnhandledKeyInput(false);
        Refresh();
        Bound?.Invoke();
    }

    private void Cancel()
    {
        _waiting = false;
        SetProcessUnhandledKeyInput(false);
        Refresh();
    }
}
