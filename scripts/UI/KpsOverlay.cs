using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 游玩中的 KPS 组件（已接入 HUD 编辑器，可拖动 / 缩放到任意位置）。
/// - 模式 1（总 KPS）：显示"KPS x.x · 本曲按键数"
/// - 模式 2（分键 KPS）：总 KPS 胶囊 + 每个轨道一个格子，显示键名与该键最近 1 秒的 KPS
///
/// 布局由 <see cref="KpsLayout"/> 统一计算；拆分模式（KpsSplit）下每个格子可单独摆放。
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
    private string _totalText = "";

    private HudConfig _cfg = new();
    private int _keyCount = 4;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>HUD 编辑器 / 游戏内同步布局参数。</summary>
    public void Configure(HudConfig cfg, int keyCount)
    {
        _cfg = cfg;
        _keyCount = keyCount;
        QueueRedraw();
    }

    public void SetData(int mode, float totalKps, int songPresses, float[] laneKps, string[] laneLabels)
    {
        _mode = mode;
        _totalKps = totalKps;
        _songPresses = songPresses;
        _laneKps = laneKps;
        _laneLabels = laneLabels;
        _totalText = Loc.T("kps.total", _totalKps, _songPresses);
        Visible = mode > 0 && _cfg.ShowKps;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_mode <= 0 || !_cfg.ShowKps) return;
        var font = Ui.MonoFont ?? GetThemeDefaultFont();
        if (font == null) return;

        float s = KpsLayout.Scale(_cfg, Size);

        // ---- 总 KPS 读数 ----
        var chip = KpsLayout.ChipRect(_cfg, Size);
        int fontSize = Mathf.Max(8, (int)(15f * s));
        string totalText = _totalText;
        DrawRect(chip, new Color("0d0b08") with { A = 0.78f });
        DrawRect(new Rect2(chip.Position, new Vector2(3f * s, chip.Size.Y)), Ui.Accent);
        DrawString(font, chip.Position + new Vector2(11f * s, 6f * s), totalText,
            HorizontalAlignment.Left, -1, fontSize, Ui.Text);

        if (_mode != ModePerKey) return;

        // ---- 分键格子 ----
        int n = Math.Min(_laneKps.Length, _keyCount);
        for (int i = 0; i < n; i++)
        {
            var cell = KpsLayout.CellRect(_cfg, Size, i, _keyCount);
            var accent = ColumnColors.Get(_keyCount, i);

            DrawRect(cell, new Color("0d0b08") with { A = 0.68f });
            DrawRect(new Rect2(cell.Position, new Vector2(cell.Size.X, 3f * s)), accent with { A = 0.9f });

            string label = i < _laneLabels.Length ? _laneLabels[i] : (i + 1).ToString();
            if (label.Length > 4) label = label[..4];
            int small = Mathf.Max(7, (int)(11f * s));
            int big = Mathf.Max(8, (int)(15f * s));
            DrawString(font, cell.Position + new Vector2(0, 6f * s), label,
                HorizontalAlignment.Center, cell.Size.X, small, Ui.TextDim);

            float kps = i < _laneKps.Length ? _laneKps[i] : 0f;
            DrawString(font, cell.Position + new Vector2(0, 22f * s), $"{kps:0.0}",
                HorizontalAlignment.Center, cell.Size.X, big, accent);
        }
    }
}
