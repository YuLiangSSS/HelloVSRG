using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩/回放的歌曲进度条（自绘，现代样式）。四种形态，均可叠加「整谱密度波形」：
/// 0=密度波形 1=霓虹渐变 2=分段 3=密度柱状。播放头是细竖线而非圆圈手柄。
/// </summary>
public sealed partial class GameProgressBar : Control
{
    /// <summary>点击/拖动到某比例（0~1）时触发。</summary>
    public event Action<double>? SeekRequested;

    /// <summary>开始/结束拖动时触发（拖动中 = true）。</summary>
    public event Action<bool>? DragToggled;

    private double _totalMs = 1;
    private double _ratio;
    private bool _dragging;
    private bool _hover;

    private double[] _kps = Array.Empty<double>();
    private double _kpsMax = 1;

    /// <summary>样式：0=密度波形 1=霓虹渐变 2=分段 3=密度柱状。</summary>
    public int Style { get; set; }

    public GameProgressBar()
    {
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(200, 22);
    }

    public void Configure(double totalMs, double[] kps)
    {
        _totalMs = Math.Max(1, totalMs);
        _kps = kps ?? Array.Empty<double>();
        _kpsMax = 1;
        foreach (var v in _kps) if (v > _kpsMax) _kpsMax = v;
        QueueRedraw();
    }

    /// <summary>只更新显示比例，不触发跳转。</summary>
    public void SetRatioSilent(double ratio)
    {
        if (_dragging) return;
        double clamped = Math.Clamp(ratio, 0, 1);
        if (Math.Abs(clamped - _ratio) < 0.0005) return;
        _ratio = clamped;
        QueueRedraw();
    }

    private float TrackHeight => Mathf.Clamp(Size.Y * 0.22f, 4f, 12f);
    private float TrackLeft => 6;
    private float TrackRight => Size.X - 6;

