using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>一个皮肤元素的显示方式。</summary>
public enum SkinElementUse
{
    /// <summary>使用皮肤文件夹里的对应元素。</summary>
    Skin = 0,

    /// <summary>使用游戏内置的默认绘制。</summary>
    GameDefault = 1,

    /// <summary>不使用，也不绘制。</summary>
    Off = 2,
}

/// <summary>osu 皮肤元素的一个条目：元素文件名 + 分组。</summary>
public sealed class SkinElementDefinition
{
    public string Id { get; }
    public string Group { get; }

    public SkinElementDefinition(string id, string group)
    {
        Id = id;
        Group = group;
    }
}

/// <summary>
/// 皮肤元素目录。每个「皮肤文件夹格式」对应一套元素清单，
/// 皮肤编辑器的元素控制页就按这里的清单逐项列出。
/// </summary>
public static class SkinElementCatalog
{
    public const string OsuFormat = "osu";
    public const string MalodyFormat = "malody";

    public static readonly string[] FormatIds = { OsuFormat, MalodyFormat };

    public static readonly string[] GroupIds = { "stage", "keys", "notes", "hits", "lighting" };

    public static readonly SkinElementDefinition[] OsuElements =
    {
        new("mania-stage-hint", "stage"),
        new("mania-stage-left", "stage"),
        new("mania-stage-right", "stage"),
        new("mania-stage-light", "stage"),
        new("mania-stage-bottom", "stage"),
        new("mania-warningarrow", "stage"),

        new("mania-key1", "keys"),
        new("mania-key2", "keys"),
        new("mania-keyS", "keys"),

        new("mania-note1", "notes"),
        new("mania-note2", "notes"),
        new("mania-noteS", "notes"),
        new("mania-note1H", "notes"),
        new("mania-note2H", "notes"),
        new("mania-noteSH", "notes"),
        new("mania-note1L", "notes"),
        new("mania-note2L", "notes"),
        new("mania-noteSL", "notes"),
        new("mania-note1T", "notes"),
        new("mania-note2T", "notes"),
        new("mania-noteST", "notes"),

        new("mania-hit300g", "hits"),
        new("mania-hit300", "hits"),
        new("mania-hit200", "hits"),
        new("mania-hit100", "hits"),
        new("mania-hit50", "hits"),
        new("mania-hit0", "hits"),

        new("lightingN", "lighting"),
        new("lightingL", "lighting"),
    };

    public static IReadOnlyList<SkinElementDefinition> ForFormat(string format)
        => format == OsuFormat ? OsuElements : Array.Empty<SkinElementDefinition>();

    public static string FormatDisplayKey(string format) => format switch
    {
        OsuFormat => "skin.format.osu",
        MalodyFormat => "skin.format.malody",
        _ => "skin.format.unknown",
    };

    public static string GroupDisplayKey(string group) => "skin.elementGroup." + group;

    /// <summary>这个皮肤文件夹里是否有该元素（含 @2x 与 name-0 动画帧文件名）。</summary>
    public static bool HasElement(SkinInfo skin, string id)
    {
        if (skin.IsDefault || id.Length == 0) return false;
        // 动画帧从 name-0 开始，单张检查不一定命中。
        if (SkinLibrary.HasSprite(skin, id) || SkinLibrary.HasSprite(skin, id + "-0")) return true;
        return ConfigReferences(skin, id);
    }

    private static bool ConfigReferences(SkinInfo skin, string id)
    {
        foreach (var cfg in skin.Ini.Mania.Values)
        {
            foreach (var name in cfg.NoteImage.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.NoteImageH.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.NoteImageL.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.NoteImageT.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.KeyImage.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.KeyImageD.Values)
                if (NameMatches(name, id)) return true;
            foreach (var name in cfg.HitImages.Values)
                if (NameMatches(name, id)) return true;
            if (NameMatches(cfg.StageLight, id) || NameMatches(cfg.StageHint, id)
                || NameMatches(cfg.StageLeft, id) || NameMatches(cfg.StageRight, id)
                || NameMatches(cfg.LightingN, id) || NameMatches(cfg.LightingL, id)) return true;
        }
        return false;
    }

