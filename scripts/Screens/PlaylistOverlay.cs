using Godot;

using System;
using System.Linq;

using HelloVSRG.Core;
using HelloVSRG.UI;

namespace HelloVSRG.Screens;

/// <summary>
/// 「我的歌单」管理弹层。使用 SIGNAL 覆盖层动画和固定尺寸面板，
/// 歌单数量再多也只占中央区域，列表内部滚动。
/// </summary>
public sealed partial class PlaylistOverlay : Control
{
    private readonly SignalOverlayEffect _effect;
    private readonly PanelContainer _surface;
    private readonly ItemList _list;
    private readonly LineEdit _name;
    private readonly Label _status;
    private SongSet? _song;
    private bool _closing;

    public PlaylistOverlay()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        SetProcessUnhandledKeyInput(true);

        var dim = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.72f),
            MouseFilter = MouseFilterEnum.Stop,
        };
        Ui.Fill(dim);
        AddChild(dim);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        Ui.Fill(center);
        AddChild(center);

        _surface = Ui.MakeCard(Ui.Presets.CardBg, Ui.Accent with { A = 0.68f }, 26, 0);
        _surface.CustomMinimumSize = new Vector2(Ui.Px(700), Ui.Px(640));
        _surface.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _surface.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        center.AddChild(_surface);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", Ui.Px(10));
        _surface.AddChild(root);

        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(34)) };
        header.AddThemeConstantOverride("separation", Ui.Px(10));
        header.AddChild(Ui.MakeDisplayLabel(Ui.T("playlist.title"), Ui.Fs(24), Colors.White));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        header.AddChild(Ui.MakeOverlayCloseButton(Ui.T("help.close"), Close, Ui.Fs(13)));
        root.AddChild(header);

        var note = Ui.MakeLabel(Ui.T("playlist.note"), 13, Ui.TextDim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(note);

        _list = new ItemList
        {
            AutoHeight = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, Ui.Px(300)),
            AllowReselect = true,
        };
        _list.ItemSelected += _ => RefreshStatus();
        var listWrap = ListFactory.Wrap(_list, 10);
        listWrap.CustomMinimumSize = new Vector2(0, Ui.Px(320));
        listWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        root.AddChild(listWrap);

        _status = Ui.MakeLabel("", 14, Ui.Accent);
        root.AddChild(_status);

        var createRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(40)) };
        createRow.AddThemeConstantOverride("separation", Ui.Px(8));
        _name = new LineEdit
        {
            PlaceholderText = Ui.T("playlist.newPlaceholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, Ui.Px(38)),
        };
        createRow.AddChild(_name);

        var create = Ui.MakeButton(Ui.T("playlist.create"), CreatePlaylist, 15);
        create.CustomMinimumSize = new Vector2(0, Ui.Px(38));
        createRow.AddChild(create);
        root.AddChild(createRow);

        var actionRow = new HBoxContainer { CustomMinimumSize = new Vector2(0, Ui.Px(42)) };
        actionRow.AddThemeConstantOverride("separation", Ui.Px(8));
        actionRow.AddChild(MakeActionButton(Ui.T("playlist.addCurrent"), AddCurrentSong));
        actionRow.AddChild(MakeActionButton(Ui.T("playlist.removeCurrent"), RemoveCurrentSong));
        actionRow.AddChild(MakeActionButton(Ui.T("playlist.delete"), DeletePlaylist));
        root.AddChild(actionRow);

        _effect = new SignalOverlayEffect();
        Ui.Fill(_effect);
        AddChild(_effect);
    }

    public void Open(SongSet? song)
    {
        _song = song;
        _closing = false;
        _name.Text = "";
        Refresh();
        _effect.Open(this, _surface);
    }

    public void Close()
    {
        if (_closing || !Visible) return;
        _closing = true;
        if (!_effect.Close(this, _surface, () => _closing = false))
            _closing = false;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Visible || _closing) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            Close();
            AcceptEvent();
        }
    }

    private Button MakeActionButton(string text, Action action)
    {
        var button = Ui.MakeButton(text, action, 14);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return button;
    }

    private void CreatePlaylist()
    {
        string name = _name.Text.Trim();
        if (!Collections.CreatePlaylist(name))
        {
            Game.Instance?.Notify(Ui.T("playlist.exists"), "error");
            return;
        }
        _name.Text = "";
        Game.Instance?.Notify(Ui.T("playlist.created", name), "success", 2.5);
        Refresh();
    }

    private void AddCurrentSong()
    {
        string? name = SelectedPlaylist();
        if (name == null || _song == null) return;
        Collections.AddSongToPlaylist(name, _song.Charts.Select(c => c.ChartPath));
        Game.Instance?.Notify(Ui.T("playlist.added", name), "success", 2.0);
        Refresh();
    }

    private void RemoveCurrentSong()
    {
        string? name = SelectedPlaylist();
        if (name == null || _song == null) return;
        Collections.RemoveSongFromPlaylist(name, _song.Charts.Select(c => c.ChartPath));
        Game.Instance?.Notify(Ui.T("playlist.removed", name), "success", 2.0);
        Refresh();
    }

    private void DeletePlaylist()
    {
        string? name = SelectedPlaylist();
        if (name == null) return;
        Collections.DeletePlaylist(name);
        Game.Instance?.Notify(Ui.T("playlist.deleted", name), "success", 2.0);
        Refresh();
    }

    private string? SelectedPlaylist()
    {
        var selected = _list.GetSelectedItems();
        var names = Collections.PlaylistNames;
        if (selected.Length == 0) return null;
        int index = selected[0];
        return index >= 0 && index < names.Count ? names[index] : null;
    }

    private void Refresh()
    {
        int keep = _list.GetSelectedItems().Length > 0 ? _list.GetSelectedItems()[0] : -1;
        _list.Clear();

        var names = Collections.PlaylistNames;
        foreach (var name in names)
            _list.AddItem($"{name}   ({Ui.T("playlist.count", Collections.PlaylistCount(name))})");

        if (names.Count == 0)
        {
            _list.AddItem(Ui.T("playlist.empty"));
            _list.Select(0);
        }
        else if (keep >= 0 && keep < names.Count)
        {
            _list.Select(keep);
        }

        RefreshStatus();
    }

    private void RefreshStatus()
    {
        string? name = SelectedPlaylist();
        _status.Text = name == null ? "" : $"{name} · {Ui.T("playlist.count", Collections.PlaylistCount(name))}";
    }
}
