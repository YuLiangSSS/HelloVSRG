using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>一张皮肤贴图，附带 osu @2x 的显示尺寸换算。</summary>
public sealed class SkinTexture
{
    public Texture2D Texture;

    /// <summary>@2x 图为 2（逻辑尺寸 = 像素尺寸 / 2），普通图为 1。</summary>
    public float ScaleAdjust = 1f;

    /// <summary>纹理像素尺寸缓存：DisplaySize 每帧被大量访问，避免反复走引擎 GetSize()。</summary>
    public readonly Vector2 PixelSize;

    /// <summary>
    /// 原图未裁剪时的像素尺寸。超长皮肤图会被裁到 GPU 上限，
    /// 但长条体取样比例必须按原图高度计算，否则圆头会被放大/拉伸。
    /// </summary>
    public readonly Vector2 SourcePixelSize;

    private bool? _fullyTransparent;
    private Rect2I? _opaqueBounds;

    /// <summary>
    /// 不透明像素的范围（纹理像素坐标）。全透明返回高度为 0 的矩形。
    /// 用于「自动拼接」：把带透明留白的贴图对准，避免长条出现缝隙或错位。
    /// </summary>
    public Rect2I OpaqueBounds
    {
        get
        {
            if (_opaqueBounds.HasValue) return _opaqueBounds.Value;

            var result = new Rect2I(0, 0, 0, 0);
            try
            {
                var image = Texture.GetImage();
                if (image != null)
                {
                    Rect2I bounds = image.GetUsedRect();
                    result = bounds;
                }
            }
            catch
            {
                // 读不到就当整张都不透明
                result = new Rect2I(0, 0, (int)Texture.GetWidth(), (int)Texture.GetHeight());
            }

            _opaqueBounds = result;
            return result;
        }
    }

    /// <summary>贴图顶部透明留白的逻辑像素数。</summary>
    public float OpaqueTop => OpaqueBounds.Position.Y / ScaleAdjust;

    /// <summary>贴图底部透明留白的逻辑像素数。</summary>
    public float OpaqueBottom
        => Math.Max(0, DisplayHeight - (OpaqueBounds.Position.Y + OpaqueBounds.Size.Y) / ScaleAdjust);

    /// <summary>贴图左侧透明留白的逻辑像素数。</summary>
    public float OpaqueLeft => OpaqueBounds.Position.X / ScaleAdjust;

    /// <summary>贴图右侧透明留白的逻辑像素数。</summary>
    public float OpaqueRight
        => Math.Max(0, DisplayWidth - (OpaqueBounds.Position.X + OpaqueBounds.Size.X) / ScaleAdjust);

    /// <summary>不透明内容的逻辑宽度。</summary>
    public float OpaqueWidth => OpaqueBounds.Size.X / ScaleAdjust;

    /// <summary>不透明内容的逻辑高度。</summary>
    public float OpaqueHeight => OpaqueBounds.Size.Y / ScaleAdjust;

    /// <summary>
    /// 贴图是否全透明（皮肤里常见的空占位图）。
    /// 首次访问时采样检测一次并缓存，判定图每帧都会用到。
    /// </summary>
    public bool IsFullyTransparent
    {
        get
        {
            if (_fullyTransparent.HasValue) return _fullyTransparent.Value;

            bool result = false;
            try
            {
                var image = Texture.GetImage();
                if (image != null)
                {
                    // 粗采样：按网格取点，任何一个不透明就认为有内容
                    result = true;
                    int stepX = Math.Max(1, image.GetWidth() / 16);
                    int stepY = Math.Max(1, image.GetHeight() / 16);

                    for (int y = 0; y < image.GetHeight() && result; y += stepY)
                    {
                        for (int x = 0; x < image.GetWidth(); x += stepX)
                        {
                            if (image.GetPixel(x, y).A > 0.02f) { result = false; break; }
                        }
                    }
                }
            }
            catch
            {
                result = false;
            }

            _fullyTransparent = result;
            return result;
        }
    }

    /// <summary>osu 语义下的逻辑尺寸（@2x 已除以 2）。</summary>
    public Vector2 DisplaySize => PixelSize / ScaleAdjust;

    public float DisplayWidth => PixelSize.X / ScaleAdjust;

    public float DisplayHeight => PixelSize.Y / ScaleAdjust;

    public float PixelWidth => PixelSize.X;

