using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.UI;

/// <summary>
/// 右上角的通知条。多条会依次往下排，自动淡出。
/// </summary>
public sealed partial class NotificationCenter : Control
{
    private const int MaxVisible = 4;
    private const double LifeSeconds = 4.0;
    private const double FadeSeconds = 0.5;

    private readonly List<Entry> _entries = new();
    private VBoxContainer _box = null!;

    private sealed class Entry
    {
        public PanelContainer Panel = null!;
        public double Elapsed;
        public double Life;
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _box = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(360, 0),
        };
        _box.SetAnchorsPreset(LayoutPreset.TopRight);
        _box.Position = new Vector2(-380, 20);
        _box.AddThemeConstantOverride("separation", 8);
        AddChild(_box);
    }

    /// <summary>弹一条通知。kind 影响左侧色条：info / success / error。</summary>
    public void Notify(string message, string kind = "info", double life = LifeSeconds)
    {
        var accent = kind switch
        {
            "success" => new Color("5ce68a"),
            "error" => Ui.Danger,
            _ => Ui.Accent,
        };

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, new Color(0.05f, 0.07f, 0.1f, 0.96f), accent, 2, 10, 20, 14));

        var label = Ui.MakeLabel(message, 17, Colors.White);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(320, 0);
        label.MouseFilter = MouseFilterEnum.Ignore;
        panel.AddChild(label);

        _box.AddChild(panel);
        var entry = new Entry { Panel = panel, Life = life };
        _entries.Add(entry);
        panel.Modulate = new Color(1, 1, 1, 0);

        // 超出上限时把最老的挤掉
        while (_entries.Count > MaxVisible) Remove(0);
    }

    public override void _Process(double delta)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            entry.Elapsed += delta;

            if (entry.Elapsed >= entry.Life)
            {
                Remove(i);
                continue;
            }

            double fadeStart = entry.Life - FadeSeconds;
            float alpha = entry.Elapsed <= fadeStart
                ? 1f
                : Mathf.Clamp((float)((entry.Life - entry.Elapsed) / FadeSeconds), 0, 1);

            // 出现时从右侧轻微滑入
            float slide = entry.Elapsed < 0.14 ? Mathf.Lerp(24f, 0f, (float)(entry.Elapsed / 0.14)) : 0f;
            entry.Panel.Modulate = new Color(1, 1, 1, alpha);
            entry.Panel.Position = new Vector2(slide, 0);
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
