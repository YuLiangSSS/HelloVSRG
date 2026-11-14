using Godot;

using System;

namespace HelloVSRG.Core;

/// <summary>图片处理小工具。</summary>
public static class ImageUtil
{
    /// <summary>
    /// 纹理单轴上限。与 osu!lazer 的 MaxDimensionLimitedTextureLoaderStore 保持一致（8192）。
    /// </summary>
    public const int MaxTextureSide = 8192;

    /// <summary>
    /// 限制纹理尺寸（对齐 osu!lazer 的 MaxDimensionLimitedTextureLoaderStore）。
    ///
    /// 关键点：**逐轴独立缩到上限，不做等比缩放**。
    /// osu 皮肤会用超长图（例如 128x40000）靠引擎的缩放机制做出「面尾缩短」效果，
    /// 这类图依赖原始宽度；等比缩小会把短边一并压掉，渲染时两侧出现细白边。
    /// 所以这里只压超限的那一轴，另一轴保持原像素数。
    /// </summary>
    public static Image ClampToMaxSize(Image image)
    {
        int w = image.GetWidth();
        int h = image.GetHeight();
        if (w <= MaxTextureSide && h <= MaxTextureSide) return image;

        int newW = Math.Min(w, MaxTextureSide);
        int newH = Math.Min(h, MaxTextureSide);

        GD.PushWarning($"贴图 {w}x{h} 超出纹理上限，逐轴缩放到 {newW}x{newH}（保持宽度不被压缩）");

        var copy = (Image)image.Duplicate();
        copy.Resize(newW, newH, Image.Interpolation.Bilinear);
        return copy;
    }
}
