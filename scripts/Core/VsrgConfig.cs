using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 本游戏专用的皮肤设置（与 osu skin.ini 完全分开）。
/// 目前保存「每个键数下，每条轨道是向上滚动还是向下滚动」。
///
/// 默认向下滚动（下落式）；每列可独立设置为向上。
/// 文件固定叫 VSRGConfig.json，放在皮肤目录里；默认皮肤放在 user://。
/// </summary>
public sealed class VsrgConfig
{
    public const string FileName = "VSRGConfig.json";
    private const string DefaultUserPath = "user://vsrgconfig_default.json";

    /// <summary>键数 → 每列是否向上滚动（true=向上，false=向下）。</summary>
    public Dictionary<string, bool[]> LaneUp { get; set; } = new();

    public int Version { get; set; } = 1;

    public bool IsLaneUp(int keys, int lane)
    {
        var lanes = GetLanes(keys);
        return lane >= 0 && lane < lanes.Length && lanes[lane];
    }

    public bool[] GetLanes(int keys)
    {
        keys = Math.Max(1, keys);
        if (LaneUp.TryGetValue(keys.ToString(), out var stored) && stored != null)
        {
            var copy = new bool[keys];
            Array.Copy(stored, copy, Math.Min(keys, stored.Length));
            return copy;
        }
        return new bool[keys];
    }

    public void SetLaneUp(int keys, int lane, bool up)
    {
        keys = Math.Max(1, keys);
        if (lane < 0 || lane >= keys) return;

        var lanes = GetLanes(keys);
        lanes[lane] = up;
        LaneUp[keys.ToString()] = lanes;
    }

    public void SetAll(int keys, bool up)
    {
        keys = Math.Max(1, keys);
        var lanes = new bool[keys];
        for (int i = 0; i < keys; i++) lanes[i] = up;
        LaneUp[keys.ToString()] = lanes;
    }

    public bool AnyUp(int keys)
    {
        foreach (bool up in GetLanes(keys)) if (up) return true;
        return false;
    }

    // ---------- 存档 ----------

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static VsrgConfig Load(SkinInfo skin)
    {
        try
        {
            string path = skin.IsDefault
                ? ProjectSettings.GlobalizePath(DefaultUserPath)
                : Path.Combine(skin.FolderPath, FileName);

            if (!File.Exists(path)) return new VsrgConfig();

            var config = JsonSerializer.Deserialize<VsrgConfig>(File.ReadAllText(path));
            return config ?? new VsrgConfig();
        }
        catch (Exception e)
        {
            GD.PushWarning($"VSRGConfig 读取失败：{e.Message}");
            return new VsrgConfig();
        }
    }

    public static void Save(SkinInfo skin, VsrgConfig config)
    {
        try
        {
            string path = skin.IsDefault
                ? ProjectSettings.GlobalizePath(DefaultUserPath)
                : Path.Combine(skin.FolderPath, FileName);

            File.WriteAllText(path, JsonSerializer.Serialize(config, JsonOptions));
        }
        catch (Exception e)
        {
            GD.PushWarning($"VSRGConfig 保存失败：{e.Message}");
        }
    }
}
