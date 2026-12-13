using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;
using HelloVSRG.Screens;

namespace HelloVSRG.UI;

/// <summary>
/// HUD 编辑器的拖拽叠加层。画在回放画面之上：
/// - 给每个元素画选中框与 8 个手柄（4 角 + 4 边）
/// - 处理鼠标点选、拖拽移动、手柄缩放
/// - 吸附：元素中心线、元素边缘、屏幕中心线、屏幕边缘
/// - 对齐参考线（绿线）
/// </summary>
public sealed partial class HudDragLayer : Control
{
    private HudConfig _config = new();
    private HudLayout.Element _selected;
    private PlayScreen? _play;

    /// <summary>false = 当前是皮肤编辑页：不拖 HUD、不画选框，只用于空白点击和进度条转发。</summary>
    public bool AllowEditing = true;

    /// <summary>吸附开关（用户可设置）。</summary>
    public bool SnapEnabled = true;

    /// <summary>吸附距离（像素）。</summary>
    public const float SnapRadius = 8f;

    /// <summary>是否正在拖拽、拖拽什么（本体/某个手柄）。</summary>
    private DragMode _dragMode;
    private Vector2 _dragStartMouse;
    private HudConfig _dragStartConfig = new();

    /// <summary>拆分模式下正在拖拽的键格下标（-1 = 拖整体）。</summary>
    private int _kpsCell = -1;

    private int KeyCount => _play?.KeyCount ?? 4;

    private enum DragMode
    {
        None,
        Move,
        ResizeN, ResizeS, ResizeW, ResizeE,
        ResizeNW, ResizeNE, ResizeSW, ResizeSE,
    }

    /// <summary>吸附参考线（本帧画出的绿线，坐标为画布坐标）。</summary>
    private readonly List<float> _verticalGuides = new();
    private readonly List<float> _horizontalGuides = new();

    /// <summary>
    /// 一条候选吸附线。Anchor：0=左/上边缘，1=中线，2=右/下边缘。
    /// Priority：1=其它元素中心，2=其它元素边缘，3=屏幕边缘（屏幕中心单独优先处理）。
    /// </summary>
    private readonly record struct SnapTarget(float Line, int Priority, int Anchor);

    /// <summary>一次吸附命中：把元素移动 <see cref="Delta"/> 后，边缘/中线会落在 <see cref="Line"/>。</summary>
    private readonly record struct SnapMatch(float Delta, float Line);

    /// <summary>绑定回放画面与配置。</summary>
    public void Setup(PlayScreen play, HudConfig config, HudLayout.Element selected)
    {
        _play = play;
        _config = config;
        _selected = selected;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        QueueRedraw();
    }

    public void Select(HudLayout.Element el)
    {
        _selected = el;
        QueueRedraw();
    }

    private float JudgeLineY() => _play?.JudgeLineY() ?? Size.Y * 0.84f;

    private float TrackCenterX() => _play?.TrackCenterX() ?? Size.X * 0.5f;

    private Rect2 RectOf(HudLayout.Element el) => HudLayout.GetRect(_config, el, Size, JudgeLineY(), TrackCenterX(), KeyCount);

    // ---------- 命中检测 ----------

    /// <summary>手柄随预览画布等比缩放；小屏时仍保留最小可点击尺寸。</summary>
    private float HandleSize => Mathf.Max(5f, 8f * Size.Y / 900f);

