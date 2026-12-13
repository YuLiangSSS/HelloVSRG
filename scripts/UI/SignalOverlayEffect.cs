using Godot;

using System;
using System.Collections.Generic;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

public sealed partial class SignalOverlayEffect : Control
{
    private sealed class Particle
    {
        public Vector2 Position;
        public Vector2 Velocity;
        public float Radius;
        public float Age;
        public float Lifetime;
    }

    private sealed class ShatterPiece
    {
        public Polygon2D Node = null!;
        public Vector2 Position;
        public Vector2 Velocity;
        public float RotationSpeed;
        public float FlipPhase;
        public float FlipSpeed;
        public float Age;
        public float Lifetime;
        public float BaseScale;
    }

    private const double CrackSeconds = 0.075;
    private const float ShardGravity = 1480f;

    private readonly List<Particle> _particles = new();
    private readonly List<ShatterPiece> _shards = new();
    private readonly List<Vector2[]> _crackLines = new();
    private readonly Random _random = new();
    private ImageTexture? _shatterTexture;
    private bool _cracking;
    private bool _shattering;
    private double _crackAge;
    private double _shatterAge;
    private float _shatterDim = 0.62f;
    private Vector2 _shatterOrigin;
    private Control? _host;
    private Control? _surface;
    private Tween? _tween;
    private Action? _afterClose;
    private Color _hostModulate = Colors.White;
    private Color _surfaceModulate = Colors.White;
    private Vector2 _surfaceScale = Vector2.One;
    private Rect2 _surfaceRect;
    private float _openProgress;
    private float _flash;
    private bool _hostTargetInitialized;
    private bool _surfaceTargetInitialized;
    private bool _opening;
    private bool _bursting;
    private bool _flashing;
    private bool _closing;
    private Control.MouseFilterEnum _hostMouseFilter;

