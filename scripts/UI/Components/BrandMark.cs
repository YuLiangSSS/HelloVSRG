using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// HelloVSRG 标志：一块带切角的信号橙铭牌，内部用黑色留白切成四段节拍。
/// 与页面中的切角卡片共享同一套几何语言。
/// </summary>
public sealed partial class BrandMark : Control
{
    public BrandMark()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(Ui.Px(46), Ui.Px(46));
    }

    public override void _Draw()
    {
        float s = Mathf.Min(Size.X, Size.Y);
        if (s < 8) return;

        float cut = s * 0.22f;
        var pts = new[]
        {
            new Vector2(cut, 0),
            new Vector2(s, 0),
            new Vector2(s, s - cut),
            new Vector2(s - cut, s),
            new Vector2(0, s),
            new Vector2(0, cut),
        };
        DrawColoredPolygon(pts, Ui.Accent);

        float pad = s * 0.23f;
        float barW = s * 0.10f;
        float gap = s * 0.06f;
        float[] heights = { 0.28f, 0.58f, 0.40f, 0.76f };
        float baseY = s - pad;
        for (int i = 0; i < 4; i++)
        {
            float h = (s - pad * 2f) * heights[i];
            DrawRect(new Rect2(pad + i * (barW + gap), baseY - h, barW, h), Ui.MutedInk);
        }

        DrawLine(new Vector2(pad, s - pad * 0.62f), new Vector2(s - pad, s - pad * 0.62f),
            Ui.MutedInk with { A = 0.55f }, 1f, true);
    }
}