    private DragMode HitHandle(Vector2 pos, Rect2 r)
    {
        bool N(Vector2 p) => Math.Abs(p.Y - r.Position.Y) <= HandleSize && p.X >= r.Position.X - HandleSize && p.X <= r.End.X + HandleSize;
        bool S(Vector2 p) => Math.Abs(p.Y - r.End.Y) <= HandleSize && p.X >= r.Position.X - HandleSize && p.X <= r.End.X + HandleSize;
        bool W(Vector2 p) => Math.Abs(p.X - r.Position.X) <= HandleSize && p.Y >= r.Position.Y - HandleSize && p.Y <= r.End.Y + HandleSize;
        bool E(Vector2 p) => Math.Abs(p.X - r.End.X) <= HandleSize && p.Y >= r.Position.Y - HandleSize && p.Y <= r.End.Y + HandleSize;

        if (N(pos) && W(pos)) return DragMode.ResizeNW;
        if (N(pos) && E(pos)) return DragMode.ResizeNE;
        if (S(pos) && W(pos)) return DragMode.ResizeSW;
        if (S(pos) && E(pos)) return DragMode.ResizeSE;
        if (N(pos)) return DragMode.ResizeN;
        if (S(pos)) return DragMode.ResizeS;
        if (W(pos)) return DragMode.ResizeW;
        if (E(pos)) return DragMode.ResizeE;
        return DragMode.None;
    }

    /// <summary>该 HUD 元素当前是否显示（点击空白判断不能把隐藏元素算进去）。</summary>
    private bool IsVisible(HudLayout.Element el) => el switch
    {
        HudLayout.Element.JudgeCounter => _config.ShowJudgeCounter,
        HudLayout.Element.ErrorBar => _config.ShowErrorBar,
        HudLayout.Element.JudgeText => _config.ShowJudgeText,
        HudLayout.Element.Combo => _config.ShowCombo,
        HudLayout.Element.Accuracy => _config.ShowAccuracy,
        HudLayout.Element.ProgressBar => _config.ShowProgressBar,
        HudLayout.Element.FastSlow => _config.ShowFastSlow,
        HudLayout.Element.Kps => _config.ShowKps,
        HudLayout.Element.Text => _config.ShowText,
        HudLayout.Element.Image => _config.ShowImage,
        _ => false,
    };

    private HudLayout.Element? HitVisibleElement(Vector2 pos)
    {
        foreach (var el in HudLayout.All)
        {
            if (!IsVisible(el)) continue;
            var rect = RectOf(el);
            if (rect.Size.X > 0.5f && rect.Size.Y > 0.5f && rect.HasPoint(pos)) return el;
        }
        return null;
    }

    // ---------- 鼠标事件 ----------

    public override void _GuiInput(InputEvent @event)
    {
        // 拖拽中的移动（Godot 在按住期间会持续投递 motion，即使指针出界）
        if (@event is InputEventMouseMotion motion)
        {
            if (_dragMode != DragMode.None)
                ApplyDrag(motion.Position);
            return;
        }

        if (@event is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Left) return;

        var pos = mb.Position;
        var sel = RectOf(_selected);

        if (mb.Pressed)
        {
            _kpsCell = -1;

            // 点击任意 HUD 控件时先选中它（全屏时没有左侧属性栏，也能直接点选编辑）。
            HudLayout.Element? clickedElement = HitVisibleElement(pos);

            // 皮肤编辑页不需要拖 HUD：空白点击用于进出全屏，进度条点击转发为 seek。
            if (!AllowEditing)
            {
                if (clickedElement == HudLayout.Element.ProgressBar)
                    ProgressBarClicked?.Invoke(mb.GlobalPosition);
                else if (!clickedElement.HasValue)
                    EmptyAreaClicked?.Invoke();
                AcceptEvent();
                return;
            }
            if (clickedElement.HasValue && clickedElement.Value != _selected)
            {
                _selected = clickedElement.Value;
                ElementClicked?.Invoke(clickedElement.Value);
                sel = RectOf(_selected);
                QueueRedraw();
            }

            // 拆分模式下：点中哪个键格就单独拖哪个
            if (_selected == HudLayout.Element.Kps && _config.KpsSplit)
            {
                for (int i = 0; i < KeyCount; i++)
                {
                    if (!KpsLayout.CellRect(_config, Size, i, KeyCount).HasPoint(pos)) continue;
                    _kpsCell = i;
                    _dragMode = DragMode.Move;
                    _dragStartMouse = pos;
                    _dragStartConfig = _config.Clone();
                    AcceptEvent();
                    return;
                }
            }

            var handle = HitHandle(pos, sel);

            if (handle != DragMode.None)
            {
                _dragMode = handle;
                _dragStartMouse = pos;
                _dragStartConfig = _config.Clone();
                AcceptEvent();
                return;
            }

            if (sel.HasPoint(pos))
            {
                _dragMode = DragMode.Move;
                _dragStartMouse = pos;
                _dragStartConfig = _config.Clone();
                AcceptEvent();
                return;
            }

            if (!clickedElement.HasValue)
            {
                EmptyAreaClicked?.Invoke();
                AcceptEvent();
            }
        }
        else
        {
            if (_dragMode != DragMode.None)
            {
                _dragMode = DragMode.None;
                _kpsCell = -1;
                _verticalGuides.Clear();
                _horizontalGuides.Clear();
                QueueRedraw();
                Accepted();
                AcceptEvent();
            }
        }
    }

