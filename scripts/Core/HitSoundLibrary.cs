using Godot;

using System;
using System.Collections.Generic;
using System.IO;

namespace HelloVSRG.Core;

/// <summary>
/// 打击音素材库：内置合成音、osu!lazer 默认打击音、皮肤/谱面文件夹里的 osu 命名样本。
///
/// osu 命名约定（见 https://osu.ppy.sh/wiki/en/Skinning/Sounds#hitsounds）：
/// 三个样本组 normal / soft / drum，各自有 hitnormal、hitclap、hitfinish、hitwhistle。
/// 查找顺序沿用 lazer HitSampleInfo.LookupNames：带序号 -> 带组名 -> 不带组名。
/// </summary>
public static class HitSoundLibrary
{
    public const string OsuDefaultResourceDir = "res://assets/hitsounds/osu-default";

    /// <summary>内置合成的几套打击音（顺序即设置下拉框顺序）。</summary>
    public static readonly HitSoundSource[] BuiltinSources =
    {
        HitSoundSource.BuiltinClassic,
        HitSoundSource.BuiltinCrisp,
        HitSoundSource.BuiltinWood,
        HitSoundSource.BuiltinDeep,
        HitSoundSource.BuiltinGlass,
    };

    /// <summary>设置界面下拉框的全部选项（与枚举值顺序一致）。</summary>
    public static readonly HitSoundSource[] AllSources =
    {
        HitSoundSource.BuiltinClassic,
        HitSoundSource.BuiltinCrisp,
        HitSoundSource.BuiltinWood,
        HitSoundSource.BuiltinDeep,
        HitSoundSource.BuiltinGlass,
        HitSoundSource.Skin,
        HitSoundSource.OsuDefault,
        HitSoundSource.None,
    };

    /// <summary>选歌界面「谱面设置」下拉框的四个选项，顺序与枚举值一致。</summary>
    public static readonly ChartHitSoundMode[] AllChartModes =
    {
        ChartHitSoundMode.Chart,
        ChartHitSoundMode.Settings,
        ChartHitSoundMode.Skin,
        ChartHitSoundMode.None,
    };

    /// <summary>osu 皮肤/谱面里所有可识别的打击音文件名主体（不含扩展名）。</summary>
    private static readonly string[] AllHitSoundNames =
    {
        "hitnormal", "hitclap", "hitfinish", "hitwhistle",
        "slidertick", "sliderslide", "sliderwhistle",
    };

    private static readonly Dictionary<HitSoundSource, AudioStream> BuiltinStreams = new();
    private static readonly Dictionary<string, AudioStream?> OsuDefaultStreams = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, AudioStream?> FileStreams = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Dictionary<string, string>> SkinFileMaps = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Dictionary<string, string>> FolderFileMaps = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsBuiltinSource(HitSoundSource source)
        => source is >= HitSoundSource.BuiltinClassic and <= HitSoundSource.BuiltinGlass;

    /// <summary>设置界面 ComboBox 用到的本地化 key。</summary>
    public static string DisplayKey(HitSoundSource source) => source switch
    {
        HitSoundSource.BuiltinClassic => "hitSound.builtinClassic",
        HitSoundSource.BuiltinCrisp => "hitSound.builtinCrisp",
        HitSoundSource.BuiltinWood => "hitSound.builtinWood",
        HitSoundSource.BuiltinDeep => "hitSound.builtinDeep",
        HitSoundSource.BuiltinGlass => "hitSound.builtinGlass",
        HitSoundSource.Skin => "hitSound.skin",
        HitSoundSource.OsuDefault => "hitSound.osuDefault",
        HitSoundSource.None => "hitSound.none",
        _ => "hitSound.builtinClassic",
    };

    public static string ChartModeDisplayKey(ChartHitSoundMode mode) => mode switch
    {
        ChartHitSoundMode.Chart => "chartHitSound.chart",
        ChartHitSoundMode.Settings => "chartHitSound.settings",
        ChartHitSoundMode.Skin => "chartHitSound.skin",
        ChartHitSoundMode.None => "chartHitSound.none",
        _ => "chartHitSound.settings",
    };