    public float PixelHeight => PixelSize.Y;

    /// <summary>原图像素高度（裁剪前）。</summary>
    public float SourcePixelHeight => SourcePixelSize.Y;

    public SkinTexture(Texture2D texture, float scaleAdjust, Vector2? sourcePixelSize = null)
    {
        Texture = texture;
        ScaleAdjust = scaleAdjust;
        PixelSize = texture.GetSize();
        SourcePixelSize = sourcePixelSize ?? PixelSize;
    }
}

/// <summary>一条 osu 皮肤动画：由 name-0、name-1 ... 多个帧组成（单帧也用它包一层）。</summary>
public sealed class SkinAnimation
{
    public readonly SkinTexture[] Frames;
    public readonly double FrameLengthMs;
    public readonly bool Loop;

    public SkinAnimation(SkinTexture[] frames, double frameLengthMs, bool loop)
    {
        Frames = frames;
        FrameLengthMs = Math.Max(1.0, frameLengthMs);
        Loop = loop;
    }

    public SkinTexture First => Frames[0];
    public Texture2D Texture => Frames[0].Texture;
    public float DisplayWidth => Frames[0].DisplayWidth;
    public float DisplayHeight => Frames[0].DisplayHeight;

    public SkinTexture FrameAt(double elapsedMs)
    {
        if (Frames.Length == 1) return Frames[0];

        long index = (long)Math.Floor(Math.Max(0.0, elapsedMs) / FrameLengthMs);
        if (Loop) index %= Frames.Length;
        else if (index >= Frames.Length) index = Frames.Length - 1;
        return Frames[(int)index];
    }
}

/// <summary>
/// 把某个键数的皮肤配置解析成可直接绘制的资产。
/// 命名规则与回退链都对齐 osu!lazer：
/// - 音符 / 长条头 / 长条体 / 长条尾：NoteImageN、NoteImageNH、NoteImageNL、NoteImageNT，
///   未配置时按 DefaultColumnIndex 取 mania-note{1|2|S}；长条尾回退到头部，再回退到普通音符。
/// - 按键：KeyImageN / KeyImageND，未配置时用 mania-key{1|2|S} 与 mania-key{1|2|S}D。
/// - 判定：mania-hit300g / 300 / 200 / 100 / 50 / 0，skin.ini 里的 Hit* 可改名。
/// </summary>
public sealed class ManiaSkinAssets
{
    public SkinInfo Skin = null!;
    public ManiaSkinConfig Config = null!;
    public SkinElementConfig ElementConfig = null!;

    public int KeyCount;

    /// <summary>皮肤里是否有该键数的 [Mania] 段（没有则整体退回默认绘制）。</summary>
    public bool HasKeyModeConfig;

    public SkinTexture?[] Note = Array.Empty<SkinTexture?>();
    public SkinTexture?[] NoteHead = Array.Empty<SkinTexture?>();
    public SkinTexture?[] NoteBody = Array.Empty<SkinTexture?>();
    public SkinTexture?[] NoteTail = Array.Empty<SkinTexture?>();
    public SkinTexture?[] KeyUp = Array.Empty<SkinTexture?>();
    public SkinTexture?[] KeyDown = Array.Empty<SkinTexture?>();

    /// <summary>判定图，按 Perfect/Great/Good/Bad/Miss 顺序。</summary>
    public SkinTexture?[] Judgement = Array.Empty<SkinTexture?>();

    /// <summary>mania-stage-light（按下时的那束光）。</summary>
    public SkinAnimation? StageLight;

    /// <summary>LightingN：普通音符/面尾的打击光（LegacyHitExplosion 用的 ExplosionImage）。</summary>
    public SkinAnimation? ExplosionImage;

    /// <summary>LightingL：长条按住时的光（LegacyBodyPiece 的 HoldNoteLightImage）。</summary>
    public SkinAnimation? HoldNoteLightImage;

    /// <summary>mania-stage-left / mania-stage-right / mania-stage-hint。</summary>
    public SkinTexture? StageLeft;
    public SkinTexture? StageRight;
    public SkinTexture? StageHint;

    public bool AnyNoteImage;
    public bool AnyKeyImage;
    public bool AnyJudgement;
    public bool AnyStage;