    // ---------- 输入 ----------

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                _dragging = true;
                DragToggled?.Invoke(true);
                ApplyFromX(mb.Position.X);
                AcceptEvent();
            }
            else
            {
                _dragging = false;
                DragToggled?.Invoke(false);
                AcceptEvent();
            }
            return;
        }

        if (@event is InputEventMouseMotion mm)
        {
            if (_dragging) ApplyFromX(mm.Position.X);
            else
            {
                bool hover = true;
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
        float left = Mathf.Min(TrackLeft, TrackRight);
        float right = Mathf.Max(TrackLeft, TrackRight);
        float span = Mathf.Max(1, right - left);
        double ratio = Math.Clamp((x - left) / span, 0, 1);
        _ratio = ratio;
        QueueRedraw();
        SeekRequested?.Invoke(ratio);
    }

    // ---------- 绘制 ----------

    public override void _Draw()
    {
        float left = Mathf.Min(TrackLeft, TrackRight);
        float right = Mathf.Max(TrackLeft, TrackRight);
        float w = right - left;
        if (w < 8 || Size.Y < 8) return;

        float barY = Size.Y * 0.62f;
        float trackH = TrackHeight;
        float ratio = (float)Math.Clamp(_ratio, 0, 1);
        float px = left + w * ratio;

        switch (Style)
        {
            case 1: DrawNeon(left, w, barY, trackH, ratio); break;
            case 2: DrawSegmented(left, w, barY, trackH, ratio); break;
            case 3: DrawBars(left, w, barY, trackH, ratio); break;
            default: DrawWave(left, w, barY, trackH, ratio); break;
        }

        // 播放头：竖直亮线 + 柔光（不再用圆圈手柄）
        float ph = Mathf.Clamp(Size.Y * 0.62f, 10f, 26f);
        DrawLine(new Vector2(px, barY - ph * 0.5f), new Vector2(px, barY + ph * 0.5f), new Color(1, 1, 1, 0.92f), 2f, true);
        DrawCircle(new Vector2(px, barY), 7f, new Color(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B, 0.30f));
        DrawCircle(new Vector2(px, barY), 3.2f, Colors.White);

        var font = GetThemeDefaultFont();
        if (font == null || Size.Y < 18) return;
        double posSec = _ratio * _totalMs / 1000.0;
        double totalSec = _totalMs / 1000.0;
        string text = $"{(int)(posSec / 60)}:{(int)(posSec % 60):00} / {(int)(totalSec / 60)}:{(int)(totalSec % 60):00}";
        DrawString(font, new Vector2(left, Math.Max(12, barY - trackH - 8)), text,
            HorizontalAlignment.Right, w, 11, new Color(1, 1, 1, 0.55f));
    }

    private void RoundedRect(Rect2 r, float radius, Color c)
    {
        radius = Mathf.Clamp(radius, 0f, Mathf.Min(r.Size.X, r.Size.Y) * 0.5f);
        if (radius <= 0.5f) { DrawRect(r, c); return; }
        DrawRect(new Rect2(r.Position.X + radius, r.Position.Y, r.Size.X - radius * 2f, r.Size.Y), c);
        DrawCircle(new Vector2(r.Position.X + radius, r.Position.Y + radius), radius, c);
        DrawCircle(new Vector2(r.Position.X + r.Size.X - radius, r.Position.Y + radius), radius, c);
    }

    private void DrawWave(float left, float w, float barY, float trackH, float ratio)
    {
        float baseY = barY + trackH * 0.9f;
        float avail = trackH * 2.4f;
        int n = _kps.Length;

        DrawRect(new Rect2(left, baseY + 2, w, 2), new Color(1, 1, 1, 0.10f));

        if (n < 2)
        {
            DrawRect(new Rect2(left, barY - trackH / 2, w, trackH), new Color(1, 1, 1, 0.14f));
            DrawRect(new Rect2(left, barY - trackH / 2, w * ratio, trackH), Ui.Accent);
            return;
        }

        for (int i = 0; i < n; i++)
        {
            float x0 = left + w * i / n;
            float segW = w / n;
            float hh = Mathf.Max(1.5f, (float)(_kps[i] / _kpsMax) * avail);
            bool played = (i + 0.5f) / n <= ratio;
            var c = played ? Ui.Accent : new Color(1, 1, 1, 0.16f);
            DrawRect(new Rect2(x0, baseY - hh, Mathf.Max(1f, segW - 0.6f), hh), c);
        }
        DrawRect(new Rect2(left, baseY + 2, w * ratio, 2), Ui.Accent);
    }

    private void DrawNeon(float left, float w, float barY, float trackH, float ratio)
    {
        float rh = trackH * 0.7f;
        RoundedRect(new Rect2(left, barY - rh, w, rh * 2f), rh, new Color(1, 1, 1, 0.10f));

        float fw = w * ratio;
        if (fw > 1f)
        {
            int steps = Mathf.Clamp((int)(fw / 3f), 1, 64);
            for (int i = 0; i < steps; i++)
            {
                float x0 = left + fw * i / steps;
                float x1 = left + fw * (i + 1) / steps;
                float t = (x0 - left) / Mathf.Max(1f, w);
                var c = Ui.Accent.Lerp(Ui.Pink, t * 0.8f);
                DrawRect(new Rect2(x0, barY - rh * 0.8f, x1 - x0 + 0.6f, rh * 1.6f), c);
            }
        }
    }

    private void DrawSegmented(float left, float w, float barY, float trackH, float ratio)
    {
        int seg = 54;
        float segW = w / seg;
        float gap = Mathf.Max(1f, segW * 0.22f);
        for (int i = 0; i < seg; i++)
        {
            float norm = _kps.Length > 0 ? (float)(_kps[Mathf.Clamp(i * _kps.Length / seg, 0, _kps.Length - 1)] / _kpsMax) : 0.5f;
            float hh = trackH * 0.9f + norm * trackH * 1.4f;
            bool filled = (i + 0.5f) / seg <= ratio;
            var c = filled ? Ui.Accent.Lerp(Ui.Pink, (float)i / seg * 0.6f) : new Color(1, 1, 1, 0.14f);
            float x = left + i * segW;
            RoundedRect(new Rect2(x + gap * 0.5f, barY - hh * 0.5f, segW - gap, hh), gap * 0.5f, c);
        }
    }

    private void DrawBars(float left, float w, float barY, float trackH, float ratio)
    {
        int n = Math.Max(24, _kps.Length);
        float baseY = barY + trackH * 1.0f;
        float avail = trackH * 2.6f;
        float segW = w / n;
        for (int i = 0; i < n; i++)
        {
            float norm = 0.5f;
            if (_kps.Length > 0) norm = (float)(_kps[Mathf.Clamp(i * _kps.Length / n, 0, _kps.Length - 1)] / _kpsMax);
            float hh = Mathf.Max(1.5f, norm * avail);
            bool played = (i + 0.5f) / n <= ratio;
            var c = played ? Ui.Accent.Lerp(Ui.Pink, (float)i / n * 0.5f) : new Color(1, 1, 1, 0.14f);
            DrawRect(new Rect2(left + i * segW, baseY - hh, Mathf.Max(1f, segW - 1.2f), hh), c);
        }
        DrawRect(new Rect2(left, baseY + 2, w, 2), new Color(1, 1, 1, 0.10f));
    }
}
