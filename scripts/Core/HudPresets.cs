using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>一个 HUD 布局预设：名称 + 一份完整的 HudConfig。</summary>
public sealed class HudPreset
{
    public string Name { get; set; } = "";
    public HudConfig Config { get; set; } = new();
}

/// <summary>
/// HUD 布局预设存储（user://hud_presets.json）。
/// 玩家在 HUD 编辑器里保存布局为预设，之后在选歌界面的「HUD 预设」下拉框一键套用。
/// </summary>
public static class HudPresetStore
{
    private const string Path = "user://hud_presets.json";

    private sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public List<HudPreset> Items { get; set; } = new();
    }

    private static FileModel _data = new();
    private static bool _loaded;

    public static event Action? Changed;

    public static IReadOnlyList<HudPreset> Items
    {
        get { EnsureLoaded(); return _data.Items; }
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(abs));
            if (model != null)
            {
                _data = model;
                _data.Items ??= new List<HudPreset>();
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"HUD 预设读取失败：{e.Message}");
            _data = new FileModel();
        }
    }

    private static void Save()
    {
        try
        {
            File.WriteAllText(ProjectSettings.GlobalizePath(Path),
                JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"HUD 预设保存失败：{e.Message}");
        }
    }

    public static int IndexOf(string name)
    {
        EnsureLoaded();
        for (int i = 0; i < _data.Items.Count; i++)
            if (string.Equals(_data.Items[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>新增或覆盖同名预设。</summary>
    public static void SavePreset(string name, HudConfig config)
    {
        EnsureLoaded();
        name = (name ?? "").Trim();
        if (name.Length == 0) return;

        int idx = IndexOf(name);
        if (idx >= 0) _data.Items[idx].Config = config.Clone();
        else _data.Items.Add(new HudPreset { Name = name, Config = config.Clone() });

        Save();
        Changed?.Invoke();
    }

    public static HudConfig? Get(int index)
    {
        EnsureLoaded();
        if (index < 0 || index >= _data.Items.Count) return null;
        return _data.Items[index].Config.Clone();
    }

    public static bool RemoveAt(int index)
    {
        EnsureLoaded();
        if (index < 0 || index >= _data.Items.Count) return false;
        _data.Items.RemoveAt(index);
        Save();
        Changed?.Invoke();
        return true;
    }
}
