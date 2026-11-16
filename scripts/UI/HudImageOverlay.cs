using Godot;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>HUD 图片组件：从 HudAssets/picture 读取图片并按配置位置/大小/透明度绘制。</summary>
public sealed partial class HudImageOverlay : Control
{
    private HudConfig _cfg = new();
    private Texture2D? _texture;
    private string _loadedFile = "";

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Configure(HudConfig cfg)
    {
        _cfg = cfg;

        if (!string.Equals(_loadedFile, cfg.ImageFile, System.StringComparison.OrdinalIgnoreCase))
        {
            _loadedFile = cfg.ImageFile;
            _texture = HudAssetLibrary.Load(cfg.ImageFile);
        }

        Visible = cfg.ShowImage && _texture != null;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_cfg.ShowImage || _texture == null) return;

        float s = Size.Y / 900f;
        float sx = Size.X / 1600f;
        var rect = new Rect2(_cfg.ImageX * sx, _cfg.ImageY * s,
            Mathf.Max(8f, _cfg.ImageWidth * sx), Mathf.Max(8f, _cfg.ImageHeight * s));
        DrawTextureRect(_texture, rect, false, new Color(1, 1, 1, Mathf.Clamp(_cfg.ImageOpacity, 0f, 1f)));
    }
}
