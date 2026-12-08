using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

public enum VisualizerStyle
{
    Radial = 0,
    Wave = 1,
    SWave = 2,
    Bars = 3,
}

/// <summary>
/// 音乐可视化（纯自绘）。多种形态：圆环径向柱 / 折线波形 / S 形波浪 / 底部柱状。
/// 数据来自 Music 总线频谱；无音频设备时用合成波形兜底，保证始终有动效。
/// </summary>
public sealed partial class MusicVisualizer : Control
{
    private const double LowPerformanceRedrawInterval = 0.10;

    public VisualizerStyle Style = VisualizerStyle.Radial;
    public Color Accent = Ui.Accent;

    private const int BandCount = 48;
    private readonly float[] _target = new float[BandCount];
    private readonly float[] _disp = new float[BandCount];
    private double _t;
    private double _lowPerformanceRedrawClock;
    private bool _lowPerformanceMode;

    public MusicVisualizer()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
    }

    public void SetLowPerformanceMode(bool enabled)
    {
        if (_lowPerformanceMode == enabled) return;
        _lowPerformanceMode = enabled;
        _lowPerformanceRedrawClock = 0;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_lowPerformanceMode)
        {
            _lowPerformanceRedrawClock += delta;
            if (_lowPerformanceRedrawClock < LowPerformanceRedrawInterval) return;
            delta = _lowPerformanceRedrawClock;
            _lowPerformanceRedrawClock = 0;
        }

        _t += delta;

        bool ok = AudioSpectrum.Sample(_target);
        float sum = 0;
        foreach (var v in _target) sum += v;
        if (!ok || sum < 0.02f) sum = 0; // 无有效频谱 → 用合成

        for (int i = 0; i < BandCount; i++)
        {
            float synth = Mathf.Abs(Mathf.Sin((float)_t * 2.1f + i * 0.45f))
                          * (0.30f + 0.25f * Mathf.Sin((float)_t * 1.3f + i * 0.18f));
            float tgt = sum <= 0 ? synth : Mathf.Max(_target[i], synth * 0.12f);
            _disp[i] = Mathf.Lerp(_disp[i], tgt, (float)Math.Min(1.0, delta * 12.0));
        }

        QueueRedraw();
    }

    private float Avg(int from, int to)
    {
        float s = 0;
        int c = 0;
        for (int i = from; i < to && i < _disp.Length; i++) { s += _disp[i]; c++; }
        return c == 0 ? 0 : s / c;
    }

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 20 || size.Y < 20) return;

        if (_lowPerformanceMode)
        {
            DrawLowPerformanceBars(size);
            return;
        }

        switch (Style)
        {
            case VisualizerStyle.Wave: DrawWave(size); break;
            case VisualizerStyle.SWave: DrawSWave(size); break;
            case VisualizerStyle.Bars: DrawBars(size); break;
            default: DrawRadial(size); break;
        }
    }

    private void DrawLowPerformanceBars(Vector2 size)
    {
        const int bars = 24;
        float pad = Ui.Px(24);
        float width = Mathf.Max(1f, size.X - pad * 2);
        float step = width / bars;
        float floorY = size.Y * 0.78f;
        float availableHeight = size.Y * 0.62f;

        for (int i = 0; i < bars; i++)
        {
            int band = i * BandCount / bars;
            float height = Mathf.Max(Ui.Px(2), _disp[band] * availableHeight);
            DrawRect(new Rect2(pad + i * step, floorY - height, Mathf.Max(1f, step - Ui.Px(2)), height),
                Accent with { A = 0.72f });
        }
    }

    private void DrawRadial(Vector2 size)
    {
        var c = size * 0.5f;
        float baseR = Mathf.Min(size.X, size.Y) * 0.20f;
        float bass = Avg(0, BandCount / 4);
        float pulse = 1f + 0.06f * bass;

        DrawCircle(c, baseR * 1.02f * pulse, new Color(Accent.R, Accent.G, Accent.B, 0.10f));
        DrawArc(c, baseR * pulse, 0, Mathf.Tau, 72, new Color(Accent.R, Accent.G, Accent.B, 0.55f), 2f, true);
        DrawArc(c, baseR * 0.55f * pulse, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.10f), 1.2f, true);

        int n = _disp.Length;
        for (int i = 0; i < n; i++)
        {
            float ang = -Mathf.Pi / 2f + i * Mathf.Tau / n;
            var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            float len = baseR * 0.22f + _disp[i] * baseR * 1.9f;
            var p0 = c + dir * (baseR * pulse);
            var p1 = c + dir * (baseR * pulse + len);
            var col = Accent.Lerp(Ui.Pink, i / (float)n);
            DrawLine(p0, p1, col, 3f, true);
        }
    }

    private void DrawWave(Vector2 size)
    {
        float pad = 24f;
        float w = size.X - pad * 2;
        float cy = size.Y * 0.52f;
        float amp = size.Y * 0.30f;
        int n = _disp.Length;

        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float x = pad + w * i / (n - 1);
            float y = cy - (_disp[i] - 0.12f) * amp;
            pts[i] = new Vector2(x, y);
        }

        var poly = new Vector2[n + 2];
        poly[0] = new Vector2(pts[0].X, cy);
        Array.Copy(pts, 0, poly, 1, n);
        poly[n + 1] = new Vector2(pts[n - 1].X, cy);
        DrawColoredPolygon(poly, new Color(Accent.R, Accent.G, Accent.B, 0.16f));
        DrawPolyline(pts, Accent, 2.2f, true);
    }

    private void DrawSWave(Vector2 size)
    {
        float pad = 20f;
        float w = size.X - pad * 2;
        float cy = size.Y * 0.5f;
        float energy = 0.4f + Avg(0, BandCount / 3) * 1.6f;
        int samples = 160;

        for (int k = 0; k < 3; k++)
        {
            var col = Accent.Lerp(Ui.Pink, k / 3f);
            float amp = size.Y * 0.14f * energy * (1f + k * 0.35f);
            float speed = 1.4f + k * 0.5f;
            float phase = (float)_t * speed + k * 2.1f;
            var pts = new Vector2[samples];
            for (int s = 0; s < samples; s++)
            {
                float x = pad + w * s / (samples - 1);
                float y = cy + amp * Mathf.Sin((s / (float)(samples - 1)) * Mathf.Tau * (1.1f + k * 0.45f) + phase);
                pts[s] = new Vector2(x, y);
            }
            DrawPolyline(pts, new Color(col.R, col.G, col.B, 0.85f), 2.2f, true);
        }
    }

    private void DrawBars(Vector2 size)
    {
        float pad = 24f;
        float w = size.X - pad * 2;
        float h = size.Y * 0.78f;
        float floorY = size.Y - 18f;
        int n = _disp.Length;
        float step = w / n;

        for (int i = 0; i < n; i++)
        {
            float bh = Mathf.Max(2f, _disp[i] * h);
            var col = Accent.Lerp(Ui.Pink, i / (float)n);
            float x = pad + i * step;
            DrawRect(new Rect2(x, floorY - bh, step * 0.72f, bh), col);
        }
    }
}
