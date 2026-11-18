using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>
/// 应用字体库。目前提供 osu!lazer 同款的 Inter 字体（开源 OFL，捆绑在 res://fonts/Inter.ttf）。
/// 加载失败时返回 null，调用方回退到系统默认字体。
/// </summary>
public static class AppFonts
{
    private static FontFile? _inter;
    private static bool _tried;

    public static FontFile? Inter
    {
        get
        {
            if (!_tried)
            {
                _tried = true;
                _inter = LoadInter();
            }
            return _inter;
        }
    }

    private static FontFile? LoadInter()
    {
        // 1) 直接读取源文件（开发/编辑器运行，不依赖导入缓存）
        try
        {
            string abs = ProjectSettings.GlobalizePath("res://fonts/Inter.ttf");
            if (System.IO.File.Exists(abs))
            {
                var f = new FontFile();
                if (f.LoadDynamicFont(abs) == Error.Ok) return f;
            }
        }
        catch { /* ignore */ }

        // 2) 走 Godot 导入资源（导出后 .ttf 被导入进 pck）
        try
        {
            if (ResourceLoader.Exists("res://fonts/Inter.ttf"))
            {
                var f = ResourceLoader.Load<FontFile>("res://fonts/Inter.ttf");
                if (f != null) return f;
            }
        }
        catch { /* ignore */ }

        return null;
    }
}
