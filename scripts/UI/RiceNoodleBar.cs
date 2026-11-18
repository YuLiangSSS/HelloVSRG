using Godot;

using System;
using System.Text;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 米 / 面 相对比例胶囊：蓝色=米（普通音符），黄色=面（长条）。
/// 自绘成一排小色块，鼠标悬浮显示每轨的米/面数量。
/// </summary>
public sealed partial class RiceNoodleBar : Control
{
    public static readonly Color RiceColor = new("4fa3ff");
    public static readonly Color NoodleColor = new("ffcf5c");

    private int[] _rice = Array.Empty<int>();
    private int[] _noodle = Array.Empty<int>();
    private int _keys;

    public int TotalRice { get; private set; }
    public int TotalNoodle { get; private set; }

    public RiceNoodleBar()
    {
        CustomMinimumSize = new Vector2(220, 18);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public void SetData(int[] rice, int[] noodle, int keys)
    {
        _rice = rice ?? Array.Empty<int>();
        _noodle = noodle ?? Array.Empty<int>();
        _keys = keys;

        TotalRice = 0;
        TotalNoodle = 0;
        foreach (var v in _rice) TotalRice += v;
        foreach (var v in _noodle) TotalNoodle += v;

        var sb = new StringBuilder();
        sb.Append(Ui.T("viz.laneHeader")).Append('\n');
        for (int i = 0; i < _keys && i < _rice.Length; i++)
            sb.Append(Ui.T("viz.laneCount", i + 1, _rice[i], _noodle[i])).Append('\n');
        TooltipText = sb.ToString().TrimEnd('\n');

        QueueRedraw();
    }

    public override void _Draw()
    {
        var size = Size;
        if (size.X < 8 || size.Y < 6) return;

        int total = TotalRice + TotalNoodle;
        float h = size.Y;
        int segs = 18;
        float segW = size.X / segs;

        // 背景
        DrawRect(new Rect2(0, 0, size.X, h), new Color(1, 1, 1, 0.06f));

        if (total <= 0)
        {
            DrawRect(new Rect2(0, 0, size.X, h), new Color(1, 1, 1, 0.08f));
            return;
        }

        double riceFrac = TotalRice / (double)total;
        for (int i = 0; i < segs; i++)
        {
            double midFrac = (i + 0.5) / segs;
            bool rice = midFrac <= riceFrac;
            var col = rice ? RiceColor : NoodleColor;
            DrawRect(new Rect2(i * segW + 0.5f, 1f, segW - 1f, h - 2f), col);
        }
    }
}
