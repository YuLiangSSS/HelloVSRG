using Godot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
        try
        {
            var fileInfo = new FileInfo(chartPath);
            if (fileInfo.Exists)
            {
                info.FileMtimeTicks = fileInfo.LastWriteTimeUtc.Ticks;
                info.FileSizeBytes = fileInfo.Length;
                info.HasFileMetadata = true;
            }
        }
        catch
        {
            // 文件系统偶发失败时留空，ChartDifficulty 会按需回退到实时读取。
        }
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
                    else if (TryValue(line, "SampleSet", out var sampleSet)) info.DefaultSampleSet = ParseSampleSet(sampleSet);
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
            string section = "";
            int defaultSampleSet = 1;
            var timingPoints = new List<HitSoundTimingPoint>();

            foreach (var raw in File.ReadLines(chartPath))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    section = line.Trim('[', ']');
                    continue;
                }
                if (line.StartsWith("//")) continue;

                if (section == "General")
                {
                    if (TryValue(line, "SampleSet", out var sampleSet)) defaultSampleSet = ParseSampleSet(sampleSet);
                    continue;
                }
                if (section == "TimingPoints")
                {
                    var tp = line.Split(',');
                    if (tp.Length < 5) continue;
                    if (!double.TryParse(tp[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double tpTime)) continue;
                    int.TryParse(tp[3], out int tpSet);
                    int.TryParse(tp[4], out int tpIndex);
                    int tpVolume = 0;
                    if (tp.Length > 5) int.TryParse(tp[5], out tpVolume);
                    timingPoints.Add(new HitSoundTimingPoint(tpTime, tpSet, tpIndex, tpVolume));
                    continue;
                }
                if (section != "HitObjects") continue;

                var parts = line.Split(',');
                if (parts.Length < 5) continue;
                if (!int.TryParse(parts[0], out int x)) continue;
                if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
                if (!int.TryParse(parts[3], out int type)) continue;

                int column = (int)((long)Math.Clamp(x, 0, 511) * keyCount / 512);
                column = Math.Clamp(column, 0, keyCount - 1);

                bool isHold = (type & 128) != 0;
                double endTime = time;
                string sampleField = "";

                if (isHold)
                {
                    if (parts.Length < 6) continue;
                    var head = parts[5].Split(':');
                    if (!double.TryParse(head[0], NumberStyles.Float, CultureInfo.InvariantCulture, out endTime)) continue;
                    if (endTime <= time + 1) isHold = false; // 长度异常的长条按普通点击处理
                    if (head.Length > 1) sampleField = string.Join(':', head.Skip(1));
                }
                else if (parts.Length > 5)
                {
                    sampleField = parts[5];
                }

                int hitSoundValue = 0;
                if (parts.Length > 4) int.TryParse(parts[4], out hitSoundValue);

                var sample = ParseHitSample(sampleField);
                var timing = FindTimingPoint(timingPoints, time);
                int bank = sample.NormalSet > 0 ? sample.NormalSet
                    : timing.SampleSet > 0 ? timing.SampleSet : defaultSampleSet;
                if (bank < 1 || bank > 3) bank = 1;
                int additionBank = sample.AdditionSet > 0 ? sample.AdditionSet : bank;
                if (additionBank < 1 || additionBank > 3) additionBank = bank;
                int sampleIndex = sample.SampleIndex > 0 ? sample.SampleIndex : timing.SampleIndex;
                int volume = sample.Volume > 0 ? sample.Volume
                    : timing.Volume > 0 ? timing.Volume : 100;

                notes.Add(new ChartNote
                {
                    Time = time,
                    EndTime = isHold ? endTime : time,
                    Column = column,
                    Kind = isHold ? NoteKind.Hold : NoteKind.Tap,
                    HitSound = new NoteHitSound
                    {
                        Flags = (HitSoundFlags)hitSoundValue,
                        Bank = bank,
                        AdditionBank = additionBank,
                        SampleIndex = sampleIndex,
                        Volume = Math.Clamp(volume, 0, 100),
                        Filename = sample.Filename,
                    },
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

    private readonly record struct HitSoundTimingPoint(double Time, int SampleSet, int SampleIndex, int Volume);

    private readonly record struct HitSampleField(int NormalSet, int AdditionSet, int SampleIndex, int Volume, string Filename);

    private static HitSampleField ParseHitSample(string field)
    {
        if (string.IsNullOrWhiteSpace(field)) return default;
        var parts = field.Split(':');
        int IntAt(int i) => i < parts.Length && int.TryParse(parts[i], out int v) ? v : 0;
        return new HitSampleField(IntAt(0), IntAt(1), IntAt(2), IntAt(3),
            parts.Length > 4 ? parts[4].Trim() : "");
    }

    private static HitSoundTimingPoint FindTimingPoint(List<HitSoundTimingPoint> points, double time)
    {
        HitSoundTimingPoint best = default;
        bool found = false;
        foreach (var point in points)
        {
            if (point.Time > time) continue;
            if (found && point.Time < best.Time) continue;
            best = point;
            found = true;
        }
        return best;
    }

    private static int ParseSampleSet(string value)
    {
        string text = value.Trim().ToLowerInvariant();
        if (text == "normal") return 1;
        if (text == "soft") return 2;
        if (text == "drum") return 3;
        return int.TryParse(text, out int number) && number is >= 0 and <= 3 ? number : 0;
    }

    /// <summary>
    /// 解析 [TimingPoints]，计算「实际滚动速度」的变更点，语义与 osu!mania 一致：
    ///
    /// - **红线（uninherited）**：beatLength = 每拍毫秒数 → BPM = 60000 / beatLength。
    ///   BPM 越高，音符下落越快（和 osu 一样）。
    /// - **绿线（inherited）**：beatLength 为负数，SV = -100 / beatLength，在当前 BPM 上再乘一个倍率。
    /// - 因此实际速度因子 = (基准BPM / 当前BPM) × SV；只有红绿线配合（绿线 SV 抵消 BPM 变化）时速度才保持恒定。
    ///
    /// 返回的相对倍率以谱面**第一条红线**的 BPM 为基准（1.0）；没有红线时只按 SV 计算。
    /// </summary>
    public static ScrollPoint[] ParseScrollVelocities(string chartPath)
    {
        var raw = new List<(double Time, double BeatLength, bool Uninherited)>();
        if (!File.Exists(chartPath)) return Array.Empty<ScrollPoint>();

        try
        {
            bool inTiming = false;
            foreach (var lineRaw in File.ReadLines(chartPath))
            {
                var line = lineRaw.Trim();
                if (line.Length == 0 || line.StartsWith("//")) continue;

                if (line[0] == '[')
                {
                    inTiming = line.StartsWith("[TimingPoints]");
                    continue;
                }
                if (!inTiming) continue;

                var parts = line.Split(',');
                if (parts.Length < 2) continue;
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
                if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLength)) continue;

                bool uninherited = true;
                if (parts.Length >= 7 && int.TryParse(parts[6], out int flag)) uninherited = flag != 0;

                raw.Add((time, beatLength, uninherited));
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"时机点解析失败 {chartPath}: {e.Message}");
        }

        if (raw.Count == 0) return Array.Empty<ScrollPoint>();

        // 按时间稳定排序（同一时刻保持文件顺序：通常红线在前、绿线在后）
        var ordered = raw.OrderBy(p => p.Time).ToList();

        // 基准 BPM：取时间最早的一条有效红线；没有红线时用 500ms/拍（120 BPM）作为参考
        double baseBeat = 0;
        foreach (var p in ordered)
        {
            if (p.Uninherited && p.BeatLength > 0)
            {
                baseBeat = p.BeatLength;
                break;
            }
        }
        if (baseBeat <= 0) baseBeat = 500;

        var points = new List<ScrollPoint>();
        double currentBeat = baseBeat;
        double currentSv = 1.0;
        double lastFactor = 1.0;

        foreach (var p in ordered)
        {
            if (p.Uninherited)
            {
                if (p.BeatLength > 0) currentBeat = p.BeatLength;
            }
            else
            {
                if (p.BeatLength >= 0) continue;
                currentSv = -100.0 / p.BeatLength;
            }

            double factor = baseBeat / currentBeat * currentSv;
            if (double.IsNaN(factor) || double.IsInfinity(factor)) continue;

            // 只有变化超过阈值才记录，避免谱面里有大量 1.0 的绿线产生无意义节点
            if (Math.Abs(factor - lastFactor) <= 0.0005) continue;
            points.Add(new ScrollPoint(p.Time, factor));
            lastFactor = factor;
        }

        return points.ToArray();
    }

    /// <summary>解析 [TimingPoints] 中红线（uninherited）的节拍长度，供 LN 类 Mod 计算拍长。</summary>
    public static (double Time, double BeatLength)[] ParseBeatLengths(string chartPath)
    {
        var points = new List<(double Time, double BeatLength)>();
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
                if (!int.TryParse(parts[6], out int uninherited) || uninherited == 0) continue;
                if (beatLength <= 0) continue;

                points.Add((time, beatLength));
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"节拍解析失败 {chartPath}: {e.Message}");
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
