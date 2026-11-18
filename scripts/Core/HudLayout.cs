using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// HUD 元素的布局矩形计算。
/// 拖拽编辑与吸附都需要知道每个元素的「实际矩形」，这部分逻辑独立出来共享。
/// </summary>
public static class HudLayout
{
    /// <summary>可编辑的 HUD 元素。</summary>
    public enum Element
    {
        JudgeCounter,
        ErrorBar,
        JudgeText,
        Combo,
        Score,
        Accuracy,
        ProgressBar,
        FastSlow,
        Kps,
        Text,
        Image,
    }

    public static readonly Element[] All =
    {
        Element.JudgeCounter,
        Element.ErrorBar,
        Element.JudgeText,
        Element.Combo,
        Element.Score,
        Element.Accuracy,
        Element.ProgressBar,
        Element.FastSlow,
        Element.Kps,
        Element.Text,
        Element.Image,
    };

    /// <summary>元素在画布上的实际矩形。</summary>
    public static Rect2 GetRect(HudConfig cfg, Element el, Vector2 viewport, float judgeY, float trackCenterX,
        int keyCount = 4)
    {
        float scale = viewport.Y / 900f;
        float scaleX = viewport.X / 1600f;

        switch (el)
        {
            case Element.JudgeCounter:
            {
                float width = cfg.JudgeCounterWidth * scale;
                int rows = 6; // 近似：以常见 6 档计
                float height = rows * cfg.JudgeCounterRowHeight * scale;
                float left = viewport.X - width - cfg.JudgeCounterRight * scale;
                float top = (viewport.Y - height) * cfg.JudgeCounterY;
                return new Rect2(left, top, width, height);
            }

            case Element.ErrorBar:
            {
                float width = cfg.ErrorBarWidth * scaleX;
                float height = cfg.ErrorBarHeight * scale;
                float bottom = cfg.ErrorBarBottom * scale;
                float left = (viewport.X - width) * 0.5f;
                return new Rect2(left, viewport.Y - height - bottom, width, height);
            }

            case Element.JudgeText:
            {
                // 判定文字：以轨道中心为锚，高度按字号
                float offset = cfg.JudgeTextOffset * scale;
                float fontSize = cfg.JudgeTextSize * scale;
                float width = 400 * scaleX;
                return new Rect2(trackCenterX - width * 0.5f, judgeY - offset - fontSize * 0.5f, width, fontSize);
            }

            case Element.Combo:
            {
                float fontSize = cfg.ComboSize * scale;
                float width = 400 * scaleX;
                return new Rect2(trackCenterX - width * 0.5f, cfg.ComboY * scale - fontSize * 0.5f, width, fontSize);
            }

            case Element.Score:
            {
                float top = cfg.ScorePos * scale;
                return new Rect2(40 * scaleX, top, 260 * scaleX, 40 * scale);
            }

            case Element.Accuracy:
            {
                float top = cfg.ScorePos * scale;
                float right = cfg.AccRight * scaleX;
                return new Rect2(viewport.X - right - 320 * scaleX, top, 320 * scaleX, 40 * scale);
            }

            case Element.ProgressBar:
            {
                float width = cfg.ProgressBarWidth * scaleX;
                float height = cfg.ProgressBarHeight * scale;
                float bottom = cfg.ProgressBarBottom * scale;
                return new Rect2((viewport.X - width) * 0.5f, viewport.Y - bottom - height, width, height);
            }

            case Element.Kps:
                return KpsLayout.Bounds(cfg, viewport, keyCount);

            case Element.FastSlow:
            {
                float fontSize = Math.Max(8f, cfg.FastSlowFontSize * scale);
                float width = 360 * scaleX;
                float cx = trackCenterX + cfg.FastSlowX * scaleX;
                float top = cfg.FastSlowY * scale - fontSize;
                return new Rect2(cx - width * 0.5f, top, width, fontSize * 2.6f);
            }

            case Element.Text:
            {
                float size = Math.Max(8f, cfg.TextSize * scale);
                int lines = 1;
                foreach (char ch in cfg.TextContent) if (ch == '\n') lines++;
                float w = Math.Max(60f, cfg.TextContent.Length * size * 0.55f);
                return new Rect2(cfg.TextX * scaleX, cfg.TextY * scale, w, lines * size * 1.25f);
            }

            case Element.Image:
                return new Rect2(cfg.ImageX * scaleX, cfg.ImageY * scale,
                    Math.Max(8f, cfg.ImageWidth * scaleX), Math.Max(8f, cfg.ImageHeight * scale));

            default:
                return new Rect2();
        }
    }
}