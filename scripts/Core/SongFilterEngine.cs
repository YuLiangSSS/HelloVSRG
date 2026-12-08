using Godot;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>按什么分组。</summary>
public enum SongGroup
{
    None = 0,
    Folder = 1,
    Initial = 2,
    /// <summary>按艺术家首字母分组。</summary>
    ArtistInitial = 3,
    KeyMode = 4,
}

/// <summary>排序方式。</summary>
public enum SongSort
{
    Title = 0,
    Artist = 1,
    RecentlyPlayed = 2,
    RecentlyAdded = 3,
    KeyMode = 4,
    Duration = 5,
    Rating = 6,
    Level = 7,
}

/// <summary>谱面库视图：筛选 + 排序 + 分组的结果。</summary>
public sealed class LibraryView
{
    /// <summary>分组标题 → 该组的歌（保持排序结果）。</summary>
    public readonly List<(string Header, List<SongSet> Songs)> Groups = new();

    /// <summary>当前筛选结果里的全部歌曲（分组前顺序，供随机 / 推荐等 O(1) 取用）。</summary>
    public readonly List<SongSet> AllSongs = new();

    public int TotalSongs;
    public int TotalCharts;

    public bool IsEmpty => Groups.Count == 0;
}

/// <summary>
/// 谱面库筛选/排序/分组的异步引擎。
///
/// 谱面量大时每次输入都同步重算会卡住 UI，所以：
/// - 计算放到线程池，不阻塞主线程
/// - 每次请求递增版本号，算完若版本已过期就丢弃（避免旧结果覆盖新结果）
/// - 同一时刻只保留一个在途任务，新请求取消旧的
///
/// 用法：Request(...) 之后每帧调 Poll()，算完会通过 Completed 回调交回主线程。
/// </summary>
public sealed class SongFilterEngine : IDisposable
{
    private const double MinimumStarGap = 0.1;
    private static readonly GameMods StarFilterMods = new();

    /// <summary>计算完成回调（**在主线程的 Poll 中调用**，可安全操作 UI）。</summary>
    public event Action<LibraryView>? Completed;

    private int _version;
    private CancellationTokenSource? _cts;
    private Task<LibraryView?>? _pending;
    private bool _disposed;

    /// <summary>当前是否有在途计算（UI 用来显示「加载中」）。</summary>
    public bool IsBusy => _pending is { IsCompleted: false };

    /// <summary>请求一次筛选（可频繁调用，旧的会被取消）。</summary>
    public void Request(List<SongSet> songs, string query, int keyFilter,
        SongSort sort, SongGroup group, bool favoritesOnly = false,
        HashSet<string>? favorites = null, HashSet<string>? allowedCharts = null,
        double starMinimum = 0, double starMaximum = 20,
        Settings.DifficultyFilterMetric starMetric = Settings.DifficultyFilterMetric.Sunny)
    {
        if (_disposed) return;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _version++;

        // 快照：后台线程不碰可能被主线程改动的集合
        var snapshot = new List<SongSet>(songs);
        var favoritesSnapshot = favorites == null
            ? null
            : new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
        var allowedChartsSnapshot = allowedCharts == null
            ? null
            : new HashSet<string>(allowedCharts, StringComparer.OrdinalIgnoreCase);

        _pending = Task.Run(() => Compute(snapshot, query, keyFilter, sort, group,
            favoritesOnly, favoritesSnapshot, allowedChartsSnapshot,
            starMinimum, starMaximum, starMetric, token), token);
    }

    /// <summary>在主线程每帧调用；有结果就触发 Completed。</summary>
    public void Poll()
    {
        if (_disposed || _pending == null || !_pending.IsCompleted) return;

        var task = _pending;
        _pending = null;

        if (task.IsCanceled || task.IsFaulted) return;
        var view = task.Result;
        if (view == null) return;

        Completed?.Invoke(view);
    }

    /// <summary>
    /// 同步计算一次筛选结果（启动预热默认视图用）。
    /// 不进线程池、不取消；大曲库下只应在后台线程调用。
    /// </summary>
    public static LibraryView ComputeView(List<SongSet> songs, string query, int keyFilter,
        SongSort sort, SongGroup group, bool favoritesOnly = false,
        HashSet<string>? favorites = null, HashSet<string>? allowedCharts = null,
        double starMinimum = 0, double starMaximum = 20,
        Settings.DifficultyFilterMetric starMetric = Settings.DifficultyFilterMetric.Sunny)
        => Compute(songs, query, keyFilter, sort, group, favoritesOnly, favorites, allowedCharts,
            starMinimum, starMaximum, starMetric, CancellationToken.None) ?? new LibraryView();

