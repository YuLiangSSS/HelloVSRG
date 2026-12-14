using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>一个 Mod 预设：名称 + 一组 Mod 状态（GameMods.StorageLabel 格式的字符串）。</summary>
public sealed class ModPreset
{
    public string Name = "";
    public string Label = "";

    public ModPreset() { }

    public ModPreset(string name, string label)
    {
        Name = name;
        Label = label;
    }
}

/// <summary>
/// Mod 预设存储：把「启用了哪些 Mod + 每个参数的值 + 速率」保存成命名预设，随时载入。
///
/// 直接复用 <see cref="GameMods.StorageLabel"/> / <see cref="GameMods.FromStorage"/> 的序列化，
/// 因此新增 Mod 或参数不需要改这里。文件放在游戏目录 <c>UserData/mod_presets.cfg</c>。
/// </summary>
public static class ModPresetStore
{
    private const string Path = "mod_presets.cfg";
    private const string Section = "presets";

    private static readonly List<ModPreset> _items = new();
    private static bool _loaded;

    public static IReadOnlyList<ModPreset> Items
    {
        get { EnsureLoaded(); return _items; }
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        Load();
    }

    private static void Load()
    {
        _items.Clear();

        var config = new ConfigFile();
        if (config.Load(AppPaths.UserDataPath(Path)) != Error.Ok) return;

        int count = (int)config.GetValue(Section, "count", 0);
        for (int i = 0; i < count; i++)
        {
            string name = (string)config.GetValue(Section, $"name_{i}", "");
            string label = (string)config.GetValue(Section, $"label_{i}", "");
            if (name.Length == 0) continue;
            _items.Add(new ModPreset(name, label));
        }
    }

    private static void Save()
    {
        var config = new ConfigFile();
        config.SetValue(Section, "count", _items.Count);
        for (int i = 0; i < _items.Count; i++)
        {
            config.SetValue(Section, $"name_{i}", _items[i].Name);
            config.SetValue(Section, $"label_{i}", _items[i].Label);
        }

        var err = config.Save(AppPaths.UserDataPath(Path));
        if (err != Error.Ok) GD.PushWarning($"Mod 预设保存失败：{err}");
    }

    /// <summary>按名称查找下标（不区分大小写），找不到返回 -1。</summary>
    public static int IndexOf(string name)
    {
        EnsureLoaded();
        for (int i = 0; i < _items.Count; i++)
            if (string.Equals(_items[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>新增或覆盖同名预设（名称重复时覆盖其内容）。</summary>
    public static void AddOrUpdate(string name, string label)
    {
        EnsureLoaded();
        name = (name ?? "").Trim();
        if (name.Length == 0) return;

        int idx = IndexOf(name);
        if (idx >= 0) _items[idx].Label = label;
        else _items.Add(new ModPreset(name, label));
        Save();
    }

    public static bool RemoveAt(int index)
    {
        EnsureLoaded();
        if (index < 0 || index >= _items.Count) return false;
        _items.RemoveAt(index);
        Save();
        return true;
    }
}
