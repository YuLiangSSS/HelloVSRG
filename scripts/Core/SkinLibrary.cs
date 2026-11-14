using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace HelloVSRG.Core;

/// <summary>一个已安装的皮肤。</summary>
public sealed class SkinInfo
{
    /// <summary>皮肤文件夹绝对路径。</summary>
    public string FolderPath = "";

    /// <summary>文件夹名，用作唯一标识。</summary>
    public string Id = "";

    public string Name = "";
    public string Author = "";

    public SkinIni Ini = new();

    /// <summary>是否是内置的三无默认皮肤（纯代码绘制）。</summary>
    public bool IsDefault;

    public string DisplayName => IsDefault
        ? Loc.T("skin.default")
        : (Name.Length > 0 ? Name : Id);
}

/// <summary>
/// 皮肤库：Skin/&lt;皮肤文件夹&gt;/skin.ini + 贴图。
/// 与 Mapset 一样放在游戏目录下并加 .gdignore，贴图走运行时 Image.LoadFromFile。
/// </summary>
public static class SkinLibrary
{
    public const string SkinDirName = "Skin";

    /// <summary>内置默认皮肤的 Id。</summary>
    public const string DefaultId = "";

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

    public static string SkinPath => Path.Combine(ProjectSettings.GlobalizePath("res://"), SkinDirName);

    private static readonly Dictionary<string, ImageTexture> TextureCache = new();
    private static readonly Dictionary<string, bool> ExistsCache = new();

    // ---------- 扫描 ----------

    /// <summary>扫描所有皮肤，第一项永远是内置默认皮肤。</summary>
    public static List<SkinInfo> Scan()
    {
        var list = new List<SkinInfo>
        {
            new() { Id = DefaultId, IsDefault = true, Name = Loc.T("skin.default") },
        };

        string root = SkinPath;
        Directory.CreateDirectory(root);

        foreach (var folder in Directory.GetDirectories(root))
        {
            var skin = LoadSkin(folder);
            if (skin != null) list.Add(skin);
        }

        list.Sort((a, b) =>
        {
            if (a.IsDefault) return -1;
            if (b.IsDefault) return 1;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        // 默认皮肤排在最前，其余按名字
        return list;
    }

    private static SkinInfo? LoadSkin(string folder)
    {
        string iniPath = Path.Combine(folder, "skin.ini");

        var fileNames = new List<string>();
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            fileNames.Add(Path.GetRelativePath(folder, file).Replace('\\', '/'));

        string text = "";
        if (File.Exists(iniPath))
        {
            try
            {
                text = File.ReadAllText(iniPath, Encoding.UTF8);
            }
            catch (Exception e)
            {
                GD.PushWarning($"skin.ini 读取失败 {iniPath}: {e.Message}");
            }
        }

        var skin = new SkinInfo
        {
            FolderPath = folder,
            Id = Path.GetFileName(folder),
            Ini = SkinIni.Parse(text, fileNames),
        };

        skin.Name = skin.Ini.Name.Length > 0 ? skin.Ini.Name : skin.Id;
        skin.Author = skin.Ini.Author;
        return skin;
    }

    public static SkinInfo? Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var skin in Scan())
            if (skin.Id == id) return skin;
        return null;
    }

    // ---------- 导入 osk ----------

    public sealed class SkinImportResult
    {
        public bool Ok;
        public string Message = "";
        public string SkinId = "";
    }