    public static ManiaSkinAssets Build(SkinInfo skin, int keyCount)
    {
        var assets = new ManiaSkinAssets
        {
            Skin = skin,
            KeyCount = keyCount,
            Config = skin.Ini.ForKeys(keyCount),
            ElementConfig = SkinElementConfig.Load(skin),
        };

        assets.HasKeyModeConfig = !skin.IsDefault && skin.Ini.Mania.ContainsKey(keyCount);

        assets.Note = new SkinTexture?[keyCount];
        assets.NoteHead = new SkinTexture?[keyCount];
        assets.NoteBody = new SkinTexture?[keyCount];
        assets.NoteTail = new SkinTexture?[keyCount];
        assets.KeyUp = new SkinTexture?[keyCount];
        assets.KeyDown = new SkinTexture?[keyCount];

        if (skin.IsDefault)
        {
            assets.Judgement = new SkinTexture?[5];
            return assets;
        }

        for (int i = 0; i < keyCount; i++)
        {
            string fallback = ManiaSkinConfig.DefaultColumnIndex(keyCount, i);
            bool noteUseSkin = assets.GetElementUse($"mania-note{fallback}") == SkinElementUse.Skin;
            bool keyUseSkin = assets.GetElementUse($"mania-key{fallback}") == SkinElementUse.Skin;

            assets.Note[i] = noteUseSkin ? Sprite(skin, TryGet(assets.Config.NoteImage, i), $"mania-note{fallback}") : null;

            // 长条头/体/尾的回退链与 osu 一致：
            // 都没配置时全部退回普通音符贴图，保证一条长条的颜色是统一的。
            // （只配了 NoteImageN、没单独配 NH/NL/NT 的皮肤非常常见）
            assets.NoteHead[i] = noteUseSkin
                ? Sprite(skin, TryGet(assets.Config.NoteImageH, i), $"mania-note{fallback}H") ?? assets.Note[i]
                : null;

            // 长条体：如果皮肤里带拆分好的「面身」图（LNBodyMid / 面身纯色段），
            // 优先用它，配合下面单独取样的面尾，得到清晰的面尾缩短效果。
            assets.NoteBody[i] = noteUseSkin
                ? Sprite(skin, TryGet(assets.Config.NoteImageL, i), $"mania-note{fallback}L") ?? assets.Note[i]
                : null;

            assets.NoteTail[i] = noteUseSkin
                ? Sprite(skin, TryGet(assets.Config.NoteImageT, i), $"mania-note{fallback}T") ?? assets.Note[i]
                : null;

            assets.KeyUp[i] = keyUseSkin ? Sprite(skin, TryGet(assets.Config.KeyImage, i), $"mania-key{fallback}") : null;
            assets.KeyDown[i] = keyUseSkin
                ? Sprite(skin, TryGet(assets.Config.KeyImageD, i), $"mania-key{fallback}D") ?? assets.KeyUp[i]
                : null;

            assets.AnyNoteImage |= assets.Note[i] != null;
            assets.AnyKeyImage |= assets.KeyUp[i] != null;
        }

        assets.StageLight = Animation(skin, assets.Config.StageLight, "mania-stage-light", true,
            1000.0 / Math.Max(1, assets.Config.LightFramePerSecond));
        assets.StageLeft = Sprite(skin, assets.Config.StageLeft, "mania-stage-left");
        assets.StageRight = Sprite(skin, assets.Config.StageRight, "mania-stage-right");
        assets.StageHint = Sprite(skin, assets.Config.StageHint, "mania-stage-hint");
        assets.AnyStage = assets.StageLeft != null || assets.StageRight != null;

        assets.ExplosionImage = Animation(skin, assets.Config.LightingN, "lightingN", false);
        assets.HoldNoteLightImage = Animation(skin, assets.Config.LightingL, "lightingL", true);

        // 判定图：skin.ini 可改名，缺省用 mania-hit*；并没有退到普通模式的 hit*
        assets.Judgement = new SkinTexture?[5];
        assets.Judgement[0] = Sprite(skin, TryGet(assets.Config.HitImages, "300g"), "mania-hit300g");
        assets.Judgement[1] = Sprite(skin, TryGet(assets.Config.HitImages, "300"), "mania-hit300");
        assets.Judgement[2] = Sprite(skin, TryGet(assets.Config.HitImages, "200"), "mania-hit200");
        assets.Judgement[3] = Sprite(skin, TryGet(assets.Config.HitImages, "100"), "mania-hit100");
        assets.Judgement[4] = Sprite(skin, TryGet(assets.Config.HitImages, "0"), "mania-hit0");

        foreach (var judge in assets.Judgement) assets.AnyJudgement |= judge != null;

        return assets;
    }

