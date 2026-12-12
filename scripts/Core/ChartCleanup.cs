using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>疑似用来撑谱包容量、而不是给玩家正常游玩的谱面。</summary>
public sealed class ChartCleanupCandidate
{
    public SongSet Song = null!;
    public ChartInfo Chart = null!;
    public int NoteCount;
    public double DurationSec;
    public string Reason = "";
}

/// <summary>
/// 曲库清洁扫描：只识别“极低密度 + 超长空白”的占位谱面。
///
/// 典型例子是 osu 上传大谱包时附带的 1K Marathon：
/// 3 个音符跨越两小时，本身不用于游玩，但会让包里所有难度都被转谱 Mod 处理。
/// 扫描只读取元数据，音符解析也放在调用方后台线程中执行。
/// </summary>
public static class ChartCleanup
{
    private const int MaxPlaceholderNotes = 6;
    private const double MinPlaceholderSeconds = 600; // 10 分钟
    private const double MaxNotesPerSecond = 0.02;

    public static List<ChartCleanupCandidate> FindCandidates(IReadOnlyList<SongSet> songs)
    {
        var result = new List<ChartCleanupCandidate>();
        if (songs == null) return result;

        foreach (var song in songs)
        {
            if (LibraryVisibility.IsSongHidden(song)) continue;

            foreach (var chart in song.Charts)
            {
                if (LibraryVisibility.IsChartHidden(chart) || !CouldBePlaceholder(chart)) continue;

                ChartNote[] notes;
                try { notes = chart.Notes; }
                catch { continue; }

                if (notes.Length == 0 || notes.Length > MaxPlaceholderNotes) continue;

                double first = double.MaxValue;
                double last = double.MinValue;
                foreach (var note in notes)
                {
                    first = Math.Min(first, note.Time);
                    last = Math.Max(last, Math.Max(note.Time, note.EndTime));
                }
                if (!double.IsFinite(first) || !double.IsFinite(last)) continue;

                double noteSpanSec = Math.Max(0, last - first) / 1000.0;
                double durationSec = Math.Max(chart.AudioLength, noteSpanSec);
                if (durationSec < MinPlaceholderSeconds) continue;

                double density = notes.Length / durationSec;
                if (density > MaxNotesPerSecond) continue;

                result.Add(new ChartCleanupCandidate
                {
                    Song = song,
                    Chart = chart,
                    NoteCount = notes.Length,
                    DurationSec = durationSec,
                    Reason = $"{notes.Length} notes / {FormatDuration(durationSec)} / {chart.KeyCount}K",
                });
            }
        }

        return result;
    }

    /// <summary>先用元数据挡掉绝大多数正常谱面，避免扫描时解析整个曲库的音符。</summary>
    private static bool CouldBePlaceholder(ChartInfo chart)
    {
        if (chart == null) return false;
        if (chart.KeyCount <= 1) return true;
        if (chart.AudioLength >= MinPlaceholderSeconds) return true;

        string version = chart.Version ?? "";
        return version.Contains("marathon", StringComparison.OrdinalIgnoreCase)
               || version.Contains("placeholder", StringComparison.OrdinalIgnoreCase)
               || version.Contains("dummy", StringComparison.OrdinalIgnoreCase)
               || version.Contains("spacer", StringComparison.OrdinalIgnoreCase)
               || version.Contains("silence", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        int total = (int)Math.Round(seconds);
        return $"{total / 60}:{total % 60:00}";
    }
}