    /// <summary>
    /// 导入 .osk（本质是 zip）。解压到 Skin/&lt;名字&gt;/，同名则加序号。
    /// </summary>
    public static SkinImportResult ImportOsk(string oskPath)
    {
        var result = new SkinImportResult();

        string baseName = Path.GetFileNameWithoutExtension(oskPath).Trim();
        if (baseName.Length == 0) baseName = "Skin";

        try
        {
            using var zip = ZipFile.OpenRead(oskPath);

            // 先读 skin.ini 拿到皮肤名，用作文件夹名
            string iniText = "";
            var entries = new List<ZipArchiveEntry>();
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                entries.Add(entry);

                if (Path.GetFileName(entry.FullName).Equals("skin.ini", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true);
                    iniText = reader.ReadToEnd();
                }
            }

            if (entries.Count == 0)
            {
                result.Message = Loc.T("skin.emptyArchive");
                return result;
            }

            var parsed = SkinIni.Parse(iniText, Array.Empty<string>());
            string folderName = Sanitize(parsed.Name.Length > 0 ? parsed.Name : baseName);

            string root = SkinPath;
            Directory.CreateDirectory(root);

            string folder = Path.Combine(root, folderName);

            // 重复导入同一个皮肤：复用已有文件夹，但先清掉旧内容，
            // 否则上次按旧规则留下的无关文件会一直堆着。
            bool reuse = Directory.Exists(folder) && LooksLikeSameSkin(folder, baseName, entries);

            if (reuse)
            {
                ClearDirectory(folder);
            }
            else
            {
                int n = 2;
                while (Directory.Exists(folder))
                    folder = Path.Combine(root, $"{folderName} ({n++})");
            }

            Directory.CreateDirectory(folder);

            int extracted = 0;
            int skipped = 0;
            foreach (var entry in entries)
            {
                string relative = entry.FullName.Replace('\\', '/').TrimStart('/');

                // 只取游玩界面真正用得到的东西：mania 贴图 + skin.ini。
                // 其余（UI 按钮、字体、cursor、音效、视频等）一律不落地，省空间也省得混淆。
                if (!IsGameplayAsset(relative))
                {
                    skipped++;
                    continue;
                }

                string dest = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                    extracted++;
                }
                catch (Exception e)
                {
                    GD.PushWarning($"皮肤文件解包失败 {entry.FullName}: {e.Message}");
                }
            }

            ExistsCache.Clear();
            TextureCache.Clear();

            result.Ok = true;
            result.SkinId = Path.GetFileName(folder);
            result.Message = Loc.T("skin.imported", extracted, skipped);
            return result;
        }
        catch (Exception e)
        {
            result.Message = Loc.T("skin.badArchive", e.Message);
            return result;
        }
    }

    /// <summary>游玩界面用得到的贴图名前缀（mania 专用 + 打击光）。</summary>
    private static readonly string[] GameplaySpritePrefixes =
    {
        "mania-note", "mania-key", "mania-hit", "mania-stage", "mania-barline", "mania-warningarrow",
        "lighting", "hit0", "hit50", "hit100", "hit200", "hit300",
    };

    /// <summary>
    /// 判断压缩包里的一个文件要不要落地。只留游玩界面用得到的：
    /// skin.ini、mania 系列贴图、打击光。字体、UI 元素、cursor、音效、视频全部跳过。
    /// </summary>
    private static bool IsGameplayAsset(string relativePath)
    {
        string name = Path.GetFileName(relativePath);
        if (name.Length == 0) return false;

        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".ini"
            or ".wav" or ".ogg" or ".mp3")) return false;

        if (name.Equals("skin.ini", StringComparison.OrdinalIgnoreCase)) return true;

        // 打击音：osu 约定是 *-hitnormal / *-hitclap 这类
        if (ext is ".wav" or ".ogg" or ".mp3")
            return name.Contains("hitnormal", StringComparison.OrdinalIgnoreCase);

        // 去掉 @2x 与动画帧后缀，拿到基础名再判断前缀
        string baseName = name[..^ext.Length].ToLowerInvariant();
        baseName = baseName.Replace("@2x", "");
        int dash = baseName.LastIndexOf('-');
        if (dash > 0 && int.TryParse(baseName[(dash + 1)..], out _))
            baseName = baseName[..dash];

        foreach (var prefix in GameplaySpritePrefixes)
        {
            if (baseName.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>清空目录内容（保留目录本身）。</summary>
    private static void ClearDirectory(string folder)
    {
        try
        {
            foreach (var file in Directory.GetFiles(folder))
                File.Delete(file);

            foreach (var dir in Directory.GetDirectories(folder))
                Directory.Delete(dir, true);
        }
        catch (Exception e)
        {
            GD.PushWarning($"清空旧皮肤目录失败 {folder}: {e.Message}");
        }
    }

    /// <summary>
    /// 目标文件夹里已经有同名贴图时，认定是同一个皮肤的重复导入。
    /// </summary>
    private static bool LooksLikeSameSkin(string folder, string baseName,
        List<ZipArchiveEntry> entries)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            existing.Add(Path.GetFileName(file));

        foreach (var entry in entries)
        {
            string name = Path.GetFileName(entry.FullName);
            if (name.Length > 0 && existing.Contains(name)) return true;
        }

        // 没有重合文件时，文件夹名就等于包名也视为同一个
        return string.Equals(Path.GetFileName(folder), baseName, StringComparison.OrdinalIgnoreCase);
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string s = sb.ToString().Trim().TrimEnd('.');
        if (s.Length == 0) s = "Skin";
        if (s.Length > 80) s = s[..80].TrimEnd();
        return s;
    }

    // ---------- 贴图 ----------

    /// <summary>
    /// 按 osu 的精灵命名规则找一张贴图：先试 name@2x，再试 name（lazer 的优先级）。
    /// 找不到返回 null。
    /// </summary>
    public static Texture2D? LoadSprite(SkinInfo skin, string spriteName)
    {
        if (skin.IsDefault || spriteName.Length == 0) return null;

        foreach (string candidate in new[] { spriteName + "@2x", spriteName })
        {
            if (!skin.Ini.Files.TryGetValue(candidate.ToLowerInvariant(), out string? relative)) continue;

            string path = Path.Combine(skin.FolderPath, relative.Replace('/', Path.DirectorySeparatorChar));
            var texture = LoadTexture(path);
            if (texture != null) return texture;
        }

        return null;
    }

    /// <summary>
    /// 取皮肤里的打击音。按 osu 约定：优先 normal-hitnormal，其次是 soft/drum 的同类文件。
    /// 文件存在但内容为空（很多皮肤只放 44 字节占位）时会返回 null，由调用方回退合成音。
    /// </summary>
    public static AudioStream? LoadHitSound(SkinInfo skin)
    {
        if (skin.IsDefault) return null;

        foreach (var name in new[] { "normal-hitnormal", "soft-hitnormal", "drum-hitnormal", "hitnormal" })
        {
            if (!skin.Ini.Files.TryGetValue(name, out string? relative)) continue;

            string path = Path.Combine(skin.FolderPath, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;

            // 占位文件一般只有几十字节，直接跳过
            if (new FileInfo(path).Length < 256) continue;

            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                return ext switch
                {
                    ".wav" => AudioStreamWav.LoadFromFile(path),
                    ".ogg" => AudioStreamOggVorbis.LoadFromFile(path),
                    ".mp3" => AudioStreamMP3.LoadFromFile(path),
                    _ => null,
                };
            }
            catch (Exception e)
            {
                GD.PushWarning($"皮肤打击音加载失败 {path}: {e.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// 按文件名尝试若干候选，返回第一个存在的。
    /// </summary>
    public static Texture2D? LoadFirst(SkinInfo skin, params string[] spriteNames)
    {
        foreach (string name in spriteNames)
        {
            var texture = LoadSprite(skin, name);
            if (texture != null) return texture;
        }
        return null;
    }

    /// <summary>贴图是否真的存在（不构造纹理，用于挑选候选名）。</summary>
    public static bool HasSprite(SkinInfo skin, string spriteName)
    {
        if (skin.IsDefault || spriteName.Length == 0) return false;
        return skin.Ini.Files.ContainsKey(spriteName.ToLowerInvariant())
               || skin.Ini.Files.ContainsKey((spriteName + "@2x").ToLowerInvariant());
    }

    private static Texture2D? LoadTexture(string path)
    {
        if (!File.Exists(path)) return null;
        if (TextureCache.TryGetValue(path, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;

        try
        {
            var image = Image.LoadFromFile(path);
            if (image == null) return null;

            var texture = ImageTexture.CreateFromImage(image);
            TextureCache[path] = texture;
            return texture;
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤贴图加载失败 {path}: {e.Message}");
            return null;
        }
    }
}
