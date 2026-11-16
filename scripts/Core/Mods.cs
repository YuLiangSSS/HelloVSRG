using Godot;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HelloVSRG.Core;

/// <summary>Mod 分类（用于界面分组与排序）。</summary>
public enum ModCategory
{
    Rate = 0,
    Mirror = 1,
    Random = 2,
    Visual = 3,
    Gameplay = 4,
    Fun = 5,
}

/// <summary>
/// 一个 Mod 的定义。新 Mod 只需要继承本类并 <see cref="ModRegistry.Register"/> 即可：
///
/// - 只改列：重写 <see cref="ApplyColumnMap"/>
/// - 改音符（如反转、加假音符）：重写 <see cref="ApplyNotes"/>
/// - 改视觉滚动速度：重写 <see cref="ScrollSpeedMultiplier"/>
/// - 改音频速率：重写 <see cref="AudioRate"/>
/// - 只是展示/特殊流程（如 Autoplay）：保留默认实现，由游戏逻辑读取 <see cref="GameMods.IsActive"/>
///
/// 所有钩子都拿到 <see cref="GameMods"/>，因此 Mod 可以读取自己的参数或其它 Mod 的状态。
/// </summary>
public abstract class ModDef
{
    /// <summary>唯一 id（存档/回放用，不要改）。</summary>
    public abstract string Id { get; }

    /// <summary>本地化显示名 key。</summary>
    public abstract string NameKey { get; }

    /// <summary>本地化说明 key。</summary>
    public abstract string DescKey { get; }

    public virtual ModCategory Category => ModCategory.Gameplay;

    /// <summary>是否是一个「开关型」Mod（界面上显示为复选框）。Rate 这类数值 Mod 为 false。</summary>
    public virtual bool IsToggle => true;

    /// <summary>是否在选歌界面的 Mod 面板中显示。</summary>
    public virtual bool ShowInPanel => true;

    /// <summary>列映射钩子：直接修改 map（长度 = 键数，map[i] = 新列）。</summary>
    public virtual void ApplyColumnMap(int[] map, int keyCount, string chartPath, GameMods mods) { }

    /// <summary>音符钩子：返回新的音符数组（可以复用原数组，但不要原地修改谱面缓存）。</summary>
    public virtual ChartNote[] ApplyNotes(ChartNote[] notes, int keyCount, string chartPath, GameMods mods)
        => notes;

    /// <summary>视觉滚动速度倍率（不影响判定时间）。</summary>
    public virtual double ScrollSpeedMultiplier(double songTimeMs, GameMods mods) => 1.0;

    /// <summary>音频速率倍率（在 Rate 之上再乘）。</summary>
    public virtual double AudioRate(GameMods mods) => 1.0;

    /// <summary>是否忽略谱面的 BPM / SV 变速（Constant Speed 这类 Mod）。</summary>
    public virtual bool IgnoresScrollVelocity => false;

    /// <summary>显示在 HUD/结算里的短标签。</summary>
    public virtual string Label(GameMods mods) => Id.ToUpperInvariant();
}

/// <summary>
/// Mod 注册表。内置 Mod 在静态构造里注册；后续要加新 Mod：
/// <code>
/// ModRegistry.Register(new MyMod());
/// </code>
/// 只要实现 <see cref="ModDef"/>，界面会自动出现开关，存档/回放会自动记录 id。
/// </summary>
public static class ModRegistry
{
    private static readonly List<ModDef> Defs = new();
    private static readonly Dictionary<string, ModDef> ById =
        new(StringComparer.OrdinalIgnoreCase);

    static ModRegistry()
    {
        Register(new MirrorMod());
        Register(new RandomMod());
        Register(new ConstantSpeedMod());
        Register(new AutoplayMod());
    }

