using Godot;

namespace HelloVSRG.Core;

/// <summary>
/// Glitch 故障 Mod 用的「上一界面截图」缓存。
/// 在开始游玩前截一张当前界面（通常是选歌界面），游玩中可把它的方形区块随机贴到画面上。
/// </summary>
public static class GlitchSnapshot
{
    public static ImageTexture? PreviousScreen { get; private set; }

    /// <summary>截取当前视口画面（交给 Glitch Mod 做区块素材）。</summary>
    public static void Capture(Viewport viewport)
    {
        try
        {
            var image = viewport.GetTexture().GetImage();
            if (image == null) return;
            PreviousScreen = ImageTexture.CreateFromImage(image);
        }
        catch
        {
            // 忽略截图失败，Glitch 会退化为纯位移/色差
        }
    }

    public static void Clear() => PreviousScreen = null;
}
