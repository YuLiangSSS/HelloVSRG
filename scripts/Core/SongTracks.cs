using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>谱包里的一个「曲目」：共用同一音频文件的一组难度谱面的代表。</summary>
public readonly record struct SongTrack(SongSet Song, ChartInfo Chart);

/// <summary>
/// 「曲目」分组：同一个谱包（SongSet）里，共用同一音频文件的多个难度属于同一首歌；
/// 一个文件夹里有多首不同音频的合辑谱包会拆成多个 SongTrack，切歌按它来而不是按难度谱面。
/// </summary>
public static class SongTracks
{
    /// <summary>把整个曲库按「谱包 → 曲目」顺序摊平成曲目列表（同一曲目只保留第一个难度作代表）。</summary>
    public static List<SongTrack> Flatten(IReadOnlyList<SongSet> library)
    {
        var tracks = new List<SongTrack>();
        foreach (var song in library)
            Append(song, tracks);
        return tracks;
    }

    /// <summary>把一个谱包里的曲目追加到列表（按原难度顺序，首次遇到某音频时作为该曲目代表）。</summary>
    public static void Append(SongSet song, List<SongTrack> tracks)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chart in song.Charts)
        {
            // 没有音频的谱面（例如纯 Metadata 难度）不能播放，也不该占一个曲目位。
            if (string.IsNullOrEmpty(chart.AudioPath)) continue;
            if (!seen.Add(chart.AudioPath)) continue;
            tracks.Add(new SongTrack(song, chart));
        }
    }

    /// <summary>两张谱面是否属于同一首歌（同音频即同一首歌）。</summary>
    public static bool IsSameChart(ChartInfo? a, ChartInfo? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (a.AudioPath.Length > 0 && b.AudioPath.Length > 0)
            return string.Equals(a.AudioPath, b.AudioPath, StringComparison.OrdinalIgnoreCase);
        return string.Equals(a.ChartPath, b.ChartPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>曲目在摊平列表中的下标；找不到时退回同谱包第一个曲目，找不到谱包返回 -1。</summary>
    public static int IndexOf(IReadOnlyList<SongTrack> tracks, SongSet song, ChartInfo? chart)
    {
        int fallback = -1;
        for (int i = 0; i < tracks.Count; i++)
        {
            if (!string.Equals(tracks[i].Song.FolderPath, song.FolderPath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (fallback < 0) fallback = i;
            if (chart != null && IsSameChart(tracks[i].Chart, chart)) return i;
        }
        return fallback;
    }

    /// <summary>一个曲目包含多少张难度谱面（同音频的谱面数）。</summary>
    public static int CountCharts(SongTrack track)
    {
        int count = 0;
        foreach (var chart in track.Song.Charts)
            if (IsSameChart(chart, track.Chart)) count++;
        return count;
    }

    /// <summary>曲目显示名：单曲目谱包用谱包名；合辑谱包的曲目名在 Version 里。</summary>
    public static string DisplayName(SongTrack track)
    {
        if (CountTracks(track.Song) <= 1) return track.Song.DisplayName;
        string version = track.Chart.Version.Trim();
        return version.Length > 0 ? version : track.Song.DisplayName;
    }

    /// <summary>曲目标题（不含艺术家）：单曲目谱包用原有 DisplayTitle，合辑谱包用 Version 里的曲目名。</summary>
    public static string DisplayTitle(SongTrack track)
    {
        if (CountTracks(track.Song) <= 1) return track.Song.DisplayTitle;
        string version = track.Chart.Version.Trim();
        return version.Length > 0 ? version : track.Song.DisplayTitle;
    }

    private static int CountTracks(SongSet song)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chart in song.Charts)
            if (!string.IsNullOrEmpty(chart.AudioPath)) seen.Add(chart.AudioPath);
        return seen.Count;
    }
}
