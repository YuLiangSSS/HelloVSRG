using Godot;

using Realms;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

public sealed class LazerCollection
{
    public string Name = "";
    public List<string> ChartPaths = new();
}

public sealed class LazerImportSummary
{
    public int Songs;
    public int Charts;
    public int SkippedNotMania;

    /// <summary>realm 文件绝对路径。</summary>
    public string RealmPath = "";

    /// <summary>读取出来的虚拟歌曲集。只保存文件引用，不复制 .osu / 音频 / 背景。</summary>
    public readonly List<SongSet> Sets = new();

    /// <summary>realm 中的 BeatmapCollection（收藏夹/歌单）。</summary>
    public readonly List<LazerCollection> Collections = new();

    public readonly List<string> Errors = new();

    public string ToMessage()
    {
        var sb = new StringBuilder();
        sb.Append(Loc.T("lazer.summary", Songs, Charts));
        if (SkippedNotMania > 0) sb.Append(Loc.T("lazer.summarySkipped", SkippedNotMania));
        if (Collections.Count > 0) sb.Append(Loc.T("lazer.summaryCollections", Collections.Count));
        if (Errors.Count > 0)
        {
            sb.Append(Loc.T("lazer.summaryErrors", Errors.Count));
            for (int i = 0; i < Math.Min(Errors.Count, 5); i++) sb.Append("\n  ").Append(Errors[i]);
        }
        return sb.ToString();
    }
}

/// <summary>
/// 直接读取 osu!lazer / ez2lazer 的 Realm 数据库与 files 哈希库。
///
/// lazer 的谱面文件不是普通目录结构：Realm 里的 BeatmapSet.Files 记录「原始文件名 → SHA-256」，
/// 实际内容在 files/&lt;首字符&gt;/&lt;前两字符&gt;/&lt;hash&gt;。这里把这种结构映射成内存里的 SongSet：
/// ChartPath / AudioPath / BackgroundPath 都直接指向哈希文件，播放和解析时按魔数识别格式。
/// 因此导入 lazer 数据只建立引用，不复制歌曲、音频或背景，原库增删歌曲也不会产生第二份缓存。
/// </summary>
public static class LazerImporter
{
    /// <summary>递归查找一个目录下所有 .realm 文件（跳过 .realm.lock / 管理目录）。</summary>
    public static List<string> FindRealms(string folder, int maxDepth = 4)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return results;

        void Walk(string dir, int depth)
        {
            if (depth > maxDepth) return;
            try
            {
                foreach (var file in Directory.GetFiles(dir, "*.realm"))
                {
                    if (file.EndsWith(".realm.lock", StringComparison.OrdinalIgnoreCase)) continue;
                    if (file.EndsWith(".realm.management", StringComparison.OrdinalIgnoreCase)) continue;
                    results.Add(file);
                }
            }
            catch { /* 无权限的目录直接跳过 */ }

            try
            {
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    // 跳过 realm 的管理/临时目录
                    if (name.EndsWith(".realm.management", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Equals("files", StringComparison.OrdinalIgnoreCase)) continue;
                    Walk(sub, depth + 1);
                }
            }
            catch { }
        }

        Walk(folder, 0);
        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    /// <summary>给界面显示的来源名，例如 “osu / client.realm”。</summary>
    public static string DisplayNameForRealm(string realmPath)
    {
        string full = Path.GetFullPath(realmPath);
        string dataDir = Path.GetDirectoryName(full) ?? "";
        string parent = Path.GetFileName(dataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(parent)) parent = "lazer";
        return $"{parent} / {Path.GetFileName(full)}";
    }

    /// <summary>realm 里记录的文件按 SHA-256 分层存放：files/&lt;首字符&gt;/&lt;前两字符&gt;/&lt;hash&gt;。</summary>
    public static string ResolveStoragePath(string filesDir, string hash)
    {
        if (string.IsNullOrEmpty(hash)) return "";
        string layered = Path.Combine(filesDir, hash[..1], hash[..Math.Min(2, hash.Length)], hash);
        if (File.Exists(layered)) return layered;
        // 兼容某些把文件平铺存放的版本
        string flat = Path.Combine(filesDir, hash);
        if (File.Exists(flat)) return flat;
        return layered;
    }