    private static bool NameMatches(string value, string id)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string file = value.Replace('\\', '/');
        int slash = file.LastIndexOf('/');
        if (slash >= 0) file = file[(slash + 1)..];
        if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        return file.Equals(id, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>自动识别皮肤文件夹格式。先做 osu! 的识别，以后可在这里扩展别的格式。</summary>
    public static string DetectFormat(SkinInfo skin)
    {
        if (skin.IsDefault) return "";

        if (skin.Ini.Mania.Count > 0) return OsuFormat;
        if (skin.FolderPath.Length > 0 && File.Exists(Path.Combine(skin.FolderPath, "skin.ini"))) return OsuFormat;

        foreach (string name in skin.Ini.Files.Keys)
        {
            if (name.StartsWith("mania-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("lighting", StringComparison.OrdinalIgnoreCase))
                return OsuFormat;
        }

        return "";
    }
}

/// <summary>
/// 元素控制页的持久化配置：当前选择的皮肤文件夹格式 + 每个元素的 SkinElementUse。
/// 存到皮肤目录下的 hellovsrelements.json（内置默认皮肤存 UserData）。
/// </summary>
public sealed class SkinElementConfig
{
    public const string FileName = "hellovsrelements.json";
    private const string DefaultUserPath = "skin_elements_default.json";

    public string Format { get; set; } = "";
    public Dictionary<string, int> Modes { get; set; } = new();

    private static string ConfigPath(SkinInfo skin)
        => skin.IsDefault
            ? AppPaths.UserDataPath(DefaultUserPath)
            : Path.Combine(skin.FolderPath, FileName);

    public static SkinElementConfig Load(SkinInfo skin)
    {
        try
        {
            string path = ConfigPath(skin);
            if (!File.Exists(path)) return new SkinElementConfig();
            var config = JsonSerializer.Deserialize<SkinElementConfig>(File.ReadAllText(path)) ?? new SkinElementConfig();
            if (config.Modes == null) config.Modes = new Dictionary<string, int>();
            return config;
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤元素配置读取失败：{e.Message}");
            return new SkinElementConfig();
        }
    }

    public static void Save(SkinInfo skin, SkinElementConfig config)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath(skin))!);
            File.WriteAllText(ConfigPath(skin), JsonSerializer.Serialize(config, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }));
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤元素配置保存失败：{e.Message}");
        }
    }

    /// <summary>读取配置；没配置过时按当前皮肤自动补一份默认值。</summary>
    public static SkinElementConfig Ensure(SkinInfo skin)
    {
        var config = Load(skin);
        if (string.IsNullOrEmpty(config.Format)) config.Format = SkinElementCatalog.DetectFormat(skin);
        if (string.IsNullOrEmpty(config.Format)) config.Format = SkinElementCatalog.OsuFormat;

        foreach (var def in SkinElementCatalog.ForFormat(config.Format))
        {
            if (!config.Modes.ContainsKey(def.Id))
                config.Modes[def.Id] = (int)(SkinElementCatalog.HasElement(skin, def.Id)
                    ? SkinElementUse.Skin
                    : SkinElementUse.Off);
        }

        return config;
    }

    /// <summary>导入皮肤后的自动初始化：识别格式，有对应元素的选皮肤内元素，没有的选不使用。</summary>
    public static void InitializeAfterImport(SkinInfo skin)
    {
        if (File.Exists(ConfigPath(skin))) return; // 重复导入不覆盖玩家已经改过的选择

        var config = new SkinElementConfig { Format = SkinElementCatalog.DetectFormat(skin) };
        foreach (var def in SkinElementCatalog.ForFormat(config.Format))
        {
            config.Modes[def.Id] = (int)(SkinElementCatalog.HasElement(skin, def.Id)
                ? SkinElementUse.Skin
                : SkinElementUse.Off);
        }

        Save(skin, config);
    }

    public SkinElementUse GetUse(SkinInfo skin, string id)
    {
        if (Modes.TryGetValue(id, out int value) && Enum.IsDefined(typeof(SkinElementUse), value))
            return (SkinElementUse)value;

        // 没配置过的旧皮肤保持原行为：皮肤里有的贴图照常使用。
        return SkinElementUse.Skin;
    }

    public void SetUse(string id, SkinElementUse use) => Modes[id] = (int)use;
}
