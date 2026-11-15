using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 全局音量提示覆盖层：Alt + 鼠标滚轮调整主音量时弹出。
///
/// 交互反馈：
/// - 每次调整时「闪现」：一个淡入动画把不透明度推上去，显示完整小 UI；
/// - 连续 2 秒没有任何调整后，自动淡出并隐藏。
///
/// 自己绘制一个圆角小面板（喇叭图标 + 音量条 + 百分比），不依赖任何控件主题。
/// </summary>
public sealed partial class VolumeOverlay : Control
{
    private const float FadeInSeconds = 0.12f;   // 淡入用很短时间，显得干脆
    private const float FadeOutSeconds = 0.35f;  // 淡出稍慢，更柔和
    private const double HoldSeconds = 2.0;      // 停止调整后保持多久再淡出

    private float _alpha;
    private double _hold;

    /// <summary>当前显示的音量（0~1），用来画条与百分比。</summary>
    private float _volume = 0.8f;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
        SetProcess(true);
    }

    /// <summary>触发一次显示（每次调整音量都调用）。</summary>
    public void Flash(float volume)
    {
        _volume = Mathf.Clamp(volume, 0f, 1f);
        _hold = HoldSeconds;
        Visible = true;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;

        // 保持计时：未到时间前保持全亮；到点后淡出
        if (_hold > 0)
        {
            _hold -= delta;
            if (_alpha < 1f)
                _alpha = Mathf.MoveToward(_alpha, 1f, (float)(delta / Mathf.Max(0.0001f, FadeInSeconds)));

            // 淡入完成后允许调整内容继续刷新的同时保持不透明
            if (_alpha > 0.001f) Modulate = new Color(1, 1, 1, _alpha);
            QueueRedraw();
            return;
        }

        // 淡出
        if (_alpha > 0f)
        {
            _alpha = Mathf.MoveToward(_alpha, 0f, (float)(delta / Mathf.Max(0.0001f, FadeOutSeconds)));
            Modulate = new Color(1, 1, 1, _alpha);
            QueueRedraw();

            if (_alpha <= 0f)
            {
                Visible = false;
                Modulate = Colors.White;
            }
        }
    }

    // ---------- 绘制 ----------

    private const float PanelW = 360f;
    private const float PanelH = 108f;

    public override void _Draw()
    {
        var vp = GetViewportRect().Size;
        var panel = new Rect2(
            (vp.X - PanelW) * 0.5f,
            // 略低于正中，避免挡住判定线等中央元素
            vp.Y * 0.62f,
            PanelW, PanelH);

        // 面板底
        var bg = Ui.Style(0, new Color(Ui.Panel, 0.96f), new Color(1, 1, 1, 0.08f), 1, 14, 20, 16);
        DrawStyleBox(bg, panel);

        var font = GetThemeDefaultFont();
        if (font == null) return;

        // 标题：喇叭符 + 文案
        string title = Loc.T("volume.title");
        DrawString(font, new Vector2(panel.Position.X + 20, panel.Position.Y + 34),
            title, HorizontalAlignment.Left, PanelW - 40, 18, Ui.TextDim);

        // 百分比（右上）
        string pct = $"{Mathf.RoundToInt(_volume * 100)}%";
        DrawString(font, new Vector2(panel.Position.X + 20, panel.Position.Y + 34),
            pct, HorizontalAlignment.Right, PanelW - 40, 20, Ui.Accent);

        // 音量条
        float barX = panel.Position.X + 20;
        float barW = PanelW - 40;
        float barY = panel.Position.Y + 66;
        float barH = 12f;
        float radius = barH * 0.5f;

        // 槽
        DrawStyleBox(Ui.Style(0, new Color(1, 1, 1, 0.10f), new Color(0, 0, 0, 0), 0, (int)radius, 0, 0),
            new Rect2(barX, barY, barW, barH));

        // 填充
        float fillW = Math.Max(0, barW * _volume);
        if (fillW > 0.5f)
        {
            DrawStyleBox(Ui.Style(0, Ui.Accent, new Color(0, 0, 0, 0), 0, (int)radius, 0, 0),
                new Rect2(barX, barY, fillW, barH));
        }
    }
}
