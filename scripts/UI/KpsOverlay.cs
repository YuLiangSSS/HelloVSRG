using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩中的 KPS 组件。
/// - 模式 1（总 KPS）：显示"KPS x.x · 本曲按键数"
/// - 模式 2（分键 KPS）：在左侧总 KPS 之外，为每个轨道画一个按键格子，
///   显示键名与该键最近 1 秒的 KPS（N 键就显示 N 个格子）。
///
/// 由 PlayScreen 每帧调用 <see cref="SetData"/> 更新；本组件只负责绘制。
/// </summary>
public sealed partial class KpsOverlay : Control
{
    public const int ModeTotal = 1;
    public const int ModePerKey = 2;

    private int _mode;
    private float _totalKps;
    private int _songPresses;
    private float[] _laneKps = Array.Empty<float>();
    private string[] _laneLabels = Array.Empty<string>();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void SetData(int mode, float totalKps, int songPresses, float[] laneKps, string[] laneLabels)
    {
        _mode = mode;
        _totalKps = totalKps;
        _songPresses = songPresses;
        _laneKps = laneKps;
        _laneLabels = laneLabels;
        Visible = mode > 0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_mode <= 0) return;
        var font = GetThemeDefaultFont();
        if (font == null) return;

        const int fontSize = 17;
        float x = 24f;
        float y = Size.Y - 176f;

        // 总 KPS 胶囊
        string totalText = $"KPS {_totalKps:0.0}   ·   本曲 {_songPresses}";
        var totalSize = font.GetStringSize(totalText, HorizontalAlignment.Left, -1, fontSize);
        float chipW = totalSize.X + 22f;
        float chipH = totalSize.Y + 12f;
        DrawRect(new Rect2(x, y, chipW, chipH), new Color(0.06f, 0.08f, 0.11f, 0.72f));
        DrawRect(new Rect2(x, y, 3f, chipH), new Color(0.35f, 0.78f, 1f, 0.9f));
        DrawString(font, new Vector2(x + 11f, y + 6f), totalText,
            HorizontalAlignment.Left, -1, fontSize, new Color(0.82f, 0.9f, 1f));

        if (_mode != ModePerKey || _laneKps.Length == 0) return;

        // 分键格子
        int n = _laneKps.Length;
        float startX = x;
        float cellY = y + chipH + 8f;
        float spacing = 6f;
        float avail = Mathf.Max(120f, Size.X - startX - 24f);
        float cellW = Mathf.Clamp((avail - spacing * (n - 1)) / n, 34f, 60f);
        float cellH = 46f;

        for (int i = 0; i < n; i++)
        {
            float cx = startX + i * (cellW + spacing);
            var accent = global::HelloVSRG.Core.ColumnColors.Get(n, i);
            DrawRect(new Rect2(cx, cellY, cellW, cellH), new Color(0.06f, 0.08f, 0.11f, 0.60f));
            DrawRect(new Rect2(cx, cellY, cellW, 3f), accent with { A = 0.85f });

            string label = i < _laneLabels.Length ? _laneLabels[i] : (i + 1).ToString();
            if (label.Length > 4) label = label[..4];
            DrawString(font, new Vector2(cx, cellY + 6f), label,
                HorizontalAlignment.Center, cellW, 12, new Color(0.75f, 0.82f, 0.92f));

            float kps = i < _laneKps.Length ? _laneKps[i] : 0f;
            DrawString(font, new Vector2(cx, cellY + 22f), $"{kps:0.0}",
                HorizontalAlignment.Center, cellW, 16, accent);
        }
    }
}
