using Godot;

using System;

namespace HelloVSRG.UI;

/// <summary>
/// 无美术资源时的封面占位：用主色绘制抽象专辑封面，并把曲名压在下半区。
/// 有真实曲绘时按 cover 方式绘制，并统一压暗，保证白色文字可读。
/// </summary>
public sealed partial class CoverArt : Control
{
    public Texture2D? Artwork { get; set; }
    public string Label { get; set; } = "";
    public Color Tint { get; set; } = Ui.Accent;
    public bool ShowLabel { get; set; } = true;

    public CoverArt()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(220, 220);
        ClipContents = true;
    }

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size);
        if (Size.X < 4 || Size.Y < 4) return;

        if (Artwork != null)
        {
            // cover：按短边比例铺满，再把多出的部分裁在控件之外（ClipContents 负责裁剪）。
            var texSize = Artwork.GetSize();
            float scale = Mathf.Max(Size.X / Mathf.Max(1f, texSize.X), Size.Y / Mathf.Max(1f, texSize.Y));
            var drawSize = texSize * scale;
            var dst = new Rect2((Size - drawSize) * 0.5f, drawSize);
            DrawTextureRect(Artwork, dst, false);
        }
        else
        {
            DrawAbstractCover(rect);
        }

        // 底部渐深，方便叠标题 / 状态。
        const int bands = 18;
        float bandH = Size.Y * 0.42f / bands;
        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)(bands - 1);
            var color = new Color(0.02f, 0.03f, 0.05f, 0.70f * t);
            DrawRect(new Rect2(0, Size.Y * 0.58f + i * bandH, Size.X, bandH + 1), color);
        }

        if (ShowLabel && !string.IsNullOrEmpty(Label))
        {
            var font = Ui.DisplayFont ?? Ui.BodyFont;
            if (font != null)
            {
                int fs = Ui.Fs(16);
                DrawString(font, new Vector2(Ui.Px(18), Size.Y - Ui.Px(18)),
                    Label, HorizontalAlignment.Left, Size.X - Ui.Px(36), fs, Colors.White);
            }
        }
    }

    private void DrawAbstractCover(Rect2 rect)
    {
        var top = new Color("122439").Lerp(Tint, 0.12f);
        var bottom = new Color("090d16");
        const int bands = 32;
        float h = Size.Y / bands;
        for (int i = 0; i < bands; i++)
        {
            float t = i / (float)(bands - 1);
            DrawRect(new Rect2(0, i * h, Size.X, h + 1), top.Lerp(bottom, t));
        }

        // 大圆轨道与斜向光带：呼应音乐 / 节奏主题。
        var center = new Vector2(Size.X * 0.68f, Size.Y * 0.38f);
        for (int i = 6; i >= 1; i--)
        {
            float r = Size.X * (0.10f + i * 0.09f);
            DrawArc(center, r, -2.5f, 1.75f, 64, Tint with { A = 0.035f + i * 0.012f }, 1.5f, true);
        }

        for (int i = 0; i < 5; i++)
        {
            float offset = i * Size.X * 0.09f - Size.X * 0.05f;
            DrawLine(new Vector2(offset, Size.Y), new Vector2(offset + Size.X * 0.55f, 0),
                Tint with { A = 0.05f }, 1.2f, true);
        }

        // 右下角脉冲块
        float barW = Size.X * 0.035f;
        float gap = barW * 0.7f;
        float startX = Size.X * 0.12f;
        float baseY = Size.Y * 0.80f;
        for (int i = 0; i < 12; i++)
        {
            float height = Size.Y * (0.08f + 0.20f * (0.5f + 0.5f * Mathf.Sin(i * 1.35f)));
            DrawRect(new Rect2(startX + i * (barW + gap), baseY - height, barW, height),
                Tint with { A = 0.18f + i * 0.012f });
        }
    }
}