    /// <summary>注册一个 Mod（重复 id 会覆盖并打印警告，方便热重载时替换）。</summary>
    public static void Register(ModDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Id)) return;

        if (ById.TryGetValue(def.Id, out var existing))
        {
            GD.PushWarning($"Mod id 重复注册：{def.Id}，后者覆盖前者");
            Defs.Remove(existing);
        }

        ById[def.Id] = def;
        Defs.Add(def);
    }

    public static IReadOnlyList<ModDef> All => Defs;

    public static ModDef? Find(string id)
        => id.Length > 0 && ById.TryGetValue(id, out var def) ? def : null;

    /// <summary>面板里要显示的开关型 Mod（按分类排序）。</summary>
    public static IEnumerable<ModDef> PanelToggles =>
        Defs.Where(d => d.IsToggle && d.ShowInPanel).OrderBy(d => (int)d.Category);

    /// <summary>按 id 解析显示名（找不到时返回 id 本身）。</summary>
    public static string NameOf(string id) => Find(id) is { } d ? Loc.T(d.NameKey) : id;

    // ---------- 内置 Mod ----------

    private sealed class MirrorMod : ModDef
    {
        public override string Id => "mirror";
        public override string NameKey => "mods.mirror";
        public override string DescKey => "mods.mirrorNote";
        public override ModCategory Category => ModCategory.Mirror;

        public override void ApplyColumnMap(int[] map, int keyCount, string chartPath, GameMods mods)
        {
            for (int i = 0; i < keyCount; i++) map[i] = keyCount - 1 - map[i];
        }

        public override string Label(GameMods mods) => "MIR";
    }

    private sealed class RandomMod : ModDef
    {
        public override string Id => "random";
        public override string NameKey => "mods.random";
        public override string DescKey => "mods.randomNote";
        public override ModCategory Category => ModCategory.Random;

        public override void ApplyColumnMap(int[] map, int keyCount, string chartPath, GameMods mods)
        {
            var rng = new Random(StableSeed(chartPath, keyCount));
            for (int i = keyCount - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (map[i], map[j]) = (map[j], map[i]);
            }
        }

        public override string Label(GameMods mods) => "RND";

        /// <summary>跨进程稳定的字符串哈希种子（不能用 string.GetHashCode，它每次进程不同）。</summary>
        private static int StableSeed(string text, int keyCount)
        {
            unchecked
            {
                uint hash = 2166136261u;
                foreach (char c in text ?? "")
                {
                    hash ^= c;
                    hash *= 16777619u;
                }
                hash ^= (uint)keyCount * 2654435761u;
                return (int)(hash & 0x7FFFFFFF);
            }
        }
    }

    private sealed class AutoplayMod : ModDef
    {
        public override string Id => "autoplay";
        public override string NameKey => "mods.autoplay";
        public override string DescKey => "mods.autoplayNote";
        public override ModCategory Category => ModCategory.Fun;
        public override bool ShowInPanel => false; // 由选歌界面的「自动回放」按钮单独控制

        public override string Label(GameMods mods) => "AUTO";
    }

    /// <summary>
    /// Constant Speed：忽略谱面所有 BPM / SV 变速，音符始终按玩家设定的落速匀速下落。
    /// 对应 osu!lazer mania 的 Constant Speed Mod。
    /// </summary>
    private sealed class ConstantSpeedMod : ModDef
    {
        public override string Id => "constant";
        public override string NameKey => "mods.constant";
        public override string DescKey => "mods.constantNote";
        public override ModCategory Category => ModCategory.Visual;
        public override bool IgnoresScrollVelocity => true;

        public override string Label(GameMods mods) => "CS";
    }
}

/// <summary>
/// 一组 Mod 状态：速率 + 已启用的开关型 Mod。
///
/// 设计成「id 集合 + 注册表钩子」而不是写死字段，
/// 这样后续加 Mod 不需要改 GameMods 本身，也不怕存档字段膨胀。
/// </summary>
public sealed class GameMods
{
    /// <summary>速率（0.5 ~ 2.0）。1.0 = 原速。</summary>
    public double Rate = 1.0;

    /// <summary>自动游玩（观谱面，不记录最佳）。</summary>
    public bool Autoplay;

