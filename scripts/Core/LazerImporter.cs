using Godot;

using Realms;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// 从 osu!lazer / ez2lazer 的数据目录读取谱面并导入到本游戏曲库。
///
/// 只读取「谱面相关」数据（BeatmapSet / Beatmap / BeatmapMetadata / 文件映射），
/// 不碰皮肤、设置、成绩等。为兼容官方 lazer 与社区魔改版（例如 ez2lazer）不同的
/// realm schema / 版本号，这里用 Realm 的「动态模式 + 只读」打开：
/// 动态模式直接从文件读取 schema，因此不关心对象类型有多少、字段有多少、版本号是多少。
/// </summary>
public sealed class LazerImportSummary
{
    public int Songs;
    public int Charts;
    public int SkippedNotMania;

    /// <summary>本次导入落盘的目标根目录（每个 realm 一个独立曲库目录）。</summary>
    public string TargetRoot = "";

    public readonly List<string> Errors = new();

    public string ToMessage()
    {
        var sb = new StringBuilder();
        sb.Append(Loc.T("import.summary", Songs, Charts));
        if (SkippedNotMania > 0) sb.Append(Loc.T("import.summarySkipped", SkippedNotMania));
        if (Errors.Count > 0)
        {
            sb.Append(Loc.T("import.summaryErrors", Errors.Count));
            for (int i = 0; i < Math.Min(Errors.Count, 5); i++) sb.Append("\n  ").Append(Errors[i]);
        }
        return sb.ToString();
    }
}

