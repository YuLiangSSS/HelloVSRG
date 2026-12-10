using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面库：Mapset/&lt;歌曲文件夹&gt;/{audio, .osu, 背景图}。
/// Mapset 位于可执行文件同级的 Mapset 目录（导出后也在游戏目录里），编辑器内则为项目根下的 Mapset。
/// </summary>
public static class ChartLibrary
{
    public const string MapsetDirName = "Mapset";

    /// <summary>Mapset 的绝对路径（导出后在 exe 同级，编辑器里在项目根）。</summary>
    public static string MapsetPath => Path.Combine(AppPaths.DataRoot, MapsetDirName);

    // ---- 扫描缓存 ----
    // 界面切换时多处会调用 Scan()（主菜单状态栏、选歌、统计、音乐管理器……），
    // 大曲库下每次全量扫盘并读音频时长很贵。扫描结果会一直保留到显式 InvalidateCache()
    // （导入 / 增删文件夹 / 手动刷新 / lazer 曲库更新），避免挂机一段时间后进页面又重扫。
    private static List<SongSet>? _cache;
    private static int _cacheVersion = -1;
    private static int _stateVersion;
    private static readonly object ScanGate = new();

    /// <summary>
    /// 同时只允许一个后台扫描；扫描本身不在 ScanGate 内执行，
    /// 这样 InvalidateCache / InvalidateCombinedCacheOnly 永远只改状态、不会等整库扫盘。
    /// </summary>
    private static readonly SemaphoreSlim ScanSemaphore = new(1, 1);

    /// <summary>
    /// 各谱面文件夹自己的解析结果。切换「参与曲库」勾选时只重建组合列表，
    /// 不重新扫盘 / 重读 lazer realm，这样取消再勾选可以瞬时恢复。
    /// 失效时整体换新字典，正在跑的扫描持旧字典写完即丢弃，避免跨线程清空冲突。
    /// </summary>
    private static Dictionary<string, List<SongSet>> _folderCache = new(StringComparer.OrdinalIgnoreCase);

    // ---- 外部文件夹扫描结果磁盘缓存 ----
    // 外部 osu 文件夹可能很大且位于机械盘 / 网络盘；每次启动重新解析 .osu、
    // 读音频头会花十几秒。这里按「文件夹路径 + 目录修改签名」缓存扫描结果，
    // 下次启动直接反序列化；目录内容变化时签名不匹配，自动重新扫描。
    private sealed class FolderScanCacheEntry
    {
        public int Version = 1;
        public string Signature = "";
        public List<CachedSong> Songs = new();
    }

    /// <summary>只缓存扫描得到的元数据，避免把 Notes 等懒加载内容写进缓存。</summary>
    private sealed class CachedSong
    {
        public string FolderPath = "";
        public string FolderName = "";
        public string Artist = "";
        public string Title = "";
        public string? DisplayTitleOverride;
        public string? DisplayArtistOverride;
        public string BackgroundPath = "";
        public List<CachedChart> Charts = new();
        public DateTime LastPlayedUtc;
        public DateTime AddedUtc;
        public string SourceRoot = "";
        public string SourceFolderPath = "";
    }

    private sealed class CachedChart
    {
        public string ChartPath = "";
        public string Artist = "";
        public string Title = "";
        public string Creator = "";
        public string Version = "";
        public int KeyCount;
        public double OverallDifficulty;
        public bool HasFileMetadata;
        public long FileMtimeTicks;
        public long FileSizeBytes;
        public double HpDrain;
        public bool IsOsu;
        public string MD5Hash = "";
        public string SourceFolderPath = "";
        public double PreviewTime;
        public double AudioLength;
        public string AudioPath = "";
        public string BackgroundPath = "";
    }

    private const string FolderScanCacheFile = "ScanCache.json";
    private static readonly object FolderScanCacheGate = new();
    private static Dictionary<string, FolderScanCacheEntry>? _folderScanCache;

