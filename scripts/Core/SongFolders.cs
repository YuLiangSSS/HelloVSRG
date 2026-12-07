using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>支持的谱面文件夹类型。</summary>
public enum SongFolderType
{
    /// <summary>osu! 谱面文件夹（含 .osu 与音频，通常来自 osz 或 osu 的 Songs 目录）。</summary>
    Osu = 0,

    /// <summary>BMS 文件夹（预留，未实现）。</summary>
    Bms = 1,

    /// <summary>Malody 谱面（预留，未实现）。</summary>
    Malody = 2,

    /// <summary>Quaver 谱面（预留，未实现）。</summary>
    Quaver = 3,

    /// <summary>osu!lazer / ez2lazer 的 realm 数据库（直接读取 files 哈希库，不复制文件）。</summary>
    Lazer = 4,
}

/// <summary>一个注册的谱面文件夹。</summary>
public sealed class SongFolder
{
    /// <summary>文件夹绝对路径。</summary>
    public string Path = "";

    /// <summary>显示名（可空；为空时界面显示路径）。lazer 导入会写一个易读的来源名。</summary>
    public string Name = "";

    /// <summary>文件夹类型。</summary>
    public SongFolderType Type = SongFolderType.Osu;

    /// <summary>是否参与曲库扫描。玩家可以同时勾选多个目录来组合曲库。</summary>
    public bool Enabled = true;

    /// <summary>是否是游戏自带的默认谱面目录（Mapset）。默认目录不能移除。</summary>
    public bool IsDefault;

    public string TypeLabel => Type switch
    {
        SongFolderType.Osu => "osu",
        SongFolderType.Bms => "BMS",
        SongFolderType.Malody => "Malody",
        SongFolderType.Quaver => "Quaver",
        SongFolderType.Lazer => "lazer",
        _ => "?",
    };

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Path : Name;
}

/// <summary>
/// 歌曲文件夹注册表：用户可以把任意位置的文件夹指定为谱面文件夹，
/// 不局限于游戏目录下的 Mapset（对齐 beatoraja / Rizu 的文件夹系统）。
/// 注册表存 user://songfolders.json；扫描时按勾选状态把 Mapset 与各目录合并。
/// </summary>
public static class SongFolders
{
    private const string RegistryPath = "user://songfolders.json";

    private static readonly object Gate = new();
    private static readonly List<SongFolder> Folders = new();
    private static bool _mapsetEnabled = true;
    private static SongFolder? _defaultFolder;

    /// <summary>所有已注册的外部文件夹（不含默认 Mapset）。返回快照，后台扫描可安全遍历。</summary>
    public static IReadOnlyList<SongFolder> All
    {
        get { lock (Gate) return Folders.ToArray(); }
    }

    /// <summary>默认谱面目录（Mapset）。始终存在、不可移除，但可以取消勾选。</summary>
    public static SongFolder DefaultFolder
    {
        get
        {
            lock (Gate)
            {
                return _defaultFolder ??= new SongFolder
                {
                    Path = ChartLibrary.MapsetPath,
                    Type = SongFolderType.Osu,
                    Enabled = _mapsetEnabled,
                    IsDefault = true,
                };
            }
        }
    }

    /// <summary>界面上展示的完整列表：默认目录在最前，然后是外部目录。</summary>
    public static IReadOnlyList<SongFolder> Entries
    {
        get
        {
            lock (Gate)
            {
                var defaultFolder = _defaultFolder ??= new SongFolder
                {
                    Path = ChartLibrary.MapsetPath,
                    Type = SongFolderType.Osu,
                    Enabled = _mapsetEnabled,
                    IsDefault = true,
                };
                var list = new List<SongFolder>(Folders.Count + 1) { defaultFolder };
                list.AddRange(Folders);
                return list;
            }
        }
    }

    /// <summary>默认目录当前是否参与曲库。</summary>
    public static bool MapsetEnabled
    {
        get { lock (Gate) return _mapsetEnabled; }
    }

    /// <summary>是否已有 osu 类型的外部文件夹（用于判断曲库页显示什么）。</summary>
    public static bool HasOsuFolder
    {
        get { lock (Gate) return Folders.Exists(f => f.Type == SongFolderType.Osu); }
    }

    public static void Load()
    {
        lock (Gate) LoadCore();
    }