    private static string ResolveExisting(string filesDir, string hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return "";
        string path = ResolveStoragePath(filesDir, hash);
        return File.Exists(path) ? path : "";
    }

    public static Task<LazerImportSummary> ReadAsync(string realmPath, bool readCollections = false,
        Action<float, string>? onProgress = null)
        => Task.Run(() => Read(realmPath, readCollections, onProgress));

    /// <summary>只读取 Realm 的 BeatmapCollection，不重新解析谱面（收藏夹重导入按钮用）。</summary>
    public static Task<LazerImportSummary> ReadCollectionsAsync(string realmPath,
        IReadOnlyDictionary<string, string> md5ToChart, Action<float, string>? onProgress = null)
        => Task.Run(() =>
        {
            var summary = new LazerImportSummary { RealmPath = Path.GetFullPath(realmPath) };
            onProgress?.Invoke(-1f, Loc.T("import.reading", Path.GetFileName(realmPath)));
            try
            {
                using var realm = Realm.GetInstance(new RealmConfiguration(summary.RealmPath)
                {
                    IsReadOnly = true,
                    IsDynamic = true,
                });
                ReadCollections(realm, md5ToChart, summary);
                onProgress?.Invoke(1f, "");
            }
            catch (Exception e)
            {
                summary.Errors.Add(e.Message);
            }
            return summary;
        });

    private sealed class ChartEntry
    {
        public ChartInfo Info = new();
        public string OsuHash = "";
        public string OsuPath = "";
        public string AudioName = "";
        public string AudioHash = "";
        public string BackgroundName = "";
        public string BackgroundHash = "";
        public double LengthMs;
    }

    private sealed class SongGroup
    {
        public string Title = "";
        public string Artist = "";
        public string SetHash = "";
        public DateTime AddedUtc;
        public readonly List<ChartEntry> Charts = new();
    }

