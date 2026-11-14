using Godot;

using System.Collections.Generic;

namespace HelloVSRG.Core;

public enum NoteKind
{
    Tap,
    Hold,
}

/// <summary>谱面里的一颗音符。时间单位为毫秒，对应音频播放位置。</summary>
public struct ChartNote
{
    public double Time;
    public double EndTime;
    public int Column;

    public NoteKind Kind;

    public readonly bool IsHold => Kind == NoteKind.Hold;
}

/// <summary>一个难度（对应一个 .osu 文件）。</summary>
public sealed class ChartInfo
{
    public string ChartPath = "";
    public string Artist = "";
    public string Title = "";
    public string Creator = "";
    public string Version = "";
    public int KeyCount = 4;
    public double OverallDifficulty = 8;
    public double PreviewTime = -1;

    /// <summary>音频绝对路径，未找到时为空串。</summary>
    public string AudioPath = "";

    /// <summary>背景图绝对路径，没有时为空串。</summary>
    public string BackgroundPath = "";

    private ChartNote[]? _notes;

    public ChartNote[] Notes => _notes ??= OsuParser.ParseNotes(ChartPath, KeyCount);

    public string DisplayLine => string.IsNullOrEmpty(Artist) ? Title : $"{Artist} - {Title}";

    public string DiffTag => $"[{KeyCount}K] {Version}";
}

/// <summary>一首歌（Mapset 下的一个歌曲文件夹）。</summary>
public sealed class SongSet
{
    public string FolderPath = "";
    public string FolderName = "";
    public string Artist = "";
    public string Title = "";
    public string BackgroundPath = "";
    public List<ChartInfo> Charts = new();

    public string DisplayName => string.IsNullOrEmpty(Artist) ? Title : $"{Artist} - {Title}";
}
