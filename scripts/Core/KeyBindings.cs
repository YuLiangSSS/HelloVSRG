using Godot;

using System;
using System.Collections.Generic;
using System.Linq;

namespace HelloVSRG.Core;

/// <summary>
/// 一个快捷键绑定：主键 + 修饰键。
/// osu 的皮肤重载键是 Ctrl+Alt+Shift+S 这类组合键，所以不能只存单个 Key。
/// </summary>
public readonly struct KeyCombo : IEquatable<KeyCombo>
{
    public readonly Key Key;
    public readonly KeyModifierMask Modifiers;

    public static readonly KeyCombo None = new(Key.None, 0);

    public KeyCombo(Key key, KeyModifierMask modifiers = 0)
    {
        Key = key;
        Modifiers = modifiers & (KeyModifierMask.MaskCtrl | KeyModifierMask.MaskShift
                                 | KeyModifierMask.MaskAlt | KeyModifierMask.MaskMeta);
    }

    public bool IsNone => Key == Key.None;

    /// <summary>是否有修饰键（有的话要考虑组合键匹配）。</summary>
    public bool HasModifiers => Modifiers != 0;

    public bool Equals(KeyCombo other) => Key == other.Key && Modifiers == other.Modifiers;

    public override bool Equals(object? obj) => obj is KeyCombo other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Key, Modifiers);

    /// <summary>显示名，例如 "Ctrl+Alt+Shift+S"。</summary>
    public string DisplayName()
    {
        if (IsNone) return "";

        var parts = new System.Collections.Generic.List<string>(4);
        if ((Modifiers & KeyModifierMask.MaskCtrl) != 0) parts.Add("Ctrl");
        if ((Modifiers & KeyModifierMask.MaskAlt) != 0) parts.Add("Alt");
        if ((Modifiers & KeyModifierMask.MaskShift) != 0) parts.Add("Shift");
        if ((Modifiers & KeyModifierMask.MaskMeta) != 0) parts.Add("Meta");
        parts.Add(DisplayKeyName(Key));
        return string.Join("+", parts);
    }

    /// <summary>按键显示名；标点键用实际字符，避免 UI 出现 BracketLeft 这种名字。</summary>
    internal static string DisplayKeyName(Key key) => key switch
    {
        Key.Bracketleft => "[",
        Key.Bracketright => "]",
        Key.Semicolon => ";",
        Key.Apostrophe => "'",
        Key.Comma => ",",
        Key.Period => ".",
        Key.Slash => "/",
        Key.Backslash => "\\",
        Key.Minus => "-",
        Key.Equal => "=",
        _ => OS.GetKeycodeString(key),
    };

    /// <summary>从按键事件取出「主键 + 当前按下的修饰键」。</summary>
    public static KeyCombo FromEvent(InputEventKey e)
        => new(e.Keycode, e.GetModifiersMask());

    /// <summary>只取修饰键部分（用于组合键的按住检测）。</summary>
    public static KeyModifierMask ModifiersOf(Key keycode) => keycode switch
    {
        Key.Ctrl => KeyModifierMask.MaskCtrl,
        Key.Shift => KeyModifierMask.MaskShift,
        Key.Alt => KeyModifierMask.MaskAlt,
        Key.Meta => KeyModifierMask.MaskMeta,
        _ => 0,
    };
}

/// <summary>快捷键所属界面；不同界面可以使用同一个按键而互不冲突。</summary>
public enum BindScope
{
    Global,
    Gameplay,
    SongSelect,
    Result,
    Listening,
}

/// <summary>可自定义的快捷键动作。</summary>
public enum BindAction
{
    /// <summary>打开 / 关闭全局通知卡片覆盖层。</summary>
    ToggleNotifications,

    /// <summary>打开 / 关闭快捷键速查浮层。</summary>
    ToggleHelp,

    /// <summary>切换全屏。</summary>
    ToggleFullscreen,

    /// <summary>落速降低（音符下落变慢）。</summary>
    ScrollSlower,

    /// <summary>落速提高（音符下落变快）。</summary>
    ScrollFaster,

    /// <summary>偏移减小（音符整体提前）。</summary>
    OffsetDecrease,

    /// <summary>偏移增大（音符整体延后）。</summary>
    OffsetIncrease,

    /// <summary>暂停 / 继续。</summary>
    Pause,

    /// <summary>重试当前谱面。</summary>
    Retry,

