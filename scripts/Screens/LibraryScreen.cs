using Godot;

using System;
using System.Collections.Generic;
using System.IO;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 曲库页面：导入 .osz 谱面包与 .osk 皮肤包，查看目录与导入日志。
/// 任何界面拖入文件都会走到这里（由 Game 统一转发）。
/// </summary>
public sealed partial class LibraryScreen : Screen
{
    private Label _status = null!;
    private Label _log = null!;
    private ProgressBar _progress = null!;
    private Button _pickButton = null!;
    private Button _backButton = null!;
    private FileDialog? _dialog;

    private readonly List<string> _lines = new();
    private bool _busy;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        var header = Ui.MakeHeader(Ui.T("library.title"), out var actions);
        column.AddChild(header);

        actions.AddChild(Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.ShowMainMenu(), 17));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        column.AddChild(Ui.MakeLabel(Ui.T("library.desc"), 17, TextDim));
        column.AddChild(Ui.MakeLabel(Ui.T("library.descFormats"), 15, TextDim));

        var mapsetPath = Ui.MakeLabel(Ui.T("library.mapset", ChartLibrary.MapsetPath), 14, TextDim);
        mapsetPath.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        column.AddChild(mapsetPath);

        var skinsPath = Ui.MakeLabel(Ui.T("library.skins", SkinLibrary.SkinsPath), 14, TextDim);
        skinsPath.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        column.AddChild(skinsPath);

        _status = Ui.MakeLabel(Ui.T("library.hint"), 19, TextColor);
        column.AddChild(_status);

        _progress = new ProgressBar
        {
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 10),
        };
        column.AddChild(_progress);

        var buttons = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        buttons.AddThemeConstantOverride("separation", 12);
        column.AddChild(buttons);

        _pickButton = Ui.MakeButton(Ui.T("library.pick"), OnPickPressed, 18);
        _pickButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(_pickButton);

        _backButton = Ui.MakeButton(Ui.T("select.backToMenu"), () => Game.Instance?.ShowMainMenu(), 17);
        _backButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(_backButton);

        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var rescan = Ui.MakeButton(Ui.T("library.rescan"), () =>
        {
            var songs = ChartLibrary.Scan();
            int charts = 0;
            foreach (var s in songs) charts += s.Charts.Count;
            _status.Text = Ui.T("library.library", songs.Count, charts);
        }, 17);
        rescan.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(rescan);

        // 日志
        var panel = Ui.MakePanel();
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(panel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        panel.AddChild(scroll);

        _log = Ui.MakeLabel("", 15, TextDim);
        _log.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _log.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _log.SizeFlagsVertical = SizeFlags.ExpandFill;
        scroll.AddChild(_log);

        // 文件选择框
        _dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFiles,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = Ui.T("library.pick"),
            UseNativeDialog = true,
        };
        _dialog.AddFilter("*.osz,*.osk,*.zip", "osu! (*.osz, *.osk, *.zip)");
        _dialog.FilesSelected += OnFilesSelected;
        AddChild(_dialog);
    }

    public override void _Ready()
    {
        base._Ready();
        GetWindow().FilesDropped += OnFilesDropped;
    }

    public override void _ExitTree()
    {
        GetWindow().FilesDropped -= OnFilesDropped;
        base._ExitTree();
    }

    private void OnPickPressed()
    {
        if (_busy) return;
        _dialog?.PopupCentered(new Vector2I(1100, 700));
    }

    private void OnFilesSelected(string[] paths) => ImportPaths(new Godot.Collections.Array<string>(paths));

    private void OnFilesDropped(string[] paths) => ImportDropped(paths);

    /// <summary>供 Game 转发拖放 / 外部触发的导入。</summary>
    public void ImportDropped(string[] paths) => ImportPaths(new Godot.Collections.Array<string>(paths));

    /// <summary>按扩展名分流：.osk 当皮肤，其余当谱面包。</summary>
    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".osz" or ".osk" or ".zip";
    }

    private async void ImportPaths(Godot.Collections.Array<string> paths)
    {
        if (_busy) return;

        var targets = new List<string>();
        foreach (var path in paths)
        {
            if (IsSupported(path) && File.Exists(path)) targets.Add(path);
        }

        if (targets.Count == 0)
        {
            AppendLog(Ui.T("library.noFiles"));
            _status.Text = Ui.T("library.noFiles");
            return;
        }

        _busy = true;
        _pickButton.Disabled = true;
        _backButton.Disabled = true;
        _progress.Value = 0;
        _log.Text = "";

        int songs = 0;
        int charts = 0;
        int skins = 0;
        var errors = new List<string>();

        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            string name = Path.GetFileName(target);
            string ext = Path.GetExtension(target).ToLowerInvariant();

            _status.Text = Ui.T("library.progress", i + 1, targets.Count, name);
            AppendLog($"== {name}");

            if (ext == ".osk")
            {
                var result = SkinLibrary.ImportOsk(target);
                AppendLog(result.Message);

                if (result.Ok)
                {
                    skins++;
                    Game.Instance?.Notify(Ui.T("notify.skinImported"), "success");
                }
                else
                {
                    errors.Add(result.Message);
                    Game.Instance?.Notify(Ui.T("notify.skinFailed", result.Message), "error");
                }
            }
            else
            {
                var summary = await OszImporter.ImportAsync(target);

                songs += summary.Songs;
                charts += summary.Charts;
                foreach (var line in summary.ToMessage().Split('\n')) AppendLog(line);

                if (summary.Songs > 0)
                    Game.Instance?.Notify(Ui.T("notify.songImported", summary.Songs, summary.Charts), "success");
                else
                    Game.Instance?.Notify(Ui.T("notify.songFailed", name), "error");

                errors.AddRange(summary.Errors);
            }

            _progress.Value = (i + 1) / (double)targets.Count;
        }

        _busy = false;
        _pickButton.Disabled = false;
        _backButton.Disabled = false;

        _status.Text = errors.Count > 0
            ? Ui.T("library.doneWithErrors", songs, charts, errors.Count)
            : Ui.T("library.done", songs, charts);

        AppendLog("");
        AppendLog(Ui.T("library.allDone", songs, charts, skins));
        AppendLog(Ui.T("library.goSelect"));
    }

    private void AppendLog(string line)
    {
        _lines.Add(line);
        if (_lines.Count > 500) _lines.RemoveRange(0, _lines.Count - 500);
        _log.Text = string.Join("\n", _lines);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || _busy) return;
        if (key.Keycode == Key.Escape)
        {
            Game.Instance?.ShowMainMenu();
            AcceptEvent();
        }
    }
}
