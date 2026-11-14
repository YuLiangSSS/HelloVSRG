using Godot;

using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>可自定义的全局动作快捷键。</summary>
public enum BindAction
{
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
}

/// <summary>
/// 按键绑定。全局动作与各键数的轨道按键都存到 user://keys.cfg，与 settings.cfg 分开。
/// </summary>
public static class KeyBindings
{
    private const string Path = "user://keys.cfg";
    private const string ActionSection = "bindings";
    private const string LaneSection = "lanes";

    /// <summary>支持的游戏键数。</summary>
    public static readonly int[] KeyModes = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18 };

    /// <summary>按设置页展示顺序排列。</summary>
    public static readonly BindAction[] Order =
    {
        BindAction.ScrollSlower,
        BindAction.ScrollFaster,
        BindAction.OffsetDecrease,
        BindAction.OffsetIncrease,
        BindAction.Pause,
        BindAction.Retry,
    };

    private static readonly Dictionary<BindAction, Key> Defaults = new()
    {
        [BindAction.ScrollSlower] = Key.F3,
        [BindAction.ScrollFaster] = Key.F4,
        [BindAction.OffsetDecrease] = Key.F5,
        [BindAction.OffsetIncrease] = Key.F6,
        [BindAction.Pause] = Key.Escape,
        [BindAction.Retry] = Key.R,
    };

    private static readonly Dictionary<BindAction, Key> Current = new(Defaults);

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

    /// <summary>当前各键数的轨道按键。</summary>
    private static readonly Dictionary<int, Key[]> Lanes = new();

    /// <summary>改动了绑定之后触发，界面上显示按键名的控件靠它刷新。</summary>
    public static event Action? Changed;

    // ---------- 全局动作 ----------

    public static Key Get(BindAction action)
        => Current.TryGetValue(action, out var key) ? key : Key.None;

    public static Key GetDefault(BindAction action)
        => Defaults.TryGetValue(action, out var key) ? key : Key.None;

    /// <summary>本地化 key。</summary>
    public static string LabelKey(BindAction action) => action switch
    {
        BindAction.ScrollSlower => "bind.scrollSlower",
        BindAction.ScrollFaster => "bind.scrollFaster",
        BindAction.OffsetDecrease => "bind.offsetDecrease",
        BindAction.OffsetIncrease => "bind.offsetIncrease",
        BindAction.Pause => "bind.pause",
        BindAction.Retry => "bind.retry",
        _ => "bind.unknown",
    };

    /// <summary>
    /// 设置全局动作绑定；与其它全局动作或轨道按键冲突时返回 true，
    /// 冲突信息通过 out 参数给出（用于界面提示）。
    /// </summary>
    public static bool Set(BindAction action, Key key, out string conflictWith)
    {
        conflictWith = "";

        if (key == Key.None)
        {
            conflictWith = Ui_T("bind.none");
            return true;
        }

        foreach (var other in Order)
        {
            if (other == action) continue;
            if (Get(other) != key) continue;
            conflictWith = Ui_T(LabelKey(other));
            return true;
        }

        // 与任意键数的轨道按键冲突也算冲突，避免绑完发现打不了音符
        if (FindLaneConflict(key, out int modes, out int lane))
        {
            conflictWith = Ui_T("bind.conflictLane", modes, lane + 1);
            return true;
        }

        Current[action] = key;
        Save();
        Changed?.Invoke();
        return false;
    }

    public static void Reset(BindAction action)
    {
        Current[action] = GetDefault(action);
        Save();
        Changed?.Invoke();
    }

    public static void ResetAll()
    {
        foreach (var action in Order) Current[action] = GetDefault(action);
        Save();
        Changed?.Invoke();
    }

    // ---------- 轨道按键 ----------

    /// <summary>某个键数的轨道按键（返回内部数组副本，调用方不应修改）。</summary>
    public static Key[] GetLanes(int keyMode)
    {
        if (Lanes.TryGetValue(keyMode, out var lanes)) return lanes;

        var generated = BuildDefaultLanes(keyMode);
        Lanes[keyMode] = generated;
        return generated;
    }

    public static Key GetLane(int keyMode, int lane)
    {
        var lanes = GetLanes(keyMode);
        return lane >= 0 && lane < lanes.Length ? lanes[lane] : Key.None;
    }

    public static Key GetDefaultLane(int keyMode, int lane)
    {
        var defaults = BuildDefaultLanes(keyMode);
        return lane >= 0 && lane < defaults.Length ? defaults[lane] : Key.None;
    }

    /// <summary>
    /// 设置某一列的轨道按键。冲突时返回 true，并通过 out 给出冲突描述。
    /// </summary>
    public static bool SetLane(int keyMode, int lane, Key key, out string conflictWith)
    {
        conflictWith = "";

        if (key == Key.None)
        {
            conflictWith = Ui_T("bind.none");
            return true;
        }

        var lanes = GetLanes(keyMode);

        // 同一键数内不能重复
        for (int i = 0; i < lanes.Length; i++)
        {
            if (i == lane || lanes[i] != key) continue;
            conflictWith = Ui_T("bind.conflictLaneSame", i + 1);
            return true;
        }

        // 与全局动作冲突
        foreach (var action in Order)
        {
            if (Get(action) != key) continue;
            conflictWith = Ui_T(LabelKey(action));
            return true;
        }

        lanes[lane] = key;
        Save();
        Changed?.Invoke();
        return false;
    }

    public static void ResetLane(int keyMode, int lane)
    {
        var lanes = GetLanes(keyMode);
        if (lane < 0 || lane >= lanes.Length) return;
        lanes[lane] = GetDefaultLane(keyMode, lane);
        Save();
        Changed?.Invoke();
    }

    public static void ResetLaneMode(int keyMode)
    {
        Lanes[keyMode] = BuildDefaultLanes(keyMode);
        Save();
        Changed?.Invoke();
    }

    public static void ResetAllLanes()
    {
        Lanes.Clear();
        foreach (int mode in KeyModes) Lanes[mode] = BuildDefaultLanes(mode);
        Save();
        Changed?.Invoke();
    }

    /// <summary>某列在某个键数下的显示名，例如 "D"。</summary>
    public static string LaneName(int keyMode, int lane) => KeyName(GetLane(keyMode, lane));

    /// <summary>这个键是否被某个键数的轨道占用。</summary>
    public static bool FindLaneConflict(Key key, out int keyMode, out int lane)
    {
        foreach (int mode in KeyModes)
        {
            var lanes = GetLanes(mode);
            for (int i = 0; i < lanes.Length; i++)
            {
                if (lanes[i] != key) continue;
                keyMode = mode;
                lane = i;
                return true;
            }
        }

        keyMode = 0;
        lane = -1;
        return false;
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
        foreach (var action in Order) Current[action] = GetDefault(action);

        Lanes.Clear();
        foreach (int mode in KeyModes) Lanes[mode] = BuildDefaultLanes(mode);

        var config = new ConfigFile();
        if (config.Load(Path) != Error.Ok) return;

        foreach (var action in Order)
        {
            var value = config.GetValue(ActionSection, action.ToString(), (int)GetDefault(action));
            if (value.VariantType != Variant.Type.Int) continue;
            var key = (Key)(int)value;
            if (key != Key.None) Current[action] = key;
        }

        foreach (int mode in KeyModes)
        {
            var value = config.GetValue(LaneSection, $"mode_{mode}", "");
            if (value.VariantType != Variant.Type.String) continue;

            var parts = ((string)value).Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != mode) continue;

            var lanes = Lanes[mode];
            for (int i = 0; i < mode; i++)
            {
                if (int.TryParse(parts[i], out int code)) lanes[i] = (Key)code;
            }
        }
    }

    public static void Save()
    {
        var config = new ConfigFile();
        foreach (var action in Order)
            config.SetValue(ActionSection, action.ToString(), (int)Get(action));

        foreach (int mode in KeyModes)
        {
            var lanes = GetLanes(mode);
            var parts = new string[lanes.Length];
            for (int i = 0; i < lanes.Length; i++) parts[i] = ((int)lanes[i]).ToString();
            config.SetValue(LaneSection, $"mode_{mode}", string.Join(",", parts));
        }

        var err = config.Save(Path);
        if (err != Error.Ok) GD.PushWarning($"快捷键保存失败：{err}");
    }

    /// <summary>按键的显示名，用于界面与提示。</summary>
    public static string KeyName(Key key) => OS.GetKeycodeString(key);

    // KeyBindings 属于 Core，不直接依赖 UI 层，本地化走 Loc。
    private static string Ui_T(string key) => Loc.T(key);

    private static string Ui_T(string key, params object[] args) => Loc.T(key, args);
}
