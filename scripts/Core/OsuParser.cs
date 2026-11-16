using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HelloVSRG.Core;

/// <summary>
/// 解析 osu! 谱面文件（只关心 osu!mania：Mode 3）。
/// 音符时间直接取音频位置，所以不需要处理 TimingPoints / BPM。
/// </summary>
public static class OsuParser
{
    private static readonly Regex QuotedFile = new("\"([^\"]+)\"");

    /// <summary>读取一个 .osu 文件的头部信息（不解析音符），解析失败或非 mania 返回 null。</summary>
    public static ChartInfo? ParseHeaderFile(string chartPath)
    {
        if (!File.Exists(chartPath)) return null;

        ChartInfo? info;
        try
        {
            using var reader = new StreamReader(chartPath, Encoding.UTF8, true);
            info = ParseHeader(reader);
        }
        catch (Exception e)
        {
            GD.PushWarning($"谱面读取失败 {chartPath}: {e.Message}");
            return null;
        }

        if (info == null) return null;

        info.ChartPath = chartPath;
        string folder = Path.GetDirectoryName(chartPath) ?? "";
        info.AudioPath = ResolveFile(folder, info.AudioPath);
        info.BackgroundPath = ResolveFile(folder, info.BackgroundPath);
        return info;
    }

    /// <summary>从 osz 里读到的文本解析头部（音频/背景先保留原名字，再由调用者决定落盘路径）。</summary>
    public static ChartInfo? ParseHeaderText(string text)
    {
        using var reader = new StringReader(text);
        return ParseHeader(reader);
    }

    private static ChartInfo? ParseHeader(TextReader reader)
    {
        var info = new ChartInfo();
        string section = "";
        string audio = "";
        string background = "";
        int mode = -1;

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line.StartsWith("//")) continue;

            if (line[0] == '[')
            {
                section = line.Trim('[', ']');
                if (section == "HitObjects") break;
                continue;
            }

