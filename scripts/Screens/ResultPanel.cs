using Godot;

using System;

using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>结算面板，纯代码构建。</summary>
public sealed partial class ResultPanel : Control
{
    public string Title = "";
    public string Subtitle = "";
    public int Score;
    public int MaxCombo;
    public double Accuracy;
    public int Perfect, Great, Good, Miss;

    public event Action? RetryPressed;
    public event Action? BackPressed;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var dim = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.86f) };
        Ui.Fill(dim);
        AddChild(dim);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(720, 0) };
        box.AddThemeConstantOverride("separation", 10);
        center.AddChild(box);

        var head = Ui.MakeLabel(Ui.T("result.header"), 20, Ui.TextDim);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(head);

        var title = Ui.MakeLabel(Title, 34, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(title);

        var sub = Ui.MakeLabel(Subtitle, 17, Ui.Accent);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(sub);

        box.AddChild(Ui.Spacer(10));

        var scoreRow = new HBoxContainer();
        scoreRow.AddThemeConstantOverride("separation", 24);
        box.AddChild(scoreRow);

        scoreRow.AddChild(Stat(Ui.T("result.score"), $"{Score:0000000}", 40, Colors.White));
        scoreRow.AddChild(Stat(Ui.T("result.accuracy"), $"{Accuracy * 100:0.00}%", 40, Ui.Accent));

        box.AddChild(Ui.Spacer(6));

        var detail = new HBoxContainer();
        detail.AddThemeConstantOverride("separation", 16);
        box.AddChild(detail);

        detail.AddChild(Stat(Ui.T("result.maxCombo"), MaxCombo.ToString(), 22, Colors.White, 140));
        detail.AddChild(Stat("PERFECT", Perfect.ToString(), 22, new Color("7fe7ff"), 140));
        detail.AddChild(Stat("GREAT", Great.ToString(), 22, new Color("9dff9d"), 140));
        detail.AddChild(Stat("GOOD", Good.ToString(), 22, new Color("ffd166"), 140));
        detail.AddChild(Stat("MISS", Miss.ToString(), 22, new Color("ff6b6b"), 140));

        box.AddChild(Ui.Spacer(16));

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 14);
        box.AddChild(buttons);

        var retry = Ui.MakeButton(Ui.T("result.retry"), () => RetryPressed?.Invoke());
        retry.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(retry);

        var back = Ui.MakeButton(Ui.T("result.back"), () => BackPressed?.Invoke());
        back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(back);
    }

    private static Control Stat(string label, string value, int size, Color color, float minWidth = 240)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(minWidth, 0) };
        var valueLabel = Ui.MakeLabel(value, size, color);
        valueLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(valueLabel);

        var nameLabel = Ui.MakeLabel(label, 15, Ui.TextDim);
        nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(nameLabel);
        return box;
    }
}
