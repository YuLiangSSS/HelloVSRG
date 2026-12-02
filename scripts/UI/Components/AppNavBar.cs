using Godot;

namespace HelloVSRG.UI;

/// <summary>
/// 顶部导航轨：不再是一整块圆角面板，而是一条横向“仪表轨”。
/// 只有底部细线 + 左侧橙色刻度 + 四个角标，页面主体因此获得更大的呼吸空间。
/// </summary>
public sealed partial class AppNavBar : HBoxContainer
{
    private readonly Color _line = new(1, 0.96f, 0.89f, 0.10f);

    public AppNavBar()
    {
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeConstantOverride("separation", Ui.Px(10));
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        if (Size.X < 8 || Size.Y < 8) return;
        float y = Size.Y - 1;
        DrawRect(new Rect2(0, y, Size.X, 1), _line);
        DrawRect(new Rect2(0, y - 2, Ui.Px(92), 3), Ui.Accent);
        DrawRect(new Rect2(0, 0, 4, 4), Ui.Accent with { A = 0.85f });
        DrawRect(new Rect2(Size.X - 4, 0, 4, 4), _line);
        // 导航轨右端的短刻度，像仪器面板。
        for (int i = 0; i < 4; i++)
            DrawRect(new Rect2(Size.X - Ui.Px(54) + i * Ui.Px(10), y - 5, 1, 4), _line);
    }
}
