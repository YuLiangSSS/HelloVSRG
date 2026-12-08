using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 全局环境背景：暖黑纸面、极淡工程网格、信号橙圆环与酸性绿刻度。
/// 纯绘制实现，不依赖贴图；低频重绘，几乎不占帧预算。
/// </summary>
public sealed partial class AppBackdrop : Control
{
    private const double AnimationRedrawInterval = 0.16;

    private double _time;
    private double _redrawClock;
    private bool _lastLowPerformanceMode;
    private readonly Color[] _bands = new Color[32];

    public AppBackdrop()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcess(true);
        Resized += QueueRedraw;
        RebuildBands();
    }

    public override void _Ready()
    {
        _lastLowPerformanceMode = Settings.LowPerformanceMode;
        QueueRedraw();
    }

    private void RebuildBands()
    {
        var top = new Color("100e0b");
        var mid = new Color("0b0a08");
        var bottom = new Color("070605");
        for (int i = 0; i < _bands.Length; i++)
        {
            float t = i / (float)(_bands.Length - 1);
            _bands[i] = t < 0.5f ? top.Lerp(mid, t / 0.5f) : mid.Lerp(bottom, (t - 0.5f) / 0.5f);
        }
    }

    public override void _Process(double delta)
    {
        bool lowPerformanceMode = Settings.LowPerformanceMode;
        if (lowPerformanceMode != _lastLowPerformanceMode)
        {
            _lastLowPerformanceMode = lowPerformanceMode;
            _redrawClock = 0;
            QueueRedraw();
            return;
        }

        if (lowPerformanceMode) return;

        _time += delta;
        _redrawClock += delta;
        if (_redrawClock < AnimationRedrawInterval) return;
        _redrawClock = 0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 4 || h < 4) return;

        if (Settings.LowPerformanceMode)
        {
            DrawLowPerformanceBackdrop(w, h);
            return;
        }

        float bandH = h / _bands.Length;
        for (int i = 0; i < _bands.Length; i++)
            DrawRect(new Rect2(0, i * bandH, w, bandH + 1), _bands[i]);

        DrawGrid(w, h);
        DrawGrain(w, h);

        float drift = (float)Math.Sin(_time * 0.18) * 10f;
        DrawAccentRing(new Vector2(w * 0.86f + drift, h * 0.12f), h * 0.42f);
        DrawGlow(new Vector2(w * 0.13f, h * 0.92f), w * 0.22f, new Color("b8d64a"), 0.020f);

        // 边角刻度与短斜线，营造“仪器 / 工程图纸”的边距。
        DrawCornerMarks(w, h);
    }

    private void DrawLowPerformanceBackdrop(float w, float h)
    {
        // Keep the depth cue while skipping animated rings, glow, grid, and grain.
        const int bands = 8;
        var top = new Color("100e0b");
        var mid = new Color("0b0a08");
        var bottom = new Color("070605");
        float bandH = h / bands;

        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)(bands - 1);
            Color color = t < 0.5f
                ? top.Lerp(mid, t / 0.5f)
                : mid.Lerp(bottom, (t - 0.5f) / 0.5f);
            DrawRect(new Rect2(0, i * bandH, w, bandH + 1), color);
        }

        DrawLine(new Vector2(0, h * 0.62f), new Vector2(Ui.Px(18), h * 0.62f),
            Ui.Accent with { A = 0.35f }, 2f, true);
    }

    private void DrawGrid(float w, float h)
    {
        float step = Ui.Px(92);
        var minor = new Color(1f, 0.95f, 0.86f, 0.022f);
        var major = new Color(1f, 0.95f, 0.86f, 0.042f);

        for (float x = step; x < w; x += step)
            DrawLine(new Vector2(x, 0), new Vector2(x, h), minor, 1f);
        for (float y = step; y < h; y += step)
            DrawLine(new Vector2(0, y), new Vector2(w, y), minor, 1f);

        // 每 4 格一个十字准星，像可编程界面的对齐基线。
        for (float x = step * 4; x < w; x += step * 4)
        for (float y = step * 2; y < h; y += step * 2)
        {
            DrawLine(new Vector2(x - 4, y), new Vector2(x + 4, y), major, 1f);
            DrawLine(new Vector2(x, y - 4), new Vector2(x, y + 4), major, 1f);
        }
    }

    private void DrawAccentRing(Vector2 center, float radius)
    {
        for (int i = 0; i < 3; i++)
        {
            float r = radius * (0.45f + i * 0.28f);
            DrawArc(center, r, -2.8f, -0.35f, 64, Ui.Accent with { A = 0.055f + i * 0.018f }, 1.2f, true);
        }
        DrawArc(center, radius * 0.16f, 0, Mathf.Tau, 48, Ui.Accent with { A = 0.09f }, 1f, true);
    }

    private void DrawGlow(Vector2 center, float radius, Color color, float alpha)
    {
        const int rings = 12;
        for (int i = rings; i >= 1; i--)
        {
            float t = i / (float)rings;
            DrawCircle(center, radius * t, color with { A = alpha * (1f - t) * 0.32f });
        }
    }

    private void DrawGrain(float w, float h)
    {
        // 固定伪随机颗粒：只画一次每帧 80 个点，形成轻微的纸面/胶片噪点。
        for (int i = 0; i < 80; i++)
        {
            float x = (i * 7919 % 1000) / 1000f * w;
            float y = (i * 104729 % 997) / 997f * h;
            DrawRect(new Rect2(x, y, 1, 1), new Color(1f, 0.95f, 0.85f, 0.026f));
        }
    }

    private void DrawCornerMarks(float w, float h)
    {
        var mark = Ui.Text with { A = 0.24f };
        // 左上与右下角的三道短刻度
        for (int i = 0; i < 3; i++)
        {
            float d = Ui.Px(18 + i * 10);
            DrawLine(new Vector2(d, Ui.Px(14)), new Vector2(d, Ui.Px(22)), mark, 1f);
            DrawLine(new Vector2(w - d, h - Ui.Px(14)), new Vector2(w - d, h - Ui.Px(22)), mark, 1f);
        }
        DrawLine(new Vector2(0, h * 0.62f), new Vector2(Ui.Px(18), h * 0.62f), Ui.Accent with { A = 0.35f }, 2f, true);
    }
}
