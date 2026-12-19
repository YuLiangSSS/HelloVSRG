using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

public sealed class ImportSummary
{
    public int Songs;
    public int Charts;
    public int SkippedNotMania;
    public readonly List<string> Errors = new();

    /// <summary>本次成功落盘的歌曲（供通知的「跳转」/子通知列表使用）。</summary>
    public readonly List<ImportedSongInfo> Imported = new();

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

public sealed class ImportedSongInfo
{
    public string FolderPath = "";
    public string DisplayName = "";
    public int Charts;
}

/// <summary>
/// osz 导入：osz 就是 zip。按 Title 把一个 osz 里的谱面分组——
/// Title 一致的难度合并成同一个歌曲文件夹（多难度、各自音频），Title 不同才拆分。
/// 组内文件按 zip 内原始相对路径解包，谱面里写的相对路径因此保持有效。
/// </summary>
public static class OszImporter
{
    private static readonly HashSet<string> SkippedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".mov", ".wmv", ".flv", ".webm", ".mkv",
    };

    /// <summary>进度回调：(总体比例 0~1，负值表示不确定进度, 明细文字)。</summary>
    public static Task<ImportSummary> ImportAsync(string oszPath, Action<float, string>? onProgress = null)
        => Task.Run(() => Import(oszPath, null, onProgress));

    /// <summary>导入到指定根目录（null = 游戏 Mapset）。用于 osu!stable Songs 等。</summary>
    public static Task<ImportSummary> ImportAsync(string oszPath, string? targetRoot, Action<float, string>? onProgress = null)
        => Task.Run(() => Import(oszPath, targetRoot, onProgress));

    /// <summary>按「设置 → 曲库设置」里的导入位置执行导入。</summary>
    public static Task<ImportSummary> ImportWithSettingsAsync(string oszPath, Action<float, string>? onProgress = null)
    {
        switch (Settings.OszTarget)
        {
            case Settings.OszImportTarget.OsuSongs:
                return ImportAsync(oszPath, Settings.OsuSongsFolder, onProgress);
            case Settings.OszImportTarget.LazerData:
                return ImportToLazerAsync(oszPath, onProgress);
            default:
                return ImportAsync(oszPath, null, onProgress);
        }
    }

    private static ImportSummary Import(string oszPath, string? targetRoot, Action<float, string>? onProgress)
    {
        var summary = new ImportSummary();
        onProgress?.Invoke(-1f, Loc.T("import.reading", Path.GetFileName(oszPath)));

        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(oszPath);
        }
        catch (Exception e)
        {
            summary.Errors.Add(Loc.T("import.badZip", Path.GetFileName(oszPath), e.Message));
            return summary;
        }

        using (zip)
        {
            var entries = new List<ZipArchiveEntry>();
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                entries.Add(entry);
            }

            // 读所有 .osu 的头部，按音频分组
            var groups = new Dictionary<string, List<ZipChart>>(StringComparer.OrdinalIgnoreCase);
            int osuCount = 0;

