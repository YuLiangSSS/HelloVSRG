using Godot;

using System.Threading.Tasks;

namespace HelloVSRG.UI;

/// <summary>代码绘制的页面转场遮罩，供页面切换和退出流程共用。</summary>
public sealed partial class ScreenTransitionOverlay : Control
{
    private string _style = "fade";
    private float _coverage;
    private bool _active;

    public ScreenTransitionOverlay()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public Task CoverAsync(string style, bool lowPerformance)
        => AnimateAsync(style, 0f, 1f, lowPerformance, leaveCovered: true);

    public Task RevealAsync(string style, bool lowPerformance)
        => AnimateAsync(style, 1f, 0f, lowPerformance, leaveCovered: false);

    private async Task AnimateAsync(string style, float from, float to, bool lowPerformance, bool leaveCovered)
    {
        _style = lowPerformance ? "fade" : style;
        _coverage = from;
        _active = true;
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        QueueRedraw();

        var tween = CreateTween();
        double duration = lowPerformance ? 0.12 : 0.24;
        tween.TweenMethod(Callable.From<float>(SetCoverage), from, to, duration)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(to > from ? Tween.EaseType.InOut : Tween.EaseType.Out);
        await ToSignal(tween, Tween.SignalName.Finished);

        _coverage = to;
        _active = leaveCovered;
        if (!leaveCovered)
        {
            Visible = false;
            MouseFilter = MouseFilterEnum.Ignore;
        }
        QueueRedraw();
    }

    private void SetCoverage(float coverage)
    {
        _coverage = Mathf.Clamp(coverage, 0f, 1f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_active && _coverage <= 0f) return;

        var bounds = new Rect2(Vector2.Zero, Size);
        if (bounds.Size.X <= 0f || bounds.Size.Y <= 0f) return;

        float coverage = Mathf.Clamp(_coverage, 0f, 1f);
        var backdrop = new Color(Ui.Bg.R, Ui.Bg.G, Ui.Bg.B, coverage);

        switch (_style)
        {
            case "wipe":
                DrawWipe(bounds, coverage, backdrop);
                break;
            case "scanline":
                DrawScanline(bounds, coverage, backdrop);
                break;
            default:
                DrawRect(bounds, backdrop);
                break;
        }
    }

    private void DrawWipe(Rect2 bounds, float coverage, Color backdrop)
    {
        float coveredWidth = bounds.Size.X * coverage;
        if (coveredWidth <= 0f) return;

        DrawRect(new Rect2(0f, 0f, coveredWidth, bounds.Size.Y), backdrop);
        if (coverage < 1f)
        {
            float edgeWidth = Ui.Px(3);
            float edgeX = Mathf.Max(0f, coveredWidth - edgeWidth);
            DrawRect(new Rect2(edgeX, 0f, Mathf.Min(edgeWidth, bounds.Size.X - edgeX), bounds.Size.Y),
                new Color(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B, coverage * 0.9f));
        }
    }

    private void DrawScanline(Rect2 bounds, float coverage, Color backdrop)
    {
        DrawRect(bounds, backdrop);
        float gap = Ui.Px(9);
        float lineHeight = Mathf.Max(1f, Ui.Px(1));
        var lineColor = new Color(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B, coverage * 0.18f);
        for (float y = 0f; y < bounds.Size.Y; y += gap)
            DrawRect(new Rect2(0f, y, bounds.Size.X, lineHeight), lineColor);

        float sweepY = bounds.Size.Y * (1f - coverage);
        DrawRect(new Rect2(0f, sweepY, bounds.Size.X, Ui.Px(2)),
            new Color(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B, coverage * 0.75f));
    }
}
