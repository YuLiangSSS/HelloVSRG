using Realms;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HelloVSRG.Core;

public sealed class LazerSongChart
{
    public string Version = "Normal";
    public int KeyCount = 4;
    public double OverallDifficulty = 8;
    public double HpDrain = 7;
    public string Title = "";
    public string Artist = "";
    public string Creator = "";
    public string AudioName = "";
    public string BackgroundName = "";
    public string OsuFilename = "";
    public string OsuHash = "";
    public double LengthMs;
    public double Bpm;
    public int PreviewTime = -1;
    public int TotalObjects;
}

public sealed class LazerSong
{
    public string Title = "";
    public string Artist = "";
    public readonly List<LazerSongChart> Charts = new();

    /// <summary>文件名（相对，和 .osu 引用一致）→ 内容。</summary>
    public readonly List<(string Filename, byte[] Data)> Files = new();
}

/// <summary>
/// 把一个导入歌曲写入 lazer 数据目录：把文件落到 files/ 内容库，并在指定 realm 里新增
/// BeatmapSet / Beatmap 等谱面记录（动态模式，兼容官方与 ez2lazer 的 schema）。
/// 只写谱面相关对象，不动皮肤、成绩、设置。
/// </summary>
public static class LazerRealmWriter
{
    public static string Sha256(byte[] data)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(data)).ToLowerInvariant();
    }

    public static string StoragePath(string filesDir, string hash)
        => Path.Combine(filesDir, hash[..1], hash[..Math.Min(2, hash.Length)], hash);

    /// <summary>把这首歌写入一个 realm。返回错误信息（null = 成功）。</summary>
    public static string? WriteSong(string realmPath, LazerSong song)
    {
        string dataDir = Path.GetDirectoryName(Path.GetFullPath(realmPath)) ?? "";
        string filesDir = Path.Combine(dataDir, "files");

        // 1) 落文件到 lazer 的 files 内容库
        try
        {
            Directory.CreateDirectory(filesDir);
            foreach (var (_, bytes) in song.Files)
            {
                string hash = Sha256(bytes);
                string path = StoragePath(filesDir, hash);
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                }
            }
        }
        catch (Exception e) { return Loc.T("lazer.writeFileFailed", e.Message); }

        // 2) 写 realm 记录（写前留一份一次性备份，避免意外损坏用户数据库）
        try
        {
            string backup = realmPath + ".hellovsrg.bak";
            if (!File.Exists(backup))
            {
                try { File.Copy(realmPath, backup, false); } catch { }
            }

            using var realm = Realm.GetInstance(new RealmConfiguration(realmPath) { IsDynamic = true });

            IRealmObject? maniaRuleset = null;
            foreach (var r in realm.DynamicApi.All("Ruleset"))
                if (r.DynamicApi.Get<string>("ShortName") == "mania") { maniaRuleset = r; break; }

            var existingHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in realm.DynamicApi.All("Beatmap"))
            {
                string h = SafeStr(b, "Hash");
                if (h.Length > 0) existingHashes.Add(h);
            }

            var charts = song.Charts.FindAll(c => !existingHashes.Contains(c.OsuHash));
            if (charts.Count == 0) return null; // 已存在，跳过

            realm.Write(() =>
            {
                var set = realm.DynamicApi.CreateObject("BeatmapSet", Guid.NewGuid());
                SafeSet(set, "OnlineID", (long)-1);
                SafeSet(set, "Status", (long)-3);
                SafeSet(set, "DeletePending", false);
                SafeSet(set, "Protected", false);
                SafeSet(set, "DateAdded", DateTimeOffset.Now);

                // 每个不同文件名建立一个 RealmNamedFileUsage
                var filesList = set.DynamicApi.GetList<IRealmObjectBase>("Files");
                var addedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (filename, bytes) in song.Files)
                {
                    if (!addedNames.Add(filename)) continue;
                    string hash = Sha256(bytes);
                    var file = realm.DynamicApi.Find("File", hash) ?? realm.DynamicApi.CreateObject("File", hash);
                    var usage = realm.DynamicApi.AddEmbeddedObjectToList(filesList);
                    SafeSet(usage, "Filename", filename);
                    SafeSet(usage, "File", RealmValue.Object(file));
                }

                var mapsList = set.DynamicApi.GetList<IRealmObjectBase>("Beatmaps");
                foreach (var chart in charts)
                {
                    var b = realm.DynamicApi.CreateObject("Beatmap", Guid.NewGuid());
                    SafeSet(b, "DifficultyName", chart.Version);
                    SafeSet(b, "OnlineID", (long)0);
                    SafeSet(b, "Status", (long)-3);
                    SafeSet(b, "Hash", chart.OsuHash);
                    SafeSet(b, "MD5Hash", chart.OsuHash);
                    SafeSet(b, "StarRating", 0.0);
                    SafeSet(b, "BPM", chart.Bpm);
                    SafeSet(b, "Length", chart.LengthMs);
                    SafeSet(b, "TotalObjectCount", (long)chart.TotalObjects);
                    SafeSet(b, "EndTimeObjectCount", (long)chart.TotalObjects);
                    SafeSet(b, "Hidden", false);
                    SafeSet(b, "BeatDivisor", (long)4);
                    SafeSet(b, "BeatmapSet", RealmValue.Object(set));
                    if (maniaRuleset != null) SafeSet(b, "Ruleset", RealmValue.Object(maniaRuleset));

                    var diff = realm.DynamicApi.CreateEmbeddedObjectForProperty(b, "Difficulty");
                    SafeSet(diff, "DrainRate", (float)chart.HpDrain);
                    SafeSet(diff, "CircleSize", (float)chart.KeyCount);
                    SafeSet(diff, "OverallDifficulty", (float)chart.OverallDifficulty);
                    SafeSet(diff, "ApproachRate", 5f);
                    SafeSet(diff, "SliderMultiplier", 1.4d);
                    SafeSet(diff, "SliderTickRate", 1.0d);

                    var meta = realm.DynamicApi.CreateObject("BeatmapMetadata");
                    SafeSet(meta, "Title", chart.Title);
                    SafeSet(meta, "TitleUnicode", chart.Title);
                    SafeSet(meta, "Artist", chart.Artist);
                    SafeSet(meta, "ArtistUnicode", chart.Artist);
                    SafeSet(meta, "Source", "");
                    SafeSet(meta, "Tags", "");
                    SafeSet(meta, "PreviewTime", (long)chart.PreviewTime);
                    SafeSet(meta, "AudioFile", chart.AudioName);
                    SafeSet(meta, "BackgroundFile", chart.BackgroundName);
                    SafeSet(b, "Metadata", RealmValue.Object(meta));

                    var us = realm.DynamicApi.CreateEmbeddedObjectForProperty(b, "UserSettings");
                    SafeSet(us, "Offset", 0.0d);

                    mapsList.Add(b);
                }
            });

            return null;
        }
        catch (Exception e)
        {
            return Loc.T("lazer.writeRealmFailed", Path.GetFileName(realmPath), e.Message);
        }
    }

    private static string SafeStr(IRealmObjectBase? obj, string prop)
    {
        if (obj == null) return "";
        try { return obj.DynamicApi.Get<string>(prop) ?? ""; } catch { return ""; }
    }

    private static void SafeSet(IRealmObjectBase obj, string prop, RealmValue value)
    {
        try { obj.DynamicApi.Set(prop, value); } catch { /* 该版本没有这个字段就跳过 */ }
    }

    private static void SafeSet(IRealmObjectBase obj, string prop, string value) => SafeSet(obj, prop, (RealmValue)value);
    private static void SafeSet(IRealmObjectBase obj, string prop, long value) => SafeSet(obj, prop, (RealmValue)value);
    private static void SafeSet(IRealmObjectBase obj, string prop, double value) => SafeSet(obj, prop, (RealmValue)value);
    private static void SafeSet(IRealmObjectBase obj, string prop, float value) => SafeSet(obj, prop, (RealmValue)value);
    private static void SafeSet(IRealmObjectBase obj, string prop, bool value) => SafeSet(obj, prop, (RealmValue)value);
    private static void SafeSet(IRealmObjectBase obj, string prop, DateTimeOffset value) => SafeSet(obj, prop, (RealmValue)value);
}
