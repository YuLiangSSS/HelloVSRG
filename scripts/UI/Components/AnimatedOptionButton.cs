using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// OptionButton 的轻量滑入/滑出包装：不改动原选项数据，只对 PopupMenu 的窗口位置做
/// 一小段位移，拖出下拉菜单的“滑出”手势。
/// </summary>
public sealed partial class AnimatedOptionButton : OptionButton
{
    private PopupMenu? _popup;
    private Tween? _popupTween;
    private bool _closingPopup;

    public override void _Ready()
    {
        _popup = GetPopup();
        if (_popup == null) return;
        _popup.HideOnItemSelection = false;
        _popup.AboutToPopup += OnAboutToPopup;
        _popup.IdPressed += OnPopupIdPressed;
        _popup.IndexPressed += OnPopupIndexPressed;
        _popup.CloseRequested += OnPopupCloseRequested;
        _popup.PopupHide += OnPopupHide;
    }

    /// <summary>设置下拉列表的最大显示尺寸；超出部分由 PopupMenu 内部滚动。</summary>
    public void SetPopupMaxSize(Vector2I maxSize)
    {
        _popup ??= GetPopup();
        if (_popup != null) _popup.MaxSize = maxSize;
    }

    private void OnAboutToPopup()
    {
        if (!Settings.UiControlAnimationsEnabled) return;
        CallDeferred(nameof(BeginPopupSlideIn));
    }

    private void BeginPopupSlideIn()
    {
        if (_popup == null || !GodotObject.IsInstanceValid(_popup) || !_popup.Visible
            || !Settings.UiControlAnimationsEnabled)
            return;

        StopPopupTween();
        _closingPopup = false;
        Vector2I target = _popup.Position;
        _popup.Position = target - new Vector2I(0, Ui.Px(18));
        _popupTween = CreateTween();
        _popupTween.TweenProperty(_popup, "position", target, 0.16)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
    }

    private void OnPopupIdPressed(long id)
    {
        if (_popup == null || !GodotObject.IsInstanceValid(_popup)) return;
        if (!Settings.UiControlAnimationsEnabled)
        {
            _popup.Hide();
            return;
        }
        StartPopupSlideOut();
    }

    private void OnPopupIndexPressed(long index)
    {
        if (_popup == null || !GodotObject.IsInstanceValid(_popup)) return;
        if (!Settings.UiControlAnimationsEnabled)
        {
            _popup.Hide();
            return;
        }
        StartPopupSlideOut();
    }

    private void OnPopupCloseRequested()
    {
        if (_popup == null || !GodotObject.IsInstanceValid(_popup) || !_popup.Visible) return;
        if (!Settings.UiControlAnimationsEnabled)
        {
            _popup.Hide();
            return;
        }
        StartPopupSlideOut();
    }

    private void StartPopupSlideOut()
    {
        if (_popup == null || _closingPopup) return;
        _closingPopup = true;
        StopPopupTween();
        Vector2I target = _popup.Position - new Vector2I(0, Ui.Px(14));
        _popupTween = CreateTween();
        _popupTween.TweenProperty(_popup, "position", target, 0.12)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.In);
        _popupTween.TweenCallback(Callable.From(HidePopupAfterSlide));
    }

    private void HidePopupAfterSlide()
    {
        if (_popup != null && GodotObject.IsInstanceValid(_popup))
            _popup.Hide();
        _closingPopup = false;
    }

    private void OnPopupHide()
    {
        StopPopupTween();
        _closingPopup = false;
    }

    private void StopPopupTween()
    {
        if (_popupTween != null && GodotObject.IsInstanceValid(_popupTween))
            _popupTween.Kill();
        _popupTween = null;
    }
}
