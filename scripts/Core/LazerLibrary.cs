using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// lazer 虚拟曲库缓存：realm + files 哈希库读取一次后，把元数据和文件引用缓存在内存/磁盘。
///
/// 这里缓存的是 SongSet 元数据（曲名、难度、哈希文件路径），不是歌曲音频本体；
/// 播放时仍然直接从 lazer 的 files 哈希文件读取，不额外占用一份歌曲存储。
/// 磁盘缓存只用于重启后免于再次解析 realm；realm 文件大小 / 修改时间变化时自动失效。
/// </summary>
public static class LazerLibrary
{
    private const string CatalogDir = "user://lazer_catalog";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, CatalogEntry> Memory = new(StringComparer.OrdinalIgnoreCase);

    private sealed class CatalogEntry
    {
        public string Signature = "";
        public List<SongSet> Sets = new();
    }

    /// <summary>取某个 realm 的虚拟歌曲集；没有缓存时同步读取一次（由导入页后台任务预热时通常已有缓存）。</summary>
    public static IReadOnlyList<SongSet> GetSongs(string realmPath)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return Array.Empty<SongSet>();

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return Array.Empty<SongSet>(); }

        string signature = ComputeSignature(full);
        lock (Gate)
        {
            if (Memory.TryGetValue(full, out var cached) &&
                string.Equals(cached.Signature, signature, StringComparison.Ordinal))
                return CloneSets(cached.Sets);
        }

        var fromDisk = LoadCatalog(full);
        if (fromDisk != null && string.Equals(fromDisk.Signature, signature, StringComparison.Ordinal))
        {
            lock (Gate) Memory[full] = fromDisk;
            return CloneSets(fromDisk.Sets);
        }

        // 没有磁盘缓存：只能同步读一次。导入按钮会先在后台调用 ReadAsync 并 Store，
        // 这里主要覆盖用户手动改了 realm 或清理了缓存目录后的恢复。
        var summary = LazerImporter.Read(full, null);
        Store(full, summary.Sets);
        return CloneSets(summary.Sets);
    }

    public static void Store(string realmPath, List<SongSet> sets)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return;

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return; }

        var entry = new CatalogEntry
        {
            Signature = ComputeSignature(full),
            Sets = CloneSets(sets),
        };

        lock (Gate) Memory[full] = entry;
        SaveCatalog(full, entry);
    }

    public static void Invalidate(string realmPath)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return;

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return; }

        lock (Gate) Memory.Remove(full);
        try
        {
            string file = CatalogFile(full);
            if (File.Exists(file)) File.Delete(file);
        }
        catch { }
    }

    private static List<SongSet> CloneSets(IReadOnlyList<SongSet> source)
    {
        var result = new List<SongSet>(source.Count);
        foreach (var s in source)
        {
            result.Add(new SongSet
            {
                FolderPath = s.FolderPath,
                FolderName = s.FolderName,
                Artist = s.Artist,
                Title = s.Title,
                BackgroundPath = s.BackgroundPath,
                Charts = new List<ChartInfo>(s.Charts),
                LastPlayedUtc = s.LastPlayedUtc,
                AddedUtc = s.AddedUtc,
                SourceRoot = s.SourceRoot,
            });
        }
        return result;
    }

    private static string ComputeSignature(string realmPath)
    {
        try
        {
            var info = new FileInfo(realmPath);
            if (!info.Exists) return "missing";
            return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }
        catch
        {
            return "error";
        }
    }

    private static string CatalogFile(string realmPath)
    {
        string hash = LazerRealmWriter.Sha256(Encoding.UTF8.GetBytes(realmPath));
        return Path.Combine(ProjectSettings.GlobalizePath(CatalogDir), hash + ".json");
    }

    private static void SaveCatalog(string realmPath, CatalogEntry entry)
    {
        try
        {
            string dir = ProjectSettings.GlobalizePath(CatalogDir);
            Directory.CreateDirectory(dir);

            var model = new CatalogModel { Signature = entry.Signature };
            foreach (var s in entry.Sets)
            {
                var setModel = new SetModel
                {
                    FolderPath = s.FolderPath,
                    FolderName = s.FolderName,
                    Artist = s.Artist,
                    Title = s.Title,
                    BackgroundPath = s.BackgroundPath,
                    LastPlayedUtc = s.LastPlayedUtc,
                    AddedUtc = s.AddedUtc,
                    SourceRoot = s.SourceRoot,
                };

                foreach (var c in s.Charts)
                {
                    setModel.Charts.Add(new ChartModel
                    {
                        ChartPath = c.ChartPath,
                        Artist = c.Artist,
                        Title = c.Title,
                        Creator = c.Creator,
                        Version = c.Version,
                        KeyCount = c.KeyCount,
                        OverallDifficulty = c.OverallDifficulty,
                        HpDrain = c.HpDrain,
                        PreviewTime = c.PreviewTime,
                        AudioLength = c.AudioLength,
                        AudioPath = c.AudioPath,
                        BackgroundPath = c.BackgroundPath,
                    });
                }

                model.Sets.Add(setModel);
            }

            File.WriteAllText(CatalogFile(realmPath), JsonSerializer.Serialize(model,
                new JsonSerializerOptions { WriteIndented = false }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer 曲库缓存保存失败：{e.Message}");
        }
    }

    private static CatalogEntry? LoadCatalog(string realmPath)
    {
        try
        {
            string file = CatalogFile(realmPath);
            if (!File.Exists(file)) return null;

            var model = JsonSerializer.Deserialize<CatalogModel>(File.ReadAllText(file));
            if (model == null) return null;

            var entry = new CatalogEntry { Signature = model.Signature };
            foreach (var s in model.Sets)
            {
                var song = new SongSet
                {
                    FolderPath = s.FolderPath,
                    FolderName = s.FolderName,
                    Artist = s.Artist,
                    Title = s.Title,
                    BackgroundPath = s.BackgroundPath,
                    LastPlayedUtc = s.LastPlayedUtc,
                    AddedUtc = s.AddedUtc,
                    SourceRoot = s.SourceRoot,
                };

                foreach (var c in s.Charts)
                {
                    song.Charts.Add(new ChartInfo
                    {
                        ChartPath = c.ChartPath,
                        Artist = c.Artist,
                        Title = c.Title,
                        Creator = c.Creator,
                        Version = c.Version,
                        KeyCount = c.KeyCount,
                        OverallDifficulty = c.OverallDifficulty,
                        HpDrain = c.HpDrain,
                        PreviewTime = c.PreviewTime,
                        AudioLength = c.AudioLength,
                        AudioPath = c.AudioPath,
                        BackgroundPath = c.BackgroundPath,
                    });
                }

                entry.Sets.Add(song);
            }

            return entry;
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer 曲库缓存读取失败：{e.Message}");
            return null;
        }
    }

    private sealed class CatalogModel
    {
        public string Signature { get; set; } = "";
        public List<SetModel> Sets { get; set; } = new();
    }

    private sealed class SetModel
    {
        public string FolderPath { get; set; } = "";
        public string FolderName { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Title { get; set; } = "";
        public string BackgroundPath { get; set; } = "";
        public DateTime LastPlayedUtc { get; set; }
        public DateTime AddedUtc { get; set; }
        public string SourceRoot { get; set; } = "";
        public List<ChartModel> Charts { get; set; } = new();
    }

    private sealed class ChartModel
    {
        public string ChartPath { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Title { get; set; } = "";
        public string Creator { get; set; } = "";
        public string Version { get; set; } = "";
        public int KeyCount { get; set; }
        public double OverallDifficulty { get; set; }
        public double HpDrain { get; set; } = -1;
        public double PreviewTime { get; set; } = -1;
        public double AudioLength { get; set; }
        public string AudioPath { get; set; } = "";
        public string BackgroundPath { get; set; } = "";
    }
}
