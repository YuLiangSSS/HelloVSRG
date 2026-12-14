using Godot;

namespace HelloVSRG.UI;

public sealed partial class SignalButtonFeedback : Control
{
    private float _progress = 1f;
    private float _origin;
    private Tween? _tween;

    public SignalButtonFeedback()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ZIndex = 1;
    }

    public void Trigger(float origin)
    {
        if (!HelloVSRG.Core.Settings.UiControlAnimationsEnabled)
        {
            _progress = 1f;
            QueueRedraw();
            return;
        }
        _origin = Mathf.Clamp(origin, 0f, Size.X);
        _progress = 0f;
        if (_tween != null && GodotObject.IsInstanceValid(_tween)) _tween.Kill();
        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(value =>
        {
            _progress = value;
            QueueRedraw();
        }), 0f, 1f, 0.34)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
    }

    public override void _Draw()
    {
        if (_progress >= 1f || Size.X <= 0f || Size.Y <= 0f) return;

        float reach = Size.X * 0.5f * _progress;
        float left = Mathf.Max(0f, _origin - reach);
        float right = Mathf.Min(Size.X, _origin + reach);
        float fade = (1f - _progress) * 0.82f;
        float y = Size.Y - Ui.Px(2);
        DrawLine(new Vector2(left, y), new Vector2(right, y), Ui.Accent with { A = fade }, Ui.Px(2));
        DrawCircle(new Vector2(_origin, y), Ui.Px(2) * (1f - _progress * 0.55f),
            Colors.White with { A = fade });
    }
}
