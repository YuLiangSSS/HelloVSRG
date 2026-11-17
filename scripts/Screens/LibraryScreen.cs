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
    private Button _lazerButton = null!;
    private Button _backButton = null!;
    private FileDialog? _dialog;
    private FileDialog? _lazerFolderPicker;
    private ConfirmationDialog? _realmDialog;
    private OptionButton? _realmOption;
    private Label? _realmTip;
    private List<string> _pendingRealms = new();

    private ItemList _folderList = null!;
    private Button _removeFolderButton = null!;
    private readonly List<string> _lines = new();
    private bool _busy;

    protected override void Build()
    {
        var margin = Ui.MakeScreenMargin();
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 14);
        margin.AddChild(column);

        var header = Ui.MakeNavBar(Ui.T("library.title"), () => Game.Instance?.GoBack(),
            out _, Ui.T("menu.title"));
        column.AddChild(header);

        column.AddChild(Ui.MakeLabel(Ui.T("library.desc"), 17, TextDim));
        column.AddChild(Ui.MakeLabel(Ui.T("library.descFormats"), 15, TextDim));

        var mapsetPath = Ui.MakeLabel(Ui.T("library.mapset", ChartLibrary.MapsetPath), 14, TextDim);
        mapsetPath.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        column.AddChild(mapsetPath);

        var skinsPath = Ui.MakeLabel(Ui.T("library.skins", SkinLibrary.SkinPath), 14, TextDim);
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

        _lazerButton = Ui.MakeButton(Ui.T("library.importLazer"), OnImportLazerPressed, 17);
        _lazerButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(_lazerButton);

        _backButton = Ui.MakeButton(Ui.T("common.back"), () => Game.Instance?.GoBack(), 17);
        _backButton.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(_backButton);

        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var rescan = Ui.MakeButton(Ui.T("library.rescan"), () =>
        {
            ChartLibrary.InvalidateCache();
            var songs = ChartLibrary.Scan();
            int charts = 0;
            foreach (var s in songs) charts += s.Charts.Count;
            _status.Text = Ui.T("library.library", songs.Count, charts);
        }, 17);
        rescan.SizeFlagsVertical = SizeFlags.ExpandFill;
        buttons.AddChild(rescan);

        // ---- 歌曲文件夹系统（beatoraja/Rizu 风格）----
        var folderHeader = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        folderHeader.AddThemeConstantOverride("separation", 12);
        column.AddChild(folderHeader);

        folderHeader.AddChild(Ui.MakeSectionTitle(Ui.T("folders.title"), 19));
        folderHeader.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var addFolder = Ui.MakeButton(Ui.T("folders.add"), OnAddFolderPressed, 15);
        addFolder.CustomMinimumSize = new Vector2(0, 40);
        folderHeader.AddChild(addFolder);

        var folderNote = Ui.MakeLabel(Ui.T("folders.note"), 14, TextDim);
        folderNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(folderNote);

        _folderList = new ItemList
        {
            CustomMinimumSize = new Vector2(0, 108),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AutoHeight = false,
        };
        _folderList.ItemSelected += _ => RefreshRemoveButton();
        var folderWrap = ListFactory.Wrap(_folderList, 10);
        folderWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(folderWrap);

        var removeRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40) };
        removeRow.AddThemeConstantOverride("separation", 10);
        column.AddChild(removeRow);

        _removeFolderButton = Ui.MakeButton(Ui.T("folders.remove"), OnRemoveFolderPressed, 14);
        _removeFolderButton.CustomMinimumSize = new Vector2(0, 36);
        _removeFolderButton.Disabled = true;
        removeRow.AddChild(_removeFolderButton);

        var folderHint = Ui.MakeLabel(Ui.T("folders.unsupportedNote"), 13, TextDim);
        folderHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        folderHint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        folderHint.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        removeRow.AddChild(folderHint);

        // 类型选择弹窗（新建用）
        _addDialog = MakeTypeDialog();
        AddChild(_addDialog);

        // 日志
        var panel = Ui.MakeCard(Ui.Presets.CardBg, null, 18, 12);
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        panel.CustomMinimumSize = new Vector2(0, 180);
        column.AddChild(panel);

        var logBox = new VBoxContainer();
        logBox.AddThemeConstantOverride("separation", 8);
        panel.AddChild(logBox);
        logBox.AddChild(Ui.MakeSectionTitle(Ui.T("library.logTitle"), 17));

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        logBox.AddChild(scroll);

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

        // lazer 数据文件夹选择框（选目录）
        _lazerFolderPicker = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = Ui.T("library.lazerPickTitle"),
            UseNativeDialog = true,
        };
        _lazerFolderPicker.DirSelected += OnLazerFolderSelected;
        AddChild(_lazerFolderPicker);

        _realmDialog = MakeRealmDialog();
        AddChild(_realmDialog);
    }

    // ---------- lazer 数据导入 ----------

    private ConfirmationDialog MakeRealmDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("library.lazerRealmTitle"),
            OkButtonText = Ui.T("library.lazerImport"),
            CancelButtonText = Ui.T("folders.cancel"),
            Size = new Vector2I(640, 220),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(600, 120) };
        box.AddThemeConstantOverride("separation", 10);
        dialog.AddChild(box);

        var tip = Ui.MakeLabel("", 14, Ui.TextDim);
        tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tip);
        _realmTip = tip;

        var option = Ui.MakeOption(15);
        box.AddChild(option);
        _realmOption = option;

        dialog.Confirmed += () =>
        {
            int idx = _realmOption?.Selected ?? -1;
            if (idx >= 0 && idx < _pendingRealms.Count)
                _ = RunLazerImportAsync(_pendingRealms[idx]);
        };

        return dialog;
    }

    private void OnImportLazerPressed()
    {
        if (_busy) return;
        _lazerFolderPicker?.PopupCentered(new Vector2I(1100, 700));
    }

    private void OnLazerFolderSelected(string path)
    {
        if (_busy) return;
        var realms = LazerImporter.FindRealms(path);
        if (realms.Count == 0)
        {
            Game.Instance?.Notify(Ui.T("library.lazerNoRealm"), "error");
            return;
        }

        if (realms.Count == 1)
        {
            _ = RunLazerImportAsync(realms[0]);
            return;
        }

        _pendingRealms = realms;
        if (_realmOption != null)
        {
            _realmOption.Clear();
            foreach (var r in realms)
            {
                string rel;
                try { rel = Path.GetRelativePath(path, r); }
                catch { rel = r; }
                _realmOption.AddItem(rel);
            }
            _realmOption.Selected = 0;
        }
        if (_realmTip != null) _realmTip.Text = Ui.T("library.lazerChooseRealm", realms.Count);
        _realmDialog?.PopupCentered();
    }

    private async System.Threading.Tasks.Task RunLazerImportAsync(string realmPath)
    {
        if (_busy) return;
        _busy = true;
        _pickButton.Disabled = true;
        _lazerButton.Disabled = true;
        _backButton.Disabled = true;
        _progress.Value = 0;
        _log.Text = "";

        string name = Path.GetFileName(realmPath);
        AppendLog($"== lazer: {name}");
        _status.Text = Ui.T("library.progress", 1, 1, name);

        var summary = await LazerImporter.ImportAsync(realmPath, (ratio, detail) =>
        {
            CallDeferred(nameof(ApplyImportProgress), ratio, detail ?? "");
        });

        foreach (var line in summary.ToMessage().Split('\n')) AppendLog(line);

        if (summary.Songs > 0)
            Game.Instance?.Notify(Ui.T("notify.songImported", summary.Songs, summary.Charts), "success");
        else
            Game.Instance?.Notify(Ui.T("notify.songFailed", name), "error");

        _busy = false;
        _pickButton.Disabled = false;
        _lazerButton.Disabled = false;
        _backButton.Disabled = false;

        _status.Text = summary.Errors.Count > 0
            ? Ui.T("library.doneWithErrors", summary.Songs, summary.Charts, summary.Errors.Count)
            : Ui.T("library.done", summary.Songs, summary.Charts);

        if (summary.Songs > 0)
        {
            ChartLibrary.InvalidateCache();
            AppendLog(Ui.T("library.goSelect"));
        }
    }

    /// <summary>后台导入线程通过 CallDeferred 回到主线程更新进度。</summary>
    public void ApplyImportProgress(double ratio, string detail)
    {
        if (ratio >= 0.0) _progress.Value = ratio;
        if (!string.IsNullOrEmpty(detail)) _status.Text = detail;
    }

    public override void _Ready()
    {
        base._Ready();
        GetWindow().FilesDropped += OnFilesDropped;
        SongFolders.Load();
        RefreshFolderList();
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
                var summary = await OszImporter.ImportWithSettingsAsync(target);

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

    // ---------- 歌曲文件夹系统 ----------

    private ConfirmationDialog _addDialog = null!;
    private Label _pendingPathLabel = null!;
    private OptionButton _typeOption = null!;
    private string _pendingPath = "";

    private ConfirmationDialog MakeTypeDialog()
    {
        var dialog = new ConfirmationDialog
        {
            Title = Ui.T("folders.typeTitle"),
            OkButtonText = Ui.T("folders.addConfirm"),
            CancelButtonText = Ui.T("folders.cancel"),
            Size = new Vector2I(520, 200),
            Exclusive = true,
        };

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(480, 100) };
        box.AddThemeConstantOverride("separation", 10);
        dialog.AddChild(box);

        _pendingPathLabel = Ui.MakeLabel("", 14, Ui.TextDim);
        _pendingPathLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_pendingPathLabel);

        box.AddChild(Ui.MakeLabel(Ui.T("folders.typeLabel"), 15, Ui.Text));
        var option = Ui.MakeOption(15);
        // 目前只有 osu 是实现了的；其它作为占位显示
        option.AddItem(Ui.T("folders.typeOsu"));
        option.AddItem(Ui.T("folders.typeBms") + Ui.T("folders.unimplementedSuffix"));
        option.AddItem(Ui.T("folders.typeMalody") + Ui.T("folders.unimplementedSuffix"));
        option.AddItem(Ui.T("folders.typeQuaver") + Ui.T("folders.unimplementedSuffix"));
        option.Selected = 0;
        box.AddChild(option);
        _typeOption = option;

        dialog.Confirmed += () =>
        {
            // 类型下拉：0 = osu（已实现），1~3 = 未实现占位
            var type = (SongFolderType)_typeOption.Selected;
            if (!SongFolders.IsSupported(type))
            {
                Game.Instance?.Notify(Ui.T("folders.unimplemented"), "error");
                return;
            }

            if (SongFolders.Add(_pendingPath, type))
            {
                RefreshFolderList();
                Game.Instance?.Notify(Ui.T("folders.added", System.IO.Path.GetFileName(_pendingPath)), "success");
                TriggerRescan();
            }
            else
            {
                Game.Instance?.Notify(Ui.T("folders.alreadyExists"), "error");
            }
        };

        return dialog;
    }

    private void OnAddFolderPressed()
    {
        if (_busy) return;

        // 用 Godot 文件夹选择器
        if (_folderPicker == null)
        {
            _folderPicker = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenDir,
                Access = FileDialog.AccessEnum.Filesystem,
                Title = Ui.T("folders.pickTitle"),
                UseNativeDialog = true,
            };
            AddChild(_folderPicker);
            _folderPicker.DirSelected += OnFolderPicked;
        }

        _folderPicker.PopupCentered(new Vector2I(1100, 700));
    }

    private FileDialog? _folderPicker;

    private void OnFolderPicked(string path)
    {
        if (!Directory.Exists(path))
        {
            Game.Instance?.Notify(Ui.T("folders.notFound", path), "error");
            return;
        }

        _pendingPath = System.IO.Path.GetFullPath(path);
        _pendingPathLabel.Text = _pendingPath;
        _addDialog.PopupCentered();
    }

    private void OnRemoveFolderPressed()
    {
        var selected = _folderList.GetSelectedItems();
        if (selected.Length == 0) return;
        int index = selected[0];
        if (index < 0 || index >= SongFolders.All.Count) return;

        var folder = SongFolders.All[index];
        if (SongFolders.Remove(folder))
        {
            RefreshFolderList();
            TriggerRescan();
            Game.Instance?.Notify(Ui.T("folders.removed", System.IO.Path.GetFileName(folder.Path)), "success");
        }
    }

    private void RefreshFolderList()
    {
        if (_folderList == null) return;
        _folderList.Clear();

        foreach (var f in SongFolders.All)
        {
            string status = SongFolders.IsSupported(f.Type)
                ? (Directory.Exists(f.Path) ? "" : Ui.T("folders.missing"))
                : Ui.T("folders.unimplementedSuffix");
            string line = $"[{f.TypeLabel}] {f.Path}" + (status.Length > 0 ? $"  ({status})" : "");
            _folderList.AddItem(line);
        }

        RefreshRemoveButton();
    }

    private void RefreshRemoveButton()
    {
        _removeFolderButton.Disabled = _folderList.GetSelectedItems().Length == 0;
    }

    /// <summary>重新扫描并更新状态行。</summary>
    private void TriggerRescan()
    {
        ChartLibrary.InvalidateCache();
        var songs = ChartLibrary.Scan();
        int charts = 0;
        foreach (var s in songs) charts += s.Charts.Count;
        _status.Text = Ui.T("library.library", songs.Count, charts);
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
            Game.Instance?.GoBack();
            AcceptEvent();
        }
    }
}
