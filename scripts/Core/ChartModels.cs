using Godot;

using System;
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

    /// <summary>这个音符的 osu 打击音设置（HitObjects 的 hitSound/hitSample）。</summary>
    public NoteHitSound HitSound;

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

    /// <summary>扫描时缓存的谱面文件元数据，避免难度查询反复做 FileInfo 系统调用。</summary>
    public bool HasFileMetadata;
    public long FileMtimeTicks;
    public long FileSizeBytes;

    /// <summary>HP 消耗（osu 的 HPDrainRate，0~10）。仅 osu 谱面有意义。</summary>
    public double HpDrain = -1;

    /// <summary>谱面来源格式（目前只有 osu）。</summary>
    public bool IsOsu = true;

    /// <summary>[General] SampleSet 的默认样本组：1 normal / 2 soft / 3 drum。</summary>
    public int DefaultSampleSet = 1;

    /// <summary>osu 谱面的 MD5（lazer 收藏夹 BeatmapMD5Hashes 用）。</summary>
    public string MD5Hash = "";

    /// <summary>
    /// 这个谱面所属的「歌曲文件夹」根路径（Mapset / 外部 osu 文件夹 / lazer realm）。
    /// 难度缓存按它分库，每个歌曲文件夹对应一个独立的 SQLite 文件。
    /// </summary>
    public string SourceFolderPath = "";

    public double PreviewTime = -1;

    /// <summary>音频总时长（秒），扫描时读取，未知为 0。</summary>
    public double AudioLength;

    /// <summary>音频绝对路径，未找到时为空串。</summary>
    public string AudioPath = "";

    /// <summary>背景图绝对路径，没有时为空串。</summary>
    public string BackgroundPath = "";

    private ChartNote[]? _notes;

    public ChartNote[] Notes => _notes ??= OsuParser.ParseNotes(ChartPath, KeyCount);

    private ScrollPoint[]? _scrollPoints;

    /// <summary>谱面的 SV 变更点（osu 绿线）。没有时为空数组。</summary>
    public ScrollPoint[] ScrollVelocities
        => _scrollPoints ??= ChartPath.Length == 0 ? Array.Empty<ScrollPoint>() : OsuParser.ParseScrollVelocities(ChartPath);

    private SvTimeline? _svTimeline;

    /// <summary>渲染用的滚动速度时间轴（无 SV 时是平直时间轴）。</summary>
    public SvTimeline ScrollTimeline
        => _svTimeline ??= ScrollVelocities.Length == 0 ? SvTimeline.Flat : SvTimeline.From(ScrollVelocities);

    /// <summary>谱面是否含 SV 变速。</summary>
    public bool HasSv => ScrollVelocities.Length > 0;

    private ChartTiming? _timing;

    /// <summary>谱面的红线节拍信息（LN 类 Mod 用）。</summary>
    public ChartTiming Timing => _timing ??= ChartTiming.FromChart(this);

    /// <summary>普通音符（点按）数量。</summary>
    public int NoteCount
    {
        get
        {
            int n = 0;
            foreach (var note in Notes) if (!note.IsHold) n++;
            return n;
        }
    }

    /// <summary>长条（长按）音符数量。</summary>
    public int LongNoteCount
    {
        get
        {
            int n = 0;
            foreach (var note in Notes) if (note.IsHold) n++;
            return n;
        }
    }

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
    /// <summary>可选的曲库展示名覆盖。保留谱面原始元数据供判定和编辑功能使用。</summary>
    public string? DisplayTitleOverride;
    /// <summary>null 表示使用原始艺术家，空字符串表示展示时隐藏艺术家。</summary>
    public string? DisplayArtistOverride;
    public string BackgroundPath = "";
    public List<ChartInfo> Charts = new();

    /// <summary>最近一次游玩的时间（UTC，未玩过为 0）。</summary>
    public DateTime LastPlayedUtc;

    /// <summary>注册/导入时间（UTC，用于「最近导入」排序）。</summary>
    public DateTime AddedUtc;

    /// <summary>来源文件夹（显示用：Mapset 或某个外部文件夹）。</summary>
    public string SourceRoot = "";

    /// <summary>来源歌曲文件夹的绝对路径（难度 SQLite 分库用；不是单曲文件夹）。</summary>
    public string SourceFolderPath = "";

    /// <summary>列表 / 标题栏实际显示的曲名（可被合辑去重覆盖）。</summary>
    public string DisplayTitle => DisplayTitleOverride ?? Title;

    /// <summary>列表 / 标题栏实际显示的艺术家（空串表示隐藏）。</summary>
    public string DisplayArtist => DisplayArtistOverride ?? Artist;

    public string DisplayName
        => string.IsNullOrEmpty(DisplayArtist) ? DisplayTitle : $"{DisplayArtist} - {DisplayTitle}";

    /// <summary>
    /// 曲名/艺术家优先取谱面文件里的原始元数据；某些合辑或旧文件夹会把
    /// SongSet.Title 改成文件夹名，不能拿它做首字母分组。
    /// </summary>
    public string GroupTitle
    {
        get
        {
            if (DisplayTitleOverride != null) return DisplayTitleOverride;
            foreach (var chart in Charts)
                if (!string.IsNullOrWhiteSpace(chart.Title)) return chart.Title.Trim();
            return Title;
        }
    }

    public string GroupArtist
    {
        get
        {
            if (DisplayArtistOverride != null) return DisplayArtistOverride;
            foreach (var chart in Charts)
                if (!string.IsNullOrWhiteSpace(chart.Artist)) return chart.Artist.Trim();
            return Artist;
        }
    }

    /// <summary>标题首字母（用于按字母分组，非字母归到 #）。</summary>
    public string TitleInitial
    {
        get
        {
            string t = GroupTitle.TrimStart();
            if (t.Length == 0) return "#";

            char c = char.ToUpperInvariant(t[0]);
            // 只保留 A-Z；中文/数字/符号统一归到 #
            return c >= 'A' && c <= 'Z' ? c.ToString() : "#";
        }
    }

    /// <summary>艺术家首字母（用于按艺术家分组，非字母归到 #）。</summary>
    public string ArtistInitial
    {
        get
        {
            string a = GroupArtist.TrimStart();
            if (a.Length == 0) return "#";

            char c = char.ToUpperInvariant(a[0]);
            return c >= 'A' && c <= 'Z' ? c.ToString() : "#";
        }
    }

    /// <summary>该歌里所有难度支持的键数集合。</summary>
    public HashSet<int> KeyModes
    {
        get
        {
            var set = new HashSet<int>();
            foreach (var c in Charts) set.Add(c.KeyCount);
            return set;
        }
    }
}