    public SignalOverlayEffect()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 16;
        Visible = false;
        SetProcess(false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Open(Control host, Control surface)
    {
        if (_closing) return;
        StopTween();
        _host = host;
        _surface = surface;
        _hostMouseFilter = host.MouseFilter;
        _afterClose = null;
        _opening = false;
        _flashing = false;
        _flash = 0f;
        _bursting = false;
        _particles.Clear();
        ClearShards();
        SetProcess(false);
        if (!CanAnimate)
        {
            ResetToVisible(host, surface);
            return;
        }

        CaptureTargets(host, surface);
        surface.Visible = true;
        surface.Scale = _surfaceScale;
        surface.Modulate = _surfaceModulate;
        host.Visible = true;
        host.Modulate = _hostModulate;
        host.MouseFilter = MouseFilterEnum.Stop;
        host.MoveToFront();

        if (Settings.OverlayOpenAnimation == Settings.OverlayAnimationStyle.Fade)
        {
            BeginFadeOpen();
            return;
        }

        surface.Modulate = _surfaceModulate with { A = 0f };
        AttachToHostLayer();
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        _opening = true;
        CallDeferred(MethodName.BeginOpen);
    }

    private void BeginFadeOpen()
    {
        if (_host == null || !GodotObject.IsInstanceValid(_host)) return;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        _host.Modulate = _hostModulate with { A = 0f };
        UiSounds.OverlayOpen();

        _tween = CreateTween();
        _tween.TweenProperty(_host, "modulate:a", _hostModulate.A, 0.18)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
        _tween.TweenCallback(Callable.From(FinishFadeOpen));
    }

    private void FinishFadeOpen()
    {
        if (_host != null && GodotObject.IsInstanceValid(_host))
            _host.Modulate = _hostModulate;
        MouseFilter = MouseFilterEnum.Ignore;
        _opening = false;
        QueueRedraw();
    }

    private void BeginOpen()
    {
        if (!_opening || _surface == null || !GodotObject.IsInstanceValid(_surface)) return;
        _surface.PivotOffset = _surface.Size * 0.5f;
        _openProgress = 0f;
        _surfaceRect = MeasureSurface();
        QueueRedraw();
        UiSounds.OverlayOpen();

        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(SetOpenProgress), 0f, 1f, 0.32)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_surface, "modulate:a", _surfaceModulate.A, 0.1)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
        _tween.TweenCallback(Callable.From(FinishOpen));
    }

    private void FinishOpen()
    {
        _opening = false;
        MouseFilter = MouseFilterEnum.Ignore;
        QueueRedraw();
    }

    public bool Close(Control host, Control surface, Action? afterClose = null)
    {
        if (_closing || !host.Visible) return false;

        StopTween();
        _host = host;
        _surface = surface;
        _hostMouseFilter = host.MouseFilter;
        if (!CanAnimate)
        {
            ResetToHidden(host, surface);
            afterClose?.Invoke();
            return true;
        }

        CaptureTargets(host, surface);
        surface.Scale = _surfaceScale;
        surface.Modulate = _surfaceModulate;
        _surfaceRect = MeasureSurface();
        _closing = true;
        _opening = false;
        _afterClose = afterClose;
        host.MouseFilter = MouseFilterEnum.Stop;
        GetViewport()?.GuiGetFocusOwner()?.ReleaseFocus();

        if (Settings.OverlayCloseAnimation == Settings.OverlayAnimationStyle.Shards
            && TryBeginShatter(host, surface))
            return true;

        // 截图失败时退化为淡出，保证关闭动作始终能完成。
        if (Settings.OverlayCloseAnimation is Settings.OverlayAnimationStyle.Fade
            or Settings.OverlayAnimationStyle.Shards)
        {
            _flashing = false;
            _bursting = false;
            _flash = 0f;
            _particles.Clear();
            SetProcess(false);
            Visible = false;
            MouseFilter = MouseFilterEnum.Ignore;
            _tween = CreateTween();
            _tween.TweenProperty(host, "modulate:a", 0f, 0.16)
                .SetTrans(Tween.TransitionType.Quad)
                .SetEase(Tween.EaseType.In);
            _tween.TweenCallback(Callable.From(FinishFadeClose));
            return true;
        }

        host.Modulate = _hostModulate;
        _flashing = true;
        _flash = 0f;
        Visible = true;
        MouseFilter = MouseFilterEnum.Stop;
        QueueRedraw();

        _tween = CreateTween();
        _tween.TweenMethod(Callable.From<float>(SetFlash), 0f, 1f, 0.16)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);
        _tween.TweenCallback(Callable.From(StartBurst));
        return true;
    }

    private void FinishFadeClose()
    {
        if (_host != null && GodotObject.IsInstanceValid(_host))
        {
            _host.Visible = false;
            _host.Modulate = _hostModulate;
            _host.MouseFilter = _hostMouseFilter;
        }
        if (_surface != null && GodotObject.IsInstanceValid(_surface))
        {
            _surface.Scale = _surfaceScale;
            _surface.Modulate = _surfaceModulate;
        }
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        _closing = false;
        Action? afterClose = _afterClose;
        _afterClose = null;
        afterClose?.Invoke();
    }

    /// <summary>
    /// 关闭动画「碎片飞散」：先抓取弹层当前画面，按不规则网格切成三角碎片。
    /// 碎片从原位置向上抛出，带旋转和横向翻转，再受重力落下。
    /// </summary>
    private bool TryBeginShatter(Control host, Control surface)
    {
        try
        {
            AttachToHostLayer();
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _surfaceRect = MeasureSurface();

            var viewport = GetViewport();
            if (viewport == null || _surfaceRect.Size.X < 16f || _surfaceRect.Size.Y < 16f)
                return false;

            Image? screenshot = viewport.GetTexture().GetImage();
            if (screenshot == null) return false;

            Rect2 globalRect = surface.GetGlobalRect();
            Vector2 visibleSize = viewport.GetVisibleRect().Size;
            float scaleX = screenshot.GetWidth() / Mathf.Max(1f, visibleSize.X);
            float scaleY = screenshot.GetHeight() / Mathf.Max(1f, visibleSize.Y);
            var source = new Rect2I(
                Mathf.RoundToInt(globalRect.Position.X * scaleX),
                Mathf.RoundToInt(globalRect.Position.Y * scaleY),
                Mathf.RoundToInt(globalRect.Size.X * scaleX),
                Mathf.RoundToInt(globalRect.Size.Y * scaleY));
            source = source.Intersection(new Rect2I(Vector2I.Zero, screenshot.GetSize()));
            if (source.Size.X < 16 || source.Size.Y < 16) return false;

            Image region = screenshot.GetRegion(source);
            if (region == null || region.GetWidth() < 8 || region.GetHeight() < 8) return false;
            ImageTexture texture = ImageTexture.CreateFromImage(region);

            ClearShards();
            _shatterTexture = texture;
            BuildShatterMesh(_surfaceRect.Size, _surfaceRect.Position, texture);
            if (_shards.Count == 0)
            {
                ClearShards();
                return false;
            }

            _cracking = true;
            _shattering = false;
            _crackAge = 0;
            _shatterAge = 0;
            _shatterDim = 0.62f;
            _flashing = false;
            _bursting = false;
            _flash = 0f;
            _particles.Clear();
            Visible = true;
            MouseFilter = MouseFilterEnum.Ignore;
            host.MouseFilter = MouseFilterEnum.Stop;
            SetProcess(true);
            QueueRedraw();
            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"弹层碎片动画准备失败，已回退淡出：{e.Message}");
            ClearShards();
            return false;
        }
    }

    private void BuildShatterMesh(Vector2 size, Vector2 origin, ImageTexture texture)
    {
        int columns = Mathf.Clamp(Mathf.RoundToInt(size.X / 170f), 4, 6);
        int rows = Mathf.Clamp(Mathf.RoundToInt(size.Y / 150f), 3, 4);
        float cellW = size.X / columns;
        float cellH = size.Y / rows;
        var grid = new Vector2[(columns + 1) * (rows + 1)];
        for (int row = 0; row <= rows; row++)
        {
            for (int column = 0; column <= columns; column++)
            {
                float x = column * cellW + (column > 0 && column < columns
                    ? RandomRange(-0.28f, 0.28f) * cellW
                    : 0f);
                float y = row * cellH + (row > 0 && row < rows
                    ? RandomRange(-0.28f, 0.28f) * cellH
                    : 0f);
                grid[row * (columns + 1) + column] = new Vector2(x, y);
            }
        }

        var seenEdges = new HashSet<(int X1, int Y1, int X2, int Y2)>();
        void AddCrack(Vector2 a, Vector2 b)
        {
            int x1 = Mathf.RoundToInt(a.X * 2f);
            int y1 = Mathf.RoundToInt(a.Y * 2f);
            int x2 = Mathf.RoundToInt(b.X * 2f);
            int y2 = Mathf.RoundToInt(b.Y * 2f);
            if (x1 > x2 || (x1 == x2 && y1 > y2))
            {
                (x1, x2) = (x2, x1);
                (y1, y2) = (y2, y1);
            }
            if (!seenEdges.Add((x1, y1, x2, y2))) return;
            _crackLines.Add(new[] { origin + a, origin + b });
        }

        void AddTriangle(Vector2 a, Vector2 b, Vector2 c)
        {
            AddCrack(a, b);
            AddCrack(b, c);
            AddCrack(c, a);
            if (Mathf.Abs((b - a).Cross(c - a)) * 0.5f < 30f) return;

            Vector2 centroid = (a + b + c) / 3f;
            Vector2[] local = { a - centroid, b - centroid, c - centroid };
            Vector2[] uv = { a / size, b / size, c / size };
            var polygon = new Polygon2D
            {
                Polygon = local,
                UV = uv,
                Texture = texture,
                Color = Colors.White,
                Position = origin + centroid,
                Visible = false,
                Rotation = Mathf.DegToRad(RandomRange(-8f, 8f)),
            };
            var outline = new Line2D
            {
                Points = new[] { local[0], local[1], local[2] },
                Closed = true,
                Width = Mathf.Max(1f, Ui.Px(1)),
                DefaultColor = Ui.Accent.Lerp(Colors.White, 0.35f) with { A = 0.42f },
                Antialiased = true,
            };
            polygon.AddChild(outline);
            AddChild(polygon);

            Vector2 away = centroid - size * 0.5f;
            if (away.LengthSquared() < 0.001f)
                away = Vector2.Right.Rotated(RandomRange(0f, Mathf.Tau));
            away = away.Normalized();
            float speed = RandomRange(110f, 290f);
            _shards.Add(new ShatterPiece
            {
                Node = polygon,
                Position = origin + centroid,
                Velocity = new Vector2(
                    away.X * speed + RandomRange(-70f, 70f),
                    -RandomRange(190f, 430f) + Mathf.Max(0f, away.Y) * 70f),
                RotationSpeed = Mathf.DegToRad(RandomRange(-250f, 250f)),
                FlipPhase = RandomRange(0f, Mathf.Tau),
                FlipSpeed = RandomRange(2.2f, 6.8f),
                Age = 0f,
                Lifetime = RandomRange(1.7f, 2.7f),
                BaseScale = RandomRange(0.86f, 1.08f),
            });
        }

        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                Vector2 p00 = grid[row * (columns + 1) + column];
                Vector2 p10 = grid[row * (columns + 1) + column + 1];
                Vector2 p01 = grid[(row + 1) * (columns + 1) + column];
                Vector2 p11 = grid[(row + 1) * (columns + 1) + column + 1];
                if (_random.NextDouble() < 0.5f)
                {
                    AddTriangle(p00, p10, p11);
                    AddTriangle(p00, p11, p01);
                }
                else
                {
                    AddTriangle(p00, p10, p01);
                    AddTriangle(p10, p11, p01);
                }
            }
        }
    }

    private void BeginShards()
    {
        _cracking = false;
        _shattering = true;
        _shatterAge = 0;
        _shatterDim = 0.62f;
        if (_host != null && GodotObject.IsInstanceValid(_host))
        {
            _host.Visible = false;
            _host.MouseFilter = _hostMouseFilter;
        }
        if (_surface != null && GodotObject.IsInstanceValid(_surface))
            _surface.Visible = false;
        foreach (var shard in _shards)
            shard.Node.Visible = true;

        UiSounds.OverlayExplode();
        _closing = false;
        MouseFilter = MouseFilterEnum.Ignore;
        Action? afterClose = _afterClose;
        _afterClose = null;
        afterClose?.Invoke();
        QueueRedraw();
    }

    private void UpdateShards(double delta)
    {
        float step = (float)delta;
        _shatterAge += step;
        _shatterDim = Mathf.MoveToward(_shatterDim, 0f, step * 0.52f);

        for (int index = _shards.Count - 1; index >= 0; index--)
        {
            var shard = _shards[index];
            shard.Age += step;
            shard.Velocity += new Vector2(0f, ShardGravity * step);
            shard.Position += shard.Velocity * step;
            shard.Node.Position = shard.Position;
            shard.Node.Rotation += shard.RotationSpeed * step;
            shard.FlipPhase += shard.FlipSpeed * step;

            float facing = Mathf.Cos(shard.FlipPhase);
            float edge = Mathf.Abs(facing);
            float depth = Mathf.Clamp(1f - (float)(shard.Age / shard.Lifetime) * 0.12f, 0.82f, 1f);
            shard.Node.Scale = new Vector2(
                facing * shard.BaseScale * depth,
                (0.90f + 0.10f * edge) * shard.BaseScale * depth);
            float shade = 0.56f + 0.44f * edge;
            float fade = Mathf.Clamp((float)((shard.Lifetime - shard.Age) / 0.50f), 0f, 1f);
            shard.Node.Modulate = new Color(shade, shade, shade, fade);

            bool gone = shard.Age >= shard.Lifetime
                || shard.Position.Y > Size.Y + Ui.Px(320)
                || shard.Position.X < -Size.X * 0.4f
                || shard.Position.X > Size.X * 1.4f;
            if (!gone) continue;

            if (shard.Node.GetParent() == this) RemoveChild(shard.Node);
            shard.Node.QueueFree();
            _shards.RemoveAt(index);
        }

        if (_shards.Count == 0)
        {
            _shattering = false;
            Visible = false;
            _shatterTexture = null;
            _crackLines.Clear();
            SetProcess(false);
            QueueRedraw();
            return;
        }
        QueueRedraw();
    }

    private void ClearShards()
    {
        foreach (var shard in _shards)
        {
            if (shard.Node.GetParent() == this) RemoveChild(shard.Node);
            if (GodotObject.IsInstanceValid(shard.Node)) shard.Node.QueueFree();
        }
        _shards.Clear();
        _crackLines.Clear();
        _cracking = false;
        _shattering = false;
        _crackAge = 0;
        _shatterAge = 0;
        _shatterDim = 0.62f;
        _shatterTexture = null;
    }

    private void SetOpenProgress(float progress)
    {
        _openProgress = progress;
        _surfaceRect = MeasureSurface();
        QueueRedraw();
    }

    private void SetFlash(float flash)
    {
        _flash = flash;
        QueueRedraw();
    }

    private void StartBurst()
    {
        if (_host == null || !GodotObject.IsInstanceValid(_host)) return;
        AttachToHostLayer();
        _surfaceRect = MeasureSurface();
        CreateParticles();
        UiSounds.OverlayExplode();
        _flash = 1f;
        _bursting = true;
        _flashing = false;
        SetProcess(true);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _host.Visible = false;
        _host.MouseFilter = _hostMouseFilter;
        if (_surface != null && GodotObject.IsInstanceValid(_surface))
        {
            _surface.Scale = _surfaceScale;
            _surface.Modulate = _surfaceModulate;
            _surface.Visible = true;
        }
        _closing = false;
        MouseFilter = MouseFilterEnum.Ignore;
        QueueRedraw();
        Action? afterClose = _afterClose;
        _afterClose = null;
        afterClose?.Invoke();
    }

    private void CreateParticles()
    {
        Vector2 center = _surfaceRect.GetCenter();
        int count = Mathf.Clamp((int)(_surfaceRect.Size.X * _surfaceRect.Size.Y / 22000f), 32, 68);
        float lowerEdge = Size.Y + Ui.Px(24);
        float gravity = 780f;

        for (int index = 0; index < count; index++)
        {
            var origin = new Vector2(
                RandomRange(_surfaceRect.Position.X, _surfaceRect.End.X),
                RandomRange(_surfaceRect.Position.Y, _surfaceRect.End.Y));
            Vector2 direction = origin - center;
            if (direction.LengthSquared() < 0.001f)
                direction = Vector2.Right.Rotated(RandomRange(0f, Mathf.Tau));
            direction = direction.Normalized();
            if (direction.Y < 0.05f) direction.Y = RandomRange(0.12f, 0.38f);
            float horizontalSpeed = direction.X * RandomRange(90f, 280f);
            float verticalSpeed = RandomRange(50f, 240f) + direction.Y * RandomRange(80f, 260f);
            float radius = RandomRange(2.2f, 5.8f);
            float fallDistance = Math.Max(0f, lowerEdge - origin.Y - radius);
            float fallTime = (-verticalSpeed + Mathf.Sqrt(verticalSpeed * verticalSpeed + 2f * gravity * fallDistance)) / gravity;

            _particles.Add(new Particle
            {
                Position = origin,
                Velocity = new Vector2(horizontalSpeed, verticalSpeed),
                Radius = radius,
                Age = 0f,
                Lifetime = Mathf.Max(0.2f, fallTime),
            });
        }
    }

    private float RandomRange(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    public override void _Process(double delta)
    {
        if (_cracking)
        {
            _crackAge += delta;
            if (_crackAge >= CrackSeconds)
                BeginShards();
            else
                QueueRedraw();
            return;
        }

        if (_shattering)
        {
            UpdateShards(delta);
            return;
        }

        if (_bursting)
        {
            float step = (float)delta;
            foreach (var particle in _particles)
            {
                particle.Age += step;
                particle.Velocity += new Vector2(0f, 780f * step);
                particle.Position += particle.Velocity * step;
            }

            _particles.RemoveAll(particle => particle.Position.Y - particle.Radius > Size.Y + Ui.Px(24));
            if (_particles.Count == 0)
            {
                _bursting = false;
                _flash = 0f;
                SetProcess(false);
                Visible = false;
                QueueRedraw();
                return;
            }
            _flash = Mathf.MoveToward(_flash, 0f, step * 2.5f);
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (_shattering)
            DrawRect(new Rect2(Vector2.Zero, Size), new Color(0f, 0f, 0f, _shatterDim));

        if (_cracking)
            DrawShatterCracks();

        if (_opening)
            DrawOpeningAperture();

        if (_flashing)
            DrawBurstFlash();

        if (_bursting)
            DrawParticles();
    }

    private void DrawShatterCracks()
    {
        float progress = Mathf.Clamp((float)(_crackAge / 0.055f), 0f, 1f);
        var glow = Ui.Accent with { A = 0.13f * progress };
        var core = Colors.White with { A = 0.34f * progress };
        foreach (var line in _crackLines)
        {
            DrawLine(line[0], line[1], glow, Ui.Px(4), true);
            DrawLine(line[0], line[1], core, Mathf.Max(1f, Ui.Px(1)), true);
        }
    }

    private void DrawOpeningAperture()
    {
        float progress = Mathf.Clamp(_openProgress, 0f, 1f);
        Vector2 center = _surfaceRect.GetCenter();
        Vector2 apertureSize = new Vector2(
            Mathf.Lerp(Ui.Px(18), _surfaceRect.Size.X, progress),
            Mathf.Lerp(Ui.Px(5), _surfaceRect.Size.Y, progress));
        var aperture = new Rect2(center - apertureSize * 0.5f, apertureSize);
        float cut = Mathf.Min(Ui.Px(14), Mathf.Min(aperture.Size.X, aperture.Size.Y) * 0.18f);
        float alpha = Mathf.Lerp(0.96f, 0f, progress);
        var fill = Ui.Accent with { A = alpha * 0.94f };
        var edge = Colors.White with { A = Mathf.Lerp(0.92f, 0.26f, progress) };
        DrawColoredPolygon(CutRect(aperture, cut), fill);
        DrawPolyline(CutRect(aperture, cut), edge, Mathf.Lerp(Ui.Px(4), Ui.Px(1), progress), true);

        float beamAlpha = (1f - progress) * 0.26f;
        if (beamAlpha > 0.01f)
        {
            float span = aperture.Size.X * 0.62f;
            DrawLine(new Vector2(center.X - span, center.Y), new Vector2(center.X + span, center.Y),
                Ui.Accent with { A = beamAlpha }, Ui.Px(3));
        }
    }

    private void DrawBurstFlash()
    {
        var color = Ui.Accent.Lerp(Colors.White, Mathf.Clamp(_flash, 0f, 1f));
        color.A = Mathf.Clamp(_flash * 1.2f, 0f, 1f);
        DrawColoredPolygon(CutRect(_surfaceRect, Ui.Px(14)), color);
        if (_flash > 0.62f)
        {
            float radius = Mathf.Lerp(Ui.Px(14), _surfaceRect.Size.Length() * 0.56f,
                (_flash - 0.62f) / 0.38f);
            float glowAlpha = (_flash - 0.62f) * 1.4f;
            Vector2 center = _surfaceRect.GetCenter();
            for (int ray = 0; ray < 12; ray++)
            {
                Vector2 direction = Vector2.Right.Rotated(Mathf.Tau * ray / 12f);
                DrawLine(center + direction * Ui.Px(6), center + direction * radius,
                    Colors.White with { A = glowAlpha }, Ui.Px(2));
            }
        }
    }

    private static Vector2[] CutRect(Rect2 rect, float cut)
        => new[]
        {
            new Vector2(rect.Position.X + cut, rect.Position.Y),
            new Vector2(rect.End.X - cut, rect.Position.Y),
            new Vector2(rect.End.X, rect.Position.Y + cut),
            new Vector2(rect.End.X, rect.End.Y - cut),
            new Vector2(rect.End.X - cut, rect.End.Y),
            new Vector2(rect.Position.X + cut, rect.End.Y),
            new Vector2(rect.Position.X, rect.End.Y - cut),
            new Vector2(rect.Position.X, rect.Position.Y + cut),
        };

    private void DrawParticles()
    {
        foreach (var particle in _particles)
        {
            float fade = Mathf.Clamp(1f - particle.Age / particle.Lifetime, 0f, 1f);
            DrawCircle(particle.Position, particle.Radius * 3.1f, Ui.Accent with { A = fade * 0.11f });
            DrawCircle(particle.Position, particle.Radius * 1.75f,
                Ui.Accent.Lerp(Colors.White, 0.3f) with { A = fade * 0.36f });
            DrawCircle(particle.Position, particle.Radius, Colors.White with { A = fade * 0.9f });
        }
    }

    private void CaptureTargets(Control host, Control surface)
    {
        if (!_hostTargetInitialized)
        {
            _hostModulate = host.Modulate;
            _hostTargetInitialized = true;
        }
        if (!_surfaceTargetInitialized)
        {
            _surfaceScale = surface.Scale;
            _surfaceModulate = surface.Modulate;
            _surfaceTargetInitialized = true;
        }
    }

    private Rect2 MeasureSurface()
    {
        if (_surface == null || !GodotObject.IsInstanceValid(_surface)) return new Rect2();

        Transform2D toLocal = GetGlobalTransform().AffineInverse() * _surface.GetGlobalTransform();
        Vector2[] corners =
        {
            toLocal * Vector2.Zero,
            toLocal * new Vector2(_surface.Size.X, 0f),
            toLocal * _surface.Size,
            toLocal * new Vector2(0f, _surface.Size.Y),
        };
        Vector2 min = corners[0];
        Vector2 max = corners[0];
        foreach (var corner in corners)
        {
            min = min.Min(corner);
            max = max.Max(corner);
        }

        return new Rect2(min, max - min);
    }

    private void AttachToHostLayer()
    {
        if (_host?.GetParent() is not Node parent) return;
        if (GetParent() != parent)
            Reparent(parent, true);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void StopTween()
    {
        if (_tween != null && GodotObject.IsInstanceValid(_tween)) _tween.Kill();
        _tween = null;
    }

    private bool CanAnimate => !Settings.LowPerformanceMode && Settings.ScreenTransitionsEnabled;

    private void ResetToVisible(Control host, Control surface)
    {
        _opening = false;
        _closing = false;
        _bursting = false;
        _flashing = false;
        _flash = 0f;
        _particles.Clear();
        ClearShards();
        SetProcess(false);
        _hostMouseFilter = host.MouseFilter;
        host.Visible = true;
        CaptureTargets(host, surface);
        host.Modulate = _hostModulate;
        surface.Visible = true;
        surface.Scale = _surfaceScale;
        surface.Modulate = _surfaceModulate;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    private void ResetToHidden(Control host, Control surface)
    {
        _opening = false;
        _closing = false;
        _bursting = false;
        _flashing = false;
        _flash = 0f;
        _particles.Clear();
        ClearShards();
        SetProcess(false);
        host.Visible = false;
        CaptureTargets(host, surface);
        host.Modulate = _hostModulate;
        host.MouseFilter = _hostMouseFilter;
        surface.Visible = true;
        surface.Scale = _surfaceScale;
        surface.Modulate = _surfaceModulate;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
    }
}
