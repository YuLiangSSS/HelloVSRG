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
    public string ActionLabel = "";
    public List<NotificationChild> Children = new();
}

/// <summary>通知历史里一条主通知下面的子条目（可带一个动作按钮）。</summary>
public sealed class NotificationChild
{
    public string Text = "";
    public string ActionLabel = "";
    public Action? Action;
}

/// <summary>
/// 全局通知中心。
///
/// 过去通知卡片一直挂在窗口右上角，会遮挡界面、也不方便回看。现在：
/// - 每个页面导航栏里有带未读角标的小铃铛，全局快捷键（默认 F2）同样可开；
/// - 新通知以右上角 toast 即时提醒，全部保留在历史覆盖层里随时回看。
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
    private bool _closing;
    private int _mainThread;

    private VBoxContainer _box = null!;
    private Control _overlay = null!;
    private Control _toastLayer = null!;
    private PanelContainer _surface = null!;
    private SignalOverlayEffect _overlayEffect = null!;
    private Vector2 _lastViewportSize;

    /// <summary>通知历史变化（新增 / 完成）时触发。</summary>
    public event Action? Changed;

    /// <summary>未读数变化（新通知 +1，打开面板清零）时触发，导航栏铃铛用它刷新角标。</summary>
    public event Action? UnreadChanged;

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
        public HBoxContainer Header = null!;
        public HBoxContainer ToastHeader = null!;
        public VBoxContainer Box = null!;
        public string ActionLabel = "";
        public Action? Action;
        public Button? HistoryAction;
        public Button? ToastAction;
        public List<NotificationChild> Children = new();
        public VBoxContainer? ChildrenBox;
        public Label? ChildrenArrow;
        public bool ChildrenExpanded;

        public NotificationRecord ToRecord() => new()
        {
            Id = Id,
            Message = Message,
            Kind = Kind,
            Detail = Detail,
            Progress = Progress,
            Persistent = Persistent,
            CreatedUtc = CreatedUtc,
            ActionLabel = ActionLabel,
            Children = new List<NotificationChild>(Children),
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
        // 右上角临时通知堆叠（自动淡出，鼠标悬停暂停）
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
        _surface = card;
        card.CustomMinimumSize = new Vector2(820, 0);
        center.AddChild(card);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        card.AddChild(column);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 12);
        column.AddChild(head);

        var titleStack = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        titleStack.AddThemeConstantOverride("separation", 0);
        titleStack.AddChild(Ui.MakeKicker("SYSTEM / NOTIFICATIONS", Ui.Accent));
        var title = Ui.MakeDisplayLabel(Ui.T("notify.historyTitle"), 23, Colors.White);
        titleStack.AddChild(title);
        titleStack.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(titleStack);

        var close = Ui.MakeOverlayCloseButton(Ui.T("help.close"), Close, Ui.Fs(13));
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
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

        _overlayEffect = new SignalOverlayEffect();
        Ui.Fill(_overlayEffect);
        _overlay.AddChild(_overlayEffect);
    }

    private static Color AccentOf(string kind) => kind switch
    {
        "success" => Ui.Success,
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

    /// <summary>按 id 删除一条历史通知（历史覆盖层条目上的 X 调用）。</summary>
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
        if (_closing || _open) return;
        _open = true;
        _unread = 0;
        UnreadChanged?.Invoke();
        _overlayEffect.Open(_overlay, _surface);
    }

    public void Close()
    {
        if (!_open || _closing) return;
        _open = false;
        _closing = true;
        foreach (var entry in _entries) SetChildrenExpanded(entry, false);
        if (!_overlayEffect.Close(_overlay, _surface, () => _closing = false))
            _closing = false;
    }

    /// <summary>弹一条通知，写入历史但不自动占右上角。</summary>
    public int Notify(string message, string kind = "info", double life = LifeSeconds)
    {
        var entry = CreateEntry(_nextProgressId++, message, kind, withBar: false);
        entry.ToastLife = life;
        _entries.Add(entry);
        TrimToasts();
        LayoutToastStack(true);
        if (!_open) _unread++;
        UnreadChanged?.Invoke();
        TrimOverflow();
        Changed?.Invoke();
        return entry.Id;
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
        UnreadChanged?.Invoke();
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
            Ui.Style(0, new Color("0d0b08"), AccentOf(kind), 1, 0, 18, 12));

        if (entry.ToastPanel != null && GodotObject.IsInstanceValid(entry.ToastPanel))
        {
            entry.ToastPanel.AddThemeStyleboxOverride("panel",
                Ui.Style(0, new Color("0d0b08"), AccentOf(kind), 1, 0, 18, 12));
            if (entry.ToastLabel != null) entry.ToastLabel.Text = message;
            if (entry.ToastPercent != null) entry.ToastPercent.Visible = false;
            if (entry.ToastDetail != null) entry.ToastDetail.Visible = false;
            if (entry.ToastBar != null) entry.ToastBar.Visible = false;
        }

        if (!_open) _unread++;
        UnreadChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>给一条已有通知挂「跳转」等动作按钮（历史与右上角卡片都会出现）。</summary>
    public void AttachAction(int id, string label, Action action)
    {
        var entry = FindEntry(id);
        if (entry == null) return;

        entry.ActionLabel = label;
        entry.Action = action;

        if (entry.HistoryAction == null || !GodotObject.IsInstanceValid(entry.HistoryAction))
        {
            var button = MakeActionButton(label, () => InvokeEntryAction(entry));
            entry.Header.AddChild(button);
            entry.Header.MoveChild(button, Math.Max(0, entry.Header.GetChildCount() - 2));
            entry.HistoryAction = button;
        }

        if (entry.ToastAction == null || !GodotObject.IsInstanceValid(entry.ToastAction))
        {
            var button = MakeActionButton(label, () => InvokeEntryAction(entry));
            entry.ToastHeader.AddChild(button);
            entry.ToastHeader.MoveChild(button, Math.Max(0, entry.ToastHeader.GetChildCount() - 2));
            entry.ToastAction = button;
        }
    }

    /// <summary>给主通知挂子通知列表（通知历史里鼠标悬浮主通知时展开）。</summary>
    public void AttachChildren(int id, IReadOnlyList<NotificationChild> children)
    {
        var entry = FindEntry(id);
        if (entry == null || children.Count == 0) return;

        entry.Children.AddRange(children);
        BuildChildrenList(entry);
    }

    private Entry? FindEntry(int id)
    {
        foreach (var entry in _entries)
            if (entry.Id == id) return entry;
        return null;
    }

    private void InvokeEntryAction(Entry entry)
    {
        var action = entry.Action;
        if (action == null) return;
        action();
        if (_open) Close();
    }

    private static Button MakeActionButton(string label, Action onPressed)
    {
        var button = Ui.MakeGhostButton(label, onPressed, Ui.Fs(12));
        button.CustomMinimumSize = new Vector2(0, Ui.Px(28));
        button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return button;
    }

    private void BuildChildrenList(Entry entry)
    {
        if (entry.ChildrenBox != null && GodotObject.IsInstanceValid(entry.ChildrenBox))
        {
            entry.Box.RemoveChild(entry.ChildrenBox);
            entry.ChildrenBox.QueueFree();
        }

        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 4);
        list.AddChild(new ColorRect
        {
            Color = new Color(1f, 0.95f, 0.86f, 0.10f),
            CustomMinimumSize = new Vector2(ContentWidth, 1),
            MouseFilter = MouseFilterEnum.Ignore,
        });

        foreach (var child in entry.Children)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var text = Ui.MakeLabel(child.Text, 14, Ui.TextDim);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            text.ClipText = true;
            text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(text);

            if (child.Action != null && !string.IsNullOrEmpty(child.ActionLabel))
            {
                var captured = child;
                var button = MakeActionButton(child.ActionLabel, () =>
                {
                    captured.Action?.Invoke();
                    if (_open) Close();
                });
                row.AddChild(button);
            }

            list.AddChild(row);
        }

        list.Visible = false;
        entry.Box.AddChild(list);
        entry.ChildrenBox = list;

        if (entry.ChildrenArrow == null)
        {
            var arrow = Ui.MakeLabel("<", 20, Ui.TextDim);
            arrow.MouseFilter = MouseFilterEnum.Ignore;
            arrow.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            entry.Header.AddChild(arrow);
            entry.Header.MoveChild(arrow, Math.Max(0, entry.Header.GetChildCount() - 2));
            entry.ChildrenArrow = arrow;
        }
    }

    private static void SetChildrenExpanded(Entry entry, bool expanded)
    {
        if (entry.ChildrenBox == null || entry.Children.Count == 0) return;
        entry.ChildrenExpanded = expanded;
        entry.ChildrenBox.Visible = expanded;
        if (entry.ChildrenArrow != null)
        {
            entry.ChildrenArrow.Text = expanded ? "∨" : "<";
            entry.ChildrenArrow.AddThemeColorOverride("font_color", expanded ? Ui.Accent : Ui.TextDim);
        }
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
            Ui.Style(0, new Color("0d0b08"), accent, 1, 0, 18, 12));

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
            Header = header,
            Box = box,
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
        var button = Ui.MakeIconButton("×", onPressed, Ui.T("notify.dismiss"), 26, 16);
        button.SizeFlagsVertical = SizeFlags.ShrinkBegin;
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
            Ui.Style(0, new Color("0d0b08"), accent, 1, 0, 18, 12));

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
        entry.ToastHeader = header;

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
            CustomMinimumSize = new Vector2(Ui.Px(64), Ui.Px(30)),
            SizeFlagsVertical = SizeFlags.ShrinkBegin,
        };
        Ui.ApplyGhostButtonStyle(button);
        button.AddThemeFontSizeOverride("font_size", Ui.Fs(13));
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
        if (!HelloVSRG.Core.Settings.UiControlAnimationsEnabled)
        {
            RemoveToast(entry);
            return;
        }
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
        UnreadChanged?.Invoke();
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

            if (animate && HelloVSRG.Core.Settings.UiControlAnimationsEnabled
                && panel.Position.DistanceTo(target) > 0.5f)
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

        // 通知历史的子列表：用面板实际矩形判断悬浮，而不是 MouseEntered/MouseExited。
        // 后两者在鼠标移到子按钮（面板的子控件）时也会触发 MouseExited，会把列表收回去。
        if (_open) UpdateChildrenHover(mouse);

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
            if (!HelloVSRG.Core.Settings.UiControlAnimationsEnabled)
            {
                RemoveToast(entry);
                continue;
            }
            var panel = entry.ToastPanel;
            var tween = CreateTween();
            tween.TweenProperty(panel, "modulate:a", 0.0f, 0.22f);
            tween.Finished += () =>
            {
                if (GodotObject.IsInstanceValid(entry.ToastPanel)) RemoveToast(entry);
            };
        }
    }

    private void UpdateChildrenHover(Vector2 mouse)
    {
        foreach (var entry in _entries)
        {
            if (entry.Children.Count == 0 || entry.Panel == null || !GodotObject.IsInstanceValid(entry.Panel)) continue;
            bool over = entry.Panel.GetGlobalRect().Grow(4f).HasPoint(mouse);
            if (over != entry.ChildrenExpanded) SetChildrenExpanded(entry, over);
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
