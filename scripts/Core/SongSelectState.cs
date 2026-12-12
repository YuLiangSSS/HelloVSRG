using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>选歌界面的搜索、筛选、分组等条件快照。</summary>
public sealed class SongSelectStateData
{
    public string Query { get; set; } = "";
    public int KeyFilter { get; set; }
    public double StarMinimum { get; set; }
    public double StarMaximum { get; set; } = 20;
    public int Sort { get; set; }
    public int Group { get; set; }
    public int ChartSort { get; set; }
    public int CollectionMode { get; set; }
    public bool FavoritesOnly { get; set; }
    public bool ListenAsPlayer { get; set; }
    /// <summary>历史成绩主排序字段（旧字段名保留，兼容已有存档）。</summary>
    public int HistorySort { get; set; }
    public bool HistorySortAscending { get; set; } = true;

    /// <summary>历史成绩次排序字段；-1 = 旧存档没有这一项，由界面选默认值。</summary>
    public int HistorySortSecondary { get; set; } = -1;
    public bool HistorySortSecondaryAscending { get; set; }
    public List<string> CollapsedGroups { get; set; } = new();
}

/// <summary>
/// 选歌界面条件的本地持久化。只在设置开启时写盘；进程内的跨界面记忆由
/// SongSelectScreen 的 static 字段负责，这里的文件用于“退出游戏再回来”。
/// </summary>
public static class SongSelectStateStore
{
    private const string FilePath = "user://songselect_state.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public static SongSelectStateData? Load()
    {
        try
        {
            string abs = ProjectSettings.GlobalizePath(FilePath);
            if (!File.Exists(abs)) return null;
            return JsonSerializer.Deserialize<SongSelectStateData>(File.ReadAllText(abs), JsonOptions);
        }
        catch (Exception e)
        {
            GD.PushWarning($"选歌条件读取失败：{e.Message}");
            return null;
        }
    }

    public static void Save(SongSelectStateData data)
    {
        try
        {
            string abs = ProjectSettings.GlobalizePath(FilePath);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            File.WriteAllText(abs, JsonSerializer.Serialize(data, JsonOptions));
        }
        catch (Exception e)
        {
            GD.PushWarning($"选歌条件保存失败：{e.Message}");
        }
    }

    public static void Delete()
    {
        try
        {
            string abs = ProjectSettings.GlobalizePath(FilePath);
            if (File.Exists(abs)) File.Delete(abs);
        }
        catch { /* 清理失败不阻断界面 */ }
    }
}
