using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>通知历史里的一条记录（从后台线程读取时只读快照）。</summary>
public sealed class NotificationRecord
{
    public int Id;
    public string Message = "";
    public string Kind = "info";
    public string Detail = "";
    public float Progress = -1f;
    public bool Persistent;
    public DateTime CreatedUtc = DateTime.UtcNow;
}

/// <summary>
/// 全局通知中心。
///
/// 过去通知卡片一直挂在窗口右上角，会遮挡界面、也不方便回看。现在：
/// - 平时只显示一个小「通知」按钮，带未读数角标；
/// - 点击按钮或按全局快捷键（默认 F2）才弹出通知卡片覆盖层；
/// - 所有通知保留在历史里，选歌界面另有「消息记录」小标签可悬停查看。
/// </summary>
public sealed partial class NotificationCenter : Control
{
    private const int MaxHistory = 80;
    private const double LifeSeconds = 4.0;
    private const int ContentWidth = 320;
    private const int PanelWidth = 400;

    private readonly List<Entry> _entries = new();
    private readonly Dictionary<int, Entry> _progress = new();
    private int _nextProgressId = 1;
    private int _unread;
    private bool _open;
    private int _mainThread;

    private VBoxContainer _box = null!;
    private Button _button = null!;
    private Control _overlay = null!;

    /// <summary>通知历史变化（新增 / 完成）时触发，选歌消息记录用它刷新。</summary>
    public event Action? Changed;

    private sealed class Entry
    {
        public int Id;
        public string Message = "";
        public string Kind = "info";
        public string Detail = "";
        public float Progress = -1f;
        public DateTime CreatedUtc = DateTime.UtcNow;

        public PanelContainer Panel = null!;
        public Label Label = null!;
        public Label? Percent;
        public Label? DetailLabel;
        public ProgressTrack? Bar;
        public bool Persistent;

        public NotificationRecord ToRecord() => new()
        {
            Id = Id,
            Message = Message,
            Kind = Kind,
            Detail = Detail,
            Progress = Progress,
            Persistent = Persistent,
            CreatedUtc = CreatedUtc,
        };
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _mainThread = System.Environment.CurrentManagedThreadId;
        Build();
    }

