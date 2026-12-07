using Godot;

using System;
using System.Collections.Generic;
using System.IO;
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
/// 读取时只解析 realm 元数据并引用 files 哈希库，不复制歌曲文件；完成后把 realm
/// 注册进「歌曲文件夹」（类型 lazer），可和 Mapset 一起勾选组合曲库。
/// </summary>
public static class LazerImportJob
{
    private static readonly object Gate = new();
    private static readonly List<string> Lines = new();

    private static int _runId;
    private static int _version;
    private static bool _running;
    private static bool _collectionsRunning;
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

    public static bool IsBusy
    {
        get { lock (Gate) return _running || _collectionsRunning; }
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
    public static bool Start(string realmPath, bool readCollections = true)
    {
        var game = HelloVSRG.Game.Instance;
        if (game == null || string.IsNullOrWhiteSpace(realmPath) || !File.Exists(realmPath)) return false;

        string realmName = Path.GetFileName(realmPath);
        lock (Gate)
        {
            if (_running || _collectionsRunning) return false;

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

        _ = RunAsync(realmPath, readCollections, progressId);
        return true;
    }

    /// <summary>只重读 Realm 收藏夹，不重新解析歌曲（曲库行上的“重新导入收藏夹”）。</summary>
    public static bool StartCollections(string realmPath)
    {
        var game = HelloVSRG.Game.Instance;
        if (game == null || string.IsNullOrWhiteSpace(realmPath) || !File.Exists(realmPath)) return false;

        lock (Gate)
        {
            if (_running || _collectionsRunning) return false;
            _collectionsRunning = true;
        }

        var md5ToChart = LazerLibrary.GetMd5ToChartPath(realmPath);
        if (md5ToChart.Count == 0)
        {
            lock (Gate) _collectionsRunning = false;
            game.Notify(Loc.T("notify.lazerCollectionsNeedReimport"), "error");
            return false;
        }

        int progressId = game.BeginProgress(Loc.T("notify.lazerCollectionsTitle"), "info");
        _ = RunCollectionsAsync(realmPath, md5ToChart, progressId);
        return true;
    }

    private static async Task RunCollectionsAsync(string realmPath,
        IReadOnlyDictionary<string, string> md5ToChart, int progressId)
    {
        LazerImportSummary summary;
        try
        {
            summary = await LazerImporter.ReadCollectionsAsync(realmPath, md5ToChart, (ratio, detail) =>
                HelloVSRG.Game.Instance?.UpdateProgress(progressId, ratio, detail));
        }
        catch (Exception e)
        {
            summary = new LazerImportSummary { RealmPath = realmPath };
            summary.Errors.Add(e.Message);
        }

        Callable.From(() =>
        {
            lock (Gate) _collectionsRunning = false;
            var game = HelloVSRG.Game.Instance;
            if (summary.Collections.Count > 0)
                Collections.ImportLazerCollections(summary.Collections);

            string message = summary.Errors.Count > 0
                ? Loc.T("notify.lazerCollectionsFailed", summary.Errors.Count)
                : Loc.T("notify.lazerCollectionsDone", summary.Collections.Count);
            game?.FinishProgress(progressId, message, summary.Errors.Count > 0 ? "error" : "success", 5.0);
        }).CallDeferred();
    }

    private static async Task RunAsync(string realmPath, bool readCollections, int progressId)
    {
        LazerImportSummary summary;
        long lastUiUpdate = 0;
        try
        {
            summary = await LazerImporter.ReadAsync(realmPath, readCollections, (ratio, detail) =>
            {
                lock (Gate)
                {
                    if (ratio >= 0f) _progress = Mathf.Clamp(ratio, 0f, 1f);
                    if (!string.IsNullOrWhiteSpace(detail)) _status = detail;
                    _version++;
                }

                // 3 万+ 首歌时每个分组都投递一次 UI 回调会把主线程淹没；节流到 100ms。
                long now = System.Environment.TickCount64;
                if (ratio < 0f || ratio >= 1f || now - lastUiUpdate >= 100)
                {
                    lastUiUpdate = now;
                    // NotificationCenter.UpdateProgress 内部会把后台线程调用转回主线程
                    HelloVSRG.Game.Instance?.UpdateProgress(progressId, ratio, detail);
                }
            });

            // 部分失败时仍把可用歌曲放进内存，避免本次会话整个曲库消失；
            // 只有完整解析结果才持久化，防止缺歌状态写进磁盘。
            // 读取收藏夹不会改变歌曲集合，同样可以安全落盘，避免下次启动重复解析大 realm。
            if (summary.Sets.Count > 0)
                LazerLibrary.Store(realmPath, summary.Sets, persist: summary.Errors.Count == 0);
        }
        catch (Exception e)
        {
            summary = new LazerImportSummary
            {
                RealmPath = Path.GetFullPath(realmPath),
            };
            summary.Errors.Add(e.Message);
        }

        // 完成阶段要碰 Godot 场景树（注册文件夹、结束通知），统一回主线程执行
        Callable.From(() => Complete(realmPath, summary, progressId)).CallDeferred();
    }

    private static void Complete(string realmPath, LazerImportSummary summary, int progressId)
    {
        var game = HelloVSRG.Game.Instance;

        bool hasSongs = summary.Sets.Count > 0;
        if (hasSongs)
        {
            SongFolders.AddOrEnable(
                summary.RealmPath,
                SongFolderType.Lazer,
                Loc.T("folders.lazerImportName", LazerImporter.DisplayNameForRealm(realmPath)));
            ChartLibrary.InvalidateCache();
            SongLibraryCache.Invalidate();
        }

        if (summary.Collections.Count > 0)
            Collections.ImportLazerCollections(summary.Collections);

        if (hasSongs)
            DifficultyPrefillService.ScheduleImportedWarmup();

        string result;
        string kind;
        if (summary.Songs > 0)
        {
            result = summary.Errors.Count > 0
                ? Loc.T("notify.lazerImportDoneWithErrors", summary.Songs, summary.Charts, summary.Errors.Count)
                : Loc.T("notify.lazerImportDone", summary.Songs, summary.Charts);
            if (summary.Collections.Count > 0)
                result += Loc.T("notify.lazerCollectionsImported", summary.Collections.Count);
            kind = summary.Errors.Count > 0 ? "error" : "success";
        }
        else if (summary.Errors.Count == 0 && File.Exists(summary.RealmPath))
        {
            result = summary.SkippedNotMania > 0
                ? Loc.T("notify.lazerNoMania", summary.SkippedNotMania)
                : Loc.T("notify.lazerImportExisting");
            kind = summary.SkippedNotMania > 0 ? "info" : "success";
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

        // 进度条结束时可能只是一条“完成/部分失败”摘要；有错误再单独弹一条错误通知，
        // 避免用户只看到绿色/灰色卡片而漏掉失败信息。
        if (summary.Errors.Count > 0)
            game?.Notify(Loc.T("notify.lazerImportErrors", summary.Errors.Count), "error", 8.0);
    }

}
