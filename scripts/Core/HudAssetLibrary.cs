using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// HUD 图片资源库：从 <see cref="AppPaths.PicturePath"/>（HudAssets/picture）读取图片，
/// 供 HUD 图片组件使用。玩家把图片/动图丢进该文件夹即可。
///
/// 支持 PNG / JPG / WEBP / BMP / SVG（静态）。动图（GIF/APNG）受 Godot 内置限制，
/// 这里只读取第一帧；需要逐帧动画时可以后续扩展。
/// </summary>
public static class HudAssetLibrary
{
    private static readonly string[] Extensions =
        { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".svg" };

    private static readonly Dictionary<string, (DateTime WriteTime, Texture2D Texture)> Cache = new();

    /// <summary>picture 目录下的图片文件名（排序）。</summary>
    public static List<string> ListImages()
    {
        var result = new List<string>();
        try
        {
            if (!Directory.Exists(AppPaths.PicturePath)) return result;
            foreach (var file in Directory.GetFiles(AppPaths.PicturePath))
            {
                if (!Extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
                var name = Path.GetFileName(file);
                if (!string.IsNullOrEmpty(name)) result.Add(name);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            // 忽略
        }
        return result;
    }

    /// <summary>按文件名加载图片；失败返回 null。</summary>
    public static Texture2D? Load(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        string path = Path.Combine(AppPaths.PicturePath, fileName);
        if (!File.Exists(path)) return null;

        try
        {
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(fileName, out var cached) && cached.WriteTime == stamp)
                return cached.Texture;

            var image = Image.LoadFromFile(path);
            if (image == null) return null;

            var texture = ImageTexture.CreateFromImage(image);
            Cache[fileName] = (stamp, texture);
            return texture;
        }
        catch (Exception e)
        {
            GD.PushWarning($"HUD 图片加载失败 {fileName}: {e.Message}");
            return null;
        }
    }
}