    private readonly HashSet<string> _active = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>开关型 Mod 的数值参数（如未来的「突然出现距离」等）。</summary>
    private readonly Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);

    public const double MinRate = 0.5;
    public const double MaxRate = 2.0;

    /// <summary>速率调节步长（跟随设置：0.05 / 0.025 / 0.01，默认 0.025）。</summary>
    public static double RateStep => Settings.RateStep;

    // ---------- 常用便捷属性（保持旧代码可读） ----------

    public bool Mirror
    {
        get => IsActive("mirror");
        set => SetActive("mirror", value);
    }

    public bool Random
    {
        get => IsActive("random");
        set => SetActive("random", value);
    }

    // ---------- 开关集合 ----------

    public bool IsActive(string id) => _active.Contains(id);

    public void SetActive(string id, bool on)
    {
        if (on) _active.Add(id);
        else _active.Remove(id);
    }

    public IReadOnlyCollection<string> ActiveIds => _active;

    public void ClearMods()
    {
        _active.Clear();
        _values.Clear();
    }

    /// <summary>设置/读取开关型 Mod 的数值参数。</summary>
    public void SetValue(string id, double value) => _values[id] = value;

    public double GetValue(string id, double fallback = 0.0)
        => _values.TryGetValue(id, out double v) ? v : fallback;

    public IReadOnlyDictionary<string, double> Values => _values;

    /// <summary>是否有任何非原速/非自动的 Mod。</summary>
    public bool IsVanilla => Math.Abs(Rate - 1.0) < 0.0001 && _active.Count == 0;

    /// <summary>是否有会改变列映射的 Mod。</summary>
    public bool HasAnyVisualMod
    {
        get
        {
            foreach (var id in _active)
                if (ModRegistry.Find(id) is { Category: ModCategory.Mirror or ModCategory.Random })
                    return true;
            return false;
        }
    }

    public GameMods Clone()
    {
        var copy = new GameMods
        {
            Rate = Rate,
            Autoplay = Autoplay,
        };
        foreach (var id in _active) copy._active.Add(id);
        foreach (var pair in _values) copy._values[pair.Key] = pair.Value;
        return copy;
    }

    // ---------- 标签 / 存档 ----------

    /// <summary>短标签，如 "1.2x MIR RND"；无 mod 时返回空串。</summary>
    public string ShortLabel()
    {
        var parts = new List<string>(4);
        if (Math.Abs(Rate - 1.0) > 0.0001) parts.Add($"{Rate:0.###}x");

        foreach (var def in ModRegistry.All)
            if (IsActive(def.Id))
                parts.Add(def.Label(this));

        if (Autoplay) parts.Add("AUTO");
        return string.Join(" ", parts);
    }

    /// <summary>回放/成绩里保存的精简描述，如 "R1.2;mirror;random;A;"。</summary>
    public string StorageLabel()
    {
        if (IsVanilla && !Autoplay) return "";

        var sb = new StringBuilder();
        if (Math.Abs(Rate - 1.0) > 0.0001) sb.Append($"R{Rate:0.###};");
        foreach (var id in _active)
        {
            sb.Append(id);
            if (_values.TryGetValue(id, out double value)) sb.Append('=').Append(value.ToString("0.###"));
            sb.Append(';');
        }
        if (Autoplay) sb.Append("A;");
        return sb.ToString();
    }

    /// <summary>从存储标签解析（兼容旧的 R/M/X/A 写法）。</summary>
    public static GameMods FromStorage(string? label)
    {
        var mods = new GameMods();
        if (string.IsNullOrEmpty(label)) return mods;

        foreach (var part in label.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length == 0) continue;

            // 带数值的写法：id=value
            int eq = part.IndexOf('=');
            if (eq > 0)
            {
                string id = part[..eq];
                if (ModRegistry.Find(id) != null
                    && double.TryParse(part[(eq + 1)..], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double value))
                {
                    mods.SetActive(id, true);
                    mods.SetValue(id, value);
                }
                continue;
            }

            // 旧格式：单字母
            switch (part)
            {
                case "M": mods.SetActive("mirror", true); continue;
                case "X": mods.SetActive("random", true); continue;
                case "A": mods.Autoplay = true; continue;
            }

            switch (part[0])
            {
                case 'R':
                    if (double.TryParse(part[1..], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double r))
                        mods.Rate = Math.Clamp(r, MinRate, MaxRate);
                    break;

                default:
                    // 新格式：直接是 Mod id
                    if (ModRegistry.Find(part) != null) mods.SetActive(part, true);
                    break;
            }
        }
        return mods;
    }

    // ---------- 应用 ----------

    /// <summary>
    /// 把 mod 应用到音符数组上。返回新数组（不修改原始谱面数据，保证多次游玩互不影响）。
    /// 依次执行所有已启用 Mod 的列映射与音符变换钩子。
    /// </summary>
    public ChartNote[] Apply(ChartNote[] notes, int keyCount, string chartPath)
    {
        keyCount = Math.Max(1, keyCount);

        // 1) 列映射
        int[] map = new int[keyCount];
        for (int i = 0; i < keyCount; i++) map[i] = i;

        bool identity = true;
        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            def.ApplyColumnMap(map, keyCount, chartPath, this);
        }
        for (int i = 0; i < keyCount; i++)
            if (map[i] != i) { identity = false; break; }

        ChartNote[] result = notes;
        if (!identity)
        {
            result = new ChartNote[notes.Length];
            for (int i = 0; i < notes.Length; i++)
            {
                var n = notes[i];
                int col = n.Column;
                if (col >= 0 && col < map.Length) col = map[col];
                result[i] = new ChartNote
                {
                    Time = n.Time,
                    EndTime = n.EndTime,
                    Column = col,
                    Kind = n.Kind,
                };
            }
        }

        // 2) 音符级变换
        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            result = def.ApplyNotes(result, keyCount, chartPath, this);
        }

        return result;
    }

    /// <summary>生成列映射表（供调试/测试；正式渲染走 Apply）。</summary>
    public int[] BuildColumnMap(int keyCount, string chartPath)
    {
        keyCount = Math.Max(1, keyCount);
        var map = new int[keyCount];
        for (int i = 0; i < keyCount; i++) map[i] = i;

        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            def.ApplyColumnMap(map, keyCount, chartPath, this);
        }
        return map;
    }

    /// <summary>当前时刻所有 Mod 叠加后的视觉滚动速度倍率。</summary>
    public double ScrollSpeedMultiplier(double songTimeMs)
    {
        double value = 1.0;
        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            value *= def.ScrollSpeedMultiplier(songTimeMs, this);
        }
        return value;
    }

    /// <summary>当前所有 Mod 叠加后的音频速率倍率。</summary>
    public double AudioRateMultiplier()
    {
        double value = 1.0;
        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            value *= def.AudioRate(this);
        }
        return value;
    }

    /// <summary>是否有 Mod 要求忽略谱面的 BPM / SV 变速。</summary>
    public bool IgnoresScrollVelocity
    {
        get
        {
            foreach (var def in ModRegistry.All)
                if (IsActive(def.Id) && def.IgnoresScrollVelocity)
                    return true;
            return false;
        }
    }
}

/// <summary>练习模式参数。</summary>
public sealed class PracticeSettings
{
    /// <summary>是否启用练习模式。</summary>
    public bool Enabled;

    /// <summary>起始时间（毫秒）。</summary>
    public double StartMs;

    /// <summary>结束时间（毫秒）。0 = 直到谱面结束。</summary>
    public double EndMs;

    /// <summary>是否循环练习段落。</summary>
    public bool Loop;

    public PracticeSettings Clone() => new()
    {
        Enabled = Enabled,
        StartMs = StartMs,
        EndMs = EndMs,
        Loop = Loop,
    };

    public string ShortLabel()
    {
        if (!Enabled) return "";
        string start = TimeText(StartMs);
        string end = EndMs > 0 ? TimeText(EndMs) : Loc.T("practice.toEnd");
        return Loop ? $"PRACTICE {start}–{end} LOOP" : $"PRACTICE {start}–{end}";
    }

    private static string TimeText(double ms)
    {
        int s = (int)Math.Round(Math.Max(0, ms) / 1000.0);
        return $"{s / 60}:{s % 60:00}";
    }
}