    private static readonly JsonSerializerOptions FolderScanJsonOptions = new()
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
        WriteIndented = false,
    };

    /// <summary>进程内扫描结果缓存是否启用（关闭缓存时连内存缓存也不用）。</summary>
    private static bool ProcessCacheEnabled => Settings.SongLibraryCacheMode != Settings.LibraryCacheMode.Off;

    /// <summary>外部扫描缓存（Cache/Charts/ScanCache.json）是否启用。</summary>
    private static bool ExternalCacheEnabled => Settings.SongLibraryCacheMode == Settings.LibraryCacheMode.External;

    /// <summary>清掉扫描缓存，下次 Scan() 重新扫盘。导入 / 增删文件夹 / 手动刷新后调用。</summary>
    public static void InvalidateCache()
    {
        lock (ScanGate)
        {
            _stateVersion++;
            _cache = null;
            _folderCache = new Dictionary<string, List<SongSet>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>彻底清掉外部文件夹的磁盘扫描缓存（「重新扫描曲库」用）。</summary>
    public static void ClearFolderScanCache()
    {
        lock (FolderScanCacheGate)
        {
            _folderScanCache = new Dictionary<string, FolderScanCacheEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(AppPaths.ChartCachePath, FolderScanCacheFile);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e)
            {
                GD.PushWarning($"曲库扫描缓存清理失败：{e.Message}");
            }
        }
    }

    /// <summary>
    /// 只丢弃组合后的列表，保留各文件夹的扫描结果；文件夹勾选变化时用。
    /// 返回 false 表示还没有任何文件夹缓存，调用方应走一次完整扫描。
    /// </summary>
    public static bool InvalidateCombinedCacheOnly()
    {
        lock (ScanGate)
        {
            if (_folderCache.Count == 0) return false;
            _stateVersion++;
            _cache = null;
            return true;
        }
    }

    /// <summary>曲库因导入而变化后触发（选歌界面监听它立即重扫，不用回主页再进）。</summary>
    public static event Action? Imported;

    /// <summary>导入完成后调用：失效扫描缓存并广播变化。</summary>
    public static void NotifyImported()
    {
        InvalidateCache();
        Imported?.Invoke();
    }

    // ---------- 删除（选歌界面右键菜单用） ----------

    /// <summary>
    /// 这首歌是否可以直接删除磁盘文件。
    /// 只有「扫描得到的真实歌曲文件夹」可以删；lazer 虚拟歌（FolderPath 形如 realm::hash，
    /// 文件在 lazer 的 files 哈希库里）由 lazer 自己管理，游戏里删会弄坏它的数据库。
    /// </summary>
    public static bool IsSongDeletable(SongSet song)
    {
        if (song == null) return false;

        // lazer 虚拟路径带 "::" 分隔符，直接判掉
        if (song.FolderPath.Contains("::")) return false;

        try
        {
            string full = Path.GetFullPath(song.FolderPath);
            if (!Directory.Exists(full)) return false;

            // 防呆：不允许把扫描根目录本身（Mapset 或注册的谱面文件夹根）当歌曲删
            if (string.Equals(full, Path.GetFullPath(MapsetPath), StringComparison.OrdinalIgnoreCase))
                return false;
            foreach (var reg in SongFolders.All)
            {
                if (string.Equals(full, Path.GetFullPath(reg.Path), StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            // 至少要真的是一首歌的文件夹（有 .osu）
            return Directory.GetFiles(full, "*.osu", SearchOption.TopDirectoryOnly).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>删除整首歌：把歌曲文件夹（谱面 + 音频 + 图片）整个移除。失败返回 false 并带上原因。</summary>
    public static bool DeleteSong(SongSet song, out string error)
    {
        error = "";
        if (!IsSongDeletable(song))
        {
            error = "not a deletable song folder";
            return false;
        }

        try
        {
            Directory.Delete(Path.GetFullPath(song.FolderPath), true);
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }

        InvalidateCache();
        return true;
    }

    /// <summary>后台删除整首歌；大文件夹递归删除不占 UI 线程。</summary>
    public static Task<(bool Ok, string Error)> DeleteSongAsync(SongSet song)
        => Task.Run(() =>
        {
            bool ok = DeleteSong(song, out string error);
            return (ok, error);
        });

    /// <summary>删除一个谱面文件（.osu）。失败返回 false 并带上原因。</summary>
    public static bool DeleteChart(ChartInfo chart, out string error)
    {
        error = "";
        if (chart == null || string.IsNullOrWhiteSpace(chart.ChartPath))
        {
            error = "empty chart path";
            return false;
        }

        try
        {
            string full = Path.GetFullPath(chart.ChartPath);
            if (!File.Exists(full))
            {
                error = "chart file missing";
                return false;
            }

            File.Delete(full);
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }

        InvalidateCache();
        return true;
    }

    /// <summary>后台删除单个谱面文件。</summary>
    public static Task<(bool Ok, string Error)> DeleteChartAsync(ChartInfo chart)
        => Task.Run(() =>
        {
            bool ok = DeleteChart(chart, out string error);
            return (ok, error);
        });

    /// <summary>扫描 Mapset 下所有歌曲文件夹（带缓存，直到显式失效）。</summary>
    public static List<SongSet> Scan()
    {
        bool useProcessCache = ProcessCacheEnabled;
        if (useProcessCache)
        {
            lock (ScanGate)
            {
                if (_cache != null && _cacheVersion == _stateVersion)
                    return _cache;
            }
        }

        // 同步入口只给后台任务 / 自检使用；界面必须 await ScanAsync()。
        ScanSemaphore.Wait();
        try
        {
            // 等锁期间可能已有别的线程扫完，直接复用，避免大曲库重复扫。
            if (useProcessCache)
            {
                lock (ScanGate)
                {
                    if (_cache != null && _cacheVersion == _stateVersion)
                        return _cache;
                }
            }

            while (true)
            {
                int version;
                Dictionary<string, List<SongSet>> folderCache;
                lock (ScanGate)
                {
                    if (useProcessCache && _cache != null && _cacheVersion == _stateVersion)
                        return _cache;
                    version = _stateVersion;
                    folderCache = useProcessCache
                        ? _folderCache
                        : new Dictionary<string, List<SongSet>>(StringComparer.OrdinalIgnoreCase);
                }

                var songs = ScanCore(folderCache);

                lock (ScanGate)
                {
                    // 扫描途中被导入 / 增删文件夹 / 勾选变化打断时，这份结果不能写回缓存，
                    // 重新按最新状态扫一遍；旧结果也不会覆盖刚失效的缓存。
                    if (useProcessCache)
                    {
                        if (version != _stateVersion) continue;

                        _cache = songs;
                        _cacheVersion = version;
                        _folderCache = folderCache;
                    }
                    return songs;
                }
            }
        }
        finally
        {
            ScanSemaphore.Release();
        }
    }

    /// <summary>后台扫描；选歌等大页面用这个，避免主线程被磁盘/Realm 读取卡住。</summary>
    public static Task<List<SongSet>> ScanAsync() => Task.Run(Scan);

    private static List<SongSet> ScanCore(Dictionary<string, List<SongSet>> folderCache)
    {
        var songs = new List<SongSet>();
        string root = MapsetPath;
        Directory.CreateDirectory(root);

        // 默认谱面目录也要尊重勾选：取消勾选后暂时从曲库组合里移除
        if (SongFolders.MapsetEnabled)
            songs.AddRange(GetOrScanMapset(root, folderCache));

        // 外部注册的谱面文件夹（beatoraja/Rizu 风格的歌曲文件夹系统）
        foreach (var reg in SongFolders.All)
        {
            if (!reg.Enabled) continue;
            songs.AddRange(GetOrScanFolder(reg, folderCache));
        }

        DisambiguateNames(songs);

        songs.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return songs;
    }

    /// <summary>扫描默认 Mapset 目录（缓存到 FolderCache，切换勾选时直接复用）。</summary>
    private static List<SongSet> GetOrScanMapset(string root,
        Dictionary<string, List<SongSet>> folderCache)
    {
        const string cacheKey = "<mapset>";
        if (folderCache.TryGetValue(cacheKey, out var cached)) return cached;

        string signature = ExternalCacheEnabled ? FolderSignature(root) : "";
        if (signature.Length > 0 && TryGetFolderScanCache(cacheKey, signature, out var cachedSongs))
        {
            folderCache[cacheKey] = cachedSongs;
            return cachedSongs;
        }

        var songs = new List<SongSet>();
        foreach (var folder in Directory.GetDirectories(root))
        {
            // 导入事务的暂存目录不是歌曲；异常退出残留时也不能进入曲库。
            if (Path.GetFileName(folder).StartsWith(".import-", StringComparison.OrdinalIgnoreCase))
                continue;

            var song = LoadSong(folder);
            if (song != null && song.Charts.Count > 0)
            {
                song.SourceRoot = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                TagSource(song, root);
                songs.Add(song);
            }
        }

        folderCache[cacheKey] = songs;
        if (signature.Length > 0) SaveFolderScanCache(cacheKey, signature, songs);
        return songs;
    }

    /// <summary>扫描一个外部文件夹（缓存到 FolderCache；仅勾选变化时不会重新扫描）。</summary>
    private static List<SongSet> GetOrScanFolder(SongFolder reg,
        Dictionary<string, List<SongSet>> folderCache)
    {
        string cacheKey = reg.Type == SongFolderType.Lazer
            ? "lazer:" + reg.Path
            : $"{(int)reg.Type}:{reg.Path}";
        if (folderCache.TryGetValue(cacheKey, out var cached)) return cached;

        var songs = new List<SongSet>();

        // lazer 不是普通目录：直接读 realm + files 哈希库，SongSet 里只存文件引用
        if (reg.Type == SongFolderType.Lazer)
        {
            if (File.Exists(reg.Path))
            {
                // 只读已预热的内存缓存；首次 1GB+ realm 的读取放到后台预热，避免卡主线程
                var cachedSongs = LazerLibrary.TryGetSongs(reg.Path);
                if (cachedSongs.Count == 0)
                {
                    // 尚未预热（不是这个文件夹真的为空）时不要把空结果缓存下来，
                    // 等后台 Warmup 完成后再扫一次。
                    return songs;
                }

                foreach (var virtualSong in cachedSongs)
                {
                    virtualSong.SourceRoot = SourceDisplayName(reg);
                    TagSource(virtualSong, reg.Path);
                    songs.Add(virtualSong);
                }
            }
        }
        else if (SongFolders.IsSupported(reg.Type) && Directory.Exists(reg.Path))
        {
            string signature = ExternalCacheEnabled ? FolderSignature(reg.Path) : "";
            if (signature.Length > 0 && TryGetFolderScanCache(cacheKey, signature, out var cachedSongs))
            {
                folderCache[cacheKey] = cachedSongs;
                return cachedSongs;
            }

            ScanExternal(songs, reg.Path, reg.Type, SourceDisplayName(reg), reg.Path);
            if (signature.Length > 0) SaveFolderScanCache(cacheKey, signature, songs);
        }

        folderCache[cacheKey] = songs;
        return songs;
    }

    /// <summary>目录内容签名：根目录及一级子目录的修改时间 + 子目录数量。</summary>
    private static string FolderSignature(string root)
    {
        try
        {
            var info = new DirectoryInfo(root);
            if (!info.Exists) return "missing";

            decimal childTicks = 0;
            int childCount = 0;
            foreach (var child in info.EnumerateDirectories())
            {
                childCount++;
                childTicks += child.LastWriteTimeUtc.Ticks;
            }

            // .osu 文件被编辑时目录时间不一定变化，再把谱面文件签名算进去。
            decimal chartTicks = 0;
            int chartCount = 0;
            long chartBytes = 0;
            foreach (var chartFile in info.EnumerateFiles("*.osu", SearchOption.AllDirectories))
            {
                chartCount++;
                chartTicks += chartFile.LastWriteTimeUtc.Ticks;
                chartBytes += chartFile.Length;
            }

            return $"{info.LastWriteTimeUtc.Ticks}:{childCount}:{childTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                 + $":{chartCount}:{chartTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)}:{chartBytes}";
        }
        catch
        {
            return "error";
        }
    }

    /// <summary>尝试读取外部文件夹的磁盘扫描缓存。</summary>
    private static bool TryGetFolderScanCache(string cacheKey, string signature, out List<SongSet> songs)
    {
        songs = new List<SongSet>();
        if (!ExternalCacheEnabled) return false;
        lock (FolderScanCacheGate)
        {
            var cache = LoadFolderScanCacheLocked();
            if (!cache.TryGetValue(cacheKey, out var entry)) return false;
            if (entry.Version != 1) return false;
            if (!string.Equals(entry.Signature, signature, StringComparison.Ordinal)) return false;
            songs = entry.Songs.Select(ToSongSet).ToList();
        }

        // 最近游玩时间可能已更新；缓存只保存扫描元数据，排序用的时间从 LibraryMeta 补最新值。
        foreach (var song in songs)
            song.LastPlayedUtc = LibraryMeta.GetLastPlayed(song.FolderPath);
        return true;
    }

    /// <summary>写入外部文件夹的磁盘扫描缓存（只缓存成功的扫描结果）。</summary>
    private static void SaveFolderScanCache(string cacheKey, string signature, List<SongSet> songs)
    {
        if (!ExternalCacheEnabled || songs.Count == 0) return;

        lock (FolderScanCacheGate)
        {
            var cache = LoadFolderScanCacheLocked();
            cache[cacheKey] = new FolderScanCacheEntry
            {
                Version = 1,
                Signature = signature,
                Songs = songs.Select(ToCachedSong).ToList(),
            };

            try
            {
                Directory.CreateDirectory(AppPaths.ChartCachePath);
                File.WriteAllText(Path.Combine(AppPaths.ChartCachePath, FolderScanCacheFile),
                    JsonSerializer.Serialize(cache, FolderScanJsonOptions));
            }
            catch (Exception e)
            {
                GD.PushWarning($"曲库扫描缓存写入失败：{e.Message}");
            }
        }
    }

    private static CachedSong ToCachedSong(SongSet song) => new()
    {
        FolderPath = song.FolderPath,
        FolderName = song.FolderName,
        Artist = song.Artist,
        Title = song.Title,
        DisplayTitleOverride = song.DisplayTitleOverride,
        DisplayArtistOverride = song.DisplayArtistOverride,
        BackgroundPath = song.BackgroundPath,
        Charts = song.Charts.Select(ToCachedChart).ToList(),
        LastPlayedUtc = song.LastPlayedUtc,
        AddedUtc = song.AddedUtc,
        SourceRoot = song.SourceRoot,
        SourceFolderPath = song.SourceFolderPath,
    };

    private static CachedChart ToCachedChart(ChartInfo chart) => new()
    {
        ChartPath = chart.ChartPath,
        Artist = chart.Artist,
        Title = chart.Title,
        Creator = chart.Creator,
        Version = chart.Version,
        KeyCount = chart.KeyCount,
        OverallDifficulty = chart.OverallDifficulty,
        HasFileMetadata = chart.HasFileMetadata,
        FileMtimeTicks = chart.FileMtimeTicks,
        FileSizeBytes = chart.FileSizeBytes,
        HpDrain = chart.HpDrain,
        IsOsu = chart.IsOsu,
        MD5Hash = chart.MD5Hash,
        SourceFolderPath = chart.SourceFolderPath,
        PreviewTime = chart.PreviewTime,
        AudioLength = chart.AudioLength,
        AudioPath = chart.AudioPath,
        BackgroundPath = chart.BackgroundPath,
    };

    private static SongSet ToSongSet(CachedSong cached) => new()
    {
        FolderPath = cached.FolderPath,
        FolderName = cached.FolderName,
        Artist = cached.Artist,
        Title = cached.Title,
        DisplayTitleOverride = cached.DisplayTitleOverride,
        DisplayArtistOverride = cached.DisplayArtistOverride,
        BackgroundPath = cached.BackgroundPath,
        Charts = cached.Charts.Select(ToChartInfo).ToList(),
        LastPlayedUtc = cached.LastPlayedUtc,
        AddedUtc = cached.AddedUtc,
        SourceRoot = cached.SourceRoot,
        SourceFolderPath = cached.SourceFolderPath,
    };

    private static ChartInfo ToChartInfo(CachedChart cached) => new()
    {
        ChartPath = cached.ChartPath,
        Artist = cached.Artist,
        Title = cached.Title,
        Creator = cached.Creator,
        Version = cached.Version,
        KeyCount = cached.KeyCount,
        OverallDifficulty = cached.OverallDifficulty,
        HasFileMetadata = cached.HasFileMetadata,
        FileMtimeTicks = cached.FileMtimeTicks,
        FileSizeBytes = cached.FileSizeBytes,
        HpDrain = cached.HpDrain,
        IsOsu = cached.IsOsu,
        MD5Hash = cached.MD5Hash,
        SourceFolderPath = cached.SourceFolderPath,
        PreviewTime = cached.PreviewTime,
        AudioLength = cached.AudioLength,
        AudioPath = cached.AudioPath,
        BackgroundPath = cached.BackgroundPath,
    };

    private static Dictionary<string, FolderScanCacheEntry> LoadFolderScanCacheLocked()
    {
        if (_folderScanCache != null) return _folderScanCache;
        _folderScanCache = new Dictionary<string, FolderScanCacheEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string path = Path.Combine(AppPaths.ChartCachePath, FolderScanCacheFile);
            if (!File.Exists(path)) return _folderScanCache;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, FolderScanCacheEntry>>(
                File.ReadAllText(path), FolderScanJsonOptions);
            if (loaded != null)
                _folderScanCache = new Dictionary<string, FolderScanCacheEntry>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            GD.PushWarning($"曲库扫描缓存读取失败：{e.Message}");
        }
        return _folderScanCache;
    }

    /// <summary>
    /// 扫描外部注册的文件夹。
    /// osu 类型：既支持「Songs/xxx/yyy.osu」的Songs 结构，也支持直接的子文件夹结构。
    /// </summary>
    private static void ScanExternal(List<SongSet> songs, string root, SongFolderType type, string sourceName,
        string sourceFolder)
    {
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string source = string.IsNullOrWhiteSpace(sourceName) ? root : sourceName;

        try
        {
            // 遍历 root 下的每个子目录（osu 的 Songs 目录结构）
            foreach (var folder in Directory.GetDirectories(root))
            {
                if (!seenFolders.Add(folder)) continue;
                if (Path.GetFileName(folder).StartsWith(".import-", StringComparison.OrdinalIgnoreCase)) continue;

                // 该子目录里直接有 .osu → 当一首歌
                if (Directory.GetFiles(folder, "*.osu", SearchOption.TopDirectoryOnly).Length > 0)
                {
                    var song = LoadSong(folder);
                    if (song != null && song.Charts.Count > 0)
                    {
                        // 分组用：标记来源根目录（优先用注册时给的易读名称）
                        song.SourceRoot = source;
                        TagSource(song, sourceFolder);
                        songs.Add(song);
                    }
                    continue;
                }

                // 没有直接 .osu → 再往下找一层（osu Songs 常见两层：下载器/曲集/难度目录）
                foreach (var sub in Directory.GetDirectories(folder))
                {
                    if (!seenFolders.Add(sub)) continue;
                    if (Path.GetFileName(sub).StartsWith(".import-", StringComparison.OrdinalIgnoreCase)) continue;
                    var song = LoadSong(sub);
                    if (song != null && song.Charts.Count > 0)
                    {
                        song.SourceRoot = source;
                        TagSource(song, sourceFolder);
                        songs.Add(song);
                    }
                }
            }

            // root 本身直接放 .osu 的情况
            if (Directory.GetFiles(root, "*.osu", SearchOption.TopDirectoryOnly).Length > 0)
            {
                var song = LoadSong(root);
                if (song != null && song.Charts.Count > 0)
                {
                    song.SourceRoot = source;
                    TagSource(song, sourceFolder);
                    songs.Add(song);
                }
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"扫描外部文件夹失败 {root}: {e.Message}");
        }
    }

    /// <summary>给一首歌及其所有难度打上所属歌曲文件夹根路径，供难度 SQLite 分库。</summary>
    private static void TagSource(SongSet song, string sourceFolder)
    {
        song.SourceFolderPath = sourceFolder;
        foreach (var chart in song.Charts)
            chart.SourceFolderPath = sourceFolder;
    }

    private static string SourceDisplayName(SongFolder folder)
    {
        if (!string.IsNullOrWhiteSpace(folder.Name)) return folder.Name;
        string leaf = Path.GetFileName(folder.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return leaf.Length > 0 ? leaf : folder.Path;
    }

    /// <summary>
    /// 合辑类 osz 里所有谱面的 Artist/Title 都写成包名，直接显示会是一串重名。
    /// 显示名撞车时改用文件夹名（导入时按真实曲名生成）。
    /// </summary>
    private static void DisambiguateNames(List<SongSet> songs)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
            counts[song.DisplayName] = counts.TryGetValue(song.DisplayName, out int c) ? c + 1 : 1;

        foreach (var song in songs)
        {
            if (counts[song.DisplayName] <= 1) continue;
            song.DisplayTitleOverride = song.FolderName;
            song.DisplayArtistOverride = "";
        }
    }

    private static SongSet? LoadSong(string folder)
    {
        var osuFiles = Directory.GetFiles(folder, "*.osu", SearchOption.TopDirectoryOnly);
        if (osuFiles.Length == 0) return null;

        var song = new SongSet
        {
            FolderPath = folder,
            FolderName = Path.GetFileName(folder),
        };

        foreach (var file in osuFiles)
        {
            var chart = OsuParser.ParseHeaderFile(file);
            if (chart == null) continue;

            chart.AudioPath = EnsureAudioLoaded(chart.AudioPath);
            song.Charts.Add(chart);

            if (song.Title.Length == 0)
            {
                song.Artist = chart.Artist;
                song.Title = chart.Title;
            }

            if (song.BackgroundPath.Length == 0 && chart.BackgroundPath.Length > 0)
                song.BackgroundPath = chart.BackgroundPath;
        }

        if (song.Charts.Count == 0) return null;

        // 合辑包（按 Title 合并、组内 Artist 不一致）时清空 Artist，
        // 避免显示成其中某一首的作者
        var artists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in song.Charts) artists.Add(c.Artist.Trim());
        artists.Remove("");
        if (artists.Count > 1) song.Artist = "";

        song.Charts.Sort((a, b) =>
        {
            int k = a.KeyCount.CompareTo(b.KeyCount);
            return k != 0 ? k : NaturalSort.Compare(a.Version, b.Version);
        });

        if (song.BackgroundPath.Length == 0)
            song.BackgroundPath = FindFirstImage(folder);

        // 元数据：最近游玩 / 导入时间 / 音频时长（来源根目录由扫描入口按注册项填入）
        song.LastPlayedUtc = LibraryMeta.GetLastPlayed(folder);
        song.AddedUtc = LibraryMeta.GetAdded(folder);

        // 音频时长：按每个难度自己的音频路径读取；合辑文件夹里的不同难度
        // 可能各用一首歌，不能只拿第一首的音频长度覆盖整包。
        var audioLengths = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var chart in song.Charts)
        {
            if (chart.AudioLength > 0 || string.IsNullOrWhiteSpace(chart.AudioPath)) continue;
            if (!audioLengths.TryGetValue(chart.AudioPath, out double len))
            {
                len = ReadAudioLength(chart.AudioPath);
                audioLengths[chart.AudioPath] = len;
            }
            chart.AudioLength = len;
        }

        return song;
    }

    /// <summary>
    /// 读音频时长（秒）。只解析文件头，不创建 Godot AudioStream：
    /// 曲库扫描在线程池执行，引擎音频对象必须留给主线程播放路径。
    /// 读不到返回 0。
    /// </summary>
    public static double ReadAudioLength(string audioPath)
    {
        if (string.IsNullOrEmpty(audioPath)) return 0;
        return AudioDurationProbe.TryGetSeconds(audioPath);
    }

    /// <summary>osu 里的音频常见为 mp3/ogg，Godot 的 LoadFromFile 能直接读；找不到就退回同目录第一个音频文件。</summary>
    private static string EnsureAudioLoaded(string audioPath)
    {
        if (audioPath.Length > 0 && File.Exists(audioPath)) return audioPath;
        return "";
    }

    private static string FindFirstImage(string folder)
    {
        string[] exts = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };
        foreach (var ext in exts)
        {
            var files = Directory.GetFiles(folder, "*" + ext, SearchOption.TopDirectoryOnly);
            if (files.Length > 0) return files[0];
        }
        foreach (var file in Directory.GetFiles(folder))
        {
            if (Array.IndexOf(exts, Path.GetExtension(file).ToLowerInvariant()) >= 0) return file;
        }
        return "";
    }

    /// <summary>
    /// 按运行时路径加载音频流（支持 mp3 / ogg / wav 原始文件）。
    /// lazer 的 files 哈希库文件名没有扩展名，因此这里同时按文件头魔数识别格式。
    /// </summary>
    public static AudioStream? LoadAudio(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        string key;
        try { key = Path.GetFullPath(path); }
        catch { key = path; }

        lock (AudioCache)
        {
            if (AudioCache.TryGetValue(key, out var cached))
            {
                if (cached == null || GodotObject.IsInstanceValid(cached)) return cached;
                AudioCache.Remove(key);
                AudioCacheOrder.Remove(key);
            }
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        AudioStream? stream = null;
        try
        {
            switch (ext)
            {
                case ".mp3":
                    stream = AudioStreamMP3.LoadFromFile(path);
                    break;
                case ".ogg":
                    stream = AudioStreamOggVorbis.LoadFromFile(path);
                    break;
                case ".wav":
                    stream = AudioStreamWav.LoadFromFile(path);
                    break;
                default:
                    // 无扩展名（lazer 哈希文件）：读魔数决定 loader；直接 LoadFromFile，避免先读整块 byte[]
                    string magic = ReadFileMagic(path, 12);
                    if (magic.StartsWith("ID3", StringComparison.Ordinal) || IsMpegAudioFrame(magic))
                        stream = AudioStreamMP3.LoadFromFile(path);
                    else if (magic.StartsWith("OggS", StringComparison.Ordinal))
                        stream = AudioStreamOggVorbis.LoadFromFile(path);
                    else if (magic.StartsWith("RIFF", StringComparison.Ordinal) && magic.Length >= 12
                             && magic.Substring(8, 4) == "WAVE")
                        stream = AudioStreamWav.LoadFromFile(path);
                    break;
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"音频加载失败 {path}: {e.Message}");
            return null;
        }

        if (stream != null) RememberAudio(key, stream);
        return stream;
    }

    private const int AudioCacheLimit = 6;
    private static readonly Dictionary<string, AudioStream?> AudioCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> AudioCacheOrder = new();

    private static void RememberAudio(string key, AudioStream stream)
    {
        lock (AudioCache)
        {
            if (AudioCache.ContainsKey(key)) return;
            AudioCache[key] = stream;
            AudioCacheOrder.Add(key);
            if (AudioCacheOrder.Count <= AudioCacheLimit) return;
            string oldest = AudioCacheOrder[0];
            AudioCacheOrder.RemoveAt(0);
            AudioCache.Remove(oldest);
        }
    }

    /// <summary>
    /// 按运行时路径加载图片纹理。lazer 的背景图同样是无扩展名哈希文件，
    /// 先按文件头选择对应解码器；普通目录里的图片仍走原路径。
    /// 纹理按完整路径缓存：选歌列表来回切换 / 反复进出游玩时不再重复解码大图，
    /// 加载失败的结果也缓存，避免坏图每次刷新都打一整套引擎错误堆栈。
    /// </summary>
    public static Texture2D? LoadTexture(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        string key;
        try { key = Path.GetFullPath(path); }
        catch { key = path; }

        lock (TextureCache)
        {
            if (TextureCache.TryGetValue(key, out var cached))
            {
                if (cached == null || GodotObject.IsInstanceValid(cached)) return cached;
                TextureCache.Remove(key);
                TextureCacheOrder.Remove(key);
            }
        }

        try
        {
            Image? image = null;
            string magic = ReadFileMagic(path, 12);
            if (magic.StartsWith("\u0089PNG", StringComparison.Ordinal))
            {
                // 显式走 PNG 解码器：扩展名写错（例如 .jpeg 实际是 PNG）也能正常加载。
                image = new Image();
                if (image.LoadPngFromBuffer(File.ReadAllBytes(path)) != Error.Ok) image = null;
            }
            else if (magic.StartsWith("\u00FF\u00D8\u00FF", StringComparison.Ordinal))
            {
                image = new Image();
                if (image.LoadJpgFromBuffer(File.ReadAllBytes(path)) != Error.Ok) image = null;
            }
            else if (magic.StartsWith("RIFF", StringComparison.Ordinal) && magic.Length >= 12
                     && magic.Substring(8, 4) == "WEBP")
            {
                image = new Image();
                if (image.LoadWebpFromBuffer(File.ReadAllBytes(path)) != Error.Ok) image = null;
            }
            else if (magic.StartsWith("BM", StringComparison.Ordinal))
            {
                image = new Image();
                if (image.LoadBmpFromBuffer(File.ReadAllBytes(path)) != Error.Ok) image = null;
            }
            else
            {
                image = Image.LoadFromFile(path);
            }

            if (image == null)
            {
                RememberTexture(key, null);
                return null;
            }

            // 背景图也可能超尺寸，超了就缩（否则纹理创建失败会连带渲染报错）
            image = ImageUtil.ClampToMaxSize(image);

            var texture = ImageTexture.CreateFromImage(image);
            RememberTexture(key, texture);
            return texture;
        }
        catch (Exception e)
        {
            RememberTexture(key, null);
            GD.PushWarning($"背景图加载失败 {path}: {e.Message}");
            return null;
        }
    }

    private const int TextureCacheLimit = 8;
    private static readonly Dictionary<string, Texture2D?> TextureCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> TextureCacheOrder = new();

    private static void RememberTexture(string key, Texture2D? texture)
    {
        lock (TextureCache)
        {
            if (TextureCache.ContainsKey(key)) return;
            TextureCache[key] = texture;
            TextureCacheOrder.Add(key);
            if (TextureCacheOrder.Count <= TextureCacheLimit) return;

            string oldest = TextureCacheOrder[0];
            TextureCacheOrder.RemoveAt(0);
            TextureCache.Remove(oldest);
        }
    }

    /// <summary>退出时释放静态缓存持有的 Godot 资源，避免引擎报 ObjectDB 泄漏。</summary>
    public static void ClearResourceCaches()
    {
        lock (TextureCache)
        {
            TextureCache.Clear();
            TextureCacheOrder.Clear();
        }
        lock (AudioCache)
        {
            AudioCache.Clear();
            AudioCacheOrder.Clear();
        }
    }

    /// <summary>读文件头若干字节，返回 Latin-1 风格的字符串（便于按 ASCII 魔数判断）。</summary>
    private static string ReadFileMagic(string path, int count)
    {
        using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[Math.Min(count, (int)Math.Min(stream.Length, count))];
        int read = stream.Read(buffer, 0, buffer.Length);
        if (read <= 0) return "";
        var chars = new char[read];
        for (int i = 0; i < read; i++) chars[i] = (char)buffer[i];
        return new string(chars);
    }

    private static bool IsMpegAudioFrame(string magic)
    {
        if (magic.Length < 2) return false;
        byte b0 = (byte)magic[0];
        byte b1 = (byte)magic[1];
        return b0 == 0xFF && (b1 & 0xE0) == 0xE0;
    }
}
