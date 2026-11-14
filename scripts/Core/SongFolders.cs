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
}

/// <summary>一个注册的外部谱面文件夹。</summary>
public sealed class SongFolder
{
    /// <summary>文件夹绝对路径。</summary>
    public string Path = "";

    /// <summary>文件夹类型。</summary>
    public SongFolderType Type = SongFolderType.Osu;

    public string TypeLabel => Type switch
    {
        SongFolderType.Osu => "osu",
        SongFolderType.Bms => "BMS",
        SongFolderType.Malody => "Malody",
        SongFolderType.Quaver => "Quaver",
        _ => "?",
    };
}

/// <summary>
/// 歌曲文件夹注册表：用户可以把任意位置的文件夹指定为谱面文件夹，
/// 不局限于游戏目录下的 Mapset（对齐 beatoraja / Rizu 的文件夹系统）。
/// 注册表存 user://songfolders.json；扫描时与 Mapset 合并。
/// </summary>
public static class SongFolders
{
    private const string Path = "user://songfolders.json";

    private static readonly List<SongFolder> Folders = new();

    /// <summary>所有已注册的文件夹。</summary>
    public static IReadOnlyList<SongFolder> All => Folders;

    /// <summary>是否已有 osu 类型的文件夹（用于判断曲库页显示什么）。</summary>
    public static bool HasOsuFolder
        => Folders.Exists(f => f.Type == SongFolderType.Osu);

    public static void Load()
    {
        Folders.Clear();

        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;

            var model = JsonSerializer.Deserialize<List<FolderModel>>(File.ReadAllText(abs));
            if (model == null) return;

            foreach (var m in model)
            {
                if (string.IsNullOrWhiteSpace(m.Path)) continue;
                if (!Enum.IsDefined(typeof(SongFolderType), m.Type)) continue;

                Folders.Add(new SongFolder { Path = m.Path, Type = (SongFolderType)m.Type });
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"歌曲文件夹注册表读取失败：{e.Message}");
        }
    }

    public static void Save()
    {
        try
        {
            var model = new List<FolderModel>();
            foreach (var f in Folders)
            {
                model.Add(new FolderModel { Path = f.Path, Type = (int)f.Type });
            }

            string abs = ProjectSettings.GlobalizePath(Path);
            File.WriteAllText(abs, JsonSerializer.Serialize(model,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"歌曲文件夹注册表保存失败：{e.Message}");
        }
    }

    private sealed class FolderModel
    {
        public string Path { get; set; } = "";
        public int Type { get; set; }
    }

    /// <summary>注册一个文件夹。重复路径返回 false。</summary>
    public static bool Add(string path, SongFolderType type)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string normalized = System.IO.Path.GetFullPath(path).TrimEnd('/', '\\');

        foreach (var f in Folders)
        {
            if (string.Equals(System.IO.Path.GetFullPath(f.Path).TrimEnd('/', '\\'),
                    normalized, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        Folders.Add(new SongFolder { Path = normalized, Type = type });
        Save();
        return true;
    }

    public static bool Remove(SongFolder folder)
    {
        if (Folders.Remove(folder))
        {
            Save();
            return true;
        }
        return false;
    }

    /// <summary>某个类型是否已实现扫描。</summary>
    public static bool IsSupported(SongFolderType type) => type == SongFolderType.Osu;
}
