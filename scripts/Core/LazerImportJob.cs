using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>后台 lazer 导入任务的一份只读快照，供界面轮询显示。</summary>
public sealed class LazerImportState
{
    public int RunId;
    public bool Running;
    public float Progress;
    public string Status = "";
    public string RealmPath = "";
    public string[] Lines = Array.Empty<string>();
    public LazerImportSummary? Summary;
}

/// <summary>
/// 曲库页的「导入 lazer 数据」后台任务。
///
/// 之前这个导入写在 LibraryScreen 里，玩家一切页面 Screen 被 QueueFree，导入回调就没了。
/// 现在任务放在 Game 常驻层：真正的读取跑在线程池，进度写到常驻通知条，
/// 曲库页只是观察者——离开页面任务继续，回到页面能看到当前进度和完整日志。
/// 读取完成后会把目标目录注册进「歌曲文件夹」，可和 Mapset 一起勾选组合曲库。
/// </summary>
public static class LazerImportJob
{
    private static readonly object Gate = new();
    private static readonly List<string> Lines = new();

    private static int _runId;
    private static int _version;
    private static bool _running;
    private static float _progress;
    private static string _status = "";
    private static string _realmPath = "";
    private static LazerImportSummary? _lastSummary;

    /// <summary>状态版本号：任何变化 +1，界面只在版本变化时同步，避免每帧刷文本。</summary>
    public static int Version
    {
        get { lock (Gate) return _version; }
    }

    public static bool IsRunning
    {
        get { lock (Gate) return _running; }
    }

    public static LazerImportState Snapshot()
    {
        lock (Gate)
        {
            return new LazerImportState
            {
                RunId = _runId,
                Running = _running,
                Progress = _progress,
                Status = _status,
                RealmPath = _realmPath,
                Lines = Lines.ToArray(),
                Summary = _lastSummary,
            };
        }
    }

    /// <summary>开始一份 lazer realm 的后台读取。同一时间只允许一个任务。</summary>
    public static bool Start(string realmPath)
    {
        var game = HelloVSRG.Game.Instance;
        if (game == null || string.IsNullOrWhiteSpace(realmPath) || !File.Exists(realmPath)) return false;

        string realmName = Path.GetFileName(realmPath);
        lock (Gate)
        {
            if (_running) return false;

            _runId++;
            _running = true;
            _progress = 0;
            _status = Loc.T("library.lazerReading", realmName);
            _realmPath = realmPath;
            _lastSummary = null;
            Lines.Clear();
            Lines.Add($"== lazer: {realmName}");
            Lines.Add(Path.GetFullPath(realmPath));
            _version++;
        }

        int progressId = game.BeginProgress(Loc.T("notify.lazerImportTitle", realmName), "info");
        game.UpdateProgress(progressId, -1f, Loc.T("library.lazerReading", realmName));

        _ = RunAsync(realmPath, progressId);
        return true;
    }

    private static async Task RunAsync(string realmPath, int progressId)
    {
        LazerImportSummary summary;
        try
        {
            string targetRoot = LazerImporter.TargetRootForRealm(realmPath);
            summary = await LazerImporter.ImportAsync(realmPath, targetRoot, (ratio, detail) =>
            {
                lock (Gate)
                {
                    if (ratio >= 0f) _progress = Mathf.Clamp(ratio, 0f, 1f);
                    if (!string.IsNullOrWhiteSpace(detail)) _status = detail;
                    _version++;
                }

                // NotificationCenter.UpdateProgress 内部会把后台线程调用转回主线程
                HelloVSRG.Game.Instance?.UpdateProgress(progressId, ratio, detail);
            });
        }
        catch (Exception e)
        {
            summary = new LazerImportSummary
            {
                TargetRoot = LazerImporter.TargetRootForRealm(realmPath),
            };
            summary.Errors.Add(e.Message);
        }

        // 完成阶段要碰 Godot 场景树（注册文件夹、结束通知），统一回主线程执行
        Callable.From(() => Complete(realmPath, summary, progressId)).CallDeferred();
    }

    private static void Complete(string realmPath, LazerImportSummary summary, int progressId)
    {
        var game = HelloVSRG.Game.Instance;

        bool hasCharts = HasAnyChart(summary.TargetRoot);
        if (hasCharts)
        {
            SongFolders.AddOrEnable(
                summary.TargetRoot,
                SongFolderType.Osu,
                Loc.T("folders.lazerImportName", LazerImporter.DisplayNameForRealm(realmPath)));
            ChartLibrary.InvalidateCache();
        }

        string result;
        string kind;
        if (summary.Songs > 0)
        {
            result = summary.Errors.Count > 0
                ? Loc.T("notify.lazerImportDoneWithErrors", summary.Songs, summary.Charts, summary.Errors.Count)
                : Loc.T("notify.lazerImportDone", summary.Songs, summary.Charts);
            kind = summary.Errors.Count > 0 ? "error" : "success";
        }
        else if (hasCharts)
        {
            result = Loc.T("notify.lazerImportExisting");
            kind = "success";
        }
        else
        {
            result = Loc.T("notify.songFailed", Path.GetFileName(realmPath));
            kind = "error";
        }

        var messageLines = summary.ToMessage().Split('\n');
        lock (Gate)
        {
            _running = false;
            _progress = 1f;
            _status = summary.ToMessage();
            _lastSummary = summary;
            Lines.AddRange(messageLines);
            if (summary.Errors.Count > 0)
            {
                int left = Math.Max(0, summary.Errors.Count - 5);
                if (left > 0) Lines.Add($"… {left} more");
            }
            _version++;
        }

        game?.FinishProgress(progressId, result, kind, 6.0);
    }

    private static bool HasAnyChart(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return false;
        try
        {
            return Directory.GetDirectories(root)
                .Any(dir => Directory.GetFiles(dir, "*.osu", SearchOption.TopDirectoryOnly).Length > 0);
        }
        catch
        {
            return false;
        }
    }
}
