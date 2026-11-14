using Godot;

using System;
using System.IO;

namespace HelloVSRG.Core;

/// <summary>
/// 启动初始化：确保 Mapset/ 与 Skin/ 存在，并写好 .gdignore。
///
/// 以前这两个目录只在「扫描曲库 / 导入」时顺带创建，玩家直接启动游戏时目录可能不存在；
/// 现在统一在 Game._Ready 里调一次。
/// </summary>
public static class AppPaths
{
    /// <summary>确保运行时数据目录存在。返回是否全部可用。</summary>
    public static bool EnsureDataDirectories()
    {
        bool ok = true;
        ok &= EnsureDirectory(ChartLibrary.MapsetPath);
        ok &= EnsureDirectory(SkinLibrary.SkinPath);
        return ok;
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
