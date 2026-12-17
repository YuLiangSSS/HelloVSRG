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
    Convert = 3,
    LN = 4,
    Visual = 5,
    Gameplay = 6,
    Fun = 7,
}

/// <summary>Mod 参数类型。</summary>
public enum ModOptionType
{
    Toggle,
    Int,
    Float,
    Text,
    Choice,
    /// <summary>颜色选择（存为 rrggbb 文本）。</summary>
    Color,
}

/// <summary>下拉选项的一个条目。</summary>
public sealed class ModOptionChoice
{
    public string Value = "";
    public string LabelKey = "";

    public ModOptionChoice(string value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
    }
}

/// <summary>
/// 一个 Mod 的可调参数定义。界面会根据它自动生成控件（复选框 / 滑条 / 文本框 / 下拉框）。
/// </summary>
public sealed class ModOption
{
    public string Id = "";
    public string LabelKey = "";
    public ModOptionType Type = ModOptionType.Toggle;
    public double Min;
    public double Max = 1;
    public double Step = 1;
    public string DefaultText = "0";
    public ModOptionChoice[] Choices = Array.Empty<ModOptionChoice>();

    public static ModOption Toggle(string id, string labelKey, bool def = false)
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Toggle, DefaultText = def ? "1" : "0" };

    public static ModOption Int(string id, string labelKey, int min, int max, int def, int step = 1)
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Int, Min = min, Max = max, Step = step, DefaultText = def.ToString() };

    public static ModOption Float(string id, string labelKey, double min, double max, double def, double step = 0.01)
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Float, Min = min, Max = max, Step = step, DefaultText = def.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    public static ModOption Text(string id, string labelKey, string def = "")
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Text, DefaultText = def };

    public static ModOption Choice(string id, string labelKey, string defaultText, params ModOptionChoice[] choices)
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Choice, DefaultText = defaultText, Choices = choices };

    /// <summary>颜色参数（默认值为 #rrggbb 文本）。UI 会显示颜色选择器。</summary>
    public static ModOption ColorHex(string id, string labelKey, string defaultHex = "#ffffff")
        => new() { Id = id, LabelKey = labelKey, Type = ModOptionType.Color, DefaultText = defaultHex };
}

/// <summary>
/// 一个 Mod 的定义。新 Mod 继承本类并注册到 <see cref="ModRegistry"/> 即可：
/// 界面会自动出现开关与参数控件，存档/回放自动记录。
/// </summary>
public abstract class ModDef
{
    public abstract string Id { get; }
    public abstract string NameKey { get; }
    public abstract string DescKey { get; }

    public virtual ModCategory Category => ModCategory.Gameplay;

    /// <summary>是否在 Mod 列表中显示（通常都为 true）。</summary>
    public virtual bool ShowInPanel => true;

    /// <summary>与哪些 Mod id 不兼容（选了这个就不能同时选那些）。</summary>
    public virtual string[] Incompatible => Array.Empty<string>();

    /// <summary>可调参数列表。</summary>
    public virtual IReadOnlyList<ModOption> Options => Array.Empty<ModOption>();

    /// <summary>列映射钩子：直接修改 map（长度 = 键数，map[i] = 新列）。</summary>
    public virtual void ApplyColumnMap(int[] map, ModContext ctx) { }

    /// <summary>音符钩子：返回新的音符数组（不要原地修改谱面缓存）。</summary>
    public virtual ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx) => notes;

    /// <summary>本 Mod 处理后谱面的目标键数（转谱类 Mod 覆写）。</summary>
    public virtual int OutputKeyCount(int currentKeys, GameMods mods) => currentKeys;

    /// <summary>应用顺序（越小越先）。转谱类应先于 LN 类。</summary>
    public virtual int Order => 50;

    /// <summary>视觉滚动速度倍率（不影响判定时间）。</summary>
    public virtual double ScrollSpeedMultiplier(double songTimeMs, GameMods mods) => 1.0;

    /// <summary>音频速率倍率（在 Rate 之上再乘）。</summary>
    public virtual double AudioRate(GameMods mods) => 1.0;

    /// <summary>是否忽略谱面的 BPM / SV 变速（Constant Speed）。</summary>
    public virtual bool IgnoresScrollVelocity => false;

    /// <summary>显示在 HUD / 结算里的短标签。</summary>
    public virtual string Label(GameMods mods) => Id.ToUpperInvariant();
}

