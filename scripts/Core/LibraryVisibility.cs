using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 曲库可见性：把玩家主动隐藏的谱包 / 难度从选歌视图中排除，
/// 不修改原曲库文件，也不影响 lazer 自己的数据库。
///
/// 谱包和难度分开记录：
/// - HiddenSongs 以 SongSet.FolderPath 为键，隐藏整个谱包；
/// - HiddenCharts 以 ChartInfo.ChartPath 为键，只隐藏一个难度。
/// </summary>
public static class LibraryVisibility
{
    private const string StorePath = "user://hidden_content.json";

    private sealed class Model
    {
        public List<string> HiddenSongs { get; set; } = new();
        public List<string> HiddenCharts { get; set; } = new();
    }

    private static readonly HashSet<string> HiddenSongs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> HiddenCharts = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;
    private static bool _dirty;
    private static int _version;

    /// <summary>隐藏内容变化时递增；选歌筛选缓存会把它计入 key。</summary>
    public static int Version => _version;

    public static bool AnyHidden
    {
        get { Load(); return HiddenSongs.Count > 0 || HiddenCharts.Count > 0; }
    }

    public static int HiddenSongCount { get { Load(); return HiddenSongs.Count; } }
    public static int HiddenChartCount { get { Load(); return HiddenCharts.Count; } }

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            string abs = ProjectSettings.GlobalizePath(StorePath);
            if (!File.Exists(abs)) return;
            var model = JsonSerializer.Deserialize<Model>(File.ReadAllText(abs));
            if (model == null) return;
            foreach (string p in model.HiddenSongs)
                if (!string.IsNullOrWhiteSpace(p)) HiddenSongs.Add(p);
            foreach (string p in model.HiddenCharts)
                if (!string.IsNullOrWhiteSpace(p)) HiddenCharts.Add(p);
        }
        catch (Exception e)
        {
            GD.PushWarning($"隐藏内容读取失败：{e.Message}");
        }
    }

    public static void Save()
    {
        if (!_dirty) return;
        try
        {
            var model = new Model
            {
                HiddenSongs = HiddenSongs.ToList(),
                HiddenCharts = HiddenCharts.ToList(),
            };
            string abs = ProjectSettings.GlobalizePath(StorePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(abs)!);
            File.WriteAllText(abs,
                JsonSerializer.Serialize(model, new JsonSerializerOptions { WriteIndented = true }));
            _dirty = false;
        }
        catch (Exception e)
        {
            GD.PushWarning($"隐藏内容保存失败：{e.Message}");
        }
    }

    public static bool IsSongHidden(SongSet song)
        => song != null && IsSongHidden(song.FolderPath);

    public static bool IsSongHidden(string folderPath)
    {
        Load();
        return !string.IsNullOrWhiteSpace(folderPath) && HiddenSongs.Contains(folderPath);
    }

    public static bool IsChartHidden(ChartInfo chart)
        => chart != null && IsChartHidden(chart.ChartPath);

    public static bool IsChartHidden(string chartPath)
    {
        Load();
        return !string.IsNullOrWhiteSpace(chartPath) && HiddenCharts.Contains(chartPath);
    }

    public static bool HideSong(SongSet song)
    {
        Load();
        if (song == null || string.IsNullOrWhiteSpace(song.FolderPath)) return false;
        bool changed = HiddenSongs.Add(song.FolderPath);
        if (changed) Commit();
        return changed;
    }

    public static bool HideChart(ChartInfo chart)
    {
        Load();
        if (chart == null || string.IsNullOrWhiteSpace(chart.ChartPath)) return false;
        bool changed = HiddenCharts.Add(chart.ChartPath);
        if (changed) Commit();
        return changed;
    }

    /// <summary>批量隐藏难度，只写一次文件；供谱面清洁的「隐藏全部候选」使用。</summary>
    public static int HideCharts(IEnumerable<ChartInfo> charts)
    {
        Load();
        int changed = 0;
        foreach (var chart in charts)
        {
            if (chart == null || string.IsNullOrWhiteSpace(chart.ChartPath)) continue;
            if (HiddenCharts.Add(chart.ChartPath)) changed++;
        }
        if (changed > 0) Commit();
        return changed;
    }

    public static bool UnhideSong(string folderPath)
    {
        Load();
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        bool changed = HiddenSongs.Remove(folderPath);
        if (changed) Commit();
        return changed;
    }

    public static bool UnhideChart(string chartPath)
    {
        Load();
        if (string.IsNullOrWhiteSpace(chartPath)) return false;
        bool changed = HiddenCharts.Remove(chartPath);
        if (changed) Commit();
        return changed;
    }

    /// <summary>移除某首歌的所有隐藏记录（谱包和其难度）。</summary>
    public static void UnhideSongAndCharts(SongSet song)
    {
        Load();
        bool changed = song != null && HiddenSongs.Remove(song.FolderPath);
        if (song != null)
            foreach (var chart in song.Charts)
                changed |= HiddenCharts.Remove(chart.ChartPath);
        if (changed) Commit();
    }

    public static List<string> HiddenSongPaths()
    {
        Load();
        return HiddenSongs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> HiddenChartPaths()
    {
        Load();
        return HiddenCharts.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// 给选歌界面构造一份过滤后的曲库快照。原始 SongSet 不原地修改，
    /// 这样谱面清洁 / 隐藏管理仍然可以访问完整曲库。
    /// </summary>
    public static List<SongSet> FilterForSelection(IReadOnlyList<SongSet> songs)
    {
        Load();
        var result = new List<SongSet>(songs.Count);
        if (HiddenSongs.Count == 0 && HiddenCharts.Count == 0)
        {
            result.AddRange(songs);
            return result;
        }

        foreach (var song in songs)
        {
            if (IsSongHidden(song)) continue;

            bool anyHiddenChart = false;
            foreach (var chart in song.Charts)
            {
                if (IsChartHidden(chart))
                {
                    anyHiddenChart = true;
                    break;
                }
            }

            if (!anyHiddenChart)
            {
                result.Add(song);
                continue;
            }

            var visibleCharts = song.Charts.Where(c => !IsChartHidden(c)).ToList();
            if (visibleCharts.Count == 0) continue;
            result.Add(new SongSet
            {
                FolderPath = song.FolderPath,
                FolderName = song.FolderName,
                Artist = song.Artist,
                Title = song.Title,
                DisplayTitleOverride = song.DisplayTitleOverride,
                DisplayArtistOverride = song.DisplayArtistOverride,
                BackgroundPath = song.BackgroundPath,
                Charts = visibleCharts,
                LastPlayedUtc = song.LastPlayedUtc,
                AddedUtc = song.AddedUtc,
                SourceRoot = song.SourceRoot,
                SourceFolderPath = song.SourceFolderPath,
            });
        }

        return result;
    }

    private static void Commit()
    {
        _version++;
        _dirty = true;
        Save();
    }
}