    /// <summary>重新加载皮肤（与 osu 一致，默认 Ctrl+Alt+Shift+S）。</summary>
    ReloadSkin,

    /// <summary>跳过休息段 / 前奏（跳到下一个音符前）。</summary>
    SkipRest,

    /// <summary>自动演示时暂停 / 继续。</summary>
    AutoplayPause,

    /// <summary>选歌界面：开始游戏。</summary>
    SelectPlay,

    /// <summary>选歌界面：上一首歌曲。</summary>
    SelectPrevSong,

    /// <summary>选歌界面：下一首歌曲。</summary>
    SelectNextSong,

    /// <summary>选歌界面：上一个难度。</summary>
    SelectPrevChart,

    /// <summary>选歌界面：下一个难度。</summary>
    SelectNextChart,

    /// <summary>选歌界面：收藏歌曲。</summary>
    SelectFavorite,

    /// <summary>选歌界面：打开练习模式。</summary>
    SelectPractice,

    /// <summary>选歌界面：自动回放。</summary>
    SelectAutoplay,

    /// <summary>选歌界面：打开全谱预览。</summary>
    SelectFullPreview,

    /// <summary>选歌界面：降低速率。</summary>
    SelectRateDown,

    /// <summary>选歌界面：提高速率。</summary>
    SelectRateUp,

    /// <summary>选歌界面：返回。</summary>
    SelectBack,

    /// <summary>结算界面：重试。</summary>
    ResultRetry,

    /// <summary>结算界面：返回。</summary>
    ResultBack,

    /// <summary>听歌界面：播放 / 暂停。</summary>
    ListeningPlayPause,

    /// <summary>听歌界面：上一首。</summary>
    ListeningPrev,

    /// <summary>听歌界面：下一首。</summary>
    ListeningNext,

    /// <summary>听歌界面：切换可视化。</summary>
    ListeningVisual,

    /// <summary>听歌界面：退出。</summary>
    ListeningBack,
}

/// <summary>
/// 按键绑定。全局动作与各键数的轨道按键都存到 user://keys.cfg，与 settings.cfg 分开。
/// </summary>
public static class KeyBindings
{
    private const string Path = "user://keys.cfg";
    private const string ActionSection = "bindings";
    private const string LaneSection = "lanes";

    /// <summary>绑定文件版本。2 = 选歌界面的字母快捷键改为 Ctrl 组合键。</summary>
    private const int CurrentVersion = 2;
    private const string VersionKey = "version";