public static class LazerImporter
{
    private static readonly HashSet<string> SkippedAssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".mov", ".wmv", ".flv", ".webm", ".mkv",
    };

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

    /// <summary>realm 里记录的文件按 SHA-256 分层存放：files/&lt;首字符&gt;/&lt;前两字符&gt;/&lt;hash&gt;。</summary>
    private static string ResolveStoragePath(string filesDir, string hash)
    {
        if (string.IsNullOrEmpty(hash)) return "";
        string layered = Path.Combine(filesDir, hash[..1], hash[..Math.Min(2, hash.Length)], hash);
        if (File.Exists(layered)) return layered;
        // 兼容某些把文件平铺存放的版本
        string flat = Path.Combine(filesDir, hash);
        if (File.Exists(flat)) return flat;
        return layered;
    }

    public static Task<LazerImportSummary> ImportAsync(string realmPath, Action<float, string>? onProgress = null)
        => Task.Run(() => Import(realmPath, null, onProgress));

    /// <summary>导入到指定曲库根目录（null / 空 = 游戏默认 Mapset）。</summary>
    public static Task<LazerImportSummary> ImportAsync(string realmPath, string? targetRoot,
        Action<float, string>? onProgress = null)
        => Task.Run(() => Import(realmPath, targetRoot, onProgress));

    /// <summary>
    /// 为一个 realm 生成独立的导入目录。目录名带来源文件夹名与路径短哈希：
    /// 同一 realm 重复导入会稳定复用同一目录，不同安装不会互相覆盖。
    /// </summary>
    public static string TargetRootForRealm(string realmPath)
    {
        string full = Path.GetFullPath(realmPath);
        string dataDir = Path.GetDirectoryName(full) ?? "";
        string parent = Path.GetFileName(dataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(parent)) parent = "lazer";

        string readable = Sanitize($"{parent}-{Path.GetFileNameWithoutExtension(full)}");
        if (readable.Length > 60) readable = readable[..60].TrimEnd();
        string hash = LazerRealmWriter.Sha256(Encoding.UTF8.GetBytes(full));
        if (hash.Length > 6) hash = hash[..6];

        return Path.Combine(AppPaths.LazerImportPath, $"{readable}-{hash}");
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

    private sealed class ChartEntry
    {
        public string OsuPath = "";
        public string Version = "";
        public string AudioName = "";
        public string AudioHash = "";
        public string BackgroundName = "";
        public string BackgroundHash = "";
    }

    private sealed class SongGroup
    {
        public string Title = "";
        public string Artist = "";
        public readonly List<ChartEntry> Charts = new();
    }

    private static LazerImportSummary Import(string realmPath, string? targetRoot, Action<float, string>? onProgress)
    {
        var summary = new LazerImportSummary();
        string importRoot = string.IsNullOrWhiteSpace(targetRoot) ? ChartLibrary.MapsetPath : targetRoot!;
        summary.TargetRoot = importRoot;
        onProgress?.Invoke(-1f, Loc.T("import.reading", Path.GetFileName(realmPath)));

        string dataDir = Path.GetDirectoryName(Path.GetFullPath(realmPath)) ?? "";
        string filesDir = Path.Combine(dataDir, "files");
        if (!Directory.Exists(filesDir))
            summary.Errors.Add(Loc.T("lazer.noFilesDir", filesDir));

        Realm realm;
        try
        {
            realm = Realm.GetInstance(new RealmConfiguration(realmPath) { IsReadOnly = true, IsDynamic = true });
        }
        catch (Exception e)
        {
            summary.Errors.Add(Loc.T("lazer.openFailed", e.Message));
            return summary;
        }

        var groups = new List<SongGroup>();

        using (realm)
        {
            foreach (var set in realm.DynamicApi.All("BeatmapSet"))
            {
                try
                {
                    if (SafeBool(set, "DeletePending")) continue;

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

                    // 本 set 内按「音频」分组（和 osz 导入一致，一首歌一个文件夹）
                    var setGroups = new Dictionary<string, SongGroup>(StringComparer.OrdinalIgnoreCase);

                    foreach (var map in set.DynamicApi.GetList<IRealmObjectBase>("Beatmaps"))
                    {
                        string ruleset = SafeObjStr(map, "Ruleset", "ShortName");
                        if (!ruleset.Equals("mania", StringComparison.OrdinalIgnoreCase))
                        {
                            summary.SkippedNotMania++;
                            continue;
                        }

                        string osuHash = SafeStr(map, "Hash");
                        string osuPath = ResolveStoragePath(filesDir, osuHash);
                        if (osuHash.Length == 0 || !File.Exists(osuPath))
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
                            OsuPath = osuPath,
                            Version = info.Version,
                            AudioName = audioName,
                            AudioHash = ResolveHash(usageByRel, usageByBase, audioName),
                            BackgroundName = bgName,
                            BackgroundHash = ResolveHash(usageByRel, usageByBase, bgName),
                        };

                        string key = entry.AudioHash.Length > 0 ? entry.AudioHash
                            : (audioName.Length > 0 ? "name:" + audioName.ToLowerInvariant()
                                                    : "set:" + SafeStr(set, "Hash") + ":" + info.Version);

                        if (!setGroups.TryGetValue(key, out var group))
                        {
                            setGroups[key] = group = new SongGroup
                            {
                                Title = info.Title,
                                Artist = info.Artist,
                            };
                        }
                        group.Charts.Add(entry);
                    }

                    groups.AddRange(setGroups.Values);
                }
                catch (Exception e)
                {
                    summary.Errors.Add(Loc.T("lazer.setFailed", e.Message));
                }
            }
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
            onProgress?.Invoke(done / (float)groups.Count,
                Loc.T("import.groupProgress", Path.GetFileName(realmPath), done + 1, groups.Count));
            try
            {
                if (ImportGroup(group, filesDir, nameCounts, importRoot, summary))
                {
                    summary.Songs++;
                    summary.Charts += group.Charts.Count;
                }
            }
            catch (Exception e)
            {
                summary.Errors.Add($"{BaseName(group)}: {e.Message}");
            }

            done++;
            onProgress?.Invoke(done / (float)groups.Count,
                Loc.T("import.groupProgress", Path.GetFileName(realmPath), done, groups.Count));
        }

        onProgress?.Invoke(1f, "");
        return summary;
    }

    /// <summary>把一个音频分组落成一个歌曲文件夹；返回是否实际导入（false = 已存在跳过）。</summary>
    private static bool ImportGroup(SongGroup group, string filesDir,
        IReadOnlyDictionary<string, int> nameCounts, string root, LazerImportSummary summary)
    {
        Directory.CreateDirectory(root);

        string baseName = BaseName(group);
        if (nameCounts.TryGetValue(baseName, out int count) && count > 1 && group.Charts.Count > 0)
            baseName = $"{baseName} [{group.Charts[0].Version}]";

        string sanitized = Sanitize(baseName);
        string folder = Path.Combine(root, sanitized);

        if (Directory.Exists(folder) && IsSameSong(folder, group)) return false;

        int n = 2;
        while (Directory.Exists(folder))
            folder = Path.Combine(root, $"{sanitized} ({n++})");
        Directory.CreateDirectory(folder);

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chart in group.Charts)
        {
            string osuName = Sanitize(FirstNonEmpty(chart.Version, "Normal"));
            string candidate = osuName + ".osu";
            int dup = 2;
            while (!usedNames.Add(candidate))
                candidate = $"{osuName} ({dup++}).osu";
            File.Copy(chart.OsuPath, Path.Combine(folder, candidate), true);

            CopyAsset(filesDir, folder, chart.AudioName, chart.AudioHash, summary);
            CopyAsset(filesDir, folder, chart.BackgroundName, chart.BackgroundHash, summary);
        }

        return true;
    }

    private static void CopyAsset(string filesDir, string folder, string name, string hash, LazerImportSummary summary)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(hash)) return;
        if (SkippedAssetExtensions.Contains(Path.GetExtension(name))) return; // 视频等大文件不落地

        string src = ResolveStoragePath(filesDir, hash);
        if (!File.Exists(src))
        {
            summary.Errors.Add(Loc.T("lazer.missingFile", name));
            return;
        }

        string rel = NormalizeRel(name);
        string dest = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (!File.Exists(dest) || new FileInfo(dest).Length != new FileInfo(src).Length)
                File.Copy(src, dest, true);
        }
        catch (Exception e)
        {
            summary.Errors.Add($"{name}: {e.Message}");
        }
    }

    private static bool IsSameSong(string folder, SongGroup group)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*.osu"))
            existing.Add(Path.GetFileNameWithoutExtension(file));

        foreach (var chart in group.Charts)
            if (existing.Contains(Sanitize(FirstNonEmpty(chart.Version, "Normal")))) return true;

        return false;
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
}
