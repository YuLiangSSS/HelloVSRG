using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

public sealed class ImportSummary
{
    public int Songs;
    public int Charts;
    public int SkippedNotMania;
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

/// <summary>
/// osz 导入：osz 就是 zip。按 AudioFilename 把一个 osz 里的谱面分组，每组落成 Mapset 下的一个歌曲文件夹。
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
        => Task.Run(() => Import(oszPath, onProgress));

    private static ImportSummary Import(string oszPath, Action<float, string>? onProgress)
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

                string key = NormalizeZipPath(info.AudioPath);
                if (key.Length == 0) key = entry.FullName; // 没写音频就单独成组

                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<ZipChart>();

                list.Add(new ZipChart(entry.FullName, info));
            }

            if (groups.Count == 0)
            {
                if (osuCount == 0) summary.Errors.Add(Loc.T("import.noOsu", Path.GetFileName(oszPath)));
                return summary;
            }

            // 统计每个 Title 出现的分组数，用来识别合辑（Title 被写成包名的情况）
            var titleCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups.Values)
            {
                string title = group[0].Info.Title;
                titleCounts[title] = titleCounts.TryGetValue(title, out int c) ? c + 1 : 1;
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

                try
                {
                    var files = CollectGroupFiles(entries, group);
                    string folder = CreateSongFolder(group, titleCounts);
                    ExtractFiles(files, folder, summary);
                    summary.Songs++;
                    summary.Charts += group.Count;
                }
                catch (Exception e)
                {
                    summary.Errors.Add($"{group[0].Info.DisplayLine}: {e.Message}");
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

    private static string CreateSongFolder(List<ZipChart> group, IReadOnlyDictionary<string, int> titleCounts)
    {
        string root = ChartLibrary.MapsetPath;
        Directory.CreateDirectory(root);

        string sanitized = Sanitize(SongFolderName(group, titleCounts));
        string folder = Path.Combine(root, sanitized);

        // 重复导入同一首歌：复用已有文件夹，直接覆盖（避免出现 "xxx (2)" 的重复条目）
        if (Directory.Exists(folder) && IsSameSong(folder, group)) return folder;

        int n = 2;
        while (Directory.Exists(folder))
            folder = Path.Combine(root, $"{sanitized} ({n++})");

        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string SongFolderName(List<ZipChart> group, IReadOnlyDictionary<string, int> titleCounts)
    {
        var info = group[0].Info;

        // 合辑类 osz 里 Title 常被写成包名（所有分组都一样），真正的曲名在 Version 里。
        // 这种情况直接用 Version 当名字，避免一堆文件夹都以包名开头。
        if (titleCounts.TryGetValue(info.Title, out int count) && count > 1 && info.Version.Length > 0)
            return info.Version;

        string name = $"{info.Artist} - {info.Title}".Trim(' ', '-');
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

    private static void ExtractFiles(List<ZipArchiveEntry> files, string folder, ImportSummary summary)
    {
        foreach (var entry in files)
        {
            if (SkippedExtensions.Contains(Path.GetExtension(entry.FullName))) continue;

            string relative = NormalizeZipPath(entry.FullName);
            string dest = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (!File.Exists(dest) || new FileInfo(dest).Length != entry.Length)
                    entry.ExtractToFile(dest, true);
            }
            catch (Exception e)
            {
                summary.Errors.Add($"{entry.FullName}: 解包失败（{e.Message}）");
            }
        }
    }

    private static string NormalizeZipPath(string path)
        => path.Replace('\\', '/').Trim().TrimStart('/');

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
}