    /// <summary>取一套内置合成打击音（每套只有一声，统一用于所有音符）。</summary>
    public static AudioStream? GetBuiltinStream(HitSoundSource source)
    {
        if (!IsBuiltinSource(source)) return null;
        if (BuiltinStreams.TryGetValue(source, out var cached)) return cached;

        AudioStream stream = source switch
        {
            HitSoundSource.BuiltinClassic => HelloVSRG.UI.HitSfx.BuildClick(880f, 0.055f, 0.35f),
            HitSoundSource.BuiltinCrisp => HelloVSRG.UI.HitSfx.BuildClick(1320f, 0.032f, 0.30f),
            HitSoundSource.BuiltinWood => HelloVSRG.UI.HitSfx.BuildClick(480f, 0.075f, 0.45f),
            HitSoundSource.BuiltinDeep => HelloVSRG.UI.HitSfx.BuildClick(300f, 0.095f, 0.55f),
            HitSoundSource.BuiltinGlass => HelloVSRG.UI.HitSfx.BuildClick(1760f, 0.028f, 0.28f),
            _ => HelloVSRG.UI.HitSfx.BuildClick(880f, 0.055f, 0.35f),
        };
        BuiltinStreams[source] = stream;
        return stream;
    }

    /// <summary>设置界面「试听」用：按当前选择的音源取一声（非 osu 谱面用的默认优先级）。</summary>
    public static AudioStream? GetPreviewStream(HitSoundSource source, SkinInfo? skin)
    {
        if (source == HitSoundSource.None) return null;
        if (IsBuiltinSource(source)) return GetBuiltinStream(source);
        if (source == HitSoundSource.Skin) return GetSkinFallbackStream(skin) ?? GetOsuDefaultFallbackStream();
        return GetOsuDefaultFallbackStream();
    }

    /// <summary>
    /// 非 osu 谱面使用 osu 系音源时的默认回退顺序：
    /// normal-hitnormal -> soft-hitnormal -> drum-hitnormal（后面的看皮肤里有没有）。
    /// </summary>
    public static AudioStream? GetSkinFallbackStream(SkinInfo? skin)
    {
        if (skin is not { IsDefault: false }) return null;
        foreach (string bank in new[] { "normal", "soft", "drum" })
        {
            var stream = GetSkinSample(skin, bank, "hitnormal", 0);
            if (stream != null) return stream;
        }
        return null;
    }

    public static AudioStream? GetOsuDefaultFallbackStream()
    {
        foreach (string bank in new[] { "normal", "soft", "drum" })
        {
            var stream = GetOsuDefaultStream(bank, "hitnormal", 0);
            if (stream != null) return stream;
        }
        return null;
    }

    /// <summary>osu!lazer 默认打击音（来自 ppy/osu-resources 的 Gameplay 样本）。</summary>
    public static AudioStream? GetOsuDefaultStream(string bank, string name, int sampleIndex)
    {
        string cacheKey = $"{bank}/{name}/{sampleIndex}";
        if (OsuDefaultStreams.TryGetValue(cacheKey, out var cached)) return cached;

        AudioStream? result = null;
        foreach (string candidate in CandidateNames(bank, name, sampleIndex))
        {
            string path = $"{OsuDefaultResourceDir}/{candidate}.wav";
            if (!ResourceLoader.Exists(path)) continue;
            result = ResourceLoader.Load<AudioStream>(path);
            if (result != null) break;
        }

        OsuDefaultStreams[cacheKey] = result;
        return result;
    }

    /// <summary>从皮肤文件夹里按 osu 命名找一份打击音，找不到返回 null。</summary>
    public static AudioStream? GetSkinSample(SkinInfo? skin, string bank, string name, int sampleIndex)
    {
        if (skin is not { IsDefault: false } || skin.FolderPath.Length == 0) return null;
        var files = GetSkinFileMap(skin);
        foreach (string candidate in CandidateNames(bank, name, sampleIndex))
        {
            if (!files.TryGetValue(candidate, out string? fullPath)) continue;
            var stream = LoadAudioFile(fullPath);
            if (stream != null) return stream;
        }
        return null;
    }