    private static LibraryView? Compute(List<SongSet> songs, string query, int keyFilter,
        SongSort sort, SongGroup group, bool favoritesOnly, HashSet<string>? favorites,
        HashSet<string>? allowedCharts, double starMinimum, double starMaximum,
        Settings.DifficultyFilterMetric starMetric, CancellationToken token)
    {
        var view = new LibraryView();
        string q = query.Trim();
        if (!double.IsFinite(starMinimum)) starMinimum = 0;
        if (!double.IsFinite(starMaximum)) starMaximum = 20;
        starMinimum = Math.Clamp(starMinimum, 0, 19.9);
        starMaximum = Math.Clamp(starMaximum, starMinimum + MinimumStarGap, 20);
        bool starFilterActive = starMinimum > 0 || starMaximum < 20;

        // ---- 筛选 ----
        var filtered = new List<SongSet>();

        for (int i = 0; i < songs.Count; i++)
        {
            if ((i & 63) == 0 && token.IsCancellationRequested) return null;

            var song = songs[i];

            // 收藏仍按整首歌曲是否有命中难度判断。
            if (favoritesOnly)
            {
                bool favoriteMatch = false;
                foreach (var chart in song.Charts)
                {
                    if (token.IsCancellationRequested) return null;
                    if (favorites?.Contains(chart.ChartPath) != true) continue;
                    favoriteMatch = true;
                    break;
                }
                if (!favoriteMatch) continue;
            }

            // 歌单筛选仍按整首歌曲是否有命中难度判断。
            if (allowedCharts != null)
            {
                bool allowedChartMatch = false;
                foreach (var chart in song.Charts)
                {
                    if (token.IsCancellationRequested) return null;
                    if (!allowedCharts.Contains(chart.ChartPath)) continue;
                    allowedChartMatch = true;
                    break;
                }
                if (!allowedChartMatch) continue;
            }

            // 键数筛选仍按整首歌曲是否有命中难度判断。
            if (keyFilter > 0 && !song.Charts.Any(chart => chart.KeyCount == keyFilter)) continue;

            // 新增难度区间用于筛选谱面和统计匹配难度数。
            int matchingCharts = 0;
            foreach (var chart in song.Charts)
            {
                if (token.IsCancellationRequested) return null;
                if (keyFilter > 0 && chart.KeyCount != keyFilter) continue;

                bool matchesStar = true;
                if (starFilterActive)
                {
                    var cachedStar = ChartDifficulty.TryPeek(chart, StarFilterMods);
                    if (cachedStar == null)
                    {
                        matchesStar = true;
                    }
                    else if (starMetric == Settings.DifficultyFilterMetric.Sunny)
                    {
                        matchesStar = !cachedStar.SunnyApplicable
                            || !cachedStar.HasSunny
                            || MatchesStarRange(cachedStar.Sunny, starMinimum, starMaximum);
                    }
                    else
                    {
                        matchesStar = MatchesStarRange(cachedStar.Osu, starMinimum, starMaximum);
                    }
                }
                if (matchesStar) matchingCharts++;
            }
            if (matchingCharts == 0) continue;

            if (q.Length > 0 && !Matches(song, q)) continue;

            filtered.Add(song);
            view.TotalCharts += matchingCharts;
        }

        if (token.IsCancellationRequested) return null;

        // ---- 排序 ----
        filtered.Sort(Comparator(sort));

        if (token.IsCancellationRequested) return null;

        view.AllSongs.AddRange(filtered);

        // ---- 统计 ----
        view.TotalSongs = filtered.Count;

        // ---- 分组 ----
        if (group == SongGroup.None)
        {
            view.Groups.Add(("", filtered));
            return view;
        }

        var order = new List<string>();
        var map = new Dictionary<string, List<SongSet>>(StringComparer.OrdinalIgnoreCase);

        foreach (var song in filtered)
        {
            string header = GroupHeaderFor(song, group, keyFilter);

            if (!map.TryGetValue(header, out var list))
            {
                map[header] = list = new List<SongSet>();
                order.Add(header);
            }
            list.Add(song);
        }

        if (group == SongGroup.KeyMode)
            order.Sort((a, b) => ParseKeyMode(a).CompareTo(ParseKeyMode(b)));
        else if (group is SongGroup.Initial or SongGroup.ArtistInitial)
            order.Sort((a, b) =>
            {
                if (a == "#") return 1;
                if (b == "#") return -1;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
        else
            order.Sort(StringComparer.OrdinalIgnoreCase);

        foreach (var header in order)
            view.Groups.Add((header, map[header]));

        return view;
    }

    private static bool MatchesStarRange(double stars, double minimum, double maximum)
        => stars >= minimum && (maximum >= 20 || stars <= maximum);

    private static Comparison<SongSet> Comparator(SongSort sort) => sort switch
    {
        SongSort.Title => (a, b) => string.Compare(a.GroupTitle, b.GroupTitle, StringComparison.OrdinalIgnoreCase),
        SongSort.Artist => (a, b) =>
        {
            int r = string.Compare(a.GroupArtist, b.GroupArtist, StringComparison.OrdinalIgnoreCase);
            return r != 0 ? r : string.Compare(a.GroupTitle, b.GroupTitle, StringComparison.OrdinalIgnoreCase);
        },
        SongSort.RecentlyPlayed => (a, b) => b.LastPlayedUtc.CompareTo(a.LastPlayedUtc),
        SongSort.RecentlyAdded => (a, b) => b.AddedUtc.CompareTo(a.AddedUtc),
        SongSort.KeyMode => (a, b) =>
        {
            int ka = a.Charts.Count > 0 ? a.Charts[0].KeyCount : 0;
            int kb = b.Charts.Count > 0 ? b.Charts[0].KeyCount : 0;
            int r = ka.CompareTo(kb);
            return r != 0 ? r : string.Compare(a.GroupTitle, b.GroupTitle, StringComparison.OrdinalIgnoreCase);
        },
        SongSort.Duration => (a, b) =>
        {
            double da = a.Charts.Count > 0 ? a.Charts[0].AudioLength : 0;
            double db = b.Charts.Count > 0 ? b.Charts[0].AudioLength : 0;
            return db.CompareTo(da);
        },
        SongSort.Rating => (a, b) => SongMaxLevel(b).CompareTo(SongMaxLevel(a)),
        SongSort.Level => (a, b) => SongMaxLevel(a).CompareTo(SongMaxLevel(b)),
        _ => (a, b) => string.Compare(a.GroupTitle, b.GroupTitle, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>一首歌里最难难度的 osu 星级（无缓存返回 0）。</summary>
    private static double SongMaxLevel(SongSet song)
    {
        double max = 0;
        foreach (var c in song.Charts)
        {
            var cached = ChartDifficulty.TryPeek(c, ChartDifficulty.SortMods);
            if (cached != null) max = Math.Max(max, cached.Osu);
        }
        return max;
    }

    /// <summary>某首歌在当前分组方式下所属的标题；供选歌界面自动收纳其它分组使用。</summary>
    public static string GroupHeaderFor(SongSet song, SongGroup group, int keyFilter)
        => group switch
        {
            SongGroup.Folder => FolderHeader(song),
            SongGroup.Initial => song.TitleInitial,
            SongGroup.ArtistInitial => song.ArtistInitial,
            SongGroup.KeyMode => KeyModeHeader(song, keyFilter),
            _ => "",
        };

    private static int ParseKeyMode(string header)
    {
        int i = header.IndexOf('K');
        return i > 0 && int.TryParse(header[..i], out int k) ? k : 0;
    }

    private static string FolderHeader(SongSet song)
    {
        string root = song.SourceRoot;
        if (string.IsNullOrEmpty(root)) return "?";
        return root;
    }

    private static string KeyModeHeader(SongSet song, int keyFilter)
    {
        if (keyFilter > 0) return $"{keyFilter}K";
        int k = song.Charts.Count > 0 ? song.Charts[0].KeyCount : 0;
        return $"{k}K";
    }

    private static bool Matches(SongSet song, string query)
    {
        if (song.GroupTitle.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (song.GroupArtist.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (song.FolderName.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var c in song.Charts)
        {
            if (c.Version.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    public void Dispose()
    {
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
