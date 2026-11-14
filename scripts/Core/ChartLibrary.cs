using Godot;

using System;
using System.Collections.Generic;
using System.IO;

namespace HelloVSRG.Core;

/// <summary>
/// 谱面库：Mapset/&lt;歌曲文件夹&gt;/{audio, .osu, 背景图}。
/// Mapset 位于可执行文件同级的 Mapset 目录（导出后也在游戏目录里），编辑器内则为项目根下的 Mapset。
/// </summary>
public static class ChartLibrary
{
    public const string MapsetDirName = "Mapset";

    /// <summary>Mapset 的绝对路径。</summary>
    public static string MapsetPath => Path.Combine(ProjectSettings.GlobalizePath("res://"), MapsetDirName);

    /// <summary>扫描 Mapset 下所有歌曲文件夹。</summary>
    public static List<SongSet> Scan()
    {
        var songs = new List<SongSet>();
        string root = MapsetPath;
        Directory.CreateDirectory(root);

        foreach (var folder in Directory.GetDirectories(root))
        {
            var song = LoadSong(folder);
            if (song != null && song.Charts.Count > 0) songs.Add(song);
        }

        DisambiguateNames(songs);

        songs.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return songs;
    }

    /// <summary>
    /// 合辑类 osz 里所有谱面的 Artist/Title 都写成包名，直接显示会是一串重名。
    /// 显示名撞车时改用文件夹名（导入时按真实曲名生成）。
    /// </summary>
    private static void DisambiguateNames(List<SongSet> songs)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
            counts[song.DisplayName] = counts.TryGetValue(song.DisplayName, out int c) ? c + 1 : 1;

        foreach (var song in songs)
        {
            if (counts[song.DisplayName] <= 1) continue;
            song.Title = song.FolderName;
            song.Artist = "";
        }
    }

    private static SongSet? LoadSong(string folder)
    {
        var osuFiles = Directory.GetFiles(folder, "*.osu", SearchOption.TopDirectoryOnly);
        if (osuFiles.Length == 0) return null;

        var song = new SongSet
        {
            FolderPath = folder,
            FolderName = Path.GetFileName(folder),
        };

        foreach (var file in osuFiles)
        {
            var chart = OsuParser.ParseHeaderFile(file);
            if (chart == null) continue;

            chart.AudioPath = EnsureAudioLoaded(chart.AudioPath);
            song.Charts.Add(chart);

            if (song.Title.Length == 0)
            {
                song.Artist = chart.Artist;
                song.Title = chart.Title;
            }

            if (song.BackgroundPath.Length == 0 && chart.BackgroundPath.Length > 0)
                song.BackgroundPath = chart.BackgroundPath;
        }

        if (song.Charts.Count == 0) return null;

        song.Charts.Sort((a, b) =>
        {
            int k = a.KeyCount.CompareTo(b.KeyCount);
            return k != 0 ? k : string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase);
        });

        if (song.BackgroundPath.Length == 0)
            song.BackgroundPath = FindFirstImage(folder);

        return song;
    }

    /// <summary>osu 里的音频常见为 mp3/ogg，Godot 的 LoadFromFile 能直接读；找不到就退回同目录第一个音频文件。</summary>
    private static string EnsureAudioLoaded(string audioPath)
    {
        if (audioPath.Length > 0 && File.Exists(audioPath)) return audioPath;
        return "";
    }

    private static string FindFirstImage(string folder)
    {
        string[] exts = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };
        foreach (var ext in exts)
        {
            var files = Directory.GetFiles(folder, "*" + ext, SearchOption.TopDirectoryOnly);
            if (files.Length > 0) return files[0];
        }
        foreach (var file in Directory.GetFiles(folder))
        {
            if (Array.IndexOf(exts, Path.GetExtension(file).ToLowerInvariant()) >= 0) return file;
        }
        return "";
    }

    /// <summary>按运行时路径加载音频流（支持 mp3 / ogg / wav 原始文件）。</summary>
    public static AudioStream? LoadAudio(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            switch (ext)
            {
                case ".mp3":
                    return AudioStreamMP3.LoadFromFile(path);
                case ".ogg":
                    return AudioStreamOggVorbis.LoadFromFile(path);
                case ".wav":
                    return AudioStreamWav.LoadFromFile(path);
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"音频加载失败 {path}: {e.Message}");
        }

        return null;
    }

    /// <summary>按运行时路径加载图片纹理。</summary>
    public static Texture2D? LoadTexture(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        try
        {
            var image = Image.LoadFromFile(path);
            if (image == null) return null;

            // 背景图也可能超尺寸，超了就缩（否则纹理创建失败会连带渲染报错）
            image = ImageUtil.ClampToMaxSize(image);

            return ImageTexture.CreateFromImage(image);
        }
        catch (Exception e)
        {
            GD.PushWarning($"背景图加载失败 {path}: {e.Message}");
            return null;
        }
    }
}
