using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 通知条里的细进度条。自绘，理由和 ValueSlider 一样：Godot 的 ProgressBar 主题项
/// 在纯暗色主题下不好控，而且这里还要「比例平滑追赶」与「不确定进度」两种形态。
///
/// 样式盒只建一次，之后只改 BgColor，不在每帧 new StyleBoxFlat。
/// </summary>
public sealed partial class ProgressTrack : Control
{
    private const float BarHeight = 7;

    private readonly StyleBoxFlat _trackStyle;
    private readonly StyleBoxFlat _fillStyle;

    private float _ratio;
    private float _target;
    private float _phase;
    private bool _indeterminate;

    public ProgressTrack()
    {
        CustomMinimumSize = new Vector2(0, BarHeight);
        MouseFilter = MouseFilterEnum.Ignore;

        _trackStyle = Ui.Style(0, new Color(1, 1, 1, 0.10f), new Color(0, 0, 0, 0), 0, 4);
        _fillStyle = Ui.Style(0, Ui.Accent, new Color(0, 0, 0, 0), 0, 4);
    }

    /// <summary>填充色（导入中用主色，结束换成成功/失败色）。</summary>
    public Color FillColor
    {
        get => _fillStyle.BgColor;
        set
        {
            _fillStyle.BgColor = value;
            QueueRedraw();
        }
    }

    /// <summary>目标比例 0~1。传负值表示进度不确定，改成来回走动的块。</summary>
    public void SetRatio(float ratio)
    {
        if (ratio < 0)
        {
            if (_indeterminate) return;
            _indeterminate = true;
            _phase = 0;
            QueueRedraw();
            return;
        }

        _indeterminate = false;
        _target = Mathf.Clamp(ratio, 0, 1);
    }

    /// <summary>直接跳到某个比例，不做平滑（收尾时用）。</summary>
    public void SnapTo(float ratio)
    {
        _indeterminate = false;
        _target = Mathf.Clamp(ratio, 0, 1);
        _ratio = _target;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_indeterminate)
        {
            _phase += (float)delta * 2.4f;
            QueueRedraw();
            return;
        }

        // 静止时不重绘：导入时每首歌只更新一两次数值，没必要每帧画
        if (Mathf.IsEqualApprox(_ratio, _target)) return;

        _ratio = Mathf.Lerp(_ratio, _target, Mathf.Min(1f, (float)delta * 14f));
        if (Mathf.Abs(_target - _ratio) < 0.002f) _ratio = _target;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        if (w <= 1) return;

        float h = Mathf.Min(BarHeight, Size.Y);
        float y = (Size.Y - h) * 0.5f;

        DrawStyleBox(_trackStyle, new Rect2(0, y, w, h));

        if (_indeterminate)
        {
            // 一段 30% 宽的高光在轨道里来回走，末端缓入缓出，看起来像在动
            float block = w * 0.3f;
            float t = 0.5f - 0.5f * Mathf.Cos(_phase * Mathf.Pi);
            DrawStyleBox(_fillStyle, new Rect2(t * (w - block), y, block, h));
            return;
        }

        if (_ratio <= 0.001f) return;
        DrawStyleBox(_fillStyle, new Rect2(0, y, Mathf.Max(h, w * _ratio), h));
    }
}