/// <summary>
/// 传给 Mod 的应用上下文：键数、谱面路径、节拍信息、随机数。
/// </summary>
public sealed class ModContext
{
    public int KeyCount = 4;
    public string ChartPath = "";
    public ChartTiming Timing = ChartTiming.Empty;
    public GameMods Mods = null!;

    /// <summary>本 Mod 专用的随机数（同一 Mod 内顺序一致；种子为空时每次游玩不同）。</summary>
    public Random Rng = new();

    public double BeatLengthAt(double timeMs) => Timing.BeatLengthAt(timeMs);

    // 便捷读取本 Mod 参数
    public int Int(string opt, int def) => Mods.GetInt(IdOfMod, opt, def);
    public double Float(string opt, double def) => Mods.GetFloat(IdOfMod, opt, def);
    public bool Bool(string opt, bool def = false) => Mods.GetBool(IdOfMod, opt, def);
    public string Text(string opt, string def = "") => Mods.GetText(IdOfMod, opt, def);

    /// <summary>当前 Mod id（由 GameMods 在构建上下文时写入）。</summary>
    public string IdOfMod = "";
}

/// <summary>Mod 注册表。内置 Mod 在静态构造里注册；新增 Mod 只需 <see cref="Register"/>。</summary>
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
        Register(new HeatWaveMod());
        Register(new PlayfieldScaleMod());
        Register(new RainMod());
        Register(new WindMod());
        Register(new SnowMod());
        Register(new SandstormMod());
        Register(new SWaveMod());
        Register(new ZigzagMod());
        Register(new SquareWaveMod());
        Register(new FireMod());
        Register(new TearMod());
        Register(new GlitchMod());
        Register(new StutterMod());
        Register(new UnderwaterMod());
        Register(new RaysMod());
        Register(new VibrationMod());
        Register(new ColorFxMod());
        Register(new AutoplayMod());

        // 转谱 / LN 系 Mod
        Register(new ColumnReorderMod());
        Register(new LNTransformerMod());
        Register(new LNLongShortMod());
        Register(new LNSimplifyMod());
        Register(new LNDoubleDistributionMod());
        Register(new NtoMMod());
        Register(new NtoMAnotherMod());
        Register(new DoublePlayMod());
        Register(new GracerMod());
        Register(new ExtendKeysMod());
    }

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

    public static IEnumerable<ModDef> PanelToggles =>
        Defs.Where(d => d.ShowInPanel).OrderBy(d => (int)d.Category);

    public static string NameOf(string id) => Find(id) is { } d ? Loc.T(d.NameKey) : id;

    /// <summary>取某 Mod 参数的默认数值。</summary>
    public static string DefaultTextOf(string modId, string optId)
    {
        var def = Find(modId);
        if (def == null) return "0";
        foreach (var opt in def.Options)
            if (string.Equals(opt.Id, optId, StringComparison.OrdinalIgnoreCase))
                return opt.DefaultText;
        return "0";
    }

    /// <summary>
    /// 把一组 Mod 状态整理成人类可读的多行文本（结算页用）：
    /// 每行一个 Mod，带名称与所有参数值；第一行是速率（非原速时）。
    /// </summary>
    public static List<string> DescribeActive(GameMods mods)
    {
        var lines = new List<string>();

        if (Math.Abs(mods.Rate - 1.0) > 0.0001)
            lines.Add($"{Loc.T("mods.rate")}: {mods.Rate:0.###}x");

        foreach (var def in Defs)
        {
            if (!mods.IsActive(def.Id)) continue;

            var parts = new List<string>();
            foreach (var opt in def.Options)
            {
                string value = mods.GetText(def.Id, opt.Id, opt.DefaultText);
                switch (opt.Type)
                {
                    case ModOptionType.Choice:
                        var choice = opt.Choices.FirstOrDefault(c =>
                            string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase));
                        if (choice != null) value = Loc.T(choice.LabelKey);
                        break;
                    case ModOptionType.Toggle:
                        value = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                            ? Loc.T("mods.paramOn")
                            : Loc.T("mods.paramOff");
                        break;
                }
                parts.Add($"{Loc.T(opt.LabelKey)}: {value}");
            }

            string name = Loc.T(def.NameKey);
            lines.Add(parts.Count > 0 ? $"{name} — {string.Join("，", parts)}" : name);
        }

        if (mods.Autoplay) lines.Add("AUTO");
        return lines;
    }
}

