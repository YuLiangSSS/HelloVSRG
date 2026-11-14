using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>图片处理小工具。</summary>
public static class ImageUtil
{
    /// <summary>
    /// 保守的纹理边长上限。多数设备支持 8192~16384，取 8192 更稳。
    /// </summary>
    public const int MaxTextureSide = 8192;

    /// <summary>
    /// 超过纹理上限的图等比缩小到上限内。
    ///
    /// GPU 对纹理尺寸有硬上限，皮肤里存在 128x40000 这种超长条贴图，
    /// 直接上传会创建失败，并导致后续渲染整帧报 "uninitialized RID"。
    /// 这些长条图本来就会被拉伸/平铺使用，缩小后观感几乎无差别。
    /// </summary>
    public static Image ClampToMaxSize(Image image)
    {
        int w = image.GetWidth();
        int h = image.GetHeight();
        if (w <= MaxTextureSide && h <= MaxTextureSide) return image;

        float scale = Math.Min(MaxTextureSide / (float)w, MaxTextureSide / (float)h);
        int newW = Math.Max(1, (int)(w * scale));
        int newH = Math.Max(1, (int)(h * scale));

        GD.PushWarning($"图片 {w}x{h} 超出纹理上限，已缩放到 {newW}x{newH}");

        var copy = (Image)image.Duplicate();
        copy.Resize(newW, newH, Image.Interpolation.Bilinear);
        return copy;
    }
}