    private static void LoadCore()
    {
        Folders.Clear();
        _mapsetEnabled = true;
        _defaultFolder = null;

        try
        {
            string abs = ProjectSettings.GlobalizePath(RegistryPath);
            if (!File.Exists(abs)) return;

            string json = File.ReadAllText(abs);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                // 旧格式：直接是文件夹数组（没有 Mapset 勾选状态）
                var oldModel = JsonSerializer.Deserialize<List<FolderModel>>(json, options);
                if (oldModel != null) AddModels(oldModel);
                return;
            }

            var model = JsonSerializer.Deserialize<RegistryModel>(json, options);
            if (model == null) return;

            _mapsetEnabled = model.MapsetEnabled;
            AddModels(model.Folders);
        }
        catch (Exception e)
        {
            GD.PushWarning($"歌曲文件夹注册表读取失败：{e.Message}");
        }
        finally
        {
            if (_defaultFolder != null) _defaultFolder.Enabled = _mapsetEnabled;
        }
    }

    private static void AddModels(IEnumerable<FolderModel> models)
    {
        foreach (var m in models)
        {
            if (string.IsNullOrWhiteSpace(m.Path)) continue;
            if (!Enum.IsDefined(typeof(SongFolderType), m.Type)) continue;
            if (IsDefaultPath(m.Path)) continue; // 旧数据里可能把 Mapset 也注册过，默认项单独展示

            Folders.Add(new SongFolder
            {
                Path = m.Path,
                Name = m.Name ?? "",
                Type = (SongFolderType)m.Type,
                Enabled = m.Enabled,
            });
        }
    }

    public static void Save()
    {
        lock (Gate) SaveCore();
    }

    private static void SaveCore()
    {
        try
        {
            var model = new RegistryModel { MapsetEnabled = _mapsetEnabled };
            foreach (var f in Folders)
            {
                model.Folders.Add(new FolderModel
                {
                    Path = f.Path,
                    Name = f.Name,
                    Type = (int)f.Type,
                    Enabled = f.Enabled,
                });
            }

            string abs = ProjectSettings.GlobalizePath(RegistryPath);
            File.WriteAllText(abs, JsonSerializer.Serialize(model,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"歌曲文件夹注册表保存失败：{e.Message}");
        }
    }

    private sealed class RegistryModel
    {
        public bool MapsetEnabled { get; set; } = true;
        public List<FolderModel> Folders { get; set; } = new();
    }

    private sealed class FolderModel
    {
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public int Type { get; set; }
        public bool Enabled { get; set; } = true;
    }

    /// <summary>注册一个文件夹。重复路径返回 false。</summary>
    public static bool Add(string path, SongFolderType type, string? name = null, bool enabled = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string normalized = NormalizePath(path);
        if (IsDefaultPath(normalized)) return false;

        lock (Gate)
        {
            foreach (var f in Folders)
            {
                if (string.Equals(NormalizePath(f.Path), normalized, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            Folders.Add(new SongFolder
            {
                Path = normalized,
                Name = name ?? "",
                Type = type,
                Enabled = enabled,
            });
            Save();
            return true;
        }
    }

    /// <summary>
    /// 注册或恢复一个文件夹：已存在时重新勾选并更新显示名，不存在时新建。
    /// 用于 lazer 导入完成后把目标目录挂到歌曲文件夹列表。
    /// </summary>
    public static SongFolder? AddOrEnable(string path, SongFolderType type, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string normalized = NormalizePath(path);
        if (IsDefaultPath(normalized)) return DefaultFolder;

        lock (Gate)
        {
            foreach (var f in Folders)
            {
                if (!string.Equals(NormalizePath(f.Path), normalized, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool changed = false;
                if (!f.Enabled) { f.Enabled = true; changed = true; }
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(f.Name, name, StringComparison.Ordinal))
                {
                    f.Name = name;
                    changed = true;
                }
                if (changed) Save();
                return f;
            }

            var folder = new SongFolder
            {
                Path = normalized,
                Name = name ?? "",
                Type = type,
                Enabled = true,
            };
            Folders.Add(folder);
            Save();
            return folder;
        }
    }

    public static bool Remove(SongFolder folder)
    {
        if (folder.IsDefault || IsDefaultPath(folder.Path)) return false;

        lock (Gate)
        {
            bool removed = Folders.Remove(folder);
            if (!removed)
                removed = Folders.RemoveAll(f =>
                    string.Equals(NormalizePath(f.Path), NormalizePath(folder.Path), StringComparison.OrdinalIgnoreCase)) > 0;

            if (removed)
            {
                if (folder.Type == SongFolderType.Lazer) LazerLibrary.Invalidate(folder.Path);
                Save();
            }
            return removed;
        }
    }

    /// <summary>勾选 / 取消勾选一个目录。默认 Mapset 只改开关，不会删除。</summary>
    public static bool SetEnabled(SongFolder folder, bool enabled)
    {
        lock (Gate)
        {
            if (folder.IsDefault || IsDefaultPath(folder.Path))
            {
                if (_mapsetEnabled == enabled) return false;
                _mapsetEnabled = enabled;
                DefaultFolder.Enabled = enabled;
                Save();
                return true;
            }

            foreach (var f in Folders)
            {
                if (!string.Equals(NormalizePath(f.Path), NormalizePath(folder.Path), StringComparison.OrdinalIgnoreCase))
                    continue;
                if (f.Enabled == enabled) return false;
                f.Enabled = enabled;
                Save();
                return true;
            }

            return false;
        }
    }

    /// <summary>某个类型是否已实现扫描。</summary>
    public static bool IsSupported(SongFolderType type)
        => type is SongFolderType.Osu or SongFolderType.Lazer;

    public static bool IsDefaultPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return string.Equals(NormalizePath(path), NormalizePath(ChartLibrary.MapsetPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('/', '\\'); }
        catch { return path.TrimEnd('/', '\\'); }
    }
}
