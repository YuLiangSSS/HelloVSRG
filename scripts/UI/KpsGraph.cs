using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// KPS / 密度折线（自绘 sparkline）：体现整张谱从头到尾的大致密度分布。
/// </summary>
public sealed partial class KpsGraph : Control
{
    private double[] _kps = Array.Empty<double>();
    private double _max = 1;
    private double _lengthMs;

    private PanelContainer? _hoverCard;
    private Label? _hoverLabel;

    /// <summary>鼠标悬浮时用于计算平均 KPS 的时间窗口（秒），由设置页控制。</summary>
    public double HoverWindowSec { get; set; } = 2.0;

    public Color LineColor = Ui.Accent;

    public KpsGraph()
    {
        CustomMinimumSize = new Vector2(0, 60);
        ClipContents = true;
        // Pass 才能收到鼠标移动事件，同时滚轮仍能交给外层 ScrollContainer。
        MouseFilter = MouseFilterEnum.Pass;
    }

    public override void _Ready()
    {
        _hoverCard = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = 10,
        };
        _hoverCard.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(Ui.Bg.R, Ui.Bg.G, Ui.Bg.B, 0.96f), Ui.Accent with { A = 0.55f }, 1, Ui.Px(3), Ui.Px(10), Ui.Px(6)));
        _hoverLabel = Ui.MakeLabel("", 12, Colors.White);
        _hoverLabel.MouseFilter = MouseFilterEnum.Ignore;
        _hoverCard.AddChild(_hoverLabel);
        AddChild(_hoverCard);

        MouseExited += HideHover;
    }

    public void SetData(double[] kps, double lengthMs)
    {
        var src = kps ?? Array.Empty<double>();
        _kps = new double[src.Length];
        _lengthMs = Math.Max(1, lengthMs);

        // 脏数据（NaN/Infinity/负数）会把顶点算成非法坐标；先清洗再求峰值。
        _max = 1;
        for (int i = 0; i < src.Length; i++)
        {
            double v = src[i];
            if (!double.IsFinite(v) || v <= 0) continue;
            _kps[i] = v;
            if (v > _max) _max = v;
        }

        HideHover();
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion)
        {
            ShowHover(motion.Position);
            AcceptEvent();
        }
    }

    private void ShowHover(Vector2 position)
    {
        if (_hoverCard == null || _hoverLabel == null || _kps.Length == 0 || Size.X < 8)
            return;

        double timeMs = Math.Clamp(position.X / Size.X * _lengthMs, 0, _lengthMs);
        double windowMs = Math.Max(250.0, HoverWindowSec * 1000.0);
        double startMs = Math.Max(0, timeMs - windowMs * 0.5);
        double endMs = Math.Min(_lengthMs, timeMs + windowMs * 0.5);
        if (endMs <= startMs) endMs = Math.Min(_lengthMs, startMs + 1);

        double kps = AverageKps(startMs, endMs);
        _hoverLabel.Text = Ui.T("viz.kpsHover", TimeLabel(startMs), TimeLabel(endMs), $"{kps:0.0}");
        _hoverCard.Visible = true;
        _hoverCard.ResetSize();

        var cardSize = _hoverCard.GetCombinedMinimumSize();
        float x = Mathf.Clamp(position.X + 14, 4, Mathf.Max(4, Size.X - cardSize.X - 4));
        float y = position.Y > Size.Y * 0.5f ? 4 : Size.Y - cardSize.Y - 4;
        _hoverCard.Position = new Vector2(x, Math.Max(4, y));
    }

    private double AverageKps(double startMs, double endMs)
    {
        int n = _kps.Length;
        if (n == 0) return 0;

        double binMs = _lengthMs / n;
        double total = 0;
        double weight = 0;
        int first = Math.Max(0, (int)Math.Floor(startMs / binMs));
        int last = Math.Min(n - 1, (int)Math.Floor((endMs - 0.0001) / binMs));
        for (int i = first; i <= last; i++)
        {
            double binStart = i * binMs;
            double binEnd = binStart + binMs;
            double overlap = Math.Min(endMs, binEnd) - Math.Max(startMs, binStart);
            if (overlap <= 0) continue;
            total += _kps[i] * overlap;
            weight += overlap;
        }

        if (weight <= 0) return 0;
        return total / weight;
    }

    private void HideHover()
    {
        if (_hoverCard != null) _hoverCard.Visible = false;
    }

    private static string TimeLabel(double ms)
    {
        int totalTenths = Math.Max(0, (int)Math.Round(ms / 100.0));
        int minutes = totalTenths / 600;
        int seconds = totalTenths / 10 % 60;
        int tenths = totalTenths % 10;
        return $"{minutes}:{seconds:00}.{tenths}";
    }

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 8 || size.Y < 8) return;

        // 背景
        DrawRect(new Rect2(Vector2.Zero, size), new Color(Ui.Panel.R, Ui.Panel.G, Ui.Panel.B, 0.72f));

        if (_kps.Length == 0)
        {
            var f0 = GetThemeDefaultFont();
            if (f0 != null)
                DrawString(f0, new Vector2(8, size.Y * 0.6f), Ui.T("viz.noData"), HorizontalAlignment.Left, size.X - 16, 12, Ui.TextDim);
            return;
        }

        int n = _kps.Length;
        float pad = 3f;
        float w = size.X - pad * 2;
        float h = size.Y - pad * 2;

        // 网格基线
        for (int g = 1; g <= 3; g++)
            DrawLine(new Vector2(pad, pad + h * g / 4f), new Vector2(pad + w, pad + h * g / 4f), new Color(1, 1, 1, 0.05f), 1f);

        float baseY = pad + h;
        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float x = n == 1 ? pad + w * 0.5f : pad + w * i / (n - 1);
            double t = Math.Clamp(_kps[i] / _max, 0.0, 1.0);
            pts[i] = new Vector2(x, baseY - (float)(t * h));
        }

        // 面积填充：按相邻两点切成凸四边形。整条轮廓在零值/脏数据处容易
        // 退化成自接触多边形，Godot 三角化会报
        // "Invalid polygon data, triangulation failed" 并丢掉整块填充。
        var fill = new Color(LineColor.R, LineColor.G, LineColor.B, 0.18f);
        var quad = new Vector2[4];
        for (int i = 0; i + 1 < n; i++)
        {
            Vector2 a = pts[i];
            Vector2 b = pts[i + 1];
            if (b.X - a.X < 0.5f || baseY - Mathf.Min(a.Y, b.Y) < 0.5f) continue;

            quad[0] = a;
            quad[1] = b;
            quad[2] = new Vector2(b.X, baseY);
            quad[3] = new Vector2(a.X, baseY);
            DrawColoredPolygon(quad, fill);
        }

        if (n >= 2) DrawPolyline(pts, LineColor, 1.8f, true);

        // 峰值标注
        var font = GetThemeDefaultFont();
        if (font != null)
            DrawString(font, new Vector2(pad + 2, pad + 12), $"max {_max:0.0}", HorizontalAlignment.Left, -1, 11, new Color(1, 1, 1, 0.45f));
    }
}