    private static string? TryGet(System.Collections.Generic.Dictionary<int, string> map, int index)
        => map.TryGetValue(index, out var value) ? value : null;

    private static string? TryGet(System.Collections.Generic.Dictionary<string, string> map, string key)
        => map.TryGetValue(key, out var value) ? value : null;

    /// <summary>先按 ini 里配置的名字找，找不到再按约定名找。</summary>
    private static SkinTexture? Sprite(SkinInfo skin, string? configured, string conventional)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var texture = LoadWithScale(skin, configured!);
            if (texture != null) return texture;
        }

        return LoadWithScale(skin, conventional);
    }

    private static SkinTexture? LoadWithScale(SkinInfo skin, string name)
    {
        // 先试 @2x（lazer: 优先高清图），再试普通图
        foreach (var (candidate, scale) in new[] { (name + "@2x", 2f), (name, 1f) })
        {
            var texture = SkinLibrary.LoadSprite(skin, candidate, out Vector2 sourcePixelSize);
            if (texture != null) return new SkinTexture(texture, scale, sourcePixelSize);
        }

        return null;
    }

    /// <summary>
    /// 读一条 osu 皮肤动画：name-0、name-1 ... 依次找，找不到再退回单张 name。
    /// 帧时长按 osu 的规则（LegacyHitExplosion / LegacyBodyPiece）计算。
    /// </summary>
    private static SkinAnimation? Animation(SkinInfo skin, string? configured, string conventional,
        bool loop, double? frameLengthMs = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var animation = AnimationByName(skin, configured!, loop, frameLengthMs);
            if (animation != null) return animation;
        }

        return AnimationByName(skin, conventional, loop, frameLengthMs);
    }

    private static SkinAnimation? AnimationByName(SkinInfo skin, string name, bool loop, double? frameLengthMs)
    {
        var frames = new List<SkinTexture>();
        for (int i = 0; i < 1024; i++)
        {
            var frame = LoadWithScale(skin, $"{name}-{i}");
            if (frame == null) break;
            frames.Add(frame);
        }

        if (frames.Count == 0)
        {
            var single = LoadWithScale(skin, name);
            if (single == null) return null;
            frames.Add(single);
        }

        double frameLength = frameLengthMs
                             ?? (frames.Count > 1
                                 ? Math.Max(1000.0 / 60.0, 170.0 / frames.Count)
                                 : 1000.0 / 60.0);
        return new SkinAnimation(frames.ToArray(), frameLength, loop);
    }

    // ---------- 尺寸计算（对齐 osu 的规则） ----------

    /// <summary>某列的目标宽度：ColumnWidth 缺项时用 30（osu 默认）。</summary>
    public float ColumnWidth(int column)
    {
        var widths = Config.ColumnWidth;
        if (widths.Length == 0) return 30f;
        if (column < widths.Length && widths[column] > 0) return widths[column];
        return widths[0] > 0 ? widths[0] : 30f;
    }

    public float ColumnSpacing(int column)
    {
        var spacing = Config.ColumnSpacing;
        if (column < 0 || column >= spacing.Length) return 0f;
        return spacing[column];
    }

    /// <summary>该皮肤元素的显示方式（没配置过时保持旧行为：使用皮肤内元素）。</summary>
    public SkinElementUse GetElementUse(string id) => ElementConfig.GetUse(Skin, id);

    public bool IsElementOff(string id) => GetElementUse(id) == SkinElementUse.Off;

    public bool UsesSkinElement(string id) => GetElementUse(id) == SkinElementUse.Skin;

    /// <summary>LightingN 打击光的缩放：LightingNWidth 有值按它，否则按列宽/30（2.5+ 版本）。</summary>
    public float ExplosionScale(int column)
    {
        if (Skin.Ini.Version < 2.5f) return 1f;
        var widths = Config.LightingNWidth;
        if (column >= 0 && column < widths.Length && widths[column] != 0)
            return widths[column] / 30f;
        return ColumnWidth(column) / 30f;
    }

    /// <summary>LightingL 长条光的缩放：LightingLWidth 有值按它，否则按列宽/30（2.5+ 版本）。</summary>
    public float HoldNoteLightScale(int column)
    {
        if (Skin.Ini.Version < 2.5f) return 1f;
        var widths = Config.LightingLWidth;
        if (column >= 0 && column < widths.Length && widths[column] != 0)
            return widths[column] / 30f;
        return ColumnWidth(column) / 30f;
    }

    public Color ColumnBackground(int column)
    {
        // ColourN 是 1 基，且表示泳道底色而不是音符颜色
        if (Config.Colour.TryGetValue(column + 1, out var color)) return color;
        return new Color(0f, 0f, 0f, 1f);
    }

    public Color ColumnLight(int column)
    {
        if (Config.ColourLight.TryGetValue(column + 1, out var color)) return color;
        return Colors.White;
    }

    /// <summary>
    /// 音符绘制高度：高度 = 纹理高 × WidthForNoteHeightScale / 纹理宽。
    /// 也就是说改列宽只改音符宽度，改 WidthForNoteHeightScale 才改高度。
    /// </summary>
    public float NoteHeight(int column, SkinTexture texture)
    {
        float reference = NoteHeightReference();
        if (texture.DisplayWidth <= 0.001f) return reference;
        return texture.DisplayHeight * reference / texture.DisplayWidth;
    }

    /// <summary>WidthForNoteHeightScale 未设（或 ≤0）时用最小列宽作参考宽。</summary>
    public float NoteHeightReference()
    {
        if (Config.WidthForNoteHeightScale > 0) return Config.WidthForNoteHeightScale;

        float min = float.MaxValue;
        for (int i = 0; i < KeyCount; i++)
        {
            float w = ColumnWidth(i);
            if (w > 0) min = Mathf.Min(min, w);
        }

        return min is float.MaxValue or <= 0 ? 30f : min;
    }

    /// <summary>是否已启用面尾缩短（皮肤版本 ≥2.5 或显式配置 NoteBodyStyle 2/3/4）。</summary>
    public bool BodyShouldRepeat =>
        Skin is { IsDefault: false }
        && Config.HasNoteBodyStyle ? Config.NoteBodyStyle is 2 or 3 or 4 : Skin.Ini.Version >= 2.5f;

    /// <summary>
    /// osu 长条体的参考高度。超长图（面尾缩短类皮肤）按这个值换算长度比例，
    /// 与 osu!lazer 的 LegacyBodyPiece 保持一致。
    /// </summary>
    public const float HoldBodyReferenceHeight = 32800f;

    // ---------- 布局（osu 480 高坐标系） ----------

    /// <summary>osu 布局基准高度。</summary>
    public const float LogicalHeight = 480f;

    /// <summary>轨道总宽度（列宽之和）。</summary>
    public float TotalColumnWidth()
    {
        float total = 0;
        for (int i = 0; i < KeyCount; i++) total += ColumnWidth(i);
        return total;
    }

    /// <summary>
    /// 第 column 列在 osu 480 坐标系里的左边界。
    /// 优先按 ColumnStart 定位；皮肤没写 ColumnStart 时就居中。
    /// </summary>
    public float ColumnLeftLogical(int column, float playfieldWidth)
    {
        float total = TotalColumnWidth();
        float start;

        if (Config.ColumnStart > 0 && Config.ColumnStart + total <= playfieldWidth + 1)
            start = Config.ColumnStart;
        else
            start = (playfieldWidth - total) * 0.5f;

        float x = start;
        for (int i = 0; i < column; i++)
        {
            x += ColumnWidth(i);
            x += ColumnSpacing(i);
        }

        return x;
    }

    /// <summary>
    /// 判定线位置：osu 的 HitPosition 是从顶部算的 Y（480 高度内），
    /// 所以 480 表示最下方。这里换算成「从底部算的距离」再返回给绘制层。
    /// 与 lazer 的 LegacyManiaSkinDecoder 一致：读取时先把 HitPosition 限制在 240..480。
    /// </summary>
    public float HitPositionFromBottom()
        => LogicalHeight - HitPositionFromTop();

    /// <summary>判定线距顶部的高度（480 坐标系），范围与 lazer 的 HitPosition 同样限制在 240..480。</summary>
    public float HitPositionFromTop()
        => Mathf.Clamp(Config.HitPosition, 240f, LogicalHeight);
}
