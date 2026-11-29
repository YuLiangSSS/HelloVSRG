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
    private Control _toastLayer = null!;
    private Vector2 _lastViewportSize;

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
        public Button? HistoryClose;
        public Button? HistoryCancel;
        public Action? CancelAction;
        public bool CancelRequested;
        public bool Persistent;

        // 右上角临时弹出卡片（与历史覆盖层里的 Panel 分开）
        public PanelContainer? ToastPanel;
        public Label? ToastLabel;
        public Label? ToastPercent;
        public Label? ToastDetail;
        public ProgressTrack? ToastBar;
        public Button? ToastClose;
        public Button? ToastCancel;
        public double ToastElapsed;
        public double ToastLife = LifeSeconds;
        public bool ToastRemoving;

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

        // 右上角临时通知堆叠（位于按钮下方；自动淡出，鼠标悬停暂停）
        _toastLayer = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(_toastLayer);
        AddChild(_toastLayer);
        _toastLayer.Resized += () => LayoutToastStack(false);
        _lastViewportSize = GetViewportRect().Size;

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

    /// <summary>按 id 删除一条历史通知（选歌页「消息」抽屉的 X 也会调用）。</summary>
    public void Dismiss(int id)
    {
        Entry? found = null;
        foreach (var entry in _entries)
        {
            if (entry.Id != id) continue;
            found = entry;
            break;
        }
        if (found != null) RemoveHistoryEntry(found);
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
        entry.ToastLife = life;
        _entries.Add(entry);
        TrimToasts();
        LayoutToastStack(true);
        if (!_open) _unread++;
        UpdateButtonText();
        TrimOverflow();
        Changed?.Invoke();
    }

    /// <summary>开始一条带进度条的通知，返回句柄。onCancel 非空时显示「停止」按钮。</summary>
    public int BeginProgress(string message, string kind = "info", Action? onCancel = null)
    {
        int id = _nextProgressId++;
        var entry = CreateEntry(id, message, kind, withBar: true, cancelAction: onCancel);
        entry.Persistent = true;
        entry.ToastLife = double.MaxValue;
        entry.ToastRemoving = false;
        _entries.Add(entry);
        TrimToasts();
        LayoutToastStack(true);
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

        if (entry.ToastPanel != null && GodotObject.IsInstanceValid(entry.ToastPanel))
        {
            if (message != null && entry.ToastLabel != null) entry.ToastLabel.Text = message;
            entry.ToastBar?.SetRatio(ratio);
            if (entry.ToastPercent != null)
                entry.ToastPercent.Text = ratio < 0 ? "" : $"{Mathf.RoundToInt(Mathf.Clamp(ratio, 0, 1) * 100)}%";
            if (entry.ToastDetail != null) entry.ToastDetail.Text = detail ?? "";
        }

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
        entry.ToastLife = life;
        entry.ToastElapsed = 0;
        entry.ToastRemoving = false;
        entry.CancelAction = null;
        entry.Label.Text = message;
        if (entry.Percent != null) entry.Percent.Visible = false;
        if (entry.DetailLabel != null) entry.DetailLabel.Visible = false;
        if (entry.Bar != null) entry.Bar.Visible = false;
        if (entry.HistoryCancel != null && GodotObject.IsInstanceValid(entry.HistoryCancel))
            entry.HistoryCancel.Visible = false;
        if (entry.ToastCancel != null && GodotObject.IsInstanceValid(entry.ToastCancel))
            entry.ToastCancel.Visible = false;
        entry.Panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), AccentOf(kind), 2, 10, 20, 14));

        if (entry.ToastPanel != null && GodotObject.IsInstanceValid(entry.ToastPanel))
        {
            entry.ToastPanel.AddThemeStyleboxOverride("panel",
                Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), AccentOf(kind), 2, 10, 20, 14));
            if (entry.ToastLabel != null) entry.ToastLabel.Text = message;
            if (entry.ToastPercent != null) entry.ToastPercent.Visible = false;
            if (entry.ToastDetail != null) entry.ToastDetail.Visible = false;
            if (entry.ToastBar != null) entry.ToastBar.Visible = false;
        }

        if (!_open) _unread++;
        UpdateButtonText();
        Changed?.Invoke();
    }

    private Entry CreateEntry(int id, string message, string kind, bool withBar, Action? cancelAction = null)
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
        // 带进度条时右侧还要放百分比、停止和关闭按钮，正文宽度相应收窄。
        float labelMin = ContentWidth;
        if (withBar) labelMin = cancelAction != null ? ContentWidth - 160 : ContentWidth - 110;
        label.CustomMinimumSize = new Vector2(labelMin, 0);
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
            Persistent = withBar,
            CancelAction = cancelAction,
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

        if (cancelAction != null)
        {
            var stop = MakeStopButton(() => RequestCancel(entry));
            header.AddChild(stop);
            entry.HistoryCancel = stop;
        }

        var historyClose = MakeCloseButton(() => RemoveHistoryEntry(entry));
        historyClose.TooltipText = Ui.T("notify.dismiss");
        header.AddChild(historyClose);
        entry.HistoryClose = historyClose;

        _box.AddChild(panel);
        AttachToast(entry);
        return entry;
    }

    /// <summary>通知卡片右上角的小 X。独立按钮，避免点卡片其它区域时误触。</summary>
    private static Button MakeCloseButton(Action onPressed)
    {
        var button = new Button
        {
            Text = "×",
            Flat = true,
            CustomMinimumSize = new Vector2(26, 26),
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
            TooltipText = Ui.T("notify.dismiss"),
        };
        button.AddThemeFontSizeOverride("font_size", 18);
        button.AddThemeColorOverride("font_color", Ui.TextDim);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>创建右上角临时卡片；历史覆盖层里的 Panel 与它相互独立。</summary>
    private void AttachToast(Entry entry)
    {
        var accent = AccentOf(entry.Kind);
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(PanelWidth, 0),
            MouseFilter = MouseFilterEnum.Stop,
        };
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), accent, 2, 10, 20, 14));

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        var label = Ui.MakeLabel(entry.Message, 15, Colors.White);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        float labelMin = entry.Persistent && entry.CancelAction != null
            ? ContentWidth - 150
            : ContentWidth - 60;
        label.CustomMinimumSize = new Vector2(labelMin, 0);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(label);
        entry.ToastLabel = label;

        if (entry.Persistent)
        {
            var percent = Ui.MakeLabel("", 14, accent);
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            percent.CustomMinimumSize = new Vector2(50, 0);
            header.AddChild(percent);
            entry.ToastPercent = percent;

            var bar = new ProgressTrack { CustomMinimumSize = new Vector2(ContentWidth, 6) };
            box.AddChild(bar);
            entry.ToastBar = bar;

            var detail = Ui.MakeLabel("", 12, Ui.TextDim);
            detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            detail.CustomMinimumSize = new Vector2(ContentWidth, 0);
            box.AddChild(detail);
            entry.ToastDetail = detail;
        }

        if (entry.CancelAction != null)
        {
            var stop = MakeStopButton(() => RequestCancel(entry));
            stop.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            header.AddChild(stop);
            entry.ToastCancel = stop;
        }

        var close = MakeCloseButton(() => DismissToast(entry));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(close);
        entry.ToastClose = close;

        _toastLayer.AddChild(panel);
        entry.ToastPanel = panel;
    }

    private static Button MakeStopButton(Action onPressed)
    {
        var button = new Button
        {
            Text = Ui.T("notify.stopCalc"),
            Flat = true,
            CustomMinimumSize = new Vector2(56, 24),
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
        };
        button.AddThemeFontSizeOverride("font_size", 12);
        button.AddThemeColorOverride("font_color", new Color("ffb45c"));
        button.AddThemeColorOverride("font_hover_color", new Color("ffd28a"));
        button.Pressed += onPressed;
        return button;
    }

    /// <summary>进度通知上的「停止」：只取消后台任务并保留断点，不删除历史。</summary>
    private void RequestCancel(Entry entry)
    {
        if (entry.CancelRequested) return;
        entry.CancelRequested = true;

        if (entry.HistoryCancel != null && GodotObject.IsInstanceValid(entry.HistoryCancel))
        {
            entry.HistoryCancel.Text = Ui.T("notify.stopping");
            entry.HistoryCancel.Disabled = true;
        }
        if (entry.ToastCancel != null && GodotObject.IsInstanceValid(entry.ToastCancel))
        {
            entry.ToastCancel.Text = Ui.T("notify.stopping");
            entry.ToastCancel.Disabled = true;
        }

        var action = entry.CancelAction;
        entry.CancelAction = null;
        action?.Invoke();
    }

    /// <summary>用户点 X：只收起右上角临时卡片，历史里仍然保留。</summary>
    private void DismissToast(Entry entry)
    {
        if (entry.ToastPanel == null || !GodotObject.IsInstanceValid(entry.ToastPanel) || entry.ToastRemoving)
            return;

        entry.ToastRemoving = true;
        var panel = entry.ToastPanel;
        var tween = CreateTween();
        tween.TweenProperty(panel, "modulate:a", 0.0f, 0.12f);
        tween.Finished += () =>
        {
            if (GodotObject.IsInstanceValid(entry.ToastPanel)) RemoveToast(entry);
        };
    }

    /// <summary>用户点历史条目的 X：从历史中永久移除（后台任务本身不会被取消）。</summary>
    private void RemoveHistoryEntry(Entry entry)
    {
        if (!_entries.Remove(entry)) return;

        foreach (var pair in _progress)
        {
            if (!ReferenceEquals(pair.Value, entry)) continue;
            _progress.Remove(pair.Key);
            break;
        }

        RemoveToast(entry);
        if (GodotObject.IsInstanceValid(entry.Panel))
        {
            _box.RemoveChild(entry.Panel);
            entry.Panel.QueueFree();
        }

        _unread = Math.Min(_unread, _entries.Count);
        UpdateButtonText();
        Changed?.Invoke();
    }

    private void TrimToasts()
    {
        // 右上角最多同时显示 5 条；更早的仍保留在历史覆盖层里
        var live = new List<Entry>();
        foreach (var entry in _entries)
            if (entry.ToastPanel != null && GodotObject.IsInstanceValid(entry.ToastPanel) && !entry.ToastRemoving)
                live.Add(entry);

        while (live.Count > 5)
        {
            RemoveToast(live[0]);
            live.RemoveAt(0);
        }
    }

    /// <summary>重新排列右上角临时卡片；新卡片从上方进入，下面的卡片平滑上移。</summary>
    private void LayoutToastStack(bool animate)
    {
        if (_toastLayer == null) return;

        Vector2 viewport = GetViewportRect().Size;
        float x = Mathf.Max(20f, viewport.X - PanelWidth - 20f);
        float y = 64f;

        // 最新通知显示在最上方
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            var panel = entry.ToastPanel;
            if (panel == null || !GodotObject.IsInstanceValid(panel) || entry.ToastRemoving) continue;

            float h = Mathf.Max(44f, panel.GetCombinedMinimumSize().Y);
            var target = new Vector2(x, y);
            panel.Size = new Vector2(PanelWidth, h);

            if (animate && panel.Position.DistanceTo(target) > 0.5f)
            {
                var tween = CreateTween();
                tween.TweenProperty(panel, "position", target, 0.16f)
                    .SetTrans(Tween.TransitionType.Cubic)
                    .SetEase(Tween.EaseType.Out);
            }
            else
            {
                panel.Position = target;
            }

            y += h + 8f;
        }
    }

    private void RemoveToast(Entry entry)
    {
        if (entry.ToastPanel == null) return;
        if (GodotObject.IsInstanceValid(entry.ToastPanel))
        {
            _toastLayer.RemoveChild(entry.ToastPanel);
            entry.ToastPanel.QueueFree();
        }
        entry.ToastPanel = null;
        entry.ToastRemoving = false;
        LayoutToastStack(true);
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
            RemoveToast(entry);
            if (GodotObject.IsInstanceValid(entry.Panel))
            {
                _box.RemoveChild(entry.Panel);
                entry.Panel.QueueFree();
            }
        }
    }

    public override void _Process(double delta)
    {
        if (_toastLayer == null) return;

        Vector2 viewport = GetViewportRect().Size;
        if (viewport != _lastViewportSize)
        {
            _lastViewportSize = viewport;
            LayoutToastStack(false);
        }

        // 鼠标停留在任意一条临时通知上时，暂停它们的计时
        Vector2 mouse = GetViewport().GetMousePosition();
        bool hover = false;
        foreach (var entry in _entries)
        {
            if (entry.ToastPanel == null || !GodotObject.IsInstanceValid(entry.ToastPanel) || entry.ToastRemoving) continue;
            if (entry.ToastPanel.GetGlobalRect().Grow(4f).HasPoint(mouse)) { hover = true; break; }
        }

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.ToastPanel == null || !GodotObject.IsInstanceValid(entry.ToastPanel)) continue;
            if (entry.ToastRemoving) continue;

            if (hover)
            {
                entry.ToastElapsed = 0;
                continue;
            }

            if (entry.Persistent) continue;
            entry.ToastElapsed += delta;
            if (entry.ToastElapsed < entry.ToastLife) continue;

            entry.ToastRemoving = true;
            var panel = entry.ToastPanel;
            var tween = CreateTween();
            tween.TweenProperty(panel, "modulate:a", 0.0f, 0.22f);
            tween.Finished += () =>
            {
                if (GodotObject.IsInstanceValid(entry.ToastPanel)) RemoveToast(entry);
            };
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
