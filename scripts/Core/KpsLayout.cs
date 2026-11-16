using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>
/// KPS 组件的布局计算（HUD 编辑器拖拽 / 游戏内绘制共用）。
///
/// 结构：左上角是一个「总 KPS」胶囊，下方一行是各键格子。
/// 拆分模式（KpsSplit）下每个格子再叠加 per-key 偏移，可单独摆放。
/// 所有基准常量都按 1600×900 设计，实际按视口缩放。
/// </summary>
public static class KpsLayout
{
    public const float CellW = 56f;
    public const float CellH = 46f;
    public const float Gap = 6f;
    public const float ChipH = 40f;
    public const float ChipW = 250f;

    public static float Scale(HudConfig cfg, Vector2 viewport)
        => Mathf.Max(0.2f, cfg.KpsScale) * viewport.Y / 900f;

    private static Vector2 Origin(HudConfig cfg, Vector2 viewport)
        => new(cfg.KpsX * viewport.X / 1600f, cfg.KpsY * viewport.Y / 900f);

    public static Rect2 ChipRect(HudConfig cfg, Vector2 viewport)
    {
        float s = Scale(cfg, viewport);
        var o = Origin(cfg, viewport);
        return new Rect2(o, new Vector2(ChipW * s, ChipH * s));
    }

    /// <summary>第 i 个键格的矩形（含拆分偏移）。</summary>
    public static Rect2 CellRect(HudConfig cfg, Vector2 viewport, int index, int keyCount)
    {
        float s = Scale(cfg, viewport);
        var o = Origin(cfg, viewport);
        float x = o.X + index * (CellW + Gap) * s;
        float y = o.Y + (ChipH + 8f) * s;

        if (cfg.KpsSplit && index < cfg.KpsKeyX.Length)
        {
            x += cfg.KpsKeyX[index] * viewport.X / 1600f;
            y += cfg.KpsKeyY[index] * viewport.Y / 900f;
        }

        return new Rect2(x, y, CellW * s, CellH * s);
    }

    /// <summary>KPS 元素整体包围盒（用于 HUD 编辑器选中框/拖拽）。</summary>
    public static Rect2 Bounds(HudConfig cfg, Vector2 viewport, int keyCount)
    {
        Rect2 r = ChipRect(cfg, viewport);
        if (keyCount <= 0) return r;

        for (int i = 0; i < keyCount; i++)
            r = r.Merge(CellRect(cfg, viewport, i, keyCount));
        return r;
    }
}