    /// <summary>支持的游戏键数。</summary>
    public static readonly int[] KeyModes = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18 };

    /// <summary>按设置页展示顺序排列（按界面分组）。</summary>
    public static readonly BindAction[] Order =
    {
        BindAction.ToggleNotifications,
        BindAction.ToggleHelp,
        BindAction.ToggleFullscreen,

        BindAction.ScrollSlower,
        BindAction.ScrollFaster,
        BindAction.OffsetDecrease,
        BindAction.OffsetIncrease,
        BindAction.Pause,
        BindAction.Retry,
        BindAction.SkipRest,
        BindAction.ReloadSkin,
        BindAction.AutoplayPause,

        BindAction.SelectPlay,
        BindAction.SelectPrevSong,
        BindAction.SelectNextSong,
        BindAction.SelectPrevChart,
        BindAction.SelectNextChart,
        BindAction.SelectFavorite,
        BindAction.SelectPractice,
        BindAction.SelectAutoplay,
        BindAction.SelectFullPreview,
        BindAction.SelectRateDown,
        BindAction.SelectRateUp,
        BindAction.SelectBack,

        BindAction.ResultRetry,
        BindAction.ResultBack,

        BindAction.ListeningPlayPause,
        BindAction.ListeningPrev,
        BindAction.ListeningNext,
        BindAction.ListeningVisual,
        BindAction.ListeningBack,
    };

    /// <summary>设置页分组顺序。</summary>
    public static readonly BindScope[] Scopes =
    {
        BindScope.Global,
        BindScope.Gameplay,
        BindScope.SongSelect,
        BindScope.Result,
        BindScope.Listening,
    };

    private static readonly Dictionary<BindAction, KeyCombo> Defaults = new()
    {
        [BindAction.ToggleNotifications] = new(Key.F2),
        [BindAction.ToggleHelp] = new(Key.F1),
        [BindAction.ToggleFullscreen] = new(Key.F11),

        [BindAction.ScrollSlower] = new(Key.F3),
        [BindAction.ScrollFaster] = new(Key.F4),
        [BindAction.OffsetDecrease] = new(Key.F5),
        [BindAction.OffsetIncrease] = new(Key.F6),
        [BindAction.Pause] = new(Key.Escape),
        [BindAction.Retry] = new(Key.R),
        // 默认 Enter 跳过休息段 / 前奏
        [BindAction.SkipRest] = new(Key.Enter),
        // 与 osu 一致：Ctrl+Alt+Shift+S 重载皮肤
        [BindAction.ReloadSkin] = new(Key.S,
            KeyModifierMask.MaskCtrl | KeyModifierMask.MaskAlt | KeyModifierMask.MaskShift),
        [BindAction.AutoplayPause] = new(Key.Space),

        [BindAction.SelectPlay] = new(Key.Enter),
        [BindAction.SelectPrevSong] = new(Key.Up),
        [BindAction.SelectNextSong] = new(Key.Down),
        [BindAction.SelectPrevChart] = new(Key.Left),
        [BindAction.SelectNextChart] = new(Key.Right),
        // 选歌界面的字母键默认都带 Ctrl：中文输入法开着时直接按 A/F/P/V
        // 不应该触发快捷操作（全屏下很容易意识不到输入法状态）。
        [BindAction.SelectFavorite] = new(Key.F, KeyModifierMask.MaskCtrl),
        [BindAction.SelectPractice] = new(Key.P, KeyModifierMask.MaskCtrl),
        [BindAction.SelectAutoplay] = new(Key.A, KeyModifierMask.MaskCtrl),
        [BindAction.SelectFullPreview] = new(Key.V, KeyModifierMask.MaskCtrl),
        [BindAction.SelectRateDown] = new(Key.Bracketleft, KeyModifierMask.MaskCtrl),
        [BindAction.SelectRateUp] = new(Key.Bracketright, KeyModifierMask.MaskCtrl),
        [BindAction.SelectBack] = new(Key.Escape),

        [BindAction.ResultRetry] = new(Key.Enter),
        [BindAction.ResultBack] = new(Key.Escape),

        [BindAction.ListeningPlayPause] = new(Key.Space),
        [BindAction.ListeningPrev] = new(Key.Left),
        [BindAction.ListeningNext] = new(Key.Right),
        [BindAction.ListeningVisual] = new(Key.V),
        [BindAction.ListeningBack] = new(Key.Escape),
    };

    /// <summary>
    /// v1 的选歌默认键。老存档里如果仍是这些「没动过」的默认值，
    /// 升级时自动换成新的 Ctrl 组合键；用户自己改过的绑定保持不动。
    /// </summary>
    private static readonly Dictionary<BindAction, KeyCombo> LegacyDefaultsV1 = new()
    {
        [BindAction.SelectFavorite] = new(Key.F),
        [BindAction.SelectPractice] = new(Key.P),
        [BindAction.SelectAutoplay] = new(Key.A),
        [BindAction.SelectFullPreview] = new(Key.V),
        [BindAction.SelectRateDown] = new(Key.Bracketleft),
        [BindAction.SelectRateUp] = new(Key.Bracketright),
    };

    private static readonly Dictionary<BindAction, KeyCombo> Current = new(Defaults);

    /// <summary>被用户单独禁用的动作。禁用只影响触发，不删除已保存的按键。</summary>
    private static readonly HashSet<BindAction> Disabled = new();

    /// <summary>各键数的默认轨道按键，按列从左到右。</summary>
    private static readonly Dictionary<int, Key[]> DefaultLanes = new()
    {
        [1] = new[] { Key.Space },
        [2] = new[] { Key.F, Key.J },
        [3] = new[] { Key.D, Key.Space, Key.K },
        [4] = new[] { Key.D, Key.F, Key.J, Key.K },
        [5] = new[] { Key.D, Key.F, Key.Space, Key.J, Key.K },
        [6] = new[] { Key.S, Key.D, Key.F, Key.J, Key.K, Key.L },
        [7] = new[] { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L },
        [8] = new[] { Key.A, Key.S, Key.D, Key.F, Key.J, Key.K, Key.L, Key.Semicolon },
        [9] = new[] { Key.A, Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L, Key.Semicolon },
        [10] = new[] { Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon },
        [12] = new[]
        {
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H,
            Key.Y, Key.U, Key.J, Key.K, Key.L, Key.Semicolon,
        },
        [14] = new[]
        {
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.T,
            Key.Y, Key.U, Key.J, Key.K, Key.L, Key.Semicolon, Key.Apostrophe,
        },
        [16] = new[]
        {
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.T, Key.B,
            Key.N, Key.Y, Key.U, Key.J, Key.K, Key.L, Key.Semicolon, Key.Apostrophe,
        },
        [18] = new[]
        {
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.T, Key.B, Key.R,
            Key.I, Key.N, Key.Y, Key.U, Key.J, Key.K, Key.L, Key.Semicolon, Key.Apostrophe,
        },
    };

    /// <summary>每列最多 5 个按键映射。</summary>
    public const int MaxKeysPerLane = 5;

    /// <summary>当前各键数的轨道按键槽：LaneSlots[键数][列] = 该列 1~5 个按键（Key.None 表示空槽）。</summary>
    private static readonly Dictionary<int, Key[][]> LaneSlots = new();

    /// <summary>改动了绑定之后触发，界面上显示按键名的控件靠它刷新。</summary>
    public static event Action? Changed;

    // ---------- 全局动作 ----------

    /// <summary>取某个动作当前绑定的组合键。</summary>
    public static KeyCombo GetCombo(BindAction action)
        => Current.TryGetValue(action, out var combo) ? combo : KeyCombo.None;

    public static KeyCombo GetDefaultCombo(BindAction action)
        => Defaults.TryGetValue(action, out var combo) ? combo : KeyCombo.None;

    /// <summary>只取主键（需要完整组合键时用 DisplayName）。</summary>
    public static Key Get(BindAction action) => GetCombo(action).Key;

    public static Key GetDefault(BindAction action) => GetDefaultCombo(action).Key;

    /// <summary>当前绑定的显示名，例如 "Ctrl+A"。</summary>
    public static string DisplayName(BindAction action) => GetCombo(action).DisplayName();

    /// <summary>默认绑定的显示名，例如 "Ctrl+A"。</summary>
    public static string DefaultDisplayName(BindAction action) => GetDefaultCombo(action).DisplayName();

    public static bool IsEnabled(BindAction action) => !Disabled.Contains(action);

    public static void SetEnabled(BindAction action, bool enabled)
    {
        if (enabled) Disabled.Remove(action);
        else Disabled.Add(action);
        Save();
        Changed?.Invoke();
    }

    public static BindScope ScopeOf(BindAction action) => action switch
    {
        BindAction.ToggleNotifications or BindAction.ToggleHelp or BindAction.ToggleFullscreen
            => BindScope.Global,
        BindAction.ScrollSlower or BindAction.ScrollFaster
            or BindAction.OffsetDecrease or BindAction.OffsetIncrease
            or BindAction.Pause or BindAction.Retry or BindAction.ReloadSkin
            or BindAction.SkipRest or BindAction.AutoplayPause
            => BindScope.Gameplay,
        BindAction.SelectPlay or BindAction.SelectPrevSong or BindAction.SelectNextSong
            or BindAction.SelectPrevChart or BindAction.SelectNextChart
            or BindAction.SelectFavorite or BindAction.SelectPractice or BindAction.SelectAutoplay
            or BindAction.SelectFullPreview
            or BindAction.SelectRateDown or BindAction.SelectRateUp or BindAction.SelectBack
            => BindScope.SongSelect,
        BindAction.ResultRetry or BindAction.ResultBack => BindScope.Result,
        BindAction.ListeningPlayPause or BindAction.ListeningPrev or BindAction.ListeningNext
            or BindAction.ListeningVisual or BindAction.ListeningBack => BindScope.Listening,
        _ => BindScope.Global,
    };

    public static List<BindAction> ForScope(BindScope scope)
    {
        var result = new List<BindAction>();
        foreach (var action in Order)
            if (ScopeOf(action) == scope) result.Add(action);
        return result;
    }

    public static string ScopeLabelKey(BindScope scope) => scope switch
    {
        BindScope.Global => "bind.scopeGlobal",
        BindScope.Gameplay => "bind.scopeGameplay",
        BindScope.SongSelect => "bind.scopeSongSelect",
        BindScope.Result => "bind.scopeResult",
        BindScope.Listening => "bind.scopeListening",
        _ => "bind.scopeGlobal",
    };

    /// <summary>该动作是否可以让某个按键事件触发；禁用动作永远返回 false。</summary>
    public static bool Matches(InputEventKey evt, BindAction action)
    {
        if (!IsEnabled(action)) return false;
        var combo = GetCombo(action);
        if (combo.IsNone || combo.Key != evt.Keycode) return false;
        var processed = evt.GetModifiersMask() & ModifierMaskAll;
        return processed == (combo.Modifiers & ModifierMaskAll);
    }

    private const KeyModifierMask ModifierMaskAll =
        KeyModifierMask.MaskCtrl | KeyModifierMask.MaskShift
        | KeyModifierMask.MaskAlt | KeyModifierMask.MaskMeta;

    /// <summary>本地化 key。</summary>
    public static string LabelKey(BindAction action) => action switch
    {
        BindAction.ToggleNotifications => "bind.notifications",
        BindAction.ToggleHelp => "bind.toggleHelp",
        BindAction.ToggleFullscreen => "bind.toggleFullscreen",
        BindAction.ScrollSlower => "bind.scrollSlower",
        BindAction.ScrollFaster => "bind.scrollFaster",
        BindAction.OffsetDecrease => "bind.offsetDecrease",
        BindAction.OffsetIncrease => "bind.offsetIncrease",
        BindAction.Pause => "bind.pause",
        BindAction.Retry => "bind.retry",
        BindAction.SkipRest => "bind.skipRest",
        BindAction.ReloadSkin => "bind.reloadSkin",
        BindAction.AutoplayPause => "bind.autoplayPause",
        BindAction.SelectPlay => "bind.selectPlay",
        BindAction.SelectPrevSong => "bind.selectPrevSong",
        BindAction.SelectNextSong => "bind.selectNextSong",
        BindAction.SelectPrevChart => "bind.selectPrevChart",
        BindAction.SelectNextChart => "bind.selectNextChart",
        BindAction.SelectFavorite => "bind.selectFavorite",
        BindAction.SelectPractice => "bind.selectPractice",
        BindAction.SelectAutoplay => "bind.selectAutoplay",
        BindAction.SelectFullPreview => "bind.selectFullPreview",
        BindAction.SelectRateDown => "bind.selectRateDown",
        BindAction.SelectRateUp => "bind.selectRateUp",
        BindAction.SelectBack => "bind.selectBack",
        BindAction.ResultRetry => "bind.resultRetry",
        BindAction.ResultBack => "bind.resultBack",
        BindAction.ListeningPlayPause => "bind.listeningPlayPause",
        BindAction.ListeningPrev => "bind.listeningPrev",
        BindAction.ListeningNext => "bind.listeningNext",
        BindAction.ListeningVisual => "bind.listeningVisual",
        BindAction.ListeningBack => "bind.listeningBack",
        _ => "bind.unknown",
    };

    /// <summary>
    /// 设置全局动作绑定；与其它全局动作或轨道按键冲突时返回 true，
    /// 冲突信息通过 out 参数给出（用于界面提示）。
    /// </summary>
    public static bool Set(BindAction action, KeyCombo combo, out string conflictWith)
    {
        conflictWith = "";

        if (combo.IsNone)
        {
            conflictWith = Ui_T("bind.none");
            return true;
        }

        var actionScope = ScopeOf(action);
        foreach (var other in Order)
        {
            if (other == action) continue;
            var otherScope = ScopeOf(other);
            // 全局动作在所有界面生效；同界面动作之间也不能撞键。
            // 不同界面（例如选歌 A 和结算 A）可以使用同一个按键。
            if (actionScope != BindScope.Global && otherScope != BindScope.Global
                && actionScope != otherScope)
                continue;
            if (!GetCombo(other).Equals(combo)) continue;
            conflictWith = Ui_T(LabelKey(other));
            return true;
        }

        // 没带修饰键时才检查轨道按键冲突。只有全局 / 游玩动作会与打歌轨道冲突；
        // 选歌 / 结算 / 听歌里的 A、F、Space 等不应被 8K 轨道按键挡住。
        // AutoplayPause 只在自动演示中生效，也不占用打歌轨道。
        if (!combo.HasModifiers && action != BindAction.AutoplayPause
            && actionScope is BindScope.Global or BindScope.Gameplay
            && FindLaneConflict(combo.Key, out int modes, out int lane))
        {
            conflictWith = Ui_T("bind.conflictLane", modes, lane + 1);
            return true;
        }

        Current[action] = combo;
        Save();
        Changed?.Invoke();
        return false;
    }

    /// <summary>兼容旧调用：只给主键时视为无修饰键。</summary>
    public static bool Set(BindAction action, Key key, out string conflictWith)
        => Set(action, new KeyCombo(key), out conflictWith);

    public static void Reset(BindAction action)
    {
        Current[action] = GetDefaultCombo(action);
        Save();
        Changed?.Invoke();
    }

    public static void ResetAll()
    {
        foreach (var action in Order) Current[action] = GetDefaultCombo(action);
        Save();
        Changed?.Invoke();
    }

    // ---------- 轨道按键 ----------

    /// <summary>某个键数的各列主按键（每列只取第一个，用于标签等只读展示）。</summary>
    public static Key[] GetLanes(int keyMode)
    {
        var slots = GetLaneSlots(keyMode);
        var result = new Key[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            result[i] = slots[i].Length > 0 ? slots[i][0] : Key.None;
        return result;
    }

    /// <summary>取某键数的全部列槽位（返回副本，调用方可以安全读取）。</summary>
    public static Key[][] GetLaneSlots(int keyMode)
    {
        var slots = GetOrCreateSlots(keyMode);
        var copy = new Key[slots.Length][];
        for (int i = 0; i < slots.Length; i++) copy[i] = (Key[])slots[i].Clone();
        return copy;
    }

    private static Key[][] GetOrCreateSlots(int keyMode)
    {
        if (LaneSlots.TryGetValue(keyMode, out var slots)) return slots;
        var generated = BuildDefaultSlots(keyMode);
        LaneSlots[keyMode] = generated;
        return generated;
    }

    /// <summary>某列的主按键（槽 0）。</summary>
    public static Key GetLane(int keyMode, int lane)
        => GetLaneKey(keyMode, lane, 0);

    public static Key GetLaneKey(int keyMode, int lane, int slot)
    {
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length) return Key.None;
        var keys = slots[lane];
        return slot >= 0 && slot < keys.Length ? keys[slot] : Key.None;
    }

    public static int GetLaneSlotCount(int keyMode, int lane)
    {
        var slots = GetOrCreateSlots(keyMode);
        return lane >= 0 && lane < slots.Length ? slots[lane].Length : 0;
    }

    public static Key GetDefaultLane(int keyMode, int lane)
    {
        var defaults = BuildDefaultLanes(keyMode);
        return lane >= 0 && lane < defaults.Length ? defaults[lane] : Key.None;
    }

    /// <summary>某一列全部按键的显示名，例如 "S / W"；空槽显示为占位符。</summary>
    public static string LaneName(int keyMode, int lane)
        => LaneKeysName(keyMode, lane);

    public static string LaneKeysName(int keyMode, int lane)
    {
        int count = GetLaneSlotCount(keyMode, lane);
        var names = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            var key = GetLaneKey(keyMode, lane, i);
            names.Add(key == Key.None ? Loc.T("bind.empty") : KeyName(key));
        }
        return string.Join(" / ", names);
    }

    /// <summary>
    /// 设置某一列某个槽位的按键。冲突时返回 true，并通过 out 给出冲突描述。
    /// key == Key.None 等价于清空该槽（Esc 取消录入时用）。
    /// </summary>
    public static bool SetLaneKey(int keyMode, int lane, int slot, Key key, out string conflictWith)
    {
        conflictWith = "";
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length || slot < 0 || slot >= slots[lane].Length)
        {
            conflictWith = Loc.T("bind.none");
            return true;
        }

        if (key == Key.None)
        {
            slots[lane][slot] = Key.None;
            Save();
            Changed?.Invoke();
            return false;
        }

        // 同一键数内不能重复（允许同一个键在其它键数里复用）
        for (int i = 0; i < slots.Length; i++)
        {
            for (int j = 0; j < slots[i].Length; j++)
            {
                if (i == lane && j == slot) continue;
                if (slots[i][j] != key) continue;
                conflictWith = Loc.T("bind.conflictLaneSame", i + 1);
                return true;
            }
        }

        // 与全局动作冲突：只有不带修饰键的动作才会和轨道按键真正撞车。
        foreach (var action in Order)
        {
            if (!IsEnabled(action) || action == BindAction.AutoplayPause) continue;
            var scope = ScopeOf(action);
            if (scope is not (BindScope.Global or BindScope.Gameplay)) continue;
            var combo = GetCombo(action);
            if (combo.HasModifiers) continue;
            if (combo.Key != key) continue;
            conflictWith = Loc.T(LabelKey(action));
            return true;
        }

        slots[lane][slot] = key;
        Save();
        Changed?.Invoke();
        return false;
    }

    /// <summary>在列尾新增一个空槽（最多 5 个）。</summary>
    public static bool AddLaneKey(int keyMode, int lane)
    {
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length) return false;
        if (slots[lane].Length >= MaxKeysPerLane) return false;

        var keys = new Key[slots[lane].Length + 1];
        Array.Copy(slots[lane], keys, slots[lane].Length);
        keys[^1] = Key.None;
        slots[lane] = keys;
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>删除列尾的最后一个槽（至少保留 1 个）。</summary>
    public static bool RemoveLaneKey(int keyMode, int lane)
    {
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length) return false;
        if (slots[lane].Length <= 1) return false;

        var keys = new Key[slots[lane].Length - 1];
        Array.Copy(slots[lane], keys, keys.Length);
        slots[lane] = keys;
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>清空某一列某个槽位（Esc 取消录入）。</summary>
    public static void ClearLaneKey(int keyMode, int lane, int slot)
    {
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length || slot < 0 || slot >= slots[lane].Length) return;
        slots[lane][slot] = Key.None;
        Save();
        Changed?.Invoke();
    }

    /// <summary>设置某一列的主按键（兼容旧调用）。</summary>
    public static bool SetLane(int keyMode, int lane, Key key, out string conflictWith)
        => SetLaneKey(keyMode, lane, 0, key, out conflictWith);

    public static void ResetLane(int keyMode, int lane)
    {
        var slots = GetOrCreateSlots(keyMode);
        if (lane < 0 || lane >= slots.Length) return;
        slots[lane] = new[] { GetDefaultLane(keyMode, lane) };
        Save();
        Changed?.Invoke();
    }

    public static void ResetLaneMode(int keyMode)
    {
        LaneSlots[keyMode] = BuildDefaultSlots(keyMode);
        Save();
        Changed?.Invoke();
    }

    public static void ResetAllLanes()
    {
        LaneSlots.Clear();
        foreach (int mode in KeyModes) LaneSlots[mode] = BuildDefaultSlots(mode);
        Save();
        Changed?.Invoke();
    }

    /// <summary>这个键是否被某个键数的轨道占用。</summary>
    public static bool FindLaneConflict(Key key, out int keyMode, out int lane)
    {
        foreach (int mode in KeyModes)
        {
            var slots = GetOrCreateSlots(mode);
            for (int i = 0; i < slots.Length; i++)
            {
                foreach (var slotKey in slots[i])
                {
                    if (slotKey != key) continue;
                    keyMode = mode;
                    lane = i;
                    return true;
                }
            }
        }

        keyMode = 0;
        lane = -1;
        return false;
    }

    private static Key[][] BuildDefaultSlots(int keyMode)
    {
        var primary = BuildDefaultLanes(keyMode);
        var slots = new Key[primary.Length][];
        for (int i = 0; i < primary.Length; i++) slots[i] = new[] { primary[i] };
        return slots;
    }

    /// <summary>键数超过预设时的兜底：沿用 4K 布局并按需重复/截断。</summary>
    private static Key[] BuildDefaultLanes(int keyMode)
    {
        if (DefaultLanes.TryGetValue(keyMode, out var preset)) return (Key[])preset.Clone();

        var fallback = DefaultLanes[4];
        var result = new Key[keyMode];
        for (int i = 0; i < keyMode; i++) result[i] = fallback[i % fallback.Length];
        return result;
    }

    // ---------- 存取 ----------

    public static void Load()
    {
        foreach (var action in Order) Current[action] = GetDefaultCombo(action);
        Disabled.Clear();

        LaneSlots.Clear();
        foreach (int mode in KeyModes) LaneSlots[mode] = BuildDefaultSlots(mode);

        var config = new ConfigFile();
        if (config.Load(Path) != Error.Ok) return;

        var versionValue = config.GetValue(ActionSection, VersionKey, 0);
        int loadedVersion = versionValue.VariantType == Variant.Type.Int ? (int)versionValue : 0;

        foreach (var action in Order)
        {
            // 新格式：主键 + 修饰键一起存；旧存档只有主键
            var keyValue = config.GetValue(ActionSection, action.ToString(),
                (int)GetDefaultCombo(action).Key);
            if (keyValue.VariantType != Variant.Type.Int) continue;
            var key = (Key)(int)keyValue;
            if (key == Key.None) continue;

            // 关键：旧存档没有 *_mods 项时，不能当成「无修饰键」，
            // 否则 Ctrl+Alt+Shift+S 这类默认组合键会被降级成单键 S。
            var modValue = config.GetValue(ActionSection, action + "_mods",
                (int)GetDefaultCombo(action).Modifiers);
            int mods = modValue.VariantType == Variant.Type.Int
                ? (int)modValue
                : (int)GetDefaultCombo(action).Modifiers;

            var combo = new KeyCombo(key, (KeyModifierMask)mods);
            // 老版本存档：只把「还是旧默认值」的选歌键升级为 Ctrl 组合，
            // 用户自己改过的绑定原样保留。
            if (loadedVersion < CurrentVersion
                && LegacyDefaultsV1.TryGetValue(action, out var legacy)
                && combo.Equals(legacy))
            {
                combo = GetDefaultCombo(action);
            }

            Current[action] = combo;
            var enabledValue = config.GetValue(ActionSection, action + "_enabled", true);
            if (enabledValue.VariantType == Variant.Type.Bool && !(bool)enabledValue)
                Disabled.Add(action);
        }

        foreach (int mode in KeyModes)
        {
            var value = config.GetValue(LaneSection, $"mode_{mode}", "");
            if (value.VariantType != Variant.Type.String) continue;

            string raw = (string)value;
            if (raw.Contains(';'))
            {
                // 新格式：mode_4 = "68;70;74;75"，分号分隔列，逗号分隔同列的多个键。
                var laneTexts = raw.Split(';', StringSplitOptions.None);
                if (laneTexts.Length != mode) continue;

                var slots = new Key[mode][];
                bool valid = true;
                for (int i = 0; i < mode; i++)
                {
                    var keyTexts = laneTexts[i].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (keyTexts.Length is < 1 or > MaxKeysPerLane) { valid = false; break; }
                    var keys = new Key[keyTexts.Length];
                    for (int j = 0; j < keyTexts.Length; j++)
                    {
                        if (!int.TryParse(keyTexts[j], out int code)) { valid = false; break; }
                        keys[j] = (Key)code;
                    }
                    if (!valid) break;
                    slots[i] = keys;
                }
                if (valid) LaneSlots[mode] = slots;
                continue;
            }

            // 旧格式：mode_4 = "68,70,74,75"（每列一个键），自动升级为一列一个槽。
            var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != mode) continue;
            var oldSlots = new Key[mode][];
            for (int i = 0; i < mode; i++)
            {
                oldSlots[i] = int.TryParse(parts[i], out int code) ? new[] { (Key)code } : new[] { Key.None };
            }
            LaneSlots[mode] = oldSlots;
        }

        // 老存档迁移后立刻落盘，避免每次启动都重复判断。
        if (loadedVersion < CurrentVersion) Save();
    }

    public static void Save()
    {
        var config = new ConfigFile();
        config.SetValue(ActionSection, VersionKey, CurrentVersion);
        foreach (var action in Order)
        {
            var combo = GetCombo(action);
            config.SetValue(ActionSection, action.ToString(), (int)combo.Key);
            config.SetValue(ActionSection, action + "_mods", (int)combo.Modifiers);
            config.SetValue(ActionSection, action + "_enabled", IsEnabled(action));
        }

        foreach (int mode in KeyModes)
        {
            var slots = GetOrCreateSlots(mode);
            var laneTexts = new string[slots.Length];
            for (int i = 0; i < slots.Length; i++)
                laneTexts[i] = string.Join(",", slots[i].Select(k => ((int)k).ToString()));
            config.SetValue(LaneSection, $"mode_{mode}", string.Join(";", laneTexts));
        }

        var err = config.Save(Path);
        if (err != Error.Ok) GD.PushWarning($"快捷键保存失败：{err}");
    }

    /// <summary>按键的显示名，用于界面与提示。</summary>
    public static string KeyName(Key key) => KeyCombo.DisplayKeyName(key);

    // KeyBindings 属于 Core，不直接依赖 UI 层，本地化走 Loc。
    private static string Ui_T(string key) => Loc.T(key);

    private static string Ui_T(string key, params object[] args) => Loc.T(key, args);
}
