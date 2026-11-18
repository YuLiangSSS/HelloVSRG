using Godot;

using System;
using System.Text;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 米 / 面 按轨柱状图：每个轨道一根柱子，蓝色=米（普通音符，底部），橙色=面（长条，顶部），
/// 柱内按该轨米/面的数量比例分段；某轨没有面则整根纯蓝，没有米则整根纯橙。
/// 鼠标悬浮显示「列横向、面/米 两行」的逐轨数量表（空值显示 -）。
/// </summary>
public sealed partial class RiceNoodleBar : Control
{
    public static readonly Color RiceColor = new("2f9bff");
    public static readonly Color NoodleColor = new("ffa51f");

    private int[] _rice = Array.Empty<int>();
    private int[] _noodle = Array.Empty<int>();
    private int _keys;

    public int TotalRice { get; private set; }
    public int TotalNoodle { get; private set; }

    public RiceNoodleBar()
    {
        CustomMinimumSize = new Vector2(200, 48);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public void SetData(int[] rice, int[] noodle, int keys)
    {
        _rice = rice ?? Array.Empty<int>();
        _noodle = noodle ?? Array.Empty<int>();
        _keys = Math.Max(1, keys);

        TotalRice = 0;
        TotalNoodle = 0;
        foreach (var v in _rice) TotalRice += v;
        foreach (var v in _noodle) TotalNoodle += v;

        TooltipText = BuildTooltip();
        QueueRedraw();
    }

    private static string Cell(int v) => v <= 0 ? "-" : v.ToString();

    private string BuildTooltip()
    {
        int keys = Math.Min(_keys, Math.Max(_rice.Length, _noodle.Length));
        if (keys <= 0) return "";

        var sb = new StringBuilder();
        string rowN = Ui.T("viz.rowNoodle");
        string rowR = Ui.T("viz.rowRice");
        int labelW = Math.Max(4, Math.Max(rowN.Length, rowR.Length) + 1);

        // 表头：N1 N2 ...
        sb.Append(' ', labelW);
        for (int i = 0; i < keys; i++) sb.Append(("N" + (i + 1)).PadLeft(6));
        sb.Append('\n');

        // 面（LN）行
        sb.Append(rowN.PadRight(labelW));
        for (int i = 0; i < keys; i++) sb.Append(Cell(i < _noodle.Length ? _noodle[i] : 0).PadLeft(6));
        sb.Append('\n');

        // 米行
        sb.Append(rowR.PadRight(labelW));
        for (int i = 0; i < keys; i++) sb.Append(Cell(i < _rice.Length ? _rice[i] : 0).PadLeft(6));

        return sb.ToString();
    }

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 8 || size.Y < 6) return;

        int keys = _keys;
        // 每轨一根窄柱，整体居中（接近参考图观感）
        float colW = Mathf.Min(size.X / keys, 30f);
        float totalW = colW * keys;
        float startX = (size.X - totalW) * 0.5f;
        float gap = Mathf.Clamp(colW * 0.18f, 1f, 4f);
        float h = size.Y;

        for (int i = 0; i < keys; i++)
        {
            float x = startX + i * colW + gap * 0.5f;
            float w = Mathf.Max(1f, colW - gap);

            // 底槽
            DrawRect(new Rect2(x, 0, w, h), new Color(1, 1, 1, 0.06f));

            int rice = i < _rice.Length ? _rice[i] : 0;
            int noodle = i < _noodle.Length ? _noodle[i] : 0;
            int total = rice + noodle;
            if (total <= 0) continue;

            float blueH = h * (rice / (float)total);
            float orangeH = h - blueH;

            if (orangeH > 0.5f) DrawRect(new Rect2(x, 0, w, orangeH), NoodleColor);
            if (blueH > 0.5f) DrawRect(new Rect2(x, h - blueH, w, blueH), RiceColor);
        }
    }
}
