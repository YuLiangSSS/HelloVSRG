using Godot;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// 选歌曲库快照：启动时在后台扫描一次，之后所有界面共用同一份结果。
///
/// 之前每次进入选歌界面都会重新 ScanAsync + PreloadAsync，屏幕切来切去
/// 会重复扫盘、重复读取难度 SQLite，大曲库下表现为“加载中”卡一阵。
/// 现在：
/// - Game 启动时调用 WarmupAsync()，后台完成扫描与难度库快照加载；
/// - 选歌界面直接取 TryGetSnapshot()，第一次进入也不用等；
/// - 导入 / 删除 / 切换歌曲文件夹后调用 Invalidate()，下次进入重新扫描一次。
/// </summary>
public static class SongLibraryCache
{
    private static readonly object Gate = new();

    private static List<SongSet>? _songs;
    private static LibraryView? _defaultView;
    private static Task<List<SongSet>>? _loading;
    private static int _generation;
    private static int _version;

    /// <summary>曲库快照版本号：重新扫描 / 删除歌曲后递增，界面缓存据此失效。</summary>
    public static int Version
    {
        get { lock (Gate) return _version; }
    }

    /// <summary>曲库是否已经预热好，可以直接取快照。</summary>
    public static bool IsReady
    {
        get { lock (Gate) return _songs != null; }
    }

    /// <summary>曲库快照有更新（首次预热 / 重新扫描 / 删除）时触发，回调在主线程。</summary>
    public static event Action? Changed;

    /// <summary>
    /// 已缓存的曲库快照；未预热完返回 null。
    /// 返回的是内部列表，只读使用，不要在调用方增删。
    /// </summary>
    public static IReadOnlyList<SongSet>? TryGetSnapshot()
    {
        lock (Gate) return _songs;
    }

    /// <summary>
    /// 默认筛选视图（无搜索 / 全部键数 / 按标题 / 不分组）。
    /// 启动预热时同步算好，选歌界面首次进入可直接显示列表，不用再等后台筛选。
    /// </summary>
    public static LibraryView? TryGetDefaultView()
    {
        lock (Gate) return _defaultView;
    }

    /// <summary>取曲库：已缓存时同步完成；否则等待后台扫描。主线程调用不会扫盘。</summary>
    public static Task<List<SongSet>> GetAsync()
    {
        lock (Gate)
        {
            if (_songs != null) return Task.FromResult(_songs);
            return _loading ??= LoadAsync(_generation);
        }
    }

    /// <summary>启动时调用：后台扫描曲库并预热难度库。重复调用共享同一个任务。</summary>
    public static Task WarmupAsync()
    {
        lock (Gate)
        {
            if (_songs != null) return Task.CompletedTask;
            return _loading ??= LoadAsync(_generation);
        }
    }

    private static async Task<List<SongSet>> LoadAsync(int generation)
    {
        try
        {
            // lazer 大 realm 必须先在后台读完，否则扫描只会看到 Mapset。
            await LazerLibrary.WarmupRegisteredAsync().ConfigureAwait(false);

            // ChartLibrary.ScanAsync 内部在线程池执行，磁盘解析不会占用主线程。
            var songs = await ChartLibrary.ScanAsync().ConfigureAwait(false);

            // 默认视图只是排序 + 分组，不涉及逐谱面音符解析，放到后台一次算好。
            LibraryView? defaultView = null;
            try
            {
                defaultView = SongFilterEngine.ComputeView(songs, "", 0,
                    SongSort.Title, SongGroup.None, favoritesOnly: false, favorites: null, allowedCharts: null);
            }
            catch (Exception e)
            {
                GD.PushWarning($"选歌默认视图预热失败：{e.Message}");
            }

            // 难度 SQLite 快照只加载一次；之后的进入选歌界面直接读内存。
            // 必须等它完成再发布快照，否则首次绘制列表时会在主线程临时读 SQLite。
            await ChartDifficulty.PreloadAsync(songs).ConfigureAwait(false);

            bool published = false;
            lock (Gate)
            {
                // 预热过程中被 Invalidate（例如刚好导入完成）时丢弃这次结果。
                if (generation == _generation)
                {
                    _songs = songs;
                    _defaultView = defaultView;
                    _version++;
                    _loading = null;
                    published = true;
                }
            }

            if (published)
            {
                ChartDifficulty.MarkDataChanged();
                RaiseChanged();
            }

            return songs;
        }
        catch (Exception e)
        {
            lock (Gate)
            {
                if (generation == _generation) _loading = null;
            }
            GD.PushWarning($"选歌曲库预加载失败：{e.Message}");
            throw;
        }
    }

    /// <summary>
    /// 曲库内容变化（导入 / 删除 / 切换文件夹）后调用：
    /// 下次需要曲库时重新扫描，并丢弃旧的默认视图。
    /// </summary>
    public static void Invalidate()
    {
        lock (Gate)
        {
            _generation++;
            _songs = null;
            _defaultView = null;
            _loading = null;
            _version++;
        }
    }

    /// <summary>更新某首歌的最近游玩时间（不重扫曲库；用于“最近游玩”排序立即生效）。</summary>
    public static void MarkLastPlayed(string folderPath, DateTime timeUtc)
    {
        if (string.IsNullOrEmpty(folderPath)) return;

        bool changed = false;
        lock (Gate)
        {
            if (_songs == null) return;
            foreach (var song in _songs)
            {
                if (!string.Equals(song.FolderPath, folderPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                song.LastPlayedUtc = timeUtc;
                _defaultView = null;
                _version++;
                changed = true;
                break;
            }
        }

        if (changed) RaiseChanged();
    }

    /// <summary>后台重新扫描并刷新快照（不阻塞调用方）。</summary>
    public static Task RefreshAsync()
    {
        ChartLibrary.InvalidateCache();
        Invalidate();
        return WarmupAsync();
    }

    /// <summary>删除整首歌后同步从快照里移除，避免为了少一首歌重扫整个曲库。</summary>
    public static void RemoveSong(SongSet song)
    {
        bool removed = false;
        lock (Gate)
        {
            if (_songs != null)
            {
                removed = _songs.RemoveAll(s => ReferenceEquals(s, song) ||
                    string.Equals(s.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase)) > 0;
            }
            _defaultView = null;
            _version++;
        }
        if (removed) RaiseChanged();
    }

    /// <summary>谱面增删（歌曲本身还在）后让界面缓存失效；曲库列表无需重扫。</summary>
    public static void MarkSongsChanged()
    {
        lock (Gate)
        {
            _defaultView = null;
            _version++;
        }
    }

    private static void RaiseChanged()
    {
        if (Game.Instance == null) return;
        Callable.From(() => Changed?.Invoke()).CallDeferred();
    }
}
