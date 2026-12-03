using Godot;

using System;

namespace HelloVSRG.Screens;

/// <summary>屏幕基类：纯代码构建，进入/退出由 Game 统一调度。</summary>
public abstract partial class Screen : Control
{
    protected static readonly Color Bg = UI.Ui.Bg;

    /// <summary>主题主色（属性，跟随设置里的主题色实时变化）。</summary>
    protected static Color Accent => UI.Ui.Accent;

    protected static readonly Color TextColor = UI.Ui.Text;
    protected static readonly Color TextDim = UI.Ui.TextDim;

    /// <summary>是否绘制全局环境背景。游玩 / 预览等自带场景的页面可以关掉。</summary>
    protected virtual bool UseAmbientBackdrop => true;

    /// <summary>
    /// 点「返回」时的行为。默认走导航栈回到上一页；
    /// 需要特殊返回路径的页面可以覆写它。
    /// </summary>
    protected virtual void Back() => Game.Instance?.GoBack();

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 根节点不拦截鼠标，让点击能走到 _UnhandledInput；按钮等子控件仍然正常接收。
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcessUnhandledKeyInput(true);

        if (UseAmbientBackdrop)
        {
            var backdrop = new UI.AppBackdrop();
            UI.Ui.Fill(backdrop);
            AddChild(backdrop);
        }

        Build();

        // 构建完统一给按钮挂点击音，省得每处 new Button 都手动接线。
        UI.UiSounds.AttachToButtons(this);

        // 界面切换：淡入 + 轻微上浮，避免硬切。
        Modulate = new Color(1, 1, 1, 0);
        Position = new Vector2(0, UI.Ui.Px(5));
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(this, "modulate:a", 1.0f, 0.20f)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        tween.TweenProperty(this, "position:y", 0.0f, 0.24f)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
    }

    /// <summary>子类在这里搭界面。</summary>
    protected abstract void Build();

    /// <summary>
    /// 当前键盘焦点是否在文本输入控件上（搜索框 / 输入框）。
    /// 中文输入法下按键会先经过 IME，不能把这些键当快捷键处理。
    /// </summary>
    protected bool IsTextInputFocused()
    {
        var focus = GetViewport()?.GuiGetFocusOwner();
        return focus is LineEdit or TextEdit;
    }

    /// <summary>保底背景；开启环境背景时由 AppBackdrop 覆盖。</summary>
    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Bg);
    }
}
