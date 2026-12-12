using Godot;

using System;
using System.Linq;

namespace HelloVSRG.UI;

/// <summary>
/// 按键统计的轨道柱状图：每个轨道一根竖向柱，柱高按该轨道按键数占总最大值的比例。
/// 纯自绘，只在数据/尺寸变化时重绘；不创建 StyleBox，也不在每帧分配节点。
/// </summary>
public sealed partial class LanePressChart : Control
{
    private int[] _values = Array.Empty<int>();
    private string[] _keyLabels = Array.Empty<string>();
    private string _emptyText = "";

    public LanePressChart()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        CustomMinimumSize = new Vector2(0, Ui.Px(250));
    }

    public void SetData(int[] values, string[] keyLabels, string emptyText = "")
    {
        _values = values ?? Array.Empty<int>();
        _keyLabels = keyLabels ?? Array.Empty<string>();
        _emptyText = emptyText ?? "";
        QueueRedraw();
    }

    public override void _Draw()
    {
        var bodyFont = Ui.BodyFont ?? GetThemeDefaultFont();
        var monoFont = Ui.MonoFont ?? bodyFont;
        if (bodyFont == null || monoFont == null) return;

        var size = Size;
        if (size.X < 80 || size.Y < 80) return;

        if (_values.Length == 0)
        {
            if (_emptyText.Length > 0)
            {
                int fs = Ui.Fs(12);
                var measure = bodyFont.GetStringSize(_emptyText, HorizontalAlignment.Left, -1, fs);
                DrawString(bodyFont,
                    new Vector2((size.X - measure.X) * 0.5f, size.Y * 0.5f),
                    _emptyText, HorizontalAlignment.Left, -1, fs, Ui.TextDim);
            }
            return;
        }

        int n = _values.Length;
        int maxValue = Math.Max(1, _values.Max());
        int scaleMax = NiceCeiling(maxValue);

        float padLeft = Ui.Px(48);
        float padRight = Ui.Px(12);
        float padTop = Ui.Px(30);
        float padBottom = Ui.Px(48);
        float plotX = padLeft;
        float plotY = padTop;
        float plotW = Math.Max(1f, size.X - padLeft - padRight);
        float plotH = Math.Max(1f, size.Y - padTop - padBottom);
        float baselineY = plotY + plotH;

        // 顶部说明文字：左侧是坐标轴含义，右侧是轨道范围。
        DrawString(monoFont, new Vector2(padLeft, Ui.Px(15)), "PRESSES",
            HorizontalAlignment.Left, -1, Ui.Fs(8), new Color(1, 1, 1, 0.28f));
        DrawString(monoFont, new Vector2(padLeft, Ui.Px(15)), $"LANE 1-{n}",
            HorizontalAlignment.Right, plotW, Ui.Fs(8), new Color(1, 1, 1, 0.22f));

        // 水平网格 + 左侧刻度。
        const int gridCount = 4;
        for (int i = 0; i <= gridCount; i++)
        {
            float t = i / (float)gridCount;
            float y = baselineY - plotH * t;
            var lineColor = new Color(1, 1, 1, i == 0 ? 0.18f : 0.045f);
            DrawLine(new Vector2(plotX, y), new Vector2(plotX + plotW, y), lineColor, 1f, true);

            int tickValue = (int)Math.Round(scaleMax * t);
            string tick = FormatCompact(tickValue);
            int fs = Ui.Fs(8);
            var tickSize = monoFont.GetStringSize(tick, HorizontalAlignment.Right, -1, fs);
            DrawString(monoFont,
                new Vector2(plotX - Ui.Px(8) - tickSize.X, y + tickSize.Y * 0.35f),
                tick, HorizontalAlignment.Left, -1, fs, new Color(1, 1, 1, 0.3f));
        }

        float slot = plotW / n;
        float barWidth = Mathf.Clamp(slot * 0.48f, Ui.Px(5), Ui.Px(42));

        for (int i = 0; i < n; i++)
        {
            float slotX = plotX + slot * i;

            // 交替轨道底色，让 18K 这种密集图也能一眼分清轨道。
            if ((i & 1) == 0)
                DrawRect(new Rect2(slotX, plotY, slot, plotH), new Color(1f, 0.96f, 0.89f, 0.018f));
            DrawLine(new Vector2(slotX, plotY), new Vector2(slotX, baselineY),
                new Color(1, 1, 1, 0.028f), 1f, true);

            int value = Math.Max(0, _values[i]);
            float barH = value <= 0 ? 0f : Math.Max(Ui.Px(2), plotH * value / scaleMax);
            float bx = slotX + (slot - barWidth) * 0.5f;
            float by = baselineY - barH;

            if (value > 0)
            {
                // 柔光底 + 竖向渐变柱体 + 顶部亮线，避免平涂色块。
                DrawRect(new Rect2(bx - Ui.Px(2), by, barWidth + Ui.Px(4), barH),
                    Ui.Accent with { A = 0.05f });
                var points = new[]
                {
                    new Vector2(bx, by),
                    new Vector2(bx + barWidth, by),
                    new Vector2(bx + barWidth, baselineY),
                    new Vector2(bx, baselineY),
                };
                var colors = new[]
                {
                    Ui.Accent with { A = 0.98f },
                    Ui.Accent.Lightened(0.12f) with { A = 0.98f },
                    Ui.Accent with { A = 0.10f },
                    Ui.Accent with { A = 0.10f },
                };
                DrawPolygon(points, colors);
                DrawRect(new Rect2(bx, by, barWidth, Ui.Px(2)), Ui.Accent.Lightened(0.25f));
            }
            else
            {
                DrawRect(new Rect2(bx, baselineY - Ui.Px(1), barWidth, Ui.Px(1)),
                    new Color(1, 1, 1, 0.12f));
            }

            // 柱顶读数。
            string valueText = FormatCompact(value);
            int valueFs = Ui.Fs(9);
            DrawString(monoFont, new Vector2(slotX, Math.Max(plotY - Ui.Px(2), by - Ui.Px(6))),
                valueText, HorizontalAlignment.Center, slot, valueFs,
                value > 0 ? Ui.Gold : new Color(1, 1, 1, 0.25f));

            // 轨道号 + 当前键位，从低到高。
            string laneText = $"L{i + 1}";
            int laneFs = Ui.Fs(8);
            DrawString(monoFont, new Vector2(slotX, baselineY + Ui.Px(15)),
                laneText, HorizontalAlignment.Center, slot, laneFs, new Color(1, 1, 1, 0.35f));

            string keyText = i < _keyLabels.Length ? _keyLabels[i] : "";
            if (keyText.Length > 0)
            {
                int keyFs = Ui.Fs(9);
                DrawString(bodyFont, new Vector2(slotX, baselineY + Ui.Px(30)),
                    Shorten(keyText, 5), HorizontalAlignment.Center, slot, keyFs,
                    new Color(0.85f, 0.85f, 0.82f, 0.9f));
            }
        }

        DrawLine(new Vector2(plotX, baselineY), new Vector2(plotX + plotW, baselineY),
            new Color(1, 1, 1, 0.2f), 1f, true);
    }

    private static int NiceCeiling(int value)
    {
        if (value <= 1) return 1;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double normalized = value / magnitude;
        double nice = normalized <= 1 ? 1
            : normalized <= 1.5 ? 1.5
            : normalized <= 2 ? 2
            : normalized <= 2.5 ? 2.5
            : normalized <= 3 ? 3
            : normalized <= 4 ? 4
            : normalized <= 5 ? 5
            : 10;
        return Math.Max(1, (int)Math.Ceiling(nice * magnitude));
    }

    private static string FormatCompact(int value)
    {
        if (value >= 1_000_000) return $"{value / 1_000_000.0:0.#}m";
        if (value >= 10_000) return $"{value / 1000.0:0.#}k";
        return value.ToString();
    }

    private static string Shorten(string text, int maxChars)
        => text.Length <= maxChars ? text : text[..maxChars];
}
