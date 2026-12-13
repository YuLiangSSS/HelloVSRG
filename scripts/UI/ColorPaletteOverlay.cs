using Godot;

using System;

using HelloVSRG.Core;

namespace HelloVSRG.UI;

/// <summary>
/// 通用调色板浮层：大量 HSV 预设 + 自定义 Hex。
/// 只负责「选一个颜色」，不依赖判定档位；以后做渐变的每个 color stop 都可以复用。
/// </summary>
public sealed partial class ColorPaletteOverlay : Control
{
    private PanelContainer _panel = null!;
    private LineEdit _hexInput = null!;
    private SignalOverlayEffect _effect = null!;
    private bool _closing;

    public event Action<Color>? ColorPicked;
    public event Action? Closed;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        var dim = new ColorRect
        {
            Color = new Color(0, 0, 0, 0.42f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Ui.Fill(dim);
        AddChild(dim);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        _panel = new PanelContainer { CustomMinimumSize = new Vector2(456, 0), MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            Ui.Style(0, Ui.Panel, Ui.Accent with { A = 0.45f }, 1, 14, 22, 18));
        center.AddChild(_panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        var title = Ui.MakeLabel(Ui.T("palette.title"), 19, Colors.White);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);

        var close = new Button { Text = "×", CustomMinimumSize = new Vector2(32, 30) };
        close.AddThemeFontSizeOverride("font_size", 18);
        close.Pressed += Close;
        header.AddChild(close);

        var hint = Ui.MakeLabel(Ui.T("palette.hint"), 12, Ui.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(hint);

        var grid = new GridContainer { Columns = 10 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        box.AddChild(grid);

        foreach (var color in ColorPalette.Presets)
        {
            var swatch = new Button
            {
                CustomMinimumSize = new Vector2(34, 26),
                TooltipText = "#" + color.ToHtml(color.A < 0.999f),
            };
            swatch.AddThemeStyleboxOverride("normal", Ui.Style(0, color, Ui.TextDim, 1, 5, 0, 0));
            swatch.AddThemeStyleboxOverride("hover", Ui.Style(0, color, Colors.White, 2, 5, 0, 0));
            swatch.AddThemeStyleboxOverride("pressed", Ui.Style(0, color, Colors.White, 2, 5, 0, 0));
            swatch.Pressed += () => Pick(color);
            grid.AddChild(swatch);
        }

        var customRow = new HBoxContainer();
        customRow.AddThemeConstantOverride("separation", 8);
        box.AddChild(customRow);

        var customLabel = Ui.MakeLabel(Ui.T("palette.hex"), 14, Ui.Text);
        customLabel.VerticalAlignment = VerticalAlignment.Center;
        customRow.AddChild(customLabel);

        _hexInput = new LineEdit
        {
            PlaceholderText = "#RRGGBB / #RRGGBBAA",
            CustomMinimumSize = new Vector2(210, 36),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _hexInput.TextSubmitted += _ => ApplyHex();
        customRow.AddChild(_hexInput);

        var apply = Ui.MakeButton(Ui.T("colors.applyHex"), ApplyHex, 14);
        apply.CustomMinimumSize = new Vector2(0, 36);
        customRow.AddChild(apply);

        var footer = Ui.MakeLabel(Ui.T("palette.footer"), 12, Ui.TextDim);
        footer.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(footer);

        _effect = new SignalOverlayEffect();
        Ui.Fill(_effect);
        AddChild(_effect);
    }

    public void Open(Color current)
    {
        if (_closing) return;
        _hexInput.Text = "#" + current.ToHtml(current.A < 0.999f);
        MoveToFront();
        _effect.Open(this, _panel);
        _hexInput.GrabFocus();
        _hexInput.SelectAll();
    }

    public void Close()
    {
        if (!Visible || _closing) return;
        _closing = true;
        if (!_effect.Close(this, _panel, () =>
        {
            _closing = false;
            Closed?.Invoke();
        }))
            _closing = false;
    }

    private void Pick(Color color)
    {
        ColorPicked?.Invoke(color);
        Close();
    }

    private void ApplyHex()
    {
        string text = _hexInput.Text.Trim();
        if (text.Length == 0) return;
        if (!text.StartsWith('#')) text = "#" + text;
        try
        {
            var color = Color.FromHtml(text);
            Pick(color);
        }
        catch
        {
            _hexInput.AddThemeColorOverride("font_color", Ui.Danger);
            GetTree().CreateTimer(1.2).Timeout += () =>
            {
                if (IsInstanceValid(_hexInput)) _hexInput.RemoveThemeColorOverride("font_color");
            };
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
        {
            if (!_panel.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
                Close();
            AcceptEvent();
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Visible || _closing) return;
        if (@event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.Escape)
        {
            Close();
            AcceptEvent();
        }
    }
}