            foreach (var entry in entries)
            {
                string ext = Path.GetExtension(entry.FullName);
                if (!ext.Equals(".osu", StringComparison.OrdinalIgnoreCase)) continue;
                osuCount++;

                string text;
                try
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true);
                    text = reader.ReadToEnd();
                }
                catch (Exception e)
                {
                    summary.Errors.Add($"{entry.FullName}: 读取失败（{e.Message}）");
                    continue;
                }

                var info = OsuParser.ParseHeaderText(text);
                if (info == null)
                {
                    summary.SkippedNotMania++;
                    continue;
                }

                string key = GroupKeyFor(info, entry.FullName);

                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<ZipChart>();

                list.Add(new ZipChart(entry.FullName, info));
            }

            if (groups.Count == 0)
            {
                if (osuCount == 0) summary.Errors.Add(Loc.T("import.noOsu", Path.GetFileName(oszPath)));
                return summary;
            }

            // 每组（= 一首歌）解包前报一次「正在处理第几首」，解包完再报一次已完成数量，
            // 这样进度条和「3/30」都能对上，单曲包也不会卡在 0%。
            int done = 0;
            int count = groups.Count;
            string packName = Path.GetFileName(oszPath);

            foreach (var group in groups.Values)
            {
                onProgress?.Invoke(done / (float)count,
                    Loc.T("import.groupProgress", packName, done + 1, count));

                string? stagingFolder = null;
                try
                {
                    var files = CollectGroupFiles(entries, group);
                    string folder = ResolveSongFolder(group, targetRoot);
                    string root = Path.GetDirectoryName(folder)!;
                    Directory.CreateDirectory(root);
                    stagingFolder = Path.Combine(root, $".import-{Guid.NewGuid():N}");
                    Directory.CreateDirectory(stagingFolder);

                    int errorsBefore = summary.Errors.Count;
                    var extracted = ExtractFiles(files, stagingFolder, summary);
                    int importedCharts = 0;
                    foreach (var chart in group)
                    {
                        if (extracted.Contains(chart.EntryName)) importedCharts++;
                    }

                    // 任何一个文件解包失败都不能覆盖旧歌曲目录：保留旧版本，整组放弃。
                    if (summary.Errors.Count > errorsBefore || importedCharts == 0)
                    {
                        TryDeleteDirectory(stagingFolder);
                        continue;
                    }

                    CommitSongFolder(stagingFolder, folder);
                    stagingFolder = null;
                    summary.Songs++;
                    summary.Charts += importedCharts;
                    summary.Imported.Add(new ImportedSongInfo
                    {
                        FolderPath = Path.GetFullPath(folder),
                        DisplayName = group[0].Info.DisplayLine,
                        Charts = importedCharts,
                    });
                }
                catch (Exception e)
                {
                    summary.Errors.Add($"{group[0].Info.DisplayLine}: {e.Message}");
                }
                finally
                {
                    if (stagingFolder != null) TryDeleteDirectory(stagingFolder);
                }

                done++;
                onProgress?.Invoke(done / (float)count,
                    Loc.T("import.groupProgress", packName, done, count));
            }
        }

        // 收尾把进度条填满，调用方随后用 FinishProgress 换成结果提示
        onProgress?.Invoke(1f, "");
        return summary;
    }

    /// <summary>收集这一组需要的 zip 内文件：谱面、音频、背景图。</summary>
    private static List<ZipArchiveEntry> CollectGroupFiles(List<ZipArchiveEntry> entries, List<ZipChart> group)
    {
        var wanted = new List<ZipArchiveEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var chart in group)
        {
            AddByPath(entries, wanted, seen, chart.EntryName);

            foreach (var name in new[] { chart.Info.AudioPath, chart.Info.BackgroundPath })
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                AddByPath(entries, wanted, seen, NormalizeZipPath(name));
            }
        }

        return wanted;
    }

    private static void AddByPath(List<ZipArchiveEntry> entries, List<ZipArchiveEntry> wanted,
        HashSet<string> seen, string path)
    {
        if (path.Length == 0 || !seen.Add(path)) return;

        // 先精确匹配，再按文件名兜底（压缩包内的路径写法五花八门）
        foreach (var entry in entries)
        {
            if (entry.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                wanted.Add(entry);
                return;
            }
        }

        string baseName = Path.GetFileName(path);
        foreach (var entry in entries)
        {
            if (Path.GetFileName(entry.FullName).Equals(baseName, StringComparison.OrdinalIgnoreCase))
            {
                wanted.Add(entry);
                return;
            }
        }
    }

    /// <summary>计算目标歌曲文件夹，不直接创建；真正写入由 CommitSongFolder 原子替换。</summary>
    private static string ResolveSongFolder(List<ZipChart> group, string? targetRoot = null)
    {
        string root = string.IsNullOrWhiteSpace(targetRoot) ? ChartLibrary.MapsetPath : targetRoot!;
        Directory.CreateDirectory(root);

        string sanitized = Sanitize(SongFolderName(group));
        string folder = Path.Combine(root, sanitized);

        // 重复导入同一首歌：复用已有文件夹，解包成功后再整体替换，避免失败时损坏旧文件。
        if (Directory.Exists(folder) && IsSameSong(folder, group)) return folder;

        int n = 2;
        while (Directory.Exists(folder))
            folder = Path.Combine(root, $"{sanitized} ({n++})");

        return folder;
    }

    /// <summary>
    /// 把 staging 目录提交为目标歌曲目录：已有目录先改名备份，成功后删除备份；
    /// 中途失败则恢复旧目录，保证重复导入失败不会破坏原有歌曲。
    /// </summary>
    private static void CommitSongFolder(string stagingFolder, string folder)
    {
        if (!Directory.Exists(folder))
        {
            Directory.Move(stagingFolder, folder);
            return;
        }

        string backup = Path.Combine(Path.GetDirectoryName(folder)!,
            $".import-bak-{Guid.NewGuid():N}");
        Directory.Move(folder, backup);
        try
        {
            Directory.Move(stagingFolder, folder);
        }
        catch
        {
            if (!Directory.Exists(folder) && Directory.Exists(backup))
                Directory.Move(backup, folder);
            throw;
        }

        TryDeleteDirectory(backup);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch { /* 清理失败不阻断导入 */ }
    }

    private static string SongFolderName(List<ZipChart> group)
    {
        var info = group[0].Info;
        string title = info.Title.Trim();

        // 组内 Artist 一致才带 Artist；合辑（Artist 不一）只显示 Title
        string artist = info.Artist.Trim();
        bool sameArtist = group.All(c =>
            string.Equals(c.Info.Artist.Trim(), artist, StringComparison.OrdinalIgnoreCase));

        string name = sameArtist && artist.Length > 0 ? $"{artist} - {title}" : title;
        if (name.Length == 0) name = group[0].EntryName;
        if (name.Length == 0) name = "Imported";
        return name;
    }

    /// <summary>目标文件夹里已经有同名谱面时，认定是同一首歌的重复导入。</summary>
    private static bool IsSameSong(string folder, List<ZipChart> group)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*.osu"))
            existing.Add(Path.GetFileNameWithoutExtension(file));

        foreach (var chart in group)
        {
            if (existing.Contains(Path.GetFileNameWithoutExtension(chart.EntryName))) return true;
        }

        return false;
    }

    private static HashSet<string> ExtractFiles(List<ZipArchiveEntry> files, string folder, ImportSummary summary)
    {
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string fullFolder = Path.GetFullPath(folder);
        string folderPrefix = fullFolder.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? fullFolder
            : fullFolder + Path.DirectorySeparatorChar;

        foreach (var entry in files)
        {
            if (SkippedExtensions.Contains(Path.GetExtension(entry.FullName))) continue;

            string relative = NormalizeZipPath(entry.FullName);
            if (!IsSafeZipPath(relative))
            {
                summary.Errors.Add($"{entry.FullName}: {Loc.T("import.invalidPath")}");
                continue;
            }

            string dest;
            try
            {
                dest = Path.GetFullPath(Path.Combine(fullFolder, relative.Replace('/', Path.DirectorySeparatorChar)));
            }
            catch (Exception e)
            {
                summary.Errors.Add($"{entry.FullName}: {Loc.T("import.invalidPath")} ({e.Message})");
                continue;
            }

            if (!dest.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                summary.Errors.Add($"{entry.FullName}: {Loc.T("import.pathEscapesFolder")}");
                continue;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
                extracted.Add(entry.FullName);
            }
            catch (Exception e)
            {
                summary.Errors.Add($"{entry.FullName}: 解包失败（{e.Message}）");
            }
        }

        return extracted;
    }

    private static string NormalizeZipPath(string path)
        => path.Replace('\\', '/').Trim();

    private static bool IsSafeZipPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return false;

        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.Contains(':')) return false;
        }

        return true;
    }

    /// <summary>
    /// 谱面包内分组：按 Title 分组。同一个谱包里 Title 一致的难度合并成一首歌
    /// （多难度、各自音频）；Title 不同（合辑包）才拆成多首歌。
    /// 没写 Title 的谱面退回按音频文件分组，避免把无关谱面并成一团。
    /// </summary>
    private static string GroupKeyFor(ChartInfo info, string entryName)
    {
        string title = info.Title.Trim();
        if (title.Length > 0) return "title:" + title;

        string key = NormalizeZipPath(info.AudioPath);
        return key.Length > 0 ? "audio:" + key : "entry:" + entryName;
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

    private readonly record struct ZipChart(string EntryName, ChartInfo Info);

    // ---------- lazer 数据目标 ----------

    public static Task<ImportSummary> ImportToLazerAsync(string oszPath, Action<float, string>? onProgress = null)
        => Task.Run(() => ImportToLazer(oszPath, onProgress));

    private static ImportSummary ImportToLazer(string oszPath, Action<float, string>? onProgress)
    {
        var summary = new ImportSummary();
        onProgress?.Invoke(-1f, Loc.T("import.reading", Path.GetFileName(oszPath)));

        var realms = Settings.LazerRealms.Where(File.Exists).ToList();
        if (realms.Count == 0)
        {
            summary.Errors.Add(Loc.T("lazer.noRealmSelected"));
            return summary;
        }

        ZipArchive zip;
        try { zip = ZipFile.OpenRead(oszPath); }
        catch (Exception e)
        {
            summary.Errors.Add(Loc.T("import.badZip", Path.GetFileName(oszPath), e.Message));
            return summary;
        }

        using (zip)
        {
            var entries = new List<ZipArchiveEntry>();
            foreach (var entry in zip.Entries)
                if (!entry.FullName.EndsWith("/", StringComparison.Ordinal)) entries.Add(entry);

            var groups = new Dictionary<string, List<ZipChart>>(StringComparer.OrdinalIgnoreCase);
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int osuCount = 0;

            foreach (var entry in entries)
            {
                if (!Path.GetExtension(entry.FullName).Equals(".osu", StringComparison.OrdinalIgnoreCase)) continue;
                osuCount++;

                string text;
                try
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true);
                    text = reader.ReadToEnd();
                }
                catch (Exception e) { summary.Errors.Add($"{entry.FullName}: {e.Message}"); continue; }

                var info = OsuParser.ParseHeaderText(text);
                if (info == null) { summary.SkippedNotMania++; continue; }

                string key = GroupKeyFor(info, entry.FullName);

                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<ZipChart>();
                list.Add(new ZipChart(entry.FullName, info));
                texts[entry.FullName] = text;
            }

            if (groups.Count == 0)
            {
                if (osuCount == 0) summary.Errors.Add(Loc.T("import.noOsu", Path.GetFileName(oszPath)));
                return summary;
            }

            int done = 0;
            int count = groups.Count;
            string packName = Path.GetFileName(oszPath);

            foreach (var group in groups.Values)
            {
                onProgress?.Invoke(done / (float)count, Loc.T("import.groupProgress", packName, done + 1, count));
                try
                {
                    var song = BuildLazerSong(entries, group, texts, summary);
                    bool any = false;
                    foreach (var realm in realms)
                    {
                        string? err = LazerRealmWriter.WriteSong(realm, song);
                        if (err == null) any = true;
                        else summary.Errors.Add(err);
                    }
                    if (any) { summary.Songs++; summary.Charts += group.Count; }
                    else summary.Errors.Add(Loc.T("lazer.noRealmWritten", song.Title));
                }
                catch (Exception e) { summary.Errors.Add($"{group[0].Info.DisplayLine}: {e.Message}"); }

                done++;
                onProgress?.Invoke(done / (float)count, Loc.T("import.groupProgress", packName, done, count));
            }
        }

        onProgress?.Invoke(1f, "");
        return summary;
    }

    private static LazerSong BuildLazerSong(List<ZipArchiveEntry> entries, List<ZipChart> group,
        Dictionary<string, string> texts, ImportSummary summary)
    {
        var song = new LazerSong { Title = group[0].Info.Title, Artist = group[0].Info.Artist };
        var files = CollectGroupFiles(entries, group);
        var byPath = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in files) byPath[e.FullName] = e;

        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var chart in group)
        {
            if (!byPath.TryGetValue(chart.EntryName, out var osuEntry))
            {
                summary.Errors.Add(Loc.T("lazer.missingFile", chart.EntryName));
                continue;
            }

            byte[] osuBytes = ReadEntry(osuEntry);
            string osuHash = LazerRealmWriter.Sha256(osuBytes);
            string osuName = Path.GetFileName(chart.EntryName);
            song.Files.Add((osuName, osuBytes));

            var info = chart.Info;
            string audioName = NormalizeZipPath(info.AudioPath);
            if (audioName.Length > 0)
            {
                var audioEntry = FindEntry(files, audioName);
                if (audioEntry != null && added.Add("a:" + audioName))
                    song.Files.Add((audioName, ReadEntry(audioEntry)));
                else if (audioEntry == null)
                    summary.Errors.Add(Loc.T("lazer.missingFile", audioName));
            }

            string bgName = NormalizeZipPath(info.BackgroundPath);
            if (bgName.Length > 0)
            {
                var bgEntry = FindEntry(files, bgName);
                if (bgEntry != null && added.Add("b:" + bgName))
                    song.Files.Add((bgName, ReadEntry(bgEntry)));
            }

            texts.TryGetValue(chart.EntryName, out var text);
            var (bpm, length, objects) = ParseTiming(text ?? "");

            song.Charts.Add(new LazerSongChart
            {
                Version = info.Version,
                KeyCount = info.KeyCount,
                OverallDifficulty = info.OverallDifficulty,
                HpDrain = info.HpDrain >= 0 ? info.HpDrain : 7,
                Title = info.Title,
                Artist = info.Artist,
                Creator = info.Creator,
                AudioName = audioName,
                BackgroundName = bgName,
                OsuFilename = osuName,
                OsuHash = osuHash,
                LengthMs = length,
                Bpm = bpm,
                PreviewTime = info.PreviewTime >= 0 ? (int)info.PreviewTime : -1,
                TotalObjects = objects,
            });
        }

        return song;
    }

    private static ZipArchiveEntry? FindEntry(List<ZipArchiveEntry> files, string path)
    {
        foreach (var e in files)
            if (e.FullName.Equals(path, StringComparison.OrdinalIgnoreCase)) return e;
        string baseName = Path.GetFileName(path);
        foreach (var e in files)
            if (Path.GetFileName(e.FullName).Equals(baseName, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>从 .osu 文本粗略取 BPM / 谱面长度 / 物件数（只用于 lazer 列表显示）。</summary>
    private static (double Bpm, double LengthMs, int Objects) ParseTiming(string text)
    {
        double bpm = 0, length = 0;
        int objects = 0;
        bool inTiming = false, inObjects = false;

        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//")) continue;
            if (line[0] == '[')
            {
                inTiming = line.StartsWith("[TimingPoints]");
                inObjects = line.StartsWith("[HitObjects]");
                continue;
            }

            if (inTiming)
            {
                var parts = line.Split(',');
                if (bpm <= 0 && parts.Length >= 2 &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beat) && beat > 0)
                    bpm = 60000.0 / beat;
            }
            else if (inObjects)
            {
                objects++;
                var parts = line.Split(',');
                if (parts.Length >= 3 &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double time))
                {
                    if (time > length) length = time;
                }
                if (parts.Length >= 6)
                {
                    var head = parts[5].Split(':');
                    if (head.Length > 0 &&
                        double.TryParse(head[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double end) && end > length)
                        length = end;
                }
            }
        }

        return (bpm, length, objects);
    }
}