    public static LazerImportSummary Read(string realmPath, bool readCollections, Action<float, string>? onProgress)
    {
        var summary = new LazerImportSummary { RealmPath = Path.GetFullPath(realmPath) };
        var md5ToChart = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        onProgress?.Invoke(-1f, Loc.T("import.reading", Path.GetFileName(realmPath)));

        string dataDir = Path.GetDirectoryName(summary.RealmPath) ?? "";
        string filesDir = Path.Combine(dataDir, "files");
        if (!Directory.Exists(filesDir))
            summary.Errors.Add(Loc.T("lazer.noFilesDir", filesDir));

        Realm realm;
        try
        {
            realm = Realm.GetInstance(new RealmConfiguration(summary.RealmPath) { IsReadOnly = true, IsDynamic = true });
        }
        catch (Exception e)
        {
            summary.Errors.Add(Loc.T("lazer.openFailed", e.Message));
            return summary;
        }

        var groups = new List<SongGroup>();

        // 先取总数用于「第 n/m 张」进度；Realm 查询本身很快，真正的耗时在下面的逐项读取。
        int totalSets = 0;
        try { totalSets = realm.DynamicApi.All("BeatmapSet").Count(); } catch { }
        int setIndex = 0;

        using (realm)
        {
            foreach (var set in realm.DynamicApi.All("BeatmapSet"))
            {
                setIndex++;
                if (totalSets > 0)
                    onProgress?.Invoke(0.7f * (setIndex - 1) / totalSets,
                        Loc.T("import.setProgress", Path.GetFileName(realmPath), setIndex, totalSets));
                else
                    onProgress?.Invoke(-1f,
                        Loc.T("import.setProgressUnknown", Path.GetFileName(realmPath), setIndex));

                try
                {
                    if (SafeBool(set, "DeletePending"))
                    {
                        if (totalSets > 0)
                            onProgress?.Invoke(0.7f * setIndex / totalSets,
                                Loc.T("import.setProgress", Path.GetFileName(realmPath), setIndex, totalSets));
                        continue;
                    }

                    // 文件名 → 内容 hash
                    var usageByRel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var usageByBase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        foreach (var usage in set.DynamicApi.GetList<IRealmObjectBase>("Files"))
                        {
                            string filename = SafeStr(usage, "Filename");
                            var file = SafeObj(usage, "File");
                            string hash = file == null ? "" : SafeStr(file, "Hash");
                            if (filename.Length == 0 || hash.Length == 0) continue;
                            usageByRel[NormalizeRel(filename)] = hash;
                            string baseName = Path.GetFileName(filename);
                            if (baseName.Length > 0) usageByBase[baseName] = hash;
                        }
                    }
                    catch { }

                    string setHash = SafeStr(set, "Hash");
                    // 同一 BeatmapSet 就是一个谱包：把里面所有 mania 难度（含不同倍速的音频版本）
                    // 都收进同一个 SongSet，选歌列表才不会把它们拆成多首歌。
                    // 曲名/艺术家优先用谱包级元数据，避免某个倍速难度的标题污染左侧歌名。
                    string setTitle = SafeObjStr(set, "Metadata", "Title");
                    string setArtist = SafeObjStr(set, "Metadata", "Artist");
                    DateTime setAddedUtc = SafeDateTimeUtc(set, "DateAdded");
                    SongGroup? setGroup = null;

                    foreach (var map in set.DynamicApi.GetList<IRealmObjectBase>("Beatmaps"))
                    {
                        string ruleset = SafeObjStr(map, "Ruleset", "ShortName");
                        if (!ruleset.Equals("mania", StringComparison.OrdinalIgnoreCase))
                        {
                            summary.SkippedNotMania++;
                            continue;
                        }

                        string osuHash = SafeStr(map, "Hash");
                        string osuPath = ResolveExisting(filesDir, osuHash);
                        if (osuHash.Length == 0 || osuPath.Length == 0)
                        {
                            summary.Errors.Add(Loc.T("lazer.missingOsu", osuHash));
                            continue;
                        }

                        ChartInfo? info;
                        try
                        {
                            string text;
                            using (var reader = new StreamReader(osuPath, Encoding.UTF8, true)) text = reader.ReadToEnd();
                            info = OsuParser.ParseHeaderText(text);
                        }
                        catch (Exception e)
                        {
                            summary.Errors.Add($"{osuHash}: {e.Message}");
                            continue;
                        }

                        if (info == null) { summary.SkippedNotMania++; continue; }

                        var meta = SafeObj(map, "Metadata");
                        if (string.IsNullOrEmpty(info.Title)) info.Title = SafeStr(meta, "Title");
                        if (string.IsNullOrEmpty(info.Artist)) info.Artist = SafeStr(meta, "Artist");
                        if (string.IsNullOrEmpty(info.Creator)) info.Creator = SafeObjStr(meta, "Author", "Username");
                        if (string.IsNullOrEmpty(info.Version)) info.Version = SafeStr(map, "DifficultyName");

                        string audioName = FirstNonEmpty(info.AudioPath, SafeStr(meta, "AudioFile"));
                        string bgName = FirstNonEmpty(info.BackgroundPath, SafeStr(meta, "BackgroundFile"));

                        var entry = new ChartEntry
                        {
                            Info = info,
                            OsuHash = osuHash,
                            OsuPath = osuPath,
                            AudioName = audioName,
                            AudioHash = ResolveHash(usageByRel, usageByBase, audioName),
                            BackgroundName = bgName,
                            BackgroundHash = ResolveHash(usageByRel, usageByBase, bgName),
                            LengthMs = SafeDouble(map, "Length"),
                        };

                        string md5 = SafeStr(map, "MD5Hash");
                        if (md5.Length == 0) md5 = ComputeFileMd5(osuPath);
                        if (md5.Length > 0)
                        {
                            info.MD5Hash = md5;
                            md5ToChart[md5] = osuPath;
                        }

                        // 新版 lazer 的 Beatmap.Hash 可能是 SHA256；收藏夹也可能用它。
                        string mapHash = SafeStr(map, "Hash");
                        if (mapHash.Length > 0) md5ToChart[mapHash] = osuPath;

                        if (setGroup == null)
                        {
                            setGroup = new SongGroup
                            {
                                Title = FirstNonEmpty(setTitle, info.Title),
                                Artist = FirstNonEmpty(setArtist, info.Artist),
                                SetHash = setHash,
                                AddedUtc = setAddedUtc,
                            };
                        }
                        setGroup.Charts.Add(entry);
                    }

                    if (setGroup != null) groups.Add(setGroup);
                }
                catch (Exception e)
                {
                    summary.Errors.Add(Loc.T("lazer.setFailed", e.Message));
                }

                if (totalSets > 0)
                    onProgress?.Invoke(0.7f * setIndex / totalSets,
                        Loc.T("import.setProgress", Path.GetFileName(realmPath), setIndex, totalSets));
            }

            if (readCollections) ReadCollections(realm, md5ToChart, summary);
        }

