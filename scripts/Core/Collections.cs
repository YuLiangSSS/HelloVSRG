using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 收藏与自定义歌单（参考 osu! collections / Interlude collections）。
///
/// - 收藏（Favorites）：一个全局的「标星」集合，选歌界面可一键只看收藏；
/// - 歌单（Collections）：玩家自建命名集合，便于按主题/练习目标分组。
///
/// 都以「谱面绝对路径」为键保存到 user://collections.json。
/// </summary>
public static class Collections
{
    private const string Path = "user://collections.json";

    private sealed class Model
    {
        public List<string> Favorites { get; set; } = new();
        public Dictionary<string, List<string>> Playlists { get; set; } = new();
    }

    private static readonly HashSet<string> Favorites = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, HashSet<string>> Playlists =
        new(StringComparer.OrdinalIgnoreCase);

    private static bool _loaded;
    private static bool _dirty;

    public static event Action? Changed;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            string abs = ProjectSettings.GlobalizePath(Path);
            if (!File.Exists(abs)) return;
            var model = JsonSerializer.Deserialize<Model>(File.ReadAllText(abs));
            if (model == null) return;

            foreach (var f in model.Favorites) Favorites.Add(f);
            foreach (var pair in model.Playlists)
                Playlists[pair.Key] = new HashSet<string>(pair.Value, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            GD.PushWarning($"收藏读取失败：{e.Message}");
        }
    }

    public static void Save()
    {
        if (!_dirty) return;
        try
        {
            var model = new Model
            {
                Favorites = Favorites.ToList(),
                Playlists = Playlists.ToDictionary(p => p.Key, p => p.Value.ToList()),
            };
            File.WriteAllText(ProjectSettings.GlobalizePath(Path),
                JsonSerializer.Serialize(model, new JsonSerializerOptions { WriteIndented = true }));
            _dirty = false;
        }
        catch (Exception e)
        {
            GD.PushWarning($"收藏保存失败：{e.Message}");
        }
    }

    // ---------- 收藏 ----------

    public static bool IsFavorite(string chartPath)
    {
        Load();
        return chartPath.Length > 0 && Favorites.Contains(chartPath);
    }

    /// <summary>切换收藏状态，返回切换后是否已收藏。</summary>
    public static bool ToggleFavorite(string chartPath)
    {
        Load();
        if (chartPath.Length == 0) return false;

        bool now;
        if (Favorites.Contains(chartPath))
        {
            Favorites.Remove(chartPath);
            now = false;
        }
        else
        {
            Favorites.Add(chartPath);
            now = true;
        }
        _dirty = true;
        Save();
        Changed?.Invoke();
        return now;
    }

    public static int FavoriteCount
    {
        get { Load(); return Favorites.Count; }
    }

    /// <summary>收藏集合快照（传给后台筛选线程，避免跨线程访问静态集合）。</summary>
    public static HashSet<string> FavoritesSnapshot()
    {
        Load();
        return new HashSet<string>(Favorites, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>某首歌（任意难度被收藏即算收藏）。</summary>
    public static bool IsSongFavorite(SongSet song)
        => song.Charts.Any(c => IsFavorite(c.ChartPath));

    /// <summary>切换整首歌的收藏：只要有一首收藏就全部取消，否则全部收藏。</summary>
    public static bool ToggleSongFavorite(SongSet song)
    {
        Load();
        bool allFav = song.Charts.Count > 0 && song.Charts.All(c => IsFavorite(c.ChartPath));
        foreach (var c in song.Charts)
        {
            if (allFav) Favorites.Remove(c.ChartPath);
            else Favorites.Add(c.ChartPath);
        }
        _dirty = true;
        Save();
        Changed?.Invoke();
        return !allFav;
    }

    // ---------- 歌单 ----------

    /// <summary>
    /// 导入 lazer Realm 中的 BeatmapCollection（按名字合并，不删除已有歌单）。
    /// 名为 Favorites / Favourites / 收藏 的集合同时写入全局收藏，方便直接在选歌页用「☆ 收藏」筛选。
    /// </summary>
    public static int ImportLazerCollections(IEnumerable<LazerCollection> collections)
    {
        Load();
        int added = 0;
        int touched = 0;

        foreach (var collection in collections)
        {
            string name = (collection.Name ?? "").Trim();
            if (name.Length == 0) continue;

            if (!Playlists.TryGetValue(name, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Playlists[name] = set;
            }

            touched++;
            bool isFavorites = IsFavoritesCollectionName(name);
            foreach (string path in collection.ChartPaths)
            {
                if (path.Length == 0) continue;
                if (set.Add(path)) added++;
                if (isFavorites) Favorites.Add(path);
            }
        }

        if (touched > 0)
        {
            _dirty = true;
            Save();
            Changed?.Invoke();
        }

        return added;
    }

    private static bool IsFavoritesCollectionName(string name)
        => name.Equals("favorites", StringComparison.OrdinalIgnoreCase)
           || name.Equals("favourites", StringComparison.OrdinalIgnoreCase)
           || name.Contains("收藏", StringComparison.Ordinal);

    public static IReadOnlyList<string> PlaylistNames
    {
        get { Load(); return Playlists.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(); }
    }

    public static bool CreatePlaylist(string name)
    {
        Load();
        name = (name ?? "").Trim();
        if (name.Length == 0 || Playlists.ContainsKey(name)) return false;
        Playlists[name] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _dirty = true;
        Save();
        Changed?.Invoke();
        return true;
    }

    public static bool DeletePlaylist(string name)
    {
        Load();
        if (!Playlists.Remove(name)) return false;
        _dirty = true;
        Save();
        Changed?.Invoke();
        return true;
    }

    public static bool AddToPlaylist(string name, string chartPath)
    {
        Load();
        if (!Playlists.TryGetValue(name, out var set)) return false;
        if (!set.Add(chartPath)) return false;
        _dirty = true;
        Save();
        Changed?.Invoke();
        return true;
    }

    public static bool RemoveFromPlaylist(string name, string chartPath)
    {
        Load();
        if (!Playlists.TryGetValue(name, out var set)) return false;
        if (!set.Remove(chartPath)) return false;
        _dirty = true;
        Save();
        Changed?.Invoke();
        return true;
    }

    public static bool PlaylistContains(string name, string chartPath)
    {
        Load();
        return Playlists.TryGetValue(name, out var set) && set.Contains(chartPath);
    }

    /// <summary>把整首歌加入歌单（只写一次盘、发一次通知）。返回新增数量。</summary>
    public static int AddSongToPlaylist(string name, IEnumerable<string> chartPaths)
    {
        Load();
        if (!Playlists.TryGetValue(name, out var set)) return 0;

        int added = 0;
        foreach (var path in chartPaths)
            if (set.Add(path)) added++;

        if (added > 0)
        {
            _dirty = true;
            Save();
            Changed?.Invoke();
        }
        return added;
    }

    /// <summary>把整首歌从歌单移出（只写一次盘）。</summary>
    public static int RemoveSongFromPlaylist(string name, IEnumerable<string> chartPaths)
    {
        Load();
        if (!Playlists.TryGetValue(name, out var set)) return 0;

        int removed = 0;
        foreach (var path in chartPaths)
            if (set.Remove(path)) removed++;

        if (removed > 0)
        {
            _dirty = true;
            Save();
            Changed?.Invoke();
        }
        return removed;
    }

    public static int PlaylistCount(string name)
    {
        Load();
        return Playlists.TryGetValue(name, out var set) ? set.Count : 0;
    }

    /// <summary>歌单内容快照（传给后台筛选线程）。</summary>
    public static HashSet<string> PlaylistSnapshot(string name)
    {
        Load();
        return Playlists.TryGetValue(name, out var set)
            ? new HashSet<string>(set, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>某谱面是否在任一歌单里。</summary>
    public static bool InAnyPlaylist(string chartPath)
    {
        Load();
        return Playlists.Values.Any(s => s.Contains(chartPath));
    }

    /// <summary>
    /// 把一组谱面从收藏与所有歌单里移除（谱面文件被删除后调用）。
    /// 返回清掉的引用数；没有任何变化时不写盘、不发通知。
    /// </summary>
    public static int ForgetCharts(IEnumerable<string> chartPaths)
    {
        Load();
        var paths = new HashSet<string>(chartPaths, StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0) return 0;

        int removed = 0;
        foreach (string path in paths)
        {
            if (Favorites.Remove(path)) removed++;
            foreach (var set in Playlists.Values)
                if (set.Remove(path)) removed++;
        }

        if (removed > 0)
        {
            _dirty = true;
            Save();
            Changed?.Invoke();
        }
        return removed;
    }
}
