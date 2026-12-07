using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面库元数据：记录每首歌的最近游玩时间与首次导入时间。
/// 这些数据不写在谱面文件里（外部文件夹可能只读），单独存一份。
/// </summary>
public static class LibraryMeta
{
    private const string Path = "user://library_meta.json";

    /// <summary>key = 歌曲文件夹绝对路径。</summary>
    private sealed class Entry
    {
        public string LastPlayed { get; set; } = "";
        public string Added { get; set; } = "";
    }

    private static readonly Dictionary<string, Entry> Data =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly object Gate = new();
    private static bool _loaded;

    public static void Load()
    {
        lock (Gate)
        {
            if (_loaded) return;
            _loaded = true;
            Data.Clear();

            try
            {
                string abs = ProjectSettings.GlobalizePath(Path);
                if (!File.Exists(abs)) return;

                var model = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(abs));
                if (model == null) return;

                foreach (var pair in model) Data[pair.Key] = pair.Value;
            }
            catch (Exception e)
            {
                GD.PushWarning($"谱面库元数据读取失败：{e.Message}");
            }
        }
    }

    public static void Save()
    {
        lock (Gate)
        {
            try
            {
                string abs = ProjectSettings.GlobalizePath(Path);
                File.WriteAllText(abs, JsonSerializer.Serialize(Data,
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e)
            {
                GD.PushWarning($"谱面库元数据保存失败：{e.Message}");
            }
        }
    }

    private static Entry GetOrCreate(string folderPath)
    {
        Load();
        if (!Data.TryGetValue(folderPath, out var entry))
        {
            entry = new Entry { Added = DateTime.UtcNow.ToString("O") };
            Data[folderPath] = entry;
        }
        return entry;
    }

    /// <summary>记录一次游玩（结算时调用）。</summary>
    public static void MarkPlayed(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath)) return;
        DateTime now = DateTime.UtcNow;
        lock (Gate)
        {
            GetOrCreate(folderPath).LastPlayed = now.ToString("O");
            Save();
        }
        // 曲库快照里的 SongSet 是同一批对象；同步更新时间，避免“最近游玩”继续按旧缓存排序。
        SongLibraryCache.MarkLastPlayed(folderPath, now);
    }

    /// <summary>取最近游玩时间（未玩过返回 DateTime.MinValue）。</summary>
    public static DateTime GetLastPlayed(string folderPath)
    {
        lock (Gate)
        {
            Load();
            if (!Data.TryGetValue(folderPath, out var entry)) return DateTime.MinValue;
            return DateTime.TryParse(entry.LastPlayed, out var t) ? t : DateTime.MinValue;
        }
    }

    /// <summary>取导入时间；没有记录时回退到文件夹创建时间。</summary>
    public static DateTime GetAdded(string folderPath)
    {
        lock (Gate)
        {
            Load();

            if (Data.TryGetValue(folderPath, out var entry) && !string.IsNullOrEmpty(entry.Added))
            {
                if (DateTime.TryParse(entry.Added, out var t)) return t;
            }

            // 没有记录：用文件夹创建时间兜底，并记录下来（首次扫描即「导入时间」）
            var created = DateTime.MinValue;
            try
            {
                if (Directory.Exists(folderPath)) created = Directory.GetCreationTimeUtc(folderPath);
            }
            catch
            {
                // 忽略：某些文件系统读不到创建时间
            }

            if (created == DateTime.MinValue) created = DateTime.UtcNow;
            GetOrCreate(folderPath).Added = created.ToString("O");
            return created;
        }
    }
}