        if (groups.Count == 0)
        {
            onProgress?.Invoke(1f, "");
            return summary;
        }

        // 同名歌曲（Artist - Title）多于一首时，用难度名区分文件夹名
        var nameCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            string n = BaseName(g);
            nameCounts[n] = nameCounts.TryGetValue(n, out int c) ? c + 1 : 1;
        }

        int done = 0;
        foreach (var group in groups)
        {
            onProgress?.Invoke(0.7f + 0.3f * done / groups.Count,
                Loc.T("import.groupProgress", Path.GetFileName(realmPath), done + 1, groups.Count));
            try
            {
                var song = BuildSongSet(group, filesDir, nameCounts, summary.RealmPath);
                if (song != null && song.Charts.Count > 0)
                {
                    summary.Sets.Add(song);
                    summary.Songs++;
                    summary.Charts += song.Charts.Count;
                }
            }
            catch (Exception e)
            {
                summary.Errors.Add($"{BaseName(group)}: {e.Message}");
            }

            done++;
            onProgress?.Invoke(0.7f + 0.3f * done / groups.Count,
                Loc.T("import.groupProgress", Path.GetFileName(realmPath), done, groups.Count));
        }

        onProgress?.Invoke(1f, "");
        return summary;
    }

    /// <summary>读取 lazer 的 BeatmapCollection（歌单/收藏夹），按 MD5 映射到已读取谱面。</summary>
    private static void ReadCollections(Realm realm, IReadOnlyDictionary<string, string> md5ToChart, LazerImportSummary summary)
    {
        try
        {
            foreach (var collection in realm.DynamicApi.All("BeatmapCollection"))
            {
                string name = SafeStr(collection, "Name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                IList<string>? hashes = null;
                try { hashes = collection.DynamicApi.GetList<string>("BeatmapMD5Hashes"); }
                catch
                {
                    try { hashes = collection.DynamicApi.GetList<string>("BeatmapHashes"); } catch { }
                }
                if (hashes == null) continue;

                var paths = new List<string>();
                foreach (string hash in hashes)
                {
                    if (string.IsNullOrWhiteSpace(hash)) continue;
                    if (md5ToChart.TryGetValue(hash, out var path) && !paths.Contains(path))
                        paths.Add(path);
                }

                if (paths.Count > 0)
                    summary.Collections.Add(new LazerCollection { Name = name, ChartPaths = paths });
            }
        }
        catch (Exception e)
        {
            // 某些版本的 realm 没有 BeatmapCollection 表，按无收藏夹处理
            GD.PushWarning($"lazer 收藏夹读取失败：{e.Message}");
        }
    }

    /// <summary>把一个音频分组映射成只读 SongSet；所有文件路径都指向 lazer 的 files 哈希库。</summary>
    private static SongSet? BuildSongSet(SongGroup group, string filesDir,
        IReadOnlyDictionary<string, int> nameCounts, string realmPath)
    {
        string baseName = BaseName(group);
        if (nameCounts.TryGetValue(baseName, out int count) && count > 1 && group.Charts.Count > 0)
            baseName = $"{baseName} [{group.Charts[0].Info.Version}]";

        string folderName = Sanitize(baseName);
        string setKey = !string.IsNullOrEmpty(group.SetHash)
            ? group.SetHash
            : (group.Charts.Count > 0 ? group.Charts[0].OsuHash : "set");
        string virtualPath = realmPath + "::" + setKey;

        var song = new SongSet
        {
            FolderPath = virtualPath,
            FolderName = folderName,
            Title = group.Title,
            Artist = group.Artist,
            SourceRoot = LazerSourceLabel(realmPath),
            LastPlayedUtc = LibraryMeta.GetLastPlayed(virtualPath),
            AddedUtc = group.AddedUtc != DateTime.MinValue
                ? group.AddedUtc
                : LibraryMeta.GetAdded(virtualPath),
        };

        foreach (var chart in group.Charts)
        {
            var info = chart.Info;
            info.ChartPath = chart.OsuPath;
            info.AudioPath = ResolveExisting(filesDir, chart.AudioHash);
            info.BackgroundPath = ResolveExisting(filesDir, chart.BackgroundHash);
            // lazer 的 Beatmap.Length 已经是毫秒；不用为了列表时长把整首音频读进内存
            info.AudioLength = chart.LengthMs > 0 ? chart.LengthMs / 1000.0 : 0;
            song.Charts.Add(info);

            if (song.BackgroundPath.Length == 0 && info.BackgroundPath.Length > 0)
                song.BackgroundPath = info.BackgroundPath;
        }

        if (song.Charts.Count == 0) return null;

        song.Charts.Sort((a, b) =>
        {
            int k = a.KeyCount.CompareTo(b.KeyCount);
            return k != 0 ? k : NaturalSort.Compare(a.Version, b.Version);
        });

        return song;
    }

    private static string LazerSourceLabel(string realmPath)
    {
        string dataDir = Path.GetDirectoryName(Path.GetFullPath(realmPath)) ?? "";
        string parent = Path.GetFileName(dataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(parent)) parent = "lazer";
        return $"lazer: {parent} / {Path.GetFileName(realmPath)}";
    }

    private static string BaseName(SongGroup group)
    {
        string name = $"{group.Artist} - {group.Title}".Trim(' ', '-');
        if (name.Length == 0) name = "Imported";
        return name;
    }

    private static string NormalizeRel(string path)
        => path.Replace('\\', '/').Trim().TrimStart('/');

    private static string ResolveHash(Dictionary<string, string> byRel, Dictionary<string, string> byBase, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        string rel = NormalizeRel(name);
        if (byRel.TryGetValue(rel, out var h)) return h;
        string baseName = Path.GetFileName(rel);
        if (byBase.TryGetValue(baseName, out h)) return h;
        return "";
    }

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    /// <summary>计算 .osu 文件原始字节的 MD5（旧版 lazer 的集合仍按 MD5 存储）。</summary>
    private static string ComputeFileMd5(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream))
                .ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string s = sb.ToString().Trim().TrimEnd('.');
        if (s.Length == 0) s = "Imported";
        if (s.Length > 100) s = s[..100].TrimEnd();
        return s;
    }

    // ---------- 动态 Realm 取值辅助（不同版本字段可能缺失 / 类型不同）----------

    private static string SafeStr(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return "";
        try { return obj.DynamicApi.Get<string>(prop) ?? ""; }
        catch { try { return obj.DynamicApi.Get<RealmValue>(prop).As<string>() ?? ""; } catch { return ""; } }
    }

    private static bool SafeBool(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return false;
        try { return obj.DynamicApi.Get<bool>(prop); } catch { return false; }
    }

    private static IRealmObjectBase? SafeObj(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return null;
        try { return obj.DynamicApi.Get<IRealmObjectBase>(prop); } catch { return null; }
    }

    private static string SafeObjStr(IRealmObjectBase? obj, string prop, string subProp)
        => SafeStr(SafeObj(obj, prop), subProp);

    private static double SafeDouble(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return 0;
        try { return obj.DynamicApi.Get<double>(prop); }
        catch
        {
            try { return Convert.ToDouble(obj.DynamicApi.Get<RealmValue>(prop).As<double>()); }
            catch { return 0; }
        }
    }

    private static DateTime SafeDateTimeUtc(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return DateTime.MinValue;

        try { return obj.DynamicApi.Get<DateTimeOffset>(prop).UtcDateTime; }
        catch { }

        try
        {
            DateTime value = obj.DynamicApi.Get<DateTime>(prop);
            return value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        }
        catch { }

        try { return obj.DynamicApi.Get<RealmValue>(prop).As<DateTimeOffset>().UtcDateTime; }
        catch { return DateTime.MinValue; }
    }
}
