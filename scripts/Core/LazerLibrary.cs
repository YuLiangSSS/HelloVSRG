using Godot;

using Realms;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// lazer 虚拟曲库缓存：realm + files 哈希库读取一次后，把元数据和文件引用缓存在内存/磁盘。
///
/// 这里缓存的是 SongSet 元数据（曲名、难度、哈希文件路径），不是歌曲音频本体；
/// 播放时仍然直接从 lazer 的 files 哈希文件读取，不额外占用一份歌曲存储。
/// 磁盘缓存放在游戏目录 Cache/Lazer，只用于重启后免于再次解析大 realm；
/// 重新导入同一个 realm 会覆盖缓存。
/// </summary>
public static class LazerLibrary
{
    private static readonly object Gate = new();
    // Version 3 invalidates catalogs that may have been written from partial Realm reads.
    private const int CatalogGroupingVersion = 3;
    private static readonly Dictionary<string, CatalogEntry> Memory = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, object> PathLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task> RescanTasks = new(StringComparer.OrdinalIgnoreCase);
    private static Task? _warmupTask;
    private static string _warmupKey = "";
    private static int _version;

    private sealed class CatalogEntry
    {
        public string Signature = "";
        public string ContentStamp = "";
        public int GroupingVersion = CatalogGroupingVersion;
        public List<SongSet> Sets = new();
    }

    /// <summary>曲库版本号：预热/重新导入后递增，选歌页据此刷新列表。</summary>
    public static int Version
    {
        get { lock (Gate) return _version; }
    }