/// <summary>
/// 一组 Mod 状态：速率 + 已启用的 Mod + 每个 Mod 的参数值。
/// </summary>
public sealed class GameMods
{
    public double Rate = 1.0;
    public bool Autoplay;

    private readonly HashSet<string> _active = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已启用 Mod 的执行顺序（先选中的在前）。</summary>
    private readonly List<string> _activeOrder = new();

    /// <summary>参数值，key = "modId.optId"。</summary>
    private readonly Dictionary<string, string> _optValues = new(StringComparer.OrdinalIgnoreCase);

    public const double MinRate = 0.5;
    public const double MaxRate = 2.0;
    public static double RateStep => Settings.RateStep;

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

    public bool IsActive(string id) => _active.Contains(id);

    public void SetActive(string id, bool on)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        id = id.Trim();
        if (on)
        {
            if (_active.Add(id) && !_activeOrder.Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)))
                _activeOrder.Add(id);
        }
        else
        {
            _active.Remove(id);
            _activeOrder.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>已启用 Mod 的执行顺序（先选中的在前，先执行）。</summary>
    public IReadOnlyList<string> ActiveOrder => _activeOrder;

    public IReadOnlyCollection<string> ActiveIds => _activeOrder;

    public void ClearMods()
    {
        _active.Clear();
        _activeOrder.Clear();
        _optValues.Clear();
    }

    /// <summary>在启用顺序中上移 / 下移一个 Mod；delta=-1 上移，+1 下移。</summary>
    public bool MoveActive(string id, int delta)
    {
        int index = _activeOrder.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        int target = Math.Clamp(index + delta, 0, _activeOrder.Count - 1);
        if (target == index) return false;
        (_activeOrder[index], _activeOrder[target]) = (_activeOrder[target], _activeOrder[index]);
        return true;
    }

    // ---------- 参数 ----------

    public string GetText(string modId, string optId, string fallback = "")
    {
        string key = modId + "." + optId;
        return _optValues.TryGetValue(key, out var value) ? value : fallback;
    }

    public void SetText(string modId, string optId, string value)
        => _optValues[modId + "." + optId] = value ?? "";

    public bool GetBool(string modId, string optId, bool fallback = false)
    {
        string text = GetText(modId, optId, ModRegistry.DefaultTextOf(modId, optId));
        return text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public int GetInt(string modId, string optId, int fallback = 0)
    {
        string text = GetText(modId, optId, ModRegistry.DefaultTextOf(modId, optId));
        return int.TryParse(text, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;
    }

    public double GetFloat(string modId, string optId, double fallback = 0)
    {
        string text = GetText(modId, optId, ModRegistry.DefaultTextOf(modId, optId));
        return double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;
    }

    /// <summary>解析本 Mod 的随机种子：填了数字就用固定种子，为空则每次游玩都不同。</summary>
    public int ResolveSeed(string modId)
    {
        string text = GetText(modId, "seed", "");
        if (int.TryParse(text, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int seed))
            return seed;
        return System.Random.Shared.Next();
    }

    /// <summary>将启用的随机型 Mod 的空种子固定为本局种子，供重试和回放复用。</summary>
    public void FreezeRandomSeeds()
    {
        foreach (string id in _active)
        {
            var definition = ModRegistry.Find(id);
            if (definition == null) continue;

            bool hasSeedOption = false;
            foreach (var option in definition.Options)
            {
                if (!string.Equals(option.Id, "seed", StringComparison.OrdinalIgnoreCase)) continue;
                hasSeedOption = true;
                break;
            }

            if (hasSeedOption && string.IsNullOrWhiteSpace(GetText(id, "seed", "")))
                SetText(id, "seed", System.Random.Shared.Next().ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public bool IsVanilla => Math.Abs(Rate - 1.0) < 0.0001 && _active.Count == 0;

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
        var copy = new GameMods { Rate = Rate, Autoplay = Autoplay };
        foreach (var id in _activeOrder)
        {
            copy._active.Add(id);
            copy._activeOrder.Add(id);
        }
        foreach (var id in _active)
        {
            if (copy._active.Contains(id)) continue;
            copy._active.Add(id);
            copy._activeOrder.Add(id);
        }
        foreach (var pair in _optValues) copy._optValues[pair.Key] = pair.Value;
        return copy;
    }

    // ---------- 标签 / 存档 ----------

    public string ShortLabel()
    {
        var parts = new List<string>(4);
        if (Math.Abs(Rate - 1.0) > 0.0001) parts.Add($"{Rate:0.###}x");

        foreach (var id in _activeOrder)
        {
            var def = ModRegistry.Find(id);
            if (def != null) parts.Add(def.Label(this));
        }

        if (Autoplay) parts.Add("AUTO");
        return string.Join(" ", parts);
    }

    /// <summary>存储格式：R1.2;modid(opt=val,opt=val);modid2;A;</summary>
    public string StorageLabel()
    {
        if (IsVanilla && !Autoplay) return "";

        var sb = new StringBuilder();
        if (Math.Abs(Rate - 1.0) > 0.0001) sb.Append($"R{Rate:0.###};");

        foreach (var id in _activeOrder)
        {
            sb.Append(id);
            var def = ModRegistry.Find(id);
            if (def != null)
            {
                bool first = true;
                foreach (var opt in def.Options)
                {
                    string key = id + "." + opt.Id;
                    if (!_optValues.TryGetValue(key, out var value)) continue;
                    sb.Append(first ? '(' : ',');
                    first = false;
                    sb.Append(opt.Id).Append('=').Append(value.Replace(";", ""));
                }
                if (!first) sb.Append(')');
            }
            sb.Append(';');
        }

        if (Autoplay) sb.Append("A;");
        return sb.ToString();
    }

    public static GameMods FromStorage(string? label)
    {
        var mods = new GameMods();
        if (string.IsNullOrEmpty(label)) return mods;

        foreach (var part in label.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length == 0) continue;

            switch (part)
            {
                case "M": mods.SetActive("mirror", true); continue;
                case "X": mods.SetActive("random", true); continue;
                case "A": mods.Autoplay = true; continue;
            }

            if (part[0] == 'R' && part.Length > 1)
            {
                if (double.TryParse(part[1..], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double r))
                    mods.Rate = Math.Clamp(r, MinRate, MaxRate);
                continue;
            }

            // id(opt=val,opt=val)
            string id = part;
            int paren = part.IndexOf('(');
            if (paren > 0)
            {
                id = part[..paren];
                int close = part.LastIndexOf(')');
                string opts = close > paren ? part[(paren + 1)..close] : part[(paren + 1)..];
                foreach (var kv in opts.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) continue;
                    mods.SetText(id, kv[..eq], kv[(eq + 1)..]);
                }
            }

            if (ModRegistry.Find(id) != null) mods.SetActive(id, true);
        }
        return mods;
    }

    // ---------- 应用 ----------

    public ChartNote[] Apply(ChartInfo chart, ChartNote[] notes)
        => Apply(chart, notes, out _);

    public ChartNote[] Apply(ChartInfo chart, ChartNote[] notes, out int outKeyCount)
    {
        int keyCount = Math.Max(1, chart.KeyCount);
        outKeyCount = keyCount;

        // 为每个启用的 Mod 建立上下文（同一种子用于列映射与音符变换）
        var contexts = new Dictionary<string, ModContext>(StringComparer.OrdinalIgnoreCase);
        var orderedDefs = new List<ModDef>();
        foreach (var id in _activeOrder)
        {
            var def = ModRegistry.Find(id);
            if (def != null && IsActive(def.Id) && !orderedDefs.Contains(def)) orderedDefs.Add(def);
        }
        // 兼容旧存档/异常状态：不在顺序表里的启用项补到末尾。
        foreach (var def in ModRegistry.All)
            if (IsActive(def.Id) && !orderedDefs.Contains(def)) orderedDefs.Add(def);
        foreach (var def in orderedDefs)
        {
            contexts[def.Id] = new ModContext
            {
                KeyCount = keyCount,
                ChartPath = chart.ChartPath,
                Timing = chart.Timing,
                Mods = this,
                Rng = new Random(ResolveSeed(def.Id)),
                IdOfMod = def.Id,
            };
        }

        // 1) 列映射（基于原始键数）
        int[] map = new int[keyCount];
        for (int i = 0; i < keyCount; i++) map[i] = i;

        foreach (var def in orderedDefs)
        {
            if (contexts.TryGetValue(def.Id, out var ctx))
                def.ApplyColumnMap(map, ctx);
        }

        ChartNote[] result = notes;
        bool identity = true;
        for (int i = 0; i < keyCount; i++)
            if (map[i] != i) { identity = false; break; }

        if (!identity)
        {
            result = new ChartNote[notes.Length];
            for (int i = 0; i < notes.Length; i++)
            {
                var n = notes[i];
                int col = n.Column;
                if (col >= 0 && col < map.Length) col = map[col];
                result[i] = new ChartNote { Time = n.Time, EndTime = n.EndTime, Column = col, Kind = n.Kind, HitSound = n.HitSound };
            }
        }

        // 2) 音符级变换（按 Order 顺序；后续 Mod 看到更新后的键数）
        foreach (var def in orderedDefs)
        {
            if (!contexts.TryGetValue(def.Id, out var ctx)) continue;
            ctx.KeyCount = outKeyCount;
            result = def.ApplyNotes(result, ctx) ?? result;
            outKeyCount = Math.Max(1, def.OutputKeyCount(outKeyCount, this));
        }

        return result;
    }

    public int[] BuildColumnMap(int keyCount, string chartPath)
    {
        keyCount = Math.Max(1, keyCount);
        var map = new int[keyCount];
        for (int i = 0; i < keyCount; i++) map[i] = i;

        foreach (var def in ModRegistry.All)
        {
            if (!IsActive(def.Id)) continue;
            var ctx = new ModContext
            {
                KeyCount = keyCount,
                ChartPath = chartPath,
                Timing = ChartTiming.Empty,
                Mods = this,
                Rng = new Random(ResolveSeed(def.Id)),
                IdOfMod = def.Id,
            };
            def.ApplyColumnMap(map, ctx);
        }
        return map;
    }

    public double ScrollSpeedMultiplier(double songTimeMs)
    {
        double value = 1.0;
        foreach (var def in ModRegistry.All)
            if (IsActive(def.Id))
                value *= def.ScrollSpeedMultiplier(songTimeMs, this);
        return value;
    }

    public double AudioRateMultiplier()
    {
        double value = 1.0;
        foreach (var def in ModRegistry.All)
            if (IsActive(def.Id))
                value *= def.AudioRate(this);
        return value;
    }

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
    public bool Enabled;
    public double StartMs;
    public double EndMs;
    public bool Loop;

    public PracticeSettings Clone() => new() { Enabled = Enabled, StartMs = StartMs, EndMs = EndMs, Loop = Loop };

    public string ShortLabel()
    {
        if (!Enabled) return "";
        string start = TimeText(StartMs);
        string end = EndMs > 0 ? TimeText(EndMs) : Loc.T("practice.toEnd");
        return Loop ? $"PRACTICE {start}–{end} LOOP" : $"PRACTICE {start}–{end}";
    }

    private static string TimeText(double ms)
    {
        int total = Math.Max(0, (int)Math.Round(ms));
        return $"{total / 60000}:{total / 1000 % 60:00}.{total % 1000:000}";
    }
}