    /// <summary>拖拽结束时回调（保存用）。</summary>
    public event Action? DragCommitted;

    /// <summary>点击 HUD 控件时触发（全屏预览里可直接点选）。</summary>
    public event Action<HudLayout.Element>? ElementClicked;

    /// <summary>点击所有可见 HUD 控件以外的空白时触发（用于全屏/小屏切换）。</summary>
    public event Action? EmptyAreaClicked;

    /// <summary>皮肤编辑页点击进度条时触发，参数为全局鼠标坐标。</summary>
    public event Action<Vector2>? ProgressBarClicked;

    private void Accepted()
    {
        DragCommitted?.Invoke();
    }

    // ---------- 拖拽应用 ----------

    private void ApplyDrag(Vector2 mouse)
    {
        if (_dragMode == DragMode.None) return;

        var dragDelta = mouse - _dragStartMouse;
        var cfg = _config;
        var start = _dragStartConfig;
        float scale = Size.Y / 900f;
        float scaleX = Size.X / 1600f;

        _verticalGuides.Clear();
        _horizontalGuides.Clear();

        // KPS 组件：整体移动 / 拆分后单键移动 / 缩放手柄改整体缩放
        if (_selected == HudLayout.Element.Kps)
        {
            switch (_dragMode)
            {
                case DragMode.Move:
                    if (_kpsCell >= 0 && _kpsCell < cfg.KpsKeyX.Length)
                    {
                        cfg.KpsKeyX[_kpsCell] = start.KpsKeyX[_kpsCell] + (float)(dragDelta.X / scaleX);
                        cfg.KpsKeyY[_kpsCell] = start.KpsKeyY[_kpsCell] + (float)(dragDelta.Y / scale);
                    }
                    else
                    {
                        cfg.KpsX = start.KpsX + (float)(dragDelta.X / scaleX);
                        cfg.KpsY = start.KpsY + (float)(dragDelta.Y / scale);
                    }
                    break;
                case DragMode.ResizeE:
                case DragMode.ResizeSE:
                case DragMode.ResizeNE:
                    cfg.KpsScale = Mathf.Max(0.2f, start.KpsScale + (float)(dragDelta.X / 300f));
                    break;
                case DragMode.ResizeW:
                case DragMode.ResizeSW:
                case DragMode.ResizeNW:
                    cfg.KpsScale = Mathf.Max(0.2f, start.KpsScale - (float)(dragDelta.X / 300f));
                    break;
                case DragMode.ResizeS:
                    cfg.KpsScale = Mathf.Max(0.2f, start.KpsScale + (float)(dragDelta.Y / 200f));
                    break;
                case DragMode.ResizeN:
                    cfg.KpsScale = Mathf.Max(0.2f, start.KpsScale - (float)(dragDelta.Y / 200f));
                    break;
            }
            if (_dragMode == DragMode.Move && SnapEnabled) ApplySnap(cfg);
            _play?.ApplyHudConfig(cfg);
            QueueRedraw();
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Move:
                ApplyMove(cfg, start, dragDelta, scaleX, scale);
                if (SnapEnabled) ApplySnap(cfg);
                break;
            case DragMode.ResizeN:
                if (_selected == HudLayout.Element.JudgeText)
                    cfg.JudgeTextOffset = start.JudgeTextOffset - (float)(dragDelta.Y / scale);
                if (_selected == HudLayout.Element.Combo)
                    cfg.ComboY = start.ComboY + (float)(dragDelta.Y / scale);
                if (_selected == HudLayout.Element.ProgressBar)
                    cfg.ProgressBarHeight = Math.Max(8, start.ProgressBarHeight - (float)(dragDelta.Y / scale));
                if (_selected == HudLayout.Element.Image)
                    cfg.ImageHeight = Math.Max(8, start.ImageHeight - (float)(dragDelta.Y / scale));
                break;
            case DragMode.ResizeS:
                if (_selected == HudLayout.Element.ErrorBar) cfg.ErrorBarHeight = Math.Max(30, start.ErrorBarHeight + (float)(dragDelta.Y / scale));
                if (_selected == HudLayout.Element.ProgressBar)
                    cfg.ProgressBarBottom = Math.Max(0, start.ProgressBarBottom - (float)(dragDelta.Y / scale));
                if (_selected == HudLayout.Element.Image)
                    cfg.ImageHeight = Math.Max(8, start.ImageHeight + (float)(dragDelta.Y / scale));
                if (_selected == HudLayout.Element.Text)
                    cfg.TextSize = Math.Max(8, start.TextSize + (int)(dragDelta.Y / scale));
                break;
            case DragMode.ResizeW:
                if (_selected == HudLayout.Element.ErrorBar) cfg.ErrorBarWidth = Math.Max(120, start.ErrorBarWidth - (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.JudgeCounter) cfg.JudgeCounterWidth = Math.Max(80, start.JudgeCounterWidth - (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.ProgressBar)
                    cfg.ProgressBarWidth = Math.Max(200, start.ProgressBarWidth - (float)(dragDelta.X * 2 / scaleX));
                if (_selected == HudLayout.Element.Image)
                    cfg.ImageWidth = Math.Max(8, start.ImageWidth - (float)(dragDelta.X / scaleX));
                break;
            case DragMode.ResizeE:
                if (_selected == HudLayout.Element.ErrorBar) cfg.ErrorBarWidth = Math.Max(120, start.ErrorBarWidth + (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.JudgeCounter) cfg.JudgeCounterWidth = Math.Max(80, start.JudgeCounterWidth + (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.ProgressBar)
                    cfg.ProgressBarWidth = Math.Max(200, start.ProgressBarWidth + (float)(dragDelta.X * 2 / scaleX));
                if (_selected == HudLayout.Element.Image)
                    cfg.ImageWidth = Math.Max(8, start.ImageWidth + (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.Text)
                    cfg.TextSize = Math.Max(8, start.TextSize + (int)(dragDelta.X / scale));
                break;
        }

        _play?.ApplyHudConfig(cfg);
        QueueRedraw();
    }

    private void ApplyMove(HudConfig cfg, HudConfig start, Vector2 delta, float scaleX, float scaleY)
    {
        switch (_selected)
        {
            case HudLayout.Element.ErrorBar:
            {
                // 误差条水平居中，只支持上下移动
                cfg.ErrorBarBottom = start.ErrorBarBottom - delta.Y / scaleY;
                break;
            }

            case HudLayout.Element.JudgeCounter:
            {
                cfg.JudgeCounterRight = start.JudgeCounterRight - delta.X / scaleX;
                // JudgeCounterY 是「可移动范围内的 0~1 比例」，不是直接的像素偏移。
                float freeHeight = Mathf.Max(1f, Size.Y - 6f * start.JudgeCounterRowHeight * scaleY);
                cfg.JudgeCounterY = Mathf.Clamp(start.JudgeCounterY + delta.Y / freeHeight, 0f, 1f);
                break;
            }

            case HudLayout.Element.JudgeText:
            {
                cfg.JudgeTextOffset = Math.Max(0, start.JudgeTextOffset - delta.Y / scaleY);
                break;
            }

            case HudLayout.Element.Combo:
            {
                cfg.ComboY = Math.Max(0, start.ComboY + delta.Y / scaleY);
                break;
            }

            case HudLayout.Element.Accuracy:
            {
                cfg.AccRight = Math.Max(0, start.AccRight - delta.X / scaleX);
                cfg.ScorePos = Math.Max(0, start.ScorePos + delta.Y / scaleY);
                break;
            }

            case HudLayout.Element.ProgressBar:
            {
                // 水平居中，只支持上下移动
                cfg.ProgressBarBottom = Math.Max(0, start.ProgressBarBottom - delta.Y / scaleY);
                break;
            }

            case HudLayout.Element.Text:
            {
                cfg.TextX = start.TextX + delta.X / scaleX;
                cfg.TextY = start.TextY + delta.Y / scaleY;
                break;
            }

            case HudLayout.Element.Image:
            {
                cfg.ImageX = start.ImageX + delta.X / scaleX;
                cfg.ImageY = start.ImageY + delta.Y / scaleY;
                break;
            }

            case HudLayout.Element.FastSlow:
            {
                cfg.FastSlowX = start.FastSlowX + delta.X / scaleX;
                cfg.FastSlowY = start.FastSlowY + delta.Y / scaleY;
                break;
            }
        }
    }

    /// <summary>
    /// 重做后的吸附：先判断屏幕中心，再判断屏幕边缘和其它可见 HUD 元素。
    /// 每次鼠标移动只在“未吸附矩形”的基础上算一次吸附，避免反复移动配置导致来回瞬移。
    /// </summary>
    private void ApplySnap(HudConfig cfg)
    {
        if (!SnapEnabled || _dragMode != DragMode.Move) return;

        var rect = SelectedRect();
        if (rect.Size.X <= 0.5f || rect.Size.Y <= 0.5f) return;

        // 1) 屏幕中心优先级最高：只把“控件中线”吸到屏幕中线。
        var matchX = CanMoveHorizontally
            ? FindCenterSnap(rect, horizontal: true) ?? FindBestSnap(rect, horizontal: true)
            : null;
        var matchY = CanMoveVertically
            ? FindCenterSnap(rect, horizontal: false) ?? FindBestSnap(rect, horizontal: false)
            : null;

        // Y 用当前 X 位置算，避免横向吸附后纵向参考线还基于旧位置。
        if (matchX.HasValue)
        {
            var shifted = ShiftRect(rect, new Vector2(matchX.Value.Delta, 0));
            if (CanMoveVertically)
                matchY = FindCenterSnap(shifted, horizontal: false) ?? FindBestSnap(shifted, horizontal: false);
        }

        var delta = new Vector2(matchX?.Delta ?? 0f, matchY?.Delta ?? 0f);
        if (delta == Vector2.Zero) return;

        ApplySnapDelta(cfg, delta, rect);

        if (matchX.HasValue) _verticalGuides.Add(matchX.Value.Line);
        if (matchY.HasValue) _horizontalGuides.Add(matchY.Value.Line);
    }

    private Rect2 SelectedRect()
    {
        if (_selected == HudLayout.Element.Kps && _config.KpsSplit
            && _kpsCell >= 0 && _kpsCell < KeyCount)
            return KpsLayout.CellRect(_config, Size, _kpsCell, KeyCount);
        return RectOf(_selected);
    }

    private static Rect2 ShiftRect(Rect2 rect, Vector2 delta)
        => new(rect.Position + delta, rect.Size);

    /// <summary>只有控件中心与屏幕中心比较，保证“中线吸附”语义明确。</summary>
    private SnapMatch? FindCenterSnap(Rect2 rect, bool horizontal)
    {
        float anchor = horizontal ? rect.GetCenter().X : rect.GetCenter().Y;
        float line = horizontal ? Size.X * 0.5f : Size.Y * 0.5f;
        float delta = line - anchor;
        return Math.Abs(delta) <= SnapRadius ? new SnapMatch(delta, line) : null;
    }

    /// <summary>屏幕边缘与其它可见 HUD 元素的中心/边缘吸附。</summary>
    private SnapMatch? FindBestSnap(Rect2 rect, bool horizontal)
    {
        var targets = BuildSnapTargets(horizontal);
        if (targets.Count == 0) return null;

        float[] anchors = horizontal
            ? new[] { rect.Position.X, rect.GetCenter().X, rect.End.X }
            : new[] { rect.Position.Y, rect.GetCenter().Y, rect.End.Y };

        SnapMatch? best = null;
        float bestDistance = SnapRadius;
        int bestPriority = int.MaxValue;

        foreach (var target in targets)
        {
            int anchorIndex = Mathf.Clamp(target.Anchor, 0, anchors.Length - 1);
            float anchor = anchors[anchorIndex];
            float delta = target.Line - anchor;
            float distance = Math.Abs(delta);
            if (distance > SnapRadius + 0.001f) continue;

            bool closer = distance < bestDistance - 0.001f;
            bool sameDistanceBetterPriority = Math.Abs(distance - bestDistance) <= 0.001f
                && target.Priority < bestPriority;
            if (!closer && !sameDistanceBetterPriority) continue;

            bestDistance = distance;
            bestPriority = target.Priority;
            best = new SnapMatch(delta, target.Line);
        }

        return best;
    }

    private List<SnapTarget> BuildSnapTargets(bool horizontal)
    {
        var targets = new List<SnapTarget>
        {
            // 屏幕左/上边缘对左/上边缘，屏幕右/下边缘对右/下边缘。
            // 屏幕中心线不放在这里，已由 FindCenterSnap 单独优先处理。
            new(0f, 3, 0),
            new(horizontal ? Size.X : Size.Y, 3, 2),
        };

        foreach (var el in HudLayout.All)
        {
            if (el == _selected || !IsVisible(el)) continue;
            var rect = RectOf(el);
            if (rect.Size.X <= 0.5f || rect.Size.Y <= 0.5f) continue;

            float center = horizontal ? rect.GetCenter().X : rect.GetCenter().Y;
            float start = horizontal ? rect.Position.X : rect.Position.Y;
            float end = horizontal ? rect.End.X : rect.End.Y;
            targets.Add(new SnapTarget(center, 1, 1));
            targets.Add(new SnapTarget(start, 2, 0));
            targets.Add(new SnapTarget(end, 2, 2));
        }

        return targets;
    }

    private bool CanMoveHorizontally => _selected switch
    {
        // 这些控件的水平位置由轨道中心或屏幕居中决定，不能单独拖动 X。
        HudLayout.Element.ErrorBar
            or HudLayout.Element.JudgeText
            or HudLayout.Element.Combo
            or HudLayout.Element.ProgressBar => false,
        _ => true,
    };

    private bool CanMoveVertically => true;

    /// <summary>把已算好的吸附位移写回各元素自己的配置字段。</summary>
    private void ApplySnapDelta(HudConfig cfg, Vector2 delta, Rect2 rect)
    {
        float scaleX = Mathf.Max(0.001f, Size.X / 1600f);
        float scaleY = Mathf.Max(0.001f, Size.Y / 900f);

        switch (_selected)
        {
            case HudLayout.Element.JudgeCounter:
                cfg.JudgeCounterRight = Math.Max(0, cfg.JudgeCounterRight - delta.X / scaleX);
                float freeHeight = Mathf.Max(1f, Size.Y - rect.Size.Y);
                cfg.JudgeCounterY = Mathf.Clamp(cfg.JudgeCounterY + delta.Y / freeHeight, 0f, 1f);
                break;

            case HudLayout.Element.ErrorBar:
                cfg.ErrorBarBottom = Math.Max(0, cfg.ErrorBarBottom - delta.Y / scaleY);
                break;

            case HudLayout.Element.JudgeText:
                cfg.JudgeTextOffset = Math.Max(0, cfg.JudgeTextOffset - delta.Y / scaleY);
                break;

            case HudLayout.Element.Combo:
                cfg.ComboY = Math.Max(0, cfg.ComboY + delta.Y / scaleY);
                break;

            case HudLayout.Element.Accuracy:
                cfg.AccRight = Math.Max(0, cfg.AccRight - delta.X / scaleX);
                cfg.ScorePos = Math.Max(0, cfg.ScorePos + delta.Y / scaleY);
                break;

            case HudLayout.Element.ProgressBar:
                cfg.ProgressBarBottom = Math.Max(0, cfg.ProgressBarBottom - delta.Y / scaleY);
                break;

            case HudLayout.Element.FastSlow:
                cfg.FastSlowX += delta.X / scaleX;
                cfg.FastSlowY += delta.Y / scaleY;
                break;

            case HudLayout.Element.Kps:
                if (_config.KpsSplit && _kpsCell >= 0 && _kpsCell < cfg.KpsKeyX.Length)
                {
                    cfg.KpsKeyX[_kpsCell] += delta.X / scaleX;
                    cfg.KpsKeyY[_kpsCell] += delta.Y / scaleY;
                }
                else
                {
                    cfg.KpsX += delta.X / scaleX;
                    cfg.KpsY += delta.Y / scaleY;
                }
                break;

            case HudLayout.Element.Text:
                cfg.TextX += delta.X / scaleX;
                cfg.TextY += delta.Y / scaleY;
                break;

            case HudLayout.Element.Image:
                cfg.ImageX += delta.X / scaleX;
                cfg.ImageY += delta.Y / scaleY;
                break;
        }
    }

    // ---------- 绘制 ----------

    public override void _Draw()
    {
        if (!AllowEditing) return;
        var sel = RectOf(_selected);

        if (_selected == HudLayout.Element.Kps && _config.KpsSplit)
        {
            // 拆分模式：给每个键格画独立选中框，提示可以单独拖
            for (int i = 0; i < KeyCount; i++)
            {
                var cell = KpsLayout.CellRect(_config, Size, i, KeyCount);
                DrawRect(cell, Ui.Accent with { A = 0.9f }, filled: false, 2f);
            }
        }
        else
        {
            // 选中框
            DrawRect(sel, new Color(0, 0, 0, 0.01f), filled: false, 2f);

            // 手柄：4 角 + 4 边
            DrawHandle(new Vector2(sel.Position.X, sel.Position.Y));
            DrawHandle(new Vector2(sel.End.X, sel.Position.Y));
            DrawHandle(new Vector2(sel.Position.X, sel.End.Y));
            DrawHandle(new Vector2(sel.End.X, sel.End.Y));
            DrawHandle(new Vector2(sel.GetCenter().X, sel.Position.Y));
            DrawHandle(new Vector2(sel.GetCenter().X, sel.End.Y));
            DrawHandle(new Vector2(sel.Position.X, sel.GetCenter().Y));
            DrawHandle(new Vector2(sel.End.X, sel.GetCenter().Y));
        }

        // 吸附参考线（绿）
        var guideColor = new Color(0.3f, 1f, 0.5f, 0.7f);
        foreach (float x in _verticalGuides)
            DrawRect(new Rect2(x - 1f, 0f, 2f, Size.Y), guideColor);
        foreach (float y in _horizontalGuides)
            DrawRect(new Rect2(0f, y - 1f, Size.X, 2f), guideColor);
    }

    private void DrawHandle(Vector2 center)
    {
        DrawRect(new Rect2(center - new Vector2(HandleSize / 2f, HandleSize / 2f), new Vector2(HandleSize, HandleSize)),
            Colors.White);
        DrawRect(new Rect2(center - new Vector2(HandleSize / 2f, HandleSize / 2f), new Vector2(HandleSize, HandleSize)),
            Ui.Accent, filled: false, 1f);
    }
}