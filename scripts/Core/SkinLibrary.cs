using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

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

    public static string SkinPath => Path.Combine(AppPaths.DataRoot, SkinDirName);

    private static readonly Dictionary<string, ImageTexture> TextureCache = new();
    private static readonly Dictionary<string, Vector2> SourceSizeCache = new();
    private static readonly Dictionary<string, bool> ExistsCache = new();

    private static readonly object ScanCacheGate = new();
    private static List<SkinInfo>? _scanCache;
    private static DateTime _scanRootStamp;
    private static int _scanVersion;

    // ---------- 扫描 ----------

    /// <summary>扫描所有皮肤，第一项永远是内置默认皮肤。</summary>
    public static List<SkinInfo> Scan()
    {
        string root = SkinPath;
        Directory.CreateDirectory(root);
        DateTime stamp = Directory.GetLastWriteTimeUtc(root);

        int version;
        lock (ScanCacheGate)
        {
            if (_scanCache != null && _scanRootStamp == stamp)
                return new List<SkinInfo>(_scanCache);
            version = _scanVersion;
        }

        var list = ScanCore(root);

        lock (ScanCacheGate)
        {
            // 扫描途中导入了新皮肤时，旧结果不能覆盖新缓存。
            if (version == _scanVersion)
            {
                _scanCache = list;
                _scanRootStamp = stamp;
            }
        }
        return new List<SkinInfo>(list);
    }

    /// <summary>后台扫描皮肤目录，供启动预热使用。</summary>
    public static Task WarmupAsync() => Task.Run(() =>
    {
        try { Scan(); }
        catch (Exception e) { GD.PushWarning($"皮肤目录预热失败：{e.Message}"); }
    });

    public static Task<List<SkinInfo>> ScanAsync() => Task.Run(Scan);

    public static void InvalidateScanCache()
    {
        lock (ScanCacheGate)
        {
            _scanVersion++;
            _scanCache = null;
        }
    }

    /// <summary>皮肤目录因导入发生变化后触发（延迟到主线程，供选歌界面刷新皮肤下拉框）。</summary>
    public static event Action? Imported;

    private static void RaiseImported()
    {
        // ImportOsk 在后台线程执行；UI 订阅者必须回到主线程再刷新。
        Callable.From(() => Imported?.Invoke()).CallDeferred();
    }

    private static List<SkinInfo> ScanCore(string root)
    {
        var list = new List<SkinInfo>
        {
            new() { Id = DefaultId, IsDefault = true, Name = Loc.T("skin.default") },
        };

        foreach (var folder in Directory.GetDirectories(root))
        {
            // 导入事务的暂存目录不是皮肤；上次异常退出残留时也不能出现在皮肤列表里。
            if (Path.GetFileName(folder).StartsWith(".import-", StringComparison.OrdinalIgnoreCase))
                continue;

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

        // 显示名统一使用皮肤文件夹名（导入时就是压缩包文件名），
        // 不读取 skin.ini 的 Name，避免同名皮肤/皮肤内名称覆盖目录名。
        skin.Name = skin.Id;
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

            // 只读压缩包根目录的 skin.ini。皮肤文件夹名和显示名都使用压缩包文件名，
            // 不读取 skin.ini 里的 Name，也不修改 skin.ini 本身。
            string iniText = "";
            var entries = new List<ZipArchiveEntry>();
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                entries.Add(entry);

                string entryPath = entry.FullName.Replace('\\', '/');
                if (entryPath.Equals("skin.ini", StringComparison.OrdinalIgnoreCase))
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

            string folderName = Sanitize(baseName);

            string root = SkinPath;
            Directory.CreateDirectory(root);

            string stagingFolder = Path.Combine(root, $".import-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingFolder);

            int extracted = 0;
            int skipped = 0;
            bool extractionFailed = false;

            // 先解析 skin.ini 里引用的素材名，自定义命名的图片（如 NoteImage5T: lnBody）
            // 也必须保留，否则皮肤里引用的图片会被过滤掉。
            var referenced = CollectReferencedSprites(iniText);
            GD.Print($"[skin] skin.ini 引用了 {referenced.Files.Count} 个素材名、{referenced.Folders.Count} 个目录");

            foreach (var entry in entries)
            {
                string relative = entry.FullName.Replace('\\', '/').Trim();

                // 只取游玩界面真正用得到的东西：skin.ini + 被引用的素材 + mania 约定贴图。
                // 其余（UI 按钮、字体、cursor、音效、视频等）一律不落地。
                if (!IsGameplayAsset(relative, referenced))
                {
                    skipped++;
                    continue;
                }

                if (!IsSafeArchivePath(relative))
                {
                    skipped++;
                    GD.PushWarning($"皮肤压缩包包含无效路径，已跳过 {entry.FullName}");
                    continue;
                }

                string fullFolder = Path.GetFullPath(stagingFolder);
                string dest = Path.GetFullPath(Path.Combine(fullFolder,
                    relative.Replace('/', Path.DirectorySeparatorChar)));
                string folderPrefix = fullFolder.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? fullFolder
                    : fullFolder + Path.DirectorySeparatorChar;
                if (!dest.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    GD.PushWarning($"皮肤压缩包路径超出目标目录，已跳过 {entry.FullName}");
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                    extracted++;
                }
                catch (Exception e)
                {
                    extractionFailed = true;
                    GD.PushWarning($"皮肤文件解包失败 {entry.FullName}: {e.Message}");
                }
            }

            if (extractionFailed || extracted == 0)
            {
                Directory.Delete(stagingFolder, true);
                result.Message = Loc.T("skin.extractionFailed");
                return result;
            }

            string folder = Path.Combine(root, folderName);
            if (Directory.Exists(folder))
            {
                if (LooksLikeSameSkin(folder, stagingFolder))
                {
                    Directory.Delete(stagingFolder, true);
                }
                else
                {
                    int n = 2;
                    do
                    {
                        folder = Path.Combine(root, $"{folderName} ({n++})");
                    } while (Directory.Exists(folder));

                    Directory.Move(stagingFolder, folder);
                }
            }
            else
            {
                Directory.Move(stagingFolder, folder);
            }

            // 导入后自动识别皮肤格式，并初始化元素控制页的默认选择：
            // 有对应元素的选「皮肤内元素」，没有的选「不使用」。
            var importedSkin = LoadSkin(folder);
            if (importedSkin != null) SkinElementConfig.InitializeAfterImport(importedSkin);

            ExistsCache.Clear();
            TextureCache.Clear();
            SourceSizeCache.Clear();
            InvalidateScanCache();
            RaiseImported();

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

    private static bool IsSafeArchivePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return false;
        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.Contains(':')) return false;
        }
        return true;
    }

    /// <summary>游玩界面用得到的贴图名前缀（mania 专用 + 打击光）。</summary>
    private static readonly string[] GameplaySpritePrefixes =
    {
        "mania-note", "mania-key", "mania-hit", "mania-stage", "mania-barline", "mania-warningarrow",
        "lighting", "hit0", "hit50", "hit100", "hit200", "hit300",
    };

    /// <summary>skin.ini 里显式引用的素材文件名与文件夹。</summary>
    private sealed class ReferencedSkinAssets
    {
        public readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Folders = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断压缩包里的一个文件要不要落地。只留游玩界面用得到的：
    /// skin.ini、mania 系列贴图、打击光，**以及 skin.ini 里显式引用的任何素材和文件夹**。
    /// 字体、UI 元素、cursor、音效、视频全部跳过；但只要某个文件夹被 skin.ini 引用，
    /// 该文件夹下的所有文件（含子文件夹）都保留，避免自定义目录结构被拆散。
    /// </summary>
    private static bool IsGameplayAsset(string relativePath, ReferencedSkinAssets referenced)
    {
        string relative = relativePath.Replace('\\', '/').Trim().TrimStart('/');
        string name = Path.GetFileName(relative);
        if (name.Length == 0) return false;

        // 0) skin.ini 指定的文件夹：整个目录原样保留，包含任意扩展名。
        foreach (string folder in referenced.Folders)
        {
            if (relative.Equals(folder, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".ini"
            or ".wav" or ".ogg" or ".mp3")) return false;

        if (name.Equals("skin.ini", StringComparison.OrdinalIgnoreCase)) return true;

        // 去掉扩展名，并同时算出「去掉 @2x / 动画帧后缀」的基础名
        string stem = name[..^ext.Length].ToLowerInvariant();
        string baseName = stem.Replace("@2x", "");
        int dash = baseName.LastIndexOf('-');
        if (dash > 0 && int.TryParse(baseName[(dash + 1)..], out _))
            baseName = baseName[..dash];

        // 1) skin.ini 里显式引用的，优先保留（支持相对路径、@2x 与动画帧）
        string relativeStem = ext.Length > 0 ? relative[..^ext.Length] : relative;
        if (referenced.Files.Contains(relative.ToLowerInvariant())
            || referenced.Files.Contains(relativeStem.ToLowerInvariant())
            || referenced.Files.Contains(stem)
            || referenced.Files.Contains(baseName)
            || referenced.Files.Contains(name.ToLowerInvariant()))
        {
            return true;
        }

        // 2) 打击音：osu 约定是 *-hitnormal 这类
        if (ext is ".wav" or ".ogg" or ".mp3")
            return name.Contains("hitnormal", StringComparison.OrdinalIgnoreCase);

        // 3) 约定命名的 mania 素材
        foreach (var prefix in GameplaySpritePrefixes)
        {
            if (baseName.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>
    /// 从 skin.ini 里收集所有被引用的素材名与文件夹。
    /// 覆盖 NoteImage* / KeyImage* / Hit* / Stage* / Lighting* / WarningArrow 等字段。
    /// 支持 `Notes4K\NZ\LNTailsbgr` 这类带目录的值；只要指定了目录，整个目录都会保留。
    /// </summary>
    private static ReferencedSkinAssets CollectReferencedSprites(string iniText)
    {
        var result = new ReferencedSkinAssets();
        if (iniText.Length == 0) return result;

        foreach (var raw in iniText.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith("//")) continue;

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string key = line[..colon].Trim();
            if (!IsSpriteKey(key)) continue;

            string value = line[(colon + 1)..].Trim();
            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string name = part.Trim().Trim('"').Trim();
                if (name.Length == 0) continue;

                // 纯数字是坐标/尺寸，不是素材名
                if (float.TryParse(name, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out _)) continue;

                string normalized = name.Replace('\\', '/').TrimStart('/');
                if (normalized.Length == 0) continue;

                // 先记录目录；值为目录或目录下任意文件时都保留整个目录。
                string? directory = Path.GetDirectoryName(normalized)?.Replace('\\', '/');
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    directory = directory.Trim('/');
                    if (directory.Length > 0) result.Folders.Add(directory);
                }

                int dot = normalized.LastIndexOf('.');
                string withoutExt = dot > 0 ? normalized[..dot] : normalized;
                result.Files.Add(normalized.ToLowerInvariant());
                result.Files.Add(withoutExt.ToLowerInvariant());

                string fileName = Path.GetFileName(withoutExt).ToLowerInvariant();
                if (fileName.Length > 0) result.Files.Add(fileName);

                string animationBase = fileName.Replace("@2x", "");
                int dash = animationBase.LastIndexOf('-');
                if (dash > 0 && int.TryParse(animationBase[(dash + 1)..], out _))
                    animationBase = animationBase[..dash];
                if (animationBase.Length > 0) result.Files.Add(animationBase);
            }
        }

        return result;
    }

    /// <summary>这些字段的值是素材文件名。</summary>
    private static bool IsSpriteKey(string key)
        => key.StartsWith("NoteImage", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("KeyImage", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("Hit", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("Stage", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("Lighting", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("WarningArrow", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("ComboPrefix", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 目标文件夹里已经有同名贴图时，认定是同一个皮肤的重复导入。
    /// </summary>
    private static bool LooksLikeSameSkin(string existingFolder, string stagingFolder)
    {
        return string.Equals(
            ComputePackageSignature(existingFolder),
            ComputePackageSignature(stagingFolder),
            StringComparison.Ordinal);
    }

    /// <summary>游戏运行时写进皮肤目录的配置文件，不属于皮肤包内容。</summary>
    private static readonly HashSet<string> RuntimeConfigFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "VSRGConfig.json",
        "hellovsrgtuning.json",
        "hellovsrelements.json",
        "hud.json",
        "colors.json",
    };

    private static string ComputePackageSignature(string folder)
    {
        var files = new List<string>(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        files.RemoveAll(file => RuntimeConfigFiles.Contains(Path.GetFileName(file)));
        files.Sort((a, b) => string.Compare(
            Path.GetRelativePath(folder, a).Replace('\\', '/'),
            Path.GetRelativePath(folder, b).Replace('\\', '/'),
            StringComparison.OrdinalIgnoreCase));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            hash.AppendData(Encoding.UTF8.GetBytes(relative.ToLowerInvariant()));
            hash.AppendData(new byte[] { 0 });

            using var stream = File.OpenRead(file);
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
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
        => LoadSprite(skin, spriteName, out _);

    /// <summary>
    /// 同上，同时返回原图像素尺寸（不含裁剪）。长条体需要按原图高度计算取样比例，
    /// 否则超长纹理被裁到 GPU 上限后，圆头尺寸会被错误放大。
    /// </summary>
    public static Texture2D? LoadSprite(SkinInfo skin, string spriteName, out Vector2 sourcePixelSize)
    {
        sourcePixelSize = Vector2.Zero;
        if (skin.IsDefault || spriteName.Length == 0) return null;

        string normalized = NormalizeSpriteName(spriteName);
        if (normalized.Length == 0) return null;

        foreach (string candidate in new[] { normalized + "@2x", normalized })
        {
            if (!skin.Ini.Files.TryGetValue(candidate.ToLowerInvariant(), out string? relative)) continue;

            string path = Path.Combine(skin.FolderPath, relative.Replace('/', Path.DirectorySeparatorChar));
            var texture = LoadTexture(path, out sourcePixelSize);
            if (texture != null) return texture;
        }

        return null;
    }

    /// <summary>
    /// 把 skin.ini 里的素材值规范成和 SkinIni.Files 一致的相对路径：
    /// 兼容 Windows 反斜杠目录、去掉图片扩展名，避免 `Notes4K\NZ\LNTailsbgr` 因分隔符
    /// 与文件表中的 `notes4k/nz/lntailsbgr` 不一致而找不到贴图。
    /// </summary>
    private static string NormalizeSpriteName(string spriteName)
    {
        string normalized = spriteName.Replace('\\', '/').Trim().TrimStart('/');
        string ext = Path.GetExtension(normalized).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp")
            normalized = normalized[..^ext.Length];
        return normalized;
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

    /// <summary>清空纹理缓存，让下次加载读到磁盘上的最新文件（重载皮肤用）。</summary>
    public static void ClearCaches()
    {
        TextureCache.Clear();
        SourceSizeCache.Clear();
        ExistsCache.Clear();
        InvalidateScanCache();
    }

    /// <summary>通过文件名尝试若干候选，返回第一个存在的。</summary>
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
        string normalized = NormalizeSpriteName(spriteName);
        return normalized.Length > 0
               && (skin.Ini.Files.ContainsKey(normalized.ToLowerInvariant())
                   || skin.Ini.Files.ContainsKey((normalized + "@2x").ToLowerInvariant()));
    }

    private static Texture2D? LoadTexture(string path, out Vector2 sourcePixelSize)
    {
        sourcePixelSize = Vector2.Zero;
        if (!File.Exists(path)) return null;
        if (TextureCache.TryGetValue(path, out var cached) && GodotObject.IsInstanceValid(cached))
        {
            if (SourceSizeCache.TryGetValue(path, out sourcePixelSize)) return cached;
            sourcePixelSize = cached.GetSize();
            return cached;
        }

        try
        {
            var image = Image.LoadFromFile(path);
            if (image == null) return null;

            sourcePixelSize = new Vector2(image.GetWidth(), image.GetHeight());

            // GPU 纹理尺寸有上限（常见 8192/16384）。皮肤里存在 128x40000 这种
            // 超长条贴图，直接上传会失败并连带整帧渲染报错。
            // 这里只从顶部裁到上限，不缩放：缩放会把「削面」圆头压扁并糊掉。
            image = ImageUtil.CropToMaxSize(image);

            var texture = ImageTexture.CreateFromImage(image);
            TextureCache[path] = texture;
            SourceSizeCache[path] = sourcePixelSize;
            return texture;
        }
        catch (Exception e)
        {
            GD.PushWarning($"皮肤贴图加载失败 {path}: {e.Message}");
            return null;
        }
    }

}