    /// <summary>从谱面所在文件夹里按 osu 命名找一份谱面自带打击音。</summary>
    public static AudioStream? GetBeatmapSample(ChartInfo chart, string bank, string name, int sampleIndex, string? filename)
    {
        string folder = Path.GetDirectoryName(chart.ChartPath) ?? "";
        if (folder.Length == 0) return null;
        var files = GetFolderFileMap(folder);

        if (!string.IsNullOrWhiteSpace(filename))
        {
            string file = filename.Replace('\\', '/');
            string fileName = Path.GetFileName(file);
            if (files.TryGetValue(fileName, out string? direct)) return LoadAudioFile(direct);
            string stem = Path.GetFileNameWithoutExtension(fileName);
            if (files.TryGetValue(stem, out direct)) return LoadAudioFile(direct);
        }

        foreach (string candidate in CandidateNames(bank, name, sampleIndex))
        {
            if (files.TryGetValue(candidate, out string? fullPath))
            {
                var stream = LoadAudioFile(fullPath);
                if (stream != null) return stream;
            }
        }
        return null;
    }

    /// <summary>是不是 osu 的打击音样本文件名（供 .osk 导入过滤用，各种 hit 声音都算）。</summary>
    public static bool IsHitSoundFileName(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        while (stem.Length > 0 && char.IsDigit(stem[^1])) stem = stem[..^1];
        foreach (string name in AllHitSoundNames)
            if (stem.EndsWith(name, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>皮肤重新加载/清缓存时调用。</summary>
    public static void ClearCaches()
    {
        OsuDefaultStreams.Clear();
        FileStreams.Clear();
        SkinFileMaps.Clear();
        FolderFileMaps.Clear();
    }

    private static IEnumerable<string> CandidateNames(string bank, string name, int sampleIndex)
    {
        if (sampleIndex >= 2) yield return $"{bank}-{name}{sampleIndex}";
        yield return $"{bank}-{name}";
        yield return name;
    }

    private static Dictionary<string, string> GetSkinFileMap(SkinInfo skin)
    {
        if (SkinFileMaps.TryGetValue(skin.FolderPath, out var map)) return map;
        map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in skin.Ini.Files)
        {
            string file = pair.Key.Replace('\\', '/');
            string stem = Path.GetFileNameWithoutExtension(file);
            if (stem.Length == 0) continue;
            map[stem] = Path.Combine(skin.FolderPath, pair.Value.Replace('/', Path.DirectorySeparatorChar));
        }
        SkinFileMaps[skin.FolderPath] = map;
        return map;
    }

    private static Dictionary<string, string> GetFolderFileMap(string folder)
    {
        if (FolderFileMaps.TryGetValue(folder, out var map)) return map;
        map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string file in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(file);
                map[name] = file;
                map[Path.GetFileNameWithoutExtension(name)] = file;
            }
        }
        catch
        {
            // 目录读不到时给空表，调用方会回退到 osu 默认音。
        }
        FolderFileMaps[folder] = map;
        return map;
    }

    private static AudioStream? LoadAudioFile(string path)
    {
        if (FileStreams.TryGetValue(path, out var cached)) return cached;
        AudioStream? stream = null;
        try
        {
            if (File.Exists(path))
            {
                // 占位文件一般只有几十字节，直接跳过
                if (new FileInfo(path).Length < 256) return null;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                stream = ext switch
                {
                    ".wav" => AudioStreamWav.LoadFromFile(path),
                    ".ogg" => AudioStreamOggVorbis.LoadFromFile(path),
                    ".mp3" => AudioStreamMP3.LoadFromFile(path),
                    _ => null,
                };
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"打击音加载失败 {path}: {e.Message}");
        }
        FileStreams[path] = stream;
        return stream;
    }
}
