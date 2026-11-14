using Godot;

using System;

namespace HelloVSRG.Screens;

/// <summary>屏幕基类：纯代码构建，进入/退出由 Game 统一调度。</summary>
public abstract partial class Screen : Control
{
    protected static readonly Color Bg = UI.Ui.Bg;
    protected static readonly Color Accent = UI.Ui.Accent;
    protected static readonly Color TextColor = UI.Ui.Text;
    protected static readonly Color TextDim = UI.Ui.TextDim;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 根节点不拦截鼠标，让点击能走到 _UnhandledInput；按钮等子控件仍然正常接收。
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcessUnhandledKeyInput(true);
        Build();

        // 构建完统一给按钮挂点击音，省得每处 new Button 都手动接线
        UI.UiSounds.AttachToButtons(this);
    }

    /// <summary>子类在这里搭界面。</summary>
    protected abstract void Build();

    /// <summary>背景装饰（子类可覆写绘制）。</summary>
    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Bg);
    }
}
