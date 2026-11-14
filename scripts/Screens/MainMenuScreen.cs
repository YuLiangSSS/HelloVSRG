using Godot;

using System;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

public sealed partial class MainMenuScreen : Screen
{
    protected override void Build()
    {
        var root = new VBoxContainer();
        Ui.Fill(root);
        root.AddThemeConstantOverride("separation", 0);
        AddChild(root);

        // 顶部标题区
        var header = new VBoxContainer { CustomMinimumSize = new Vector2(0, 240) };
        header.AddThemeConstantOverride("separation", 6);
        root.AddChild(header);

        header.AddChild(Ui.Spacer(60));

        var title = Ui.MakeLabel("HelloVSRG", 84, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        header.AddChild(title);

        var subtitle = Ui.MakeLabel(Ui.T("menu.subtitle"), 20, TextDim);
        subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        header.AddChild(subtitle);

        header.AddChild(Ui.Spacer(26));

        // 中间菜单
        var center = new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(center);

        var menu = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) };
        menu.AddThemeConstantOverride("separation", 14);
        center.AddChild(menu);

        menu.AddChild(Ui.MakeButton(Ui.T("menu.play"), () => Game.Instance?.ShowSongSelect()));
        menu.AddChild(Ui.MakeButton(Ui.T("menu.library"), () => Game.Instance?.ShowLibrary()));
        menu.AddChild(Ui.MakeButton(Ui.T("menu.guide"), () => Game.Instance?.ShowGuide()));
        menu.AddChild(Ui.MakeButton(Ui.T("common.settings"),
            () => Game.Instance?.ShowSettings(() => Game.Instance?.ShowMainMenu())));
        menu.AddChild(Ui.MakeButton(Ui.T("menu.quit"), () => GetTree().Quit()));

        // 底部状态
        var footer = new CenterContainer { CustomMinimumSize = new Vector2(0, 96) };
        root.AddChild(footer);

        var info = Ui.MakeLabel(StatusText(), 16, TextDim);
        info.HorizontalAlignment = HorizontalAlignment.Center;
        footer.AddChild(info);
    }

    private static string StatusText()
    {
        var songs = ChartLibrary.Scan();
        int charts = 0;
        foreach (var s in songs) charts += s.Charts.Count;
        return songs.Count == 0
            ? Ui.T("menu.empty", ChartLibrary.MapsetPath)
            : Ui.T("menu.status", songs.Count, charts);
    }
}
