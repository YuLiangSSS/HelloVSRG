using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>
/// 右上角的通知条。两条路：
/// 1. Notify() —— 一次性提示，几秒后自动淡出
/// 2. BeginProgress() —— 常驻的进度条通知，手动 UpdateProgress() / FinishProgress() 结束
///
/// 进度条用于导入这类耗时操作：标题右侧显示百分比，下方显示「3/30 首」这类明细，
/// 不会因为超时消失，直到明确结束。
/// </summary>
public sealed partial class NotificationCenter : Control
{
    private const int MaxVisible = 5;
    private const double LifeSeconds = 4.0;
    private const double FadeSeconds = 0.5;

    private const int ContentWidth = 320;
    private const int PanelWidth = 400;

    private readonly List<Entry> _entries = new();
    private readonly Dictionary<int, Entry> _progress = new();
    private int _nextProgressId = 1;

    /// <summary>主线程 ID：进度回调来自后台线程，需要转投回主线程再碰控件。</summary>
    private int _mainThread;

    private VBoxContainer _box = null!;

    private sealed class Entry
    {
        public PanelContainer Panel = null!;
        public Label Label = null!;
        public Label? Percent;
        public Label? Detail;
        public ProgressTrack? Bar;
        public double Elapsed;
        public double Life;

        /// <summary>进度条条目在被显式结束前不会自动消失。</summary>
        public bool Persistent;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _mainThread = System.Environment.CurrentManagedThreadId;

        // 布局交给容器：全屏留边 + 右对齐一列。
        // 之前用 SetAnchorsPreset + Position 直接摆 VBox，高度增长时方向不受控，
        // 多条通知会叠在同一位置。
        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_top", 20);
        margin.AddThemeConstantOverride("margin_bottom", 20);
        margin.AddThemeConstantOverride("margin_left", 20);
        margin.AddThemeConstantOverride("margin_right", 20);
        AddChild(margin);

        var row = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        margin.AddChild(row);

