using Godot;

using System;
using System.IO;

namespace HelloVSRG.Core;

/// <summary>
/// 运行时数据根目录（Mapset / Skin 所在位置）。
///
/// 规则：
/// - **导出后的游戏**：可执行文件（.exe）所在目录，玩家能直接看到、方便管理和导入。
/// - **编辑器里运行**：项目根目录（res://），方便开发时看文件。
///
/// 不能用 ProjectSettings.GlobalizePath("res://") 作为唯一依据：
/// 导出后 res:// 指向 .pck 内部，不可写，放进去的歌曲与皮肤玩家根本看不到。
/// </summary>
public static class AppPaths
{
    /// <summary>数据根目录的绝对路径。</summary>
    public static string DataRoot => ResolveDataRoot();

    /// <summary>
    /// 用户数据根目录：设置、按键、成绩、收藏等所有持久化文件都放在这里，
    /// 跟着数据根目录走（导出后就是 exe 同级的 UserData 文件夹），不再用 user://。
    /// </summary>
    public static string UserDataRoot => Path.Combine(DataRoot, "UserData");

    /// <summary>把用户数据文件名（或旧版 user:// 路径）映射到数据根目录下的 UserData 文件夹。</summary>
    public static string UserDataPath(string path)
    {
        const string prefix = "user://";
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            path = path.Substring(prefix.Length);
        return Path.Combine(UserDataRoot,
            path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));
    }

    /// <summary>HUD 资源包根目录（导出的 exe 同级 / 编辑器项目根）。</summary>
    public static string HudAssetsPath => Path.Combine(DataRoot, "HudAssets");

    /// <summary>运行日志根目录（设置里开启日志时才会创建）。</summary>
    public static string LogRoot => Path.Combine(DataRoot, "Log");

    /// <summary>HUD 图片资源目录：文本/图片 HUD 组件用的图片、动图放这里。</summary>
    public static string PicturePath => Path.Combine(HudAssetsPath, "picture");

    /// <summary>
    /// 游戏自己的缓存根目录：lazer 元数据、全库难度/PP 预计算结果都放这里，
    /// 不占系统盘 user:// 空间。导出后就是 exe 同级的 Cache 文件夹。
    /// </summary>
    public static string CacheRoot => Path.Combine(DataRoot, "Cache");

    /// <summary>lazer Realm 元数据缓存目录。</summary>
    public static string LazerCachePath => Path.Combine(CacheRoot, "Lazer");

    /// <summary>全库难度 / PP 预计算缓存目录。</summary>
    public static string ChartCachePath => Path.Combine(CacheRoot, "Charts");

    /// <summary>按歌曲文件夹分库的难度 SQLite 目录。</summary>
    public static string DifficultyDbPath => Path.Combine(ChartCachePath, "Difficulty");

    /// <summary>确保运行时数据目录存在。返回是否全部可用。</summary>
    public static bool EnsureDataDirectories()
    {
        bool ok = true;
        ok &= EnsureDirectory(UserDataRoot);
        ok &= EnsureDirectory(ChartLibrary.MapsetPath);
        ok &= EnsureDirectory(SkinLibrary.SkinPath);
        ok &= EnsureDirectory(CacheRoot);
        ok &= EnsureDirectory(LazerCachePath);
        ok &= EnsureDirectory(ChartCachePath);
        ok &= EnsureDirectory(DifficultyDbPath);
        ok &= EnsureDirectory(HudAssetsPath);
        ok &= EnsureDirectory(PicturePath);
        return ok;
    }

    private static string? _cachedRoot;

    private static string ResolveDataRoot()
    {
        if (_cachedRoot != null) return _cachedRoot;

        // 自动化截图 / 开发自检：显式指定数据根，避免使用 Godot 可执行文件所在目录。
        string overrideRoot = OS.GetEnvironment("HELLOVSRG_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
        {
            _cachedRoot = Path.GetFullPath(overrideRoot);
            return _cachedRoot;
        }

        // 编辑器 / 开发环境：放在项目根，方便直接查看
        if (OS.HasFeature("editor"))
        {
            _cachedRoot = ProjectSettings.GlobalizePath("res://");
            return _cachedRoot;
        }

        // 导出后的游戏：放在 exe 同级目录
        string exePath = OS.GetExecutablePath();
        string? dir = string.IsNullOrEmpty(exePath) ? null : Path.GetDirectoryName(exePath);

        // macOS 的 .app 包：exe 在 Contents/MacOS 下，数据放到 .app 同级更符合习惯
        if (dir != null && dir.EndsWith("Contents/MacOS", StringComparison.OrdinalIgnoreCase))
        {
            var macParent = Path.GetDirectoryName(Path.GetDirectoryName(dir));
            if (!string.IsNullOrEmpty(macParent)) dir = macParent;
        }

        // exe 目录不可写时（例如装在 Program Files）回退到用户数据目录，
        // 否则导入谱面会静默失败，玩家完全看不到原因。
        if (!string.IsNullOrEmpty(dir) && IsWritable(dir))
        {
            _cachedRoot = dir;
            return _cachedRoot;
        }

        string fallback = ProjectSettings.GlobalizePath("user://");
        GD.PushWarning($"exe 目录不可写，数据改放到 {fallback}");
        _cachedRoot = fallback;
        return _cachedRoot;
    }

    /// <summary>探测目录是否可写（不能只看权限位，Windows 上有 UAC 虚拟化）。</summary>
    private static bool IsWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write_probe");
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool EnsureDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);

            // .gdignore 必须存在，否则编辑器会尝试导入里面的音频与贴图。
            // 已存在就不动它，避免覆盖掉各目录自己的说明文字。
            string ignore = Path.Combine(path, ".gdignore");
            if (!File.Exists(ignore)) File.WriteAllText(ignore, GdIgnoreComment);

            return true;
        }
        catch (Exception e)
        {
            GD.PushError($"目录初始化失败 {path}: {e.Message}");
            return false;
        }
    }

    private const string GdIgnoreComment =
        "# 告诉 Godot 忽略这个目录：内容走运行时文件读取，不需要编辑器导入。\n";
}
