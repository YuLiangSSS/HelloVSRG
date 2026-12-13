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
    private Rect2 _dragStartRect;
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
    private readonly List<float> _guideLines = new();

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

    private JudgeSet JudgeSet => _play?.JudgeSetRef ?? JudgeDefaults.OsuMania(8);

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

        _guideLines.Clear();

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
            _play?.ApplyHudConfig(cfg);
            QueueRedraw();
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Move:
                ApplyMove(cfg, start, dragDelta, scale, scaleX);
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
                if (_selected == HudLayout.Element.JudgeCounter) cfg.JudgeCounterWidth = Math.Max(80, start.JudgeCounterWidth - (float)(dragDelta.X / scale));
                if (_selected == HudLayout.Element.ProgressBar)
                    cfg.ProgressBarWidth = Math.Max(200, start.ProgressBarWidth - (float)(dragDelta.X * 2 / scaleX));
                if (_selected == HudLayout.Element.Image)
                    cfg.ImageWidth = Math.Max(8, start.ImageWidth - (float)(dragDelta.X / scaleX));
                break;
            case DragMode.ResizeE:
                if (_selected == HudLayout.Element.ErrorBar) cfg.ErrorBarWidth = Math.Max(120, start.ErrorBarWidth + (float)(dragDelta.X / scaleX));
                if (_selected == HudLayout.Element.JudgeCounter) cfg.JudgeCounterWidth = Math.Max(80, start.JudgeCounterWidth + (float)(dragDelta.X / scale));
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

    private void ApplyMove(HudConfig cfg, HudConfig start, Vector2 delta, float scale, float scaleX)
    {
        switch (_selected)
        {
            case HudLayout.Element.ErrorBar:
            {
                // 误差条水平居中，只支持上下移动
                cfg.ErrorBarBottom = start.ErrorBarBottom - (float)(delta.Y / scale);
                break;
            }

            case HudLayout.Element.JudgeCounter:
            {
                cfg.JudgeCounterRight = start.JudgeCounterRight - (float)(delta.X / scale);
                cfg.JudgeCounterY = Math.Clamp(start.JudgeCounterY + (float)(delta.Y / scale / Size.Y), 0f, 1f);
                break;
            }

            case HudLayout.Element.JudgeText:
            {
                cfg.JudgeTextOffset = Math.Max(0, start.JudgeTextOffset - (float)(delta.Y / scale));
                break;
            }

            case HudLayout.Element.Combo:
            {
                cfg.ComboY = Math.Max(0, start.ComboY + (float)(delta.Y / scale));
                break;
            }

            case HudLayout.Element.Accuracy:
            {
                cfg.AccRight = Math.Max(0, start.AccRight - (float)(delta.X / scale));
                cfg.ScorePos = Math.Max(0, start.ScorePos + (float)(delta.Y / scale));
                break;
            }

            case HudLayout.Element.ProgressBar:
            {
                // 水平居中，只支持上下移动
                cfg.ProgressBarBottom = Math.Max(0, start.ProgressBarBottom - (float)(delta.Y / scale));
                break;
            }

            case HudLayout.Element.Text:
            {
                cfg.TextX = start.TextX + (float)(delta.X / scaleX);
                cfg.TextY = start.TextY + (float)(delta.Y / scale);
                break;
            }

            case HudLayout.Element.Image:
            {
                cfg.ImageX = start.ImageX + (float)(delta.X / scaleX);
                cfg.ImageY = start.ImageY + (float)(delta.Y / scale);
                break;
            }

            case HudLayout.Element.FastSlow:
            {
                cfg.FastSlowX = start.FastSlowX + (float)(delta.X / scaleX);
                cfg.FastSlowY = start.FastSlowY + (float)(delta.Y / scale);
                break;
            }
        }

        // 吸附
        if (SnapEnabled) ApplySnap(cfg, scale, scaleX);
    }

    /// <summary>对元素矩形应用吸附。</summary>
    private void ApplySnap(HudConfig cfg, float scale, float scaleX)
    {
        // KPS / 文本 / 图片支持自由摆放，不参与吸附
        if (_selected is HudLayout.Element.Kps or HudLayout.Element.Text or HudLayout.Element.Image or HudLayout.Element.FastSlow) return;

        var rect = HudLayout.GetRect(cfg, _selected, Size, JudgeLineY(), TrackCenterX(), KeyCount);

        // 收集吸附目标线（横竖各一组）
        var vLines = new List<float>(); // 竖直吸附线（X）
        var hLines = new List<float>(); // 水平吸附线（Y）

        // 屏幕中心线与边缘
        vLines.Add(Size.X * 0.5f);
        vLines.Add(0);
        vLines.Add(Size.X);
        hLines.Add(Size.Y * 0.5f);
        hLines.Add(0);
        hLines.Add(Size.Y);

        // 其它元素的边缘与中心
        foreach (HudLayout.Element el in HudLayout.All)
        {
            if (el == _selected) continue;
            var r = HudLayout.GetRect(cfg, el, Size, JudgeLineY(), TrackCenterX(), KeyCount);
            if (r.Size == Vector2.Zero) continue;
            vLines.Add(r.Position.X);
            vLines.Add(r.Position.X + r.Size.X * 0.5f);
            vLines.Add(r.End.X);
            hLines.Add(r.Position.Y);
            hLines.Add(r.Position.Y + r.Size.Y * 0.5f);
            hLines.Add(r.End.Y);
        }

        // 找最近的吸附线
        float Snap(float[] edges, List<float> lines)
        {
            float bestDelta = 0;
            float bestDist = SnapRadius;
            foreach (var line in lines)
            {
                foreach (var edge in edges)
                {
                    float d = line - edge;
                    if (Math.Abs(d) < bestDist)
                    {
                        bestDist = Math.Abs(d);
                        bestDelta = d;
                    }
                }
            }
            return bestDelta;
        }

        float snapX = Snap(new[] { rect.Position.X, rect.Position.X + rect.Size.X * 0.5f, rect.End.X }, vLines);
        float snapY = Snap(new[] { rect.Position.Y, rect.Position.Y + rect.Size.Y * 0.5f, rect.End.Y }, hLines);

        // 应用吸附：把元素矩形平移到吸附线上
        if (snapX != 0)
        {
            var after = HudLayout.GetRect(cfg, _selected, Size, JudgeLineY(), TrackCenterX(), KeyCount);
            float targetX = snapX;
            float deltaX = targetX - after.Position.X;
            ApplyHorizontalDelta(cfg, deltaX, scale, scaleX);
            RecordGuide(true, snapX);
        }

        if (snapY != 0)
        {
            var after = HudLayout.GetRect(cfg, _selected, Size, JudgeLineY(), TrackCenterX(), KeyCount);
            float deltaY = snapY - after.Position.Y;
            ApplyVerticalDelta(cfg, deltaY, scale, scaleX);
            RecordGuide(false, snapY);
        }
    }

    private void RecordGuide(bool vertical, float pos) => _guideLines.Add(pos);

    private void ApplyHorizontalDelta(HudConfig cfg, float deltaX, float scale, float scaleX)
    {
        switch (_selected)
        {
            case HudLayout.Element.JudgeCounter:
                cfg.JudgeCounterRight -= deltaX / scale;
                break;
            case HudLayout.Element.ErrorBar:
                // 误差条水平居中，仅记录参考线不位移
                break;
            case HudLayout.Element.Combo:
            case HudLayout.Element.JudgeText:
                // 这两个以轨道中心为锚，水平吸附只记录参考线
                break;
            case HudLayout.Element.Accuracy:
                cfg.AccRight -= deltaX / scaleX;
                break;
            case HudLayout.Element.ProgressBar:
                // 进度条水平居中，不响应水平位移
                break;
            case HudLayout.Element.FastSlow:
                cfg.FastSlowX += deltaX / scaleX;
                break;
        }
    }

    private void ApplyVerticalDelta(HudConfig cfg, float deltaY, float scale, float scaleX)
    {
        switch (_selected)
        {
            case HudLayout.Element.ErrorBar:
                cfg.ErrorBarBottom -= deltaY / scale;
                break;
            case HudLayout.Element.ProgressBar:
                cfg.ProgressBarBottom = Math.Max(0, cfg.ProgressBarBottom - deltaY / scale);
                break;
            case HudLayout.Element.JudgeCounter:
                cfg.JudgeCounterY += deltaY / scale / Size.Y;
                break;
            case HudLayout.Element.JudgeText:
                cfg.JudgeTextOffset -= deltaY / scale;
                break;
            case HudLayout.Element.Combo:
                cfg.ComboY += deltaY / scale;
                break;
            case HudLayout.Element.Accuracy:
                cfg.ScorePos += deltaY / scale;
                break;
            case HudLayout.Element.FastSlow:
                cfg.FastSlowY += deltaY / scale;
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
        foreach (var line in _guideLines)
        {
            if (line <= Size.X) DrawRect(new Rect2(line - 1, 0, 2, Size.Y), new Color(0.3f, 1f, 0.5f, 0.7f));
            else DrawRect(new Rect2(0, line - Size.X - 1, Size.X, 2), new Color(0.3f, 1f, 0.5f, 0.7f));
        }
    }

    private void DrawHandle(Vector2 center)
    {
        DrawRect(new Rect2(center - new Vector2(HandleSize / 2f, HandleSize / 2f), new Vector2(HandleSize, HandleSize)),
            Colors.White);
        DrawRect(new Rect2(center - new Vector2(HandleSize / 2f, HandleSize / 2f), new Vector2(HandleSize, HandleSize)),
            Ui.Accent, filled: false, 1f);
    }
}