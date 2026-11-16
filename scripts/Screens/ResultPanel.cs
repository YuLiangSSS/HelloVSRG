using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>结算面板，纯代码构建。判定明细按判定集的档位数动态生成。</summary>
public sealed partial class ResultPanel : Control
{
    public string Title = "";
    public string Subtitle = "";
    public int Score;
    public int MaxCombo;
    public double Accuracy;

    /// <summary>本局使用的判定集（决定明细显示几档、叫什么、什么颜色）。</summary>
    public JudgeSet JudgeSet = JudgeDefaults.OsuMania(8);
    public int[] JudgeCounts = Array.Empty<int>();

    /// <summary>是否为自动回放（回放不计入最佳成绩）。</summary>
    public bool IsAutoplay;

    /// <summary>本局是否刷新了最佳成绩。</summary>
    public bool IsNewBest;

    /// <summary>本局之前的最佳成绩（用于对比）。</summary>
    public ScoreRecord? PreviousBest;

    public event Action? RetryPressed;
    public event Action? BackPressed;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var dim = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.88f) };
        Ui.Fill(dim);
        AddChild(dim);

        // 顶部的新最佳光带
        if (IsNewBest && !IsAutoplay)
        {
            var glow = new ColorRect { Color = Ui.Accent with { A = 0.10f }, MouseFilter = MouseFilterEnum.Ignore };
            Ui.Fill(glow);
            AddChild(glow);
        }

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        var card = Ui.MakePanel(Ui.Panel, 40);
        card.CustomMinimumSize = new Vector2(820, 0);
        card.AddThemeStyleboxOverride("panel",
            Ui.Style(40, Ui.Panel, IsNewBest && !IsAutoplay ? Ui.Accent : new Color(1, 1, 1, 0.09f),
                IsNewBest && !IsAutoplay ? 2 : 1, 16));
        center.AddChild(card);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        card.AddChild(root);

        // ---- 标题区 ----
        string headKey = IsAutoplay ? "result.replayHeader"
            : IsNewBest ? "result.newBest" : "result.header";
        var head = Ui.MakeLabel(Ui.T(headKey), 20, IsNewBest && !IsAutoplay ? Ui.Accent : Ui.TextDim);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(head);

        var titleLabel = Ui.MakeLabel(Title, 36, Colors.White);
        titleLabel.HorizontalAlignment = HorizontalAlignment.Center;
        titleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(titleLabel);

        var sub = Ui.MakeLabel(Subtitle, 17, Ui.Accent);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(sub);

        var judgeName = Ui.MakeLabel(JudgeSet.Name, 15, Ui.TextDim);
        judgeName.HorizontalAlignment = HorizontalAlignment.Center;
        root.AddChild(judgeName);

        root.AddChild(Ui.Spacer(14));

        // ---- 主数据 ----
        var scoreRow = new HBoxContainer();
        scoreRow.AddThemeConstantOverride("separation", 30);
        scoreRow.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(scoreRow);

        scoreRow.AddChild(Stat(Ui.T("result.score"), $"{Score:0000000}", 46, Colors.White, 260));
        scoreRow.AddChild(Stat(Ui.T("result.accuracy"), $"{Accuracy * 100:0.00}%", 46, Ui.Accent, 260));
        scoreRow.AddChild(Stat(Ui.T("result.maxCombo"), MaxCombo.ToString(), 46,
            MaxCombo > 0 ? Ui.Pink : Ui.TextDim, 260));

        root.AddChild(Ui.Spacer(8));

        // ---- 与最佳对比 ----
        if (!IsAutoplay && PreviousBest != null)
        {
            var cmp = new HBoxContainer();
            cmp.Alignment = BoxContainer.AlignmentMode.Center;
            cmp.AddThemeConstantOverride("separation", 18);
            root.AddChild(cmp);

            cmp.AddChild(DiffChip(Ui.T("result.prevBest"), $"{PreviousBest.Score:0000000}", Ui.TextDim));
            int delta = Score - PreviousBest.Score;
            if (delta > 0)
                cmp.AddChild(DiffChip(Ui.T("result.plusScore"), $"+{delta}", Ui.Accent));
            else if (delta < 0)
                cmp.AddChild(DiffChip(Ui.T("result.minusScore"), $"{delta}", Ui.Danger));
            else
                cmp.AddChild(DiffChip(Ui.T("result.tie"), "±0", Ui.TextDim));

            double accDelta = (Accuracy - PreviousBest.Accuracy) * 100;
            cmp.AddChild(DiffChip(Ui.T("result.plusAcc"),
                $"{accDelta:+0.00;-0.00;0.00}%", accDelta >= 0 ? Ui.Accent : Ui.Danger));
        }
        else if (!IsAutoplay && IsNewBest)
        {
            var first = Ui.MakeLabel(Ui.T("result.firstClear"), 16, Ui.Accent);
            first.HorizontalAlignment = HorizontalAlignment.Center;
            root.AddChild(first);
        }

        root.AddChild(Ui.Spacer(10));

        // ---- 判定明细：按判定集的档位数动态生成，档数多时自动缩窄 ----
        int count = Math.Max(1, JudgeSet.Windows.Count);
        float width = Math.Max(78, 720f / (count + 0.5f));

        var detail = new HBoxContainer();
        detail.AddThemeConstantOverride("separation", 8);
        detail.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(detail);

        for (int i = 0; i < JudgeSet.Windows.Count; i++)
        {
            int hits = i < JudgeCounts.Length ? JudgeCounts[i] : 0;
            detail.AddChild(Stat(JudgeSet.NameOf(i), hits.ToString(), 22, JudgeSet.ColorOf(i), width));
        }

        root.AddChild(Ui.Spacer(18));

        // ---- 按钮 ----
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 14);
        root.AddChild(buttons);

        var retry = Ui.MakeButton(Ui.T("result.retry"), () => RetryPressed?.Invoke());
        retry.CustomMinimumSize = new Vector2(0, 56);
        retry.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(retry);

        var back = Ui.MakeButton(Ui.T("result.back"), () => BackPressed?.Invoke());
        back.CustomMinimumSize = new Vector2(0, 56);
        back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        buttons.AddChild(back);

        // 带入场：轻微上浮 + 淡入，比硬邦邦弹出更舒服
        Modulate = new Color(1, 1, 1, 0);
        card.Scale = new Vector2(0.96f, 0.96f);
        card.PivotOffset = new Vector2(410, 0);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(this, "modulate:a", 1.0f, 0.20f).SetTrans(Tween.TransitionType.Sine);
        tween.TweenProperty(card, "scale", Vector2.One, 0.24f)
            .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    /// <summary>回车直接重试，Esc 返回选歌——和游玩界面手感应一致。</summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        if (key.Keycode is Key.Enter or Key.KpEnter)
        {
            RetryPressed?.Invoke();
            AcceptEvent();
        }
        else if (key.Keycode == Key.Escape)
        {
            BackPressed?.Invoke();
            AcceptEvent();
        }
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

    /// <summary>对比小胶囊：上面标签、下面数值。</summary>
    private static Control DiffChip(string label, string value, Color color)
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(120, 0) };
        var v = Ui.MakeLabel(value, 20, color);
        v.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(v);

        var l = Ui.MakeLabel(label, 13, Ui.TextDim);
        l.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(l);
        return box;
    }
}
