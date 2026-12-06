using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HelloVSRG.Core;

/// <summary>
/// 一次游玩的一次输入事件（按键按下 / 松开 / 鼠标点击）。
/// 回放时按时间轴重放这些事件即可还原判定与连击。
/// </summary>
public struct ReplayInput
{
    /// <summary>事件发生时的歌曲时间（毫秒，可为负 = 准备阶段）。</summary>
    public double Time { get; set; }

    /// <summary>轨道列（0 基）。</summary>
    public int Column { get; set; }

    /// <summary>true = 按下，false = 松开。</summary>
    public bool Down { get; set; }

    /// <summary>触发事件的物理键码。旧回放和鼠标输入保持 0。</summary>
    public int KeyCode { get; set; }

    public ReplayInput() { }

    public ReplayInput(double time, int column, bool down)
    {
        Time = time;
        Column = column;
        Down = down;
        KeyCode = 0;
    }

    public ReplayInput(double time, int column, bool down, int keyCode)
    {
        Time = time;
        Column = column;
        Down = down;
        KeyCode = keyCode;
    }
}

/// <summary>
/// 一份完整的游玩回放：谱面标识 + 所用判定集 + 初始参数 + 全部输入。
/// 与成绩一起保存到 user://replays/&lt;id&gt;.json，可在结算页看回放。
/// </summary>
public sealed class ReplayData
{
    /// <summary>回放文件 id（建议用 <see cref="NewId"/> 生成）。</summary>
    public string Id { get; set; } = "";

    /// <summary>谱面绝对路径（用于找到对应谱面重放）。</summary>
    public string ChartPath { get; set; } = "";

    /// <summary>判定集 id（重放时解析；解析不到则跟随谱面 OD）。</summary>
    public string JudgeSetId { get; set; } = "";

    /// <summary>落速（毫秒），重放时还原当时的视觉速度。</summary>
    public double ScrollMs { get; set; } = 700;

    /// <summary>生效的音频偏移（毫秒）。</summary>
    public double OffsetMs { get; set; }

    /// <summary>是否自动回放（自动回放不回放、也不需要输入）。</summary>
    public bool Autoplay { get; set; }

    /// <summary>本局使用的 Mod（存储标签，如 "R1.2;M;X;"）。</summary>
    public string ModsLabel { get; set; } = "";

    /// <summary>是否练习模式对局。</summary>
    public bool Practice { get; set; }

    /// <summary>练习区间起点（毫秒）；非练习回放为 0。</summary>
    public double PracticeStartMs { get; set; }

    /// <summary>练习区间终点（毫秒）；0 = 练到曲终。</summary>
    public double PracticeEndMs { get; set; }

    /// <summary>练习区间是否循环。</summary>
    public bool PracticeLoop { get; set; }

    /// <summary>完整输入序列（按 Time 升序）。</summary>
    public List<ReplayInput> Inputs { get; set; } = new();

    public static string NewId() => Guid.NewGuid().ToString("N");
}

/// <summary>回放文件的读写（每条成绩一个 json）。</summary>
public static class ReplayStore
{
    /// <summary>回放目录。</summary>
    public static string Dir => "user://replays";

    private static string AbsDir => ProjectSettings.GlobalizePath(Dir);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // ReplayInput 历史上用字段存过；IncludeFields 兼容旧版本，同时新版本用属性序列化。
        IncludeFields = true,
        WriteIndented = false,
    };

    private static void EnsureDir()
    {
        try
        {
            string abs = AbsDir;
            if (!Directory.Exists(abs)) Directory.CreateDirectory(abs);
        }
        catch (Exception e)
        {
            GD.PushWarning($"回放目录创建失败：{e.Message}");
        }
    }

    private static string? PathOf(string id)
    {
        if (id.Length != 32 || !Guid.TryParseExact(id, "N", out _)) return null;
        return Path.Combine(AbsDir, id + ".json");
    }

    /// <summary>保存一份回放，返回其 id（失败返回空串）。</summary>
    public static string Save(ReplayData data)
    {
        if (string.IsNullOrEmpty(data.Id)) data.Id = ReplayData.NewId();
        if (PathOf(data.Id) == null) return "";
        EnsureDir();
        try
        {
            File.WriteAllText(PathOf(data.Id)!,
                JsonSerializer.Serialize(data, JsonOptions));
            return data.Id;
        }
        catch (Exception e)
        {
            GD.PushWarning($"回放保存失败：{e.Message}");
            return "";
        }
    }

    /// <summary>读取一份回放，失败返回 null。</summary>
    public static ReplayData? Load(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try
        {
            string? path = PathOf(id);
            if (path == null) return null;
            if (!File.Exists(path)) return null;
            var data = JsonSerializer.Deserialize<ReplayData>(File.ReadAllText(path), JsonOptions);
            if (data != null) data.Id = id;
            // 旧版本把 ReplayInput 的字段漏序列化成 {}；这种回放没有输入可重演，
            // 继续播放只会全 Miss，直接按损坏文件处理。
            if (data != null && (data.Inputs.Count == 0
                || data.Inputs.All(i => i.Time == 0 && i.Column == 0 && !i.Down)))
            {
                GD.PushWarning($"旧版回放缺少输入数据：{id}");
                return null;
            }
            return data;
        }
        catch (Exception e)
        {
            GD.PushWarning($"回放读取失败 {id}：{e.Message}");
            return null;
        }
    }

    /// <summary>删除一份回放文件（不存在则忽略）。</summary>
    public static void Delete(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        try
        {
            string? path = PathOf(id);
            if (path == null) return;
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception e)
        {
            GD.PushWarning($"回放删除失败 {id}：{e.Message}");
        }
    }

    public static bool Exists(string id)
    {
        string? path = PathOf(id);
        return path != null && File.Exists(path);
    }

    /// <summary>清空全部回放（清除成绩时用）。</summary>
    public static void DeleteAll()
    {
        try
        {
            string abs = AbsDir;
            if (!Directory.Exists(abs)) return;
            foreach (var f in Directory.GetFiles(abs, "*.json")) File.Delete(f);
        }
        catch (Exception e)
        {
            GD.PushWarning($"回放清空失败：{e.Message}");
        }
    }
}