            switch (section)
            {
                case "General":
                    if (TryValue(line, "AudioFilename", out var a)) audio = a;
                    else if (TryValue(line, "Mode", out var m) && int.TryParse(m, out var mv)) mode = mv;
                    else if (TryValue(line, "PreviewTime", out var p)) info.PreviewTime = Num(p);
                    break;

                case "Metadata":
                    if (TryValue(line, "Title", out var t)) info.Title = t;
                    else if (TryValue(line, "Artist", out var ar)) info.Artist = ar;
                    else if (TryValue(line, "Creator", out var cr)) info.Creator = cr;
                    else if (TryValue(line, "Version", out var v)) info.Version = v;
                    else if (TryValue(line, "TitleUnicode", out var tu) && info.Title.Length == 0) info.Title = tu;
                    else if (TryValue(line, "ArtistUnicode", out var au) && info.Artist.Length == 0) info.Artist = au;
                    break;

                case "Difficulty":
                    if (TryValue(line, "CircleSize", out var cs)) info.KeyCount = Mathf.RoundToInt(Num(cs));
                    else if (TryValue(line, "OverallDifficulty", out var od)) info.OverallDifficulty = Num(od);
                    else if (TryValue(line, "HPDrainRate", out var hp)) info.HpDrain = Num(hp);
                    break;

                case "Events":
                    if (background.Length == 0 && line.StartsWith("0,"))
                    {
                        var m = QuotedFile.Match(line);
                        if (m.Success) background = m.Groups[1].Value.Replace('\\', '/');
                    }
                    break;
            }
        }

        // 只收 mania 谱面；Mode 缺省时 osu 默认为 0（standard），同样跳过。
        if (mode != 3) return null;
        if (info.KeyCount < 1 || info.KeyCount > 18) info.KeyCount = 4;

        info.AudioPath = audio.Replace('\\', '/');
        info.BackgroundPath = background;
        if (info.Title.Length == 0) info.Title = Path.GetFileNameWithoutExtension(info.ChartPath);
        if (info.Version.Length == 0) info.Version = "Normal";
        return info;
    }

    /// <summary>解析 [HitObjects]，返回按时间排序的音符。</summary>
    public static ChartNote[] ParseNotes(string chartPath, int keyCount)
    {
        var notes = new List<ChartNote>(1024);
        if (!File.Exists(chartPath)) return notes.ToArray();

        try
        {
            bool inObjects = false;
            foreach (var raw in File.ReadLines(chartPath))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    inObjects = line.StartsWith("[HitObjects]");
                    continue;
                }
                if (!inObjects || line.StartsWith("//")) continue;

                var parts = line.Split(',');
                if (parts.Length < 5) continue;
                if (!int.TryParse(parts[0], out int x)) continue;
                if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
                if (!int.TryParse(parts[3], out int type)) continue;

                int column = (int)((long)Math.Clamp(x, 0, 511) * keyCount / 512);
                column = Math.Clamp(column, 0, keyCount - 1);

                bool isHold = (type & 128) != 0;
                double endTime = time;

                if (isHold)
                {
                    if (parts.Length < 6) continue;
                    var head = parts[5].Split(':');
                    if (!double.TryParse(head[0], NumberStyles.Float, CultureInfo.InvariantCulture, out endTime)) continue;
                    if (endTime <= time + 1) isHold = false; // 长度异常的长条按普通点击处理
                }

                notes.Add(new ChartNote
                {
                    Time = time,
                    EndTime = isHold ? endTime : time,
                    Column = column,
                    Kind = isHold ? NoteKind.Hold : NoteKind.Tap,
                });
            }
        }
        catch (Exception e)
        {
            GD.PushError($"谱面解析失败 {chartPath}: {e.Message}");
        }

        notes.Sort((a, b) => a.Time.CompareTo(b.Time));
        return notes.ToArray();
    }

    /// <summary>
    /// 解析 [TimingPoints] 里的滚动速度变更（osu 的绿线 / inherited 继承段）。
    ///
    /// osu!mania 的滚动速度只看继承段：`-100 / beatLength` 就是 SV 倍率，
    /// 红线段（uninherited）只改 BPM，不影响 mania 的下落速度，因此跳过。
    /// </summary>
    public static ScrollPoint[] ParseScrollVelocities(string chartPath)
    {
        var points = new List<ScrollPoint>();
        if (!File.Exists(chartPath)) return points.ToArray();

        try
        {
            bool inTiming = false;
            foreach (var raw in File.ReadLines(chartPath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//")) continue;

                if (line[0] == '[')
                {
                    inTiming = line.StartsWith("[TimingPoints]");
                    continue;
                }
                if (!inTiming) continue;

                var parts = line.Split(',');
                if (parts.Length < 7) continue;
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
                if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLength)) continue;
                if (!int.TryParse(parts[6], out int uninherited)) continue;

                // 只要继承段（绿线）：beatLength 为负数，SV = -100 / beatLength
                if (uninherited != 0) continue;
                if (beatLength >= 0) continue;

                double multiplier = -100.0 / beatLength;
                if (double.IsNaN(multiplier) || double.IsInfinity(multiplier)) continue;
                points.Add(new ScrollPoint(time, multiplier));
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"SV 解析失败 {chartPath}: {e.Message}");
        }

        points.Sort((a, b) => a.Time.CompareTo(b.Time));
        return points.ToArray();
    }

    private static bool TryValue(string line, string key, out string value)
    {
        value = "";
        if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return false;
        int colon = line.IndexOf(':');
        if (colon < 0) return false;
        if (!line.AsSpan(0, colon).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return false;
        value = line[(colon + 1)..].Trim();
        return true;
    }

    private static double Num(string s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>把谱面里写的相对文件名落到实际存在的文件上（容忍子目录、大小写差异）。</summary>
    private static string ResolveFile(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || folder.Length == 0) return "";

        name = name.Replace('\\', '/');
        string direct = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(direct)) return direct;

        string baseName = Path.GetFileName(name);
        string flat = Path.Combine(folder, baseName);
        if (File.Exists(flat)) return flat;

        foreach (var file in Directory.GetFiles(folder))
        {
            if (string.Equals(Path.GetFileName(file), baseName, StringComparison.OrdinalIgnoreCase))
                return file;
        }

        return "";
    }
}