        _box = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
        };
        _box.AddThemeConstantOverride("separation", 8);
        row.AddChild(_box);
    }

    private static Color AccentOf(string kind) => kind switch
    {
        "success" => new Color("5ce68a"),
        "error" => Ui.Danger,
        _ => Ui.Accent,
    };

    /// <summary>弹一条一次性通知。</summary>
    public void Notify(string message, string kind = "info", double life = LifeSeconds)
    {
        var entry = CreateEntry(message, kind, withBar: false);
        entry.Life = life;
        _entries.Add(entry);
        TrimOverflow();
    }

    /// <summary>开始一条带进度条的常驻通知，返回句柄（用于后续更新/结束）。</summary>
    public int BeginProgress(string message, string kind = "info")
    {
        var entry = CreateEntry(message, kind, withBar: true);
        entry.Persistent = true;

        int id = _nextProgressId++;
        _entries.Add(entry);
        _progress[id] = entry;

        TrimOverflow();
        return id;
    }

    /// <summary>
    /// 更新进度：0~1 的比例（负值表示不确定进度），可附带明细文字 / 替换标题。
    /// 可以从后台线程调用。
    /// </summary>
    public void UpdateProgress(int id, float ratio, string? detail = null, string? message = null)
    {
        if (System.Environment.CurrentManagedThreadId != _mainThread)
        {
            // 导入跑在 Task.Run 里，直接改 Control 属性会踩到线程安全
            Callable.From(() => UpdateProgress(id, ratio, detail, message)).CallDeferred();
            return;
        }

        if (!_progress.TryGetValue(id, out var entry)) return;
        if (!GodotObject.IsInstanceValid(entry.Panel)) return;

        if (message != null) entry.Label.Text = message;

        entry.Bar?.SetRatio(ratio);

        if (entry.Percent != null)
        {
            entry.Percent.Text = ratio < 0 ? "" : $"{Mathf.RoundToInt(Mathf.Clamp(ratio, 0, 1) * 100)}%";
        }

        if (entry.Detail != null)
            entry.Detail.Text = detail ?? "";
    }

    /// <summary>结束进度通知，转为一次性结果提示（带成功/失败色与自动淡出）。</summary>
    public void FinishProgress(int id, string message, string kind = "success", double life = 5.0)
    {
        if (!_progress.Remove(id, out var entry)) return;
        if (!GodotObject.IsInstanceValid(entry.Panel)) return;

        entry.Persistent = false;
        entry.Elapsed = 0;
        entry.Life = life;
        entry.Label.Text = message;

        // 结果色：百分比与进度条都收掉，只留一句话
        // 结果色：百分比与进度条都收掉，只留一句话（结果文案自己会说明成败）
        if (entry.Percent != null) entry.Percent.Visible = false;
        if (entry.Detail != null) entry.Detail.Visible = false;
        if (entry.Bar != null) entry.Bar.Visible = false;

        entry.Panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), AccentOf(kind), 2, 10, 20, 14));
    }

    private Entry CreateEntry(string message, string kind, bool withBar)
    {
        var accent = AccentOf(kind);

        var panel = new PanelContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(PanelWidth, 0),
        };
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), accent, 2, 10, 20, 14));

        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        // 标题行：左边标题，右边百分比
        var header = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        header.AddThemeConstantOverride("separation", 10);
        box.AddChild(header);

        var label = Ui.MakeLabel(message, 17, Colors.White);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(ContentWidth, 0);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        label.MouseFilter = MouseFilterEnum.Ignore;
        header.AddChild(label);

        Entry entry = new() { Panel = panel, Label = label };

        if (withBar)
        {
            var percent = Ui.MakeLabel("", 16, accent);
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            percent.CustomMinimumSize = new Vector2(64, 0);
            percent.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            percent.MouseFilter = MouseFilterEnum.Ignore;
            header.AddChild(percent);
            entry.Percent = percent;

            var bar = new ProgressTrack { CustomMinimumSize = new Vector2(ContentWidth, 7) };
            box.AddChild(bar);
            entry.Bar = bar;

            var detail = Ui.MakeLabel("", 14, Ui.TextDim);
            detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            detail.CustomMinimumSize = new Vector2(ContentWidth, 0);
            detail.MouseFilter = MouseFilterEnum.Ignore;
            box.AddChild(detail);
            entry.Detail = detail;
        }

        _box.AddChild(panel);
        panel.Modulate = new Color(1, 1, 1, 0);
        return entry;
    }

    private void TrimOverflow()
    {
        while (_entries.Count > MaxVisible)
        {
            // 优先挤掉最老的一次性通知；都是进度条时挤掉最老的
            int victim = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (!_entries[i].Persistent) { victim = i; break; }
            }

            // 进度条被挤掉时同步清理句柄
            foreach (var pair in _progress)
            {
                if (ReferenceEquals(pair.Value, _entries[victim]))
                {
                    _progress.Remove(pair.Key);
                    break;
                }
            }

            Remove(victim);
        }
    }

    public override void _Process(double delta)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            entry.Elapsed += delta;

            // 常驻条目（进度中）不自动消失
            if (!entry.Persistent && entry.Elapsed >= entry.Life)
            {
                Remove(i);
                continue;
            }

            float alpha;
            if (entry.Persistent)
            {
                alpha = 1f;
            }
            else
            {
                double fadeStart = entry.Life - FadeSeconds;
                alpha = entry.Elapsed <= fadeStart
                    ? 1f
                    : Mathf.Clamp((float)((entry.Life - entry.Elapsed) / FadeSeconds), 0, 1);
            }

            // 只做淡入淡出，不动 Position：panel 是 VBoxContainer 的子项，
            // 位置由容器排，自己写 Position 会让多条通知全叠到同一个点上。
            entry.Panel.Modulate = new Color(1, 1, 1, alpha);
        }
    }

    private void Remove(int index)
    {
        if (index < 0 || index >= _entries.Count) return;

        var entry = _entries[index];
        _entries.RemoveAt(index);

        if (GodotObject.IsInstanceValid(entry.Panel))
        {
            _box.RemoveChild(entry.Panel);
            entry.Panel.QueueFree();
        }
    }
}