    /// <summary>只在内存中取已预热结果；没有预热时不阻塞主线程。</summary>
    public static IReadOnlyList<SongSet> TryGetSongs(string realmPath)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return Array.Empty<SongSet>();

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return Array.Empty<SongSet>(); }

        string signature = ComputeSignature(full);

        lock (Gate)
        {
            if (Memory.TryGetValue(full, out var cached))
            {
                if (cached.Signature == signature) return CloneSets(cached.Sets);
                if (RescanTasks.TryGetValue(full, out var rescan) && !rescan.IsCompleted)
                    return CloneSets(cached.Sets);
                Memory.Remove(full);
                _version++;
            }
        }
        return Array.Empty<SongSet>();
    }

    /// <summary>已缓存谱面的 MD5 → ChartPath，用于快速重读 Realm 收藏夹。</summary>
    public static Dictionary<string, string> GetMd5ToChartPath(string realmPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in TryGetSongs(realmPath))
        {
            foreach (var chart in song.Charts)
            {
                if (!string.IsNullOrWhiteSpace(chart.MD5Hash))
                {
                    map[chart.MD5Hash] = chart.ChartPath;
                    continue;
                }

                // 旧缓存没有 MD5 时按文件补算，保证收藏夹重新导入仍能匹配。
                try
                {
                    using var stream = File.OpenRead(chart.ChartPath);
                    string md5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream))
                        .ToLowerInvariant();
                    map[md5] = chart.ChartPath;
                }
                catch { }
            }
        }
        return map;
    }

    /// <summary>取某个 realm 的虚拟歌曲集；没有缓存时读取一次。只应在后台线程调用。</summary>
    public static IReadOnlyList<SongSet> GetSongs(string realmPath)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return Array.Empty<SongSet>();

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return Array.Empty<SongSet>(); }

        // 同一个 realm 只允许一个线程解析，避免两个 Realm 实例同时打开大数据库
        object pathLock;
        lock (PathLocks)
        {
            if (!PathLocks.TryGetValue(full, out var existing))
            {
                existing = new object();
                PathLocks[full] = existing;
            }
            pathLock = existing;
        }

        lock (pathLock)
        {
            string signature = ComputeSignature(full);

            CatalogEntry? cached;
            lock (Gate) Memory.TryGetValue(full, out cached);

            if (cached != null)
            {
                if (cached.Signature == signature) return CloneSets(cached.Sets);
                // 后台重扫还没结束时继续用旧目录，不要让选歌界面空等。
                if (IsRescanRunning(full)) return CloneSets(cached.Sets);
            }

            // 游玩期间不解析大 realm / 62MB 级 catalog：后台解析会持续分配并触发进程级 GC，
            // 在节奏游戏里表现为音符合集处的顿挫。离开游玩后自动继续。
            while (ChartDifficulty.BackgroundLowPriority)
                System.Threading.Thread.Sleep(50);

            MigrateLegacyCatalog(full);
            var fromDisk = cached ?? LoadCatalog(full);
            if (fromDisk != null && (fromDisk.Signature == signature || IsCatalogStillValid(full, fromDisk, signature)))
            {
                // lazer 运行过之后只是文件元数据变了、曲库目录没变：刷新签名，下次直接命中。
                if (fromDisk.Signature != signature)
                {
                    fromDisk.Signature = signature;
                    SaveCatalog(full, fromDisk);
                }

                lock (Gate)
                {
                    Memory[full] = fromDisk;
                    _version++;
                }
                ChartLibrary.InvalidateCache();
                return CloneSets(fromDisk.Sets);
            }

            if (fromDisk != null)
            {
                // 内容真的变了（下载/删除了谱面）：旧目录先照常显示，后台慢慢重扫，
                // 扫完 Store 会替换缓存并让选歌页刷新。
                lock (Gate)
                {
                    Memory[full] = fromDisk;
                    _version++;
                }
                StartBackgroundRescan(full, fromDisk.Sets);
                return CloneSets(fromDisk.Sets);
            }

            // 没有磁盘缓存：读取 realm。调用方（预热任务/导入任务）保证不在 UI 主线程。
            // 即使有个别谱面损坏，也把成功解析出的歌放进内存；只要读到了歌曲就写入磁盘缓存，
            // 避免下一次启动又为同一个大 realm 花几十分钟，用户可手动「重新导入歌曲」刷新。
            var summary = LazerImporter.Read(full, false, null);
            Store(full, summary.Sets, persist: summary.Sets.Count > 0);
            return CloneSets(summary.Sets);
        }
    }

    /// <summary>预热所有已注册的 lazer 文件夹；多个入口共享同一个后台任务。</summary>
    public static Task WarmupRegisteredAsync()
    {
        var paths = SongFolders.All
            .Where(f => f.Type == SongFolderType.Lazer && f.Enabled && File.Exists(f.Path))
            .Select(f => Path.GetFullPath(f.Path))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (paths.Length == 0) return Task.CompletedTask;

        string key = string.Join("|", paths.Select(path => $"{path}:{ComputeSignature(path)}"));
        lock (Gate)
        {
            if (_warmupKey == key)
            {
                if (_warmupTask is { IsCompleted: false }) return _warmupTask;
                if (_warmupTask is { IsCompleted: true }) return Task.CompletedTask;
            }
        }

        var task = Task.Run(() =>
        {
            try { System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal; }
            catch { /* 某些平台不支持 */ }

            foreach (string path in paths)
            {
                try { GetSongs(path); }
                catch (Exception e) { GD.PushWarning($"lazer 曲库预热失败 {path}: {e.Message}"); }
            }
        });

        lock (Gate)
        {
            _warmupTask = task;
            _warmupKey = key;
        }
        return task;
    }

    private static bool IsRescanRunning(string realmPath)
    {
        lock (Gate) return RescanTasks.TryGetValue(realmPath, out var task) && !task.IsCompleted;
    }

    /// <summary>
    /// 内容真的变了（lazer 下载/删除了谱面）时：旧目录继续显示，后台慢慢重扫。
    /// 完成后 Store 会替换内存/磁盘缓存并递增 Version，选歌页自动刷新。
    /// </summary>
    private static void StartBackgroundRescan(string realmPath, IReadOnlyList<SongSet> oldSets)
    {
        lock (Gate)
        {
            if (RescanTasks.TryGetValue(realmPath, out var running) && !running.IsCompleted) return;
            RescanTasks[realmPath] = Task.Run(() => RunBackgroundRescan(realmPath, oldSets));
        }
    }

    private sealed class RescanNotice
    {
        public int Id;
    }

    private static void RunBackgroundRescan(string realmPath, IReadOnlyList<SongSet> oldSets)
    {
        string name = Path.GetFileName(realmPath);
        var notice = new RescanNotice();

        Callable.From(() =>
        {
            var game = HelloVSRG.Game.Instance;
            if (game == null) return;
            notice.Id = game.BeginProgress(Loc.T("notify.lazerRescanStart", name), "info");
        }).CallDeferred();

        try
        {
            try { System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.BelowNormal; }
            catch { /* 某些平台不支持 */ }

            while (ChartDifficulty.BackgroundLowPriority)
                System.Threading.Thread.Sleep(50);

            long lastUiUpdate = 0;
            var summary = LazerImporter.Read(realmPath, false, (ratio, detail) =>
            {
                long now = System.Environment.TickCount64;
                if (ratio < 0f || ratio >= 1f || now - lastUiUpdate >= 100)
                {
                    lastUiUpdate = now;
                    HelloVSRG.Game.Instance?.UpdateProgress(notice.Id, ratio, detail);
                }
            });

            int newSongs = summary.Sets.Count;
            int newCharts = CountCharts(summary.Sets);
            if (summary.Sets.Count > 0) Store(realmPath, summary.Sets, persist: true);

            var delta = DiffSongSets(oldSets, summary.Sets);
            string message = summary.Sets.Count > 0
                ? Loc.T("notify.lazerRescanDone", delta.AddedSongs, delta.AddedCharts,
                    delta.RemovedSongs, delta.RemovedCharts, newSongs, newCharts)
                : Loc.T("notify.lazerRescanFailed", summary.Errors.Count > 0
                    ? summary.Errors[0] : "no songs");
            string kind = summary.Sets.Count > 0 ? "success" : "error";

            Callable.From(() =>
            {
                var game = HelloVSRG.Game.Instance;
                if (game == null) return;

                if (notice.Id > 0)
                {
                    game.FinishProgress(notice.Id, message, kind, 8.0);
                    if (delta.Added.Count > 0) game.AttachNotificationChildren(notice.Id, BuildJumpChildren(delta.Added));
                    if (delta.Added.Count > 0)
                        game.AttachNotificationAction(notice.Id, Loc.T("notify.jump"),
                            () => game.JumpToSongFolder(delta.Added[0].FolderPath));
                }
                else
                {
                    game.Notify(message, kind, 8.0);
                }

                // 已 Store → LazerLibrary.Version 已变，选歌页的 _Process 会据此重载。
                // 这里先让进程级快照失效，保证不在选歌页时下一次进入也能拿到新曲库。
                if (summary.Sets.Count > 0) SongLibraryCache.Invalidate();
            }).CallDeferred();
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer 曲库后台重扫失败 {realmPath}: {e.Message}");
            Callable.From(() =>
            {
                var game = HelloVSRG.Game.Instance;
                if (game == null) return;
                string message = Loc.T("notify.lazerRescanFailed", e.Message);
                if (notice.Id > 0) game.FinishProgress(notice.Id, message, "error", 8.0);
                else game.Notify(message, "error", 8.0);
            }).CallDeferred();
        }
    }

    private static List<HelloVSRG.UI.NotificationChild> BuildJumpChildren(IReadOnlyList<SongSet> songs)
    {
        var children = new List<HelloVSRG.UI.NotificationChild>(songs.Count);
        foreach (var song in songs)
        {
            string path = song.FolderPath;
            children.Add(new HelloVSRG.UI.NotificationChild
            {
                Text = Loc.T("notify.importChild", song.DisplayName, song.Charts.Count),
                ActionLabel = Loc.T("notify.jump"),
                Action = () => HelloVSRG.Game.Instance?.JumpToSongFolder(path),
            });
        }
        return children;
    }

    private static int CountCharts(IReadOnlyList<SongSet> sets)
    {
        int n = 0;
        foreach (var s in sets) n += s.Charts.Count;
        return n;
    }

    private static (List<SongSet> Added, int AddedSongs, int AddedCharts,
        int RemovedSongs, int RemovedCharts) DiffSongSets(
        IReadOnlyList<SongSet> oldSets, IReadOnlyList<SongSet> newSets)
    {
        var oldByPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in oldSets) oldByPath.Add(s.FolderPath);
        var newByPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in newSets) newByPath.Add(s.FolderPath);

        var added = new List<SongSet>();
        int addedCharts = 0;
        foreach (var s in newSets)
        {
            if (oldByPath.Contains(s.FolderPath)) continue;
            added.Add(s);
            addedCharts += s.Charts.Count;
        }

        int removedSongs = 0, removedCharts = 0;
        foreach (var s in oldSets)
        {
            if (newByPath.Contains(s.FolderPath)) continue;
            removedSongs++;
            removedCharts += s.Charts.Count;
        }

        return (added, added.Count, addedCharts, removedSongs, removedCharts);
    }

    /// <summary>
    /// 把解析结果放进内存缓存；persist 为 true 时同时写磁盘目录。
    /// 部分失败（仍有可用歌曲）时只进内存，避免缺歌状态被持久化。
    /// </summary>
    public static void Store(string realmPath, List<SongSet> sets, bool persist = true)
    {
        if (string.IsNullOrWhiteSpace(realmPath)) return;

        string full;
        try { full = Path.GetFullPath(realmPath); }
        catch { return; }

        var entry = new CatalogEntry
        {
            Signature = ComputeSignature(full),
            ContentStamp = sets.Count > 0 ? ComputeRealmContentStamp(full) : "",
            Sets = CloneSets(sets),
        };

        lock (Gate)
        {
            Memory[full] = entry;
            _version++;
        }
        if (persist) SaveCatalog(full, entry);
        ChartLibrary.InvalidateCache();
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

            string hash = LazerRealmWriter.Sha256(Encoding.UTF8.GetBytes(full));
            string legacy = Path.Combine(ProjectSettings.GlobalizePath("user://lazer_catalog"), hash + ".json");
            if (File.Exists(legacy)) File.Delete(legacy);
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
                DisplayTitleOverride = s.DisplayTitleOverride,
                DisplayArtistOverride = s.DisplayArtistOverride,
                BackgroundPath = s.BackgroundPath,
                Charts = new List<ChartInfo>(s.Charts),
                LastPlayedUtc = s.LastPlayedUtc,
                AddedUtc = s.AddedUtc,
                SourceRoot = s.SourceRoot,
                SourceFolderPath = s.SourceFolderPath,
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

    /// <summary>
    /// 判断磁盘目录还能不能用。除了原始文件签名，还允许用「Realm 内容指纹」兜底：
    /// lazer 每次启动都会写 realm（RealmFileStore 清理、在线数据更新、星数补算……），
    /// 文件 LastWriteTime 每次都会变，但真正决定曲库的谱包/谱面集合没有变。
    /// 只看 mtime 会让 64MB 的目录缓存作废，重新逐张解析 2.5 万个 set / 9 万个 beatmap（需要几分钟）。
    /// </summary>
    private static bool IsCatalogStillValid(string realmPath, CatalogEntry entry, string signature)
    {
        if (entry.Signature == signature) return true;
        if (string.IsNullOrEmpty(entry.ContentStamp)) return false;

        string current = ComputeRealmContentStamp(realmPath);
        return current.Length > 0 && string.Equals(current, entry.ContentStamp, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 当前 Realm 的曲库内容指纹：只取 BeatmapSet.Hash 和 Beatmap.Hash 的集合（整份集合排序后 SHA-256）。
    /// 不读 .osu 文件，只扫 Realm 的字符串列（约 1 秒，远小于整库解析的几分钟）；用来判断 lazer 的写入有没有改到曲库目录。
    /// 新增/删除谱包或谱面都会变，纯内部写入（星数、在线状态、文件清理）不会变。
    /// </summary>
    private static string ComputeRealmContentStamp(string realmPath)
    {
        try
        {
            using var realm = Realm.GetInstance(new RealmConfiguration(realmPath)
            {
                IsReadOnly = true,
                IsDynamic = true,
            });

            var tokens = new List<string>();
            foreach (var set in realm.DynamicApi.All("BeatmapSet"))
            {
                string setHash = DynamicStr(set, "Hash");
                if (setHash.Length > 0) tokens.Add("S|" + setHash);

                foreach (var map in set.DynamicApi.GetList<IRealmObjectBase>("Beatmaps"))
                {
                    string mapHash = DynamicStr(map, "Hash");
                    if (mapHash.Length > 0) tokens.Add("B|" + mapHash);
                }
            }

            tokens.Sort(StringComparer.Ordinal);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (string token in tokens)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(token));
                hash.AppendData(new byte[] { 10 });
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch
        {
            return "";
        }
    }

    private static string DynamicStr(IRealmObjectBase obj, string prop)
    {
        try { return obj.DynamicApi.Get<string>(prop) ?? ""; }
        catch { return ""; }
    }

    private static string CatalogFile(string realmPath)
    {
        string hash = LazerRealmWriter.Sha256(Encoding.UTF8.GetBytes(realmPath));
        return Path.Combine(AppPaths.LazerCachePath, hash + ".json");
    }

    /// <summary>旧版本的 lazer 缓存曾放在 user://，首次读取时搬到游戏目录并删掉 C 盘旧文件。</summary>
    private static void MigrateLegacyCatalog(string realmPath)
    {
        try
        {
            string target = CatalogFile(realmPath);
            if (File.Exists(target)) return;

            string hash = LazerRealmWriter.Sha256(Encoding.UTF8.GetBytes(realmPath));
            string legacyDir = ProjectSettings.GlobalizePath("user://lazer_catalog");
            string legacy = Path.Combine(legacyDir, hash + ".json");
            if (!File.Exists(legacy)) return;

            Directory.CreateDirectory(AppPaths.LazerCachePath);
            File.Copy(legacy, target, true);
            try
            {
                File.Delete(legacy);
                if (!Directory.EnumerateFileSystemEntries(legacyDir).Any())
                    Directory.Delete(legacyDir);
            }
            catch { /* 删不掉也无碍，下次启动仍会用新缓存 */ }
        }
        catch (Exception e)
        {
            GD.PushWarning($"lazer 旧缓存迁移失败：{e.Message}");
        }
    }

    private static void SaveCatalog(string realmPath, CatalogEntry entry)
    {
        try
        {
            string dir = AppPaths.LazerCachePath;
            Directory.CreateDirectory(dir);

            var model = new CatalogModel
            {
                Signature = entry.Signature,
                ContentStamp = entry.ContentStamp,
                GroupingVersion = entry.GroupingVersion,
            };
            foreach (var s in entry.Sets)
            {
                var setModel = new SetModel
                {
                    FolderPath = s.FolderPath,
                    FolderName = s.FolderName,
                    Artist = s.Artist,
                    Title = s.Title,
                    DisplayTitleOverride = s.DisplayTitleOverride,
                    DisplayArtistOverride = s.DisplayArtistOverride,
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
                        MD5Hash = c.MD5Hash,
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
            // 旧缓存按音频 hash 拆过歌，分组规则升级后必须重读 realm
            if (model.GroupingVersion < CatalogGroupingVersion) return null;

            var entry = new CatalogEntry
            {
                Signature = model.Signature,
                ContentStamp = model.ContentStamp ?? "",
                GroupingVersion = model.GroupingVersion,
            };
            foreach (var s in model.Sets)
            {
                var song = new SongSet
                {
                    FolderPath = s.FolderPath,
                    FolderName = s.FolderName,
                    Artist = s.Artist,
                    Title = s.Title,
                    DisplayTitleOverride = s.DisplayTitleOverride,
                    DisplayArtistOverride = s.DisplayArtistOverride,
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
                        MD5Hash = c.MD5Hash,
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
        public string ContentStamp { get; set; } = "";
        public int GroupingVersion { get; set; }
        public List<SetModel> Sets { get; set; } = new();
    }

    private sealed class SetModel
    {
        public string FolderPath { get; set; } = "";
        public string FolderName { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Title { get; set; } = "";
        public string? DisplayTitleOverride { get; set; }
        public string? DisplayArtistOverride { get; set; }
        public string BackgroundPath { get; set; } = "";
        public DateTime LastPlayedUtc { get; set; }
        public DateTime AddedUtc { get; set; }
        public string SourceRoot { get; set; } = "";
        public List<ChartModel> Charts { get; set; } = new();
    }

    private sealed class ChartModel
    {
        public string ChartPath { get; set; } = "";
        public string MD5Hash { get; set; } = "";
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