    private void Build()
    {
        // 常驻右上角的小按钮（不显示通知卡片本体）
        var buttonMargin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        buttonMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        buttonMargin.AddThemeConstantOverride("margin_top", 18);
        buttonMargin.AddThemeConstantOverride("margin_right", 20);
        AddChild(buttonMargin);

        var buttonRow = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        buttonMargin.AddChild(buttonRow);

        _button = new Button
        {
            Text = Ui.T("notify.button"),
            CustomMinimumSize = new Vector2(92, 34),
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _button.AddThemeFontSizeOverride("font_size", 14);
        _button.Pressed += Toggle;
        buttonRow.AddChild(_button);

        // 覆盖层：默认隐藏；点击按钮/快捷键打开
        _overlay = new Control { Visible = false, MouseFilter = MouseFilterEnum.Stop };
        Ui.Fill(_overlay);
        AddChild(_overlay);

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.68f), MouseFilter = MouseFilterEnum.Stop };
        Ui.Fill(dim);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
        };
        _overlay.AddChild(dim);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        _overlay.AddChild(center);

        var card = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.65f }, 18, 14);
        card.CustomMinimumSize = new Vector2(820, 0);
        center.AddChild(card);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        card.AddChild(column);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 12);
        column.AddChild(head);

        var title = Ui.MakeLabel(Ui.T("notify.historyTitle"), 22, Colors.White);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);

        var close = Ui.MakeButton(Ui.T("help.close"), Close, 14);
        close.CustomMinimumSize = new Vector2(86, 34);
        head.AddChild(close);

        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(780, 540),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        column.AddChild(scroll);

        _box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _box.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_box);
    }

    private static Color AccentOf(string kind) => kind switch
    {
        "success" => new Color("5ce68a"),
        "error" => Ui.Danger,
        _ => Ui.Accent,
    };

    public int UnreadCount => _unread;
    public bool IsOpen => _open;

    /// <summary>给选歌页消息记录用的只读快照。</summary>
    public IReadOnlyList<NotificationRecord> GetHistorySnapshot()
    {
        var list = new List<NotificationRecord>(_entries.Count);
        foreach (var entry in _entries) list.Add(entry.ToRecord());
        return list;
    }

    public void Toggle()
    {
        if (_open) Close();
        else Open();
    }

    public void Open()
    {
        _open = true;
        _unread = 0;
        _overlay.Visible = true;
        UpdateButtonText();
        _overlay.Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween();
        tween.TweenProperty(_overlay, "modulate:a", 1.0f, 0.12f);
    }

    public void Close()
    {
        _open = false;
        _overlay.Visible = false;
    }

    /// <summary>弹一条通知，写入历史但不自动占右上角。</summary>
    public void Notify(string message, string kind = "info", double life = LifeSeconds)
    {
        var entry = CreateEntry(_nextProgressId++, message, kind, withBar: false);
        _entries.Add(entry);
        if (!_open) _unread++;
        UpdateButtonText();
        TrimOverflow();
        Changed?.Invoke();
    }

    /// <summary>开始一条带进度条的通知，返回句柄。</summary>
    public int BeginProgress(string message, string kind = "info")
    {
        int id = _nextProgressId++;
        var entry = CreateEntry(id, message, kind, withBar: true);
        entry.Persistent = true;
        _entries.Add(entry);
        _progress[id] = entry;
        if (!_open) _unread++;
        UpdateButtonText();
        TrimOverflow();
        Changed?.Invoke();
        return id;
    }

    /// <summary>更新进度（可从后台线程调用）。</summary>
    public void UpdateProgress(int id, float ratio, string? detail = null, string? message = null)
    {
        if (System.Environment.CurrentManagedThreadId != _mainThread)
        {
            Callable.From(() => UpdateProgress(id, ratio, detail, message)).CallDeferred();
            return;
        }

        if (!_progress.TryGetValue(id, out var entry) || !GodotObject.IsInstanceValid(entry.Panel)) return;

        if (message != null)
        {
            entry.Message = message;
            entry.Label.Text = message;
        }
        if (detail != null) entry.Detail = detail;
        entry.Progress = ratio;
        entry.Bar?.SetRatio(ratio);

        if (entry.Percent != null)
            entry.Percent.Text = ratio < 0 ? "" : $"{Mathf.RoundToInt(Mathf.Clamp(ratio, 0, 1) * 100)}%";
        if (entry.DetailLabel != null)
            entry.DetailLabel.Text = detail ?? "";

        // 选歌页的消息记录如果正展开，用它刷新进度卡片
        Changed?.Invoke();
    }

    /// <summary>结束进度通知，保留结果到历史。</summary>
    public void FinishProgress(int id, string message, string kind = "success", double life = 5.0)
    {
        if (!_progress.Remove(id, out var entry) || !GodotObject.IsInstanceValid(entry.Panel)) return;

        entry.Persistent = false;
        entry.Message = message;
        entry.Kind = kind;
        entry.Detail = "";
        entry.Label.Text = message;
        if (entry.Percent != null) entry.Percent.Visible = false;
        if (entry.DetailLabel != null) entry.DetailLabel.Visible = false;
        if (entry.Bar != null) entry.Bar.Visible = false;
        entry.Panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), AccentOf(kind), 2, 10, 20, 14));

        if (!_open) _unread++;
        UpdateButtonText();
        Changed?.Invoke();
    }

    private Entry CreateEntry(int id, string message, string kind, bool withBar)
    {
        var accent = AccentOf(kind);
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(PanelWidth, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), accent, 2, 10, 20, 14));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        box.AddChild(header);

        var label = Ui.MakeLabel(message, 17, Colors.White);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(ContentWidth, 0);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(label);

        var entry = new Entry
        {
            Id = id,
            Message = message,
            Kind = kind,
            Label = label,
            Panel = panel,
        };

        if (withBar)
        {
            var percent = Ui.MakeLabel("", 16, accent);
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            percent.CustomMinimumSize = new Vector2(64, 0);
            percent.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            header.AddChild(percent);
            entry.Percent = percent;

            var bar = new ProgressTrack { CustomMinimumSize = new Vector2(ContentWidth, 7) };
            box.AddChild(bar);
            entry.Bar = bar;

            var detail = Ui.MakeLabel("", 14, Ui.TextDim);
            detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            detail.CustomMinimumSize = new Vector2(ContentWidth, 0);
            box.AddChild(detail);
            entry.DetailLabel = detail;
        }

        _box.AddChild(panel);
        return entry;
    }

    private void UpdateButtonText()
    {
        string text = Ui.T("notify.button");
        if (_unread > 0) text += $" {_unread}";
        _button.Text = text;
    }

    private void TrimOverflow()
    {
        while (_entries.Count > MaxHistory)
        {
            int victim = 0;
            var entry = _entries[victim];
            _entries.RemoveAt(victim);
            foreach (var pair in _progress)
            {
                if (ReferenceEquals(pair.Value, entry))
                {
                    _progress.Remove(pair.Key);
                    break;
                }
            }
            if (GodotObject.IsInstanceValid(entry.Panel))
            {
                _box.RemoveChild(entry.Panel);
                entry.Panel.QueueFree();
            }
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_open) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            Close();
            AcceptEvent();
        }
    }
}
