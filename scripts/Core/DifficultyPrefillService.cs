using Godot;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// 难度预计算/重算的后台调度。
///
/// - 打开选歌界面：增量补齐所有歌曲文件夹缺失的难度（有进度通知）；
/// - 选中歌曲：按设置重算当前谱包（无 Mod 时写 SQLite，有 Mod 时只写内存）；
/// - 歌曲文件夹行的「重算难度库」：强制重算该文件夹里的全部谱面。
///
/// 所有重活都在线程池执行，界面线程只收进度与刷新通知。
/// </summary>
public static class DifficultyPrefillService
{
    private static readonly object Gate = new();
    private static Task? _warmupTask;
    private static bool _warmupDirty;
    private static readonly Dictionary<string, Task> FolderTasks = new(StringComparer.OrdinalIgnoreCase);
    private static CancellationTokenSource? _selectedCts;

    private static readonly GameMods NoMods = new();

    private static int BeginProgress(string title)
        => Game.Instance?.BeginProgress(title) ?? 0;

    private static void UpdateProgress(int id, float ratio, string detail, string? message = null)
    {
        if (id != 0) Game.Instance?.UpdateProgress(id, ratio, detail, message);
    }

    private static void FinishProgress(int id, string message, string kind, double life)
    {
        if (id == 0) return;
        Callable.From(() => Game.Instance?.FinishProgress(id, message, kind, life)).CallDeferred();
    }

    /// <summary>后台线程请求主线程创建进度通知。没有游戏实例时返回 0（静默计算）。</summary>
    private static int BeginProgressThreadSafe(string title)
    {
        if (Game.Instance == null) return 0;
        int id = 0;
        using var signal = new ManualResetEventSlim(false);
        Callable.From(() =>
        {
            id = Game.Instance?.BeginProgress(title) ?? 0;
            signal.Set();
        }).CallDeferred();
        signal.Wait(3000);
        return id;
    }

    /// <summary>在当前难度设置下，这个谱面是否需要（重新）计算。</summary>
    public static bool NeedsWork(ChartInfo chart)
    {
        var star = ChartDifficulty.GetPersisted(chart);
        if (star == null) return true;
        if (Settings.ShowSunnyStar && star.SunnyApplicable && !star.HasSunny) return true;
        return false;
    }

    /// <summary>
    /// 打开选歌界面时调用（主线程）：增量补齐整库。
    /// queueIfRunning=true 时（导入完成）若已有任务在跑，会在结束后再扫一次，避免漏掉新谱。
    /// </summary>
    public static void StartWarmup(IReadOnlyList<SongSet> songs, bool notify = true, bool queueIfRunning = false)
    {
        if (songs.Count == 0) return;

        lock (Gate)
        {
            if (_warmupTask is { IsCompleted: false })
            {
                if (queueIfRunning) _warmupDirty = true;
                return;
            }

            var snapshot = songs.ToList();
            _warmupTask = Task.Run(() => RunWarmup(snapshot, notify));
        }
    }

    private static void RunWarmup(List<SongSet> songs, bool notify)
    {
        int computed = 0;
        int failed = 0;
        int progressId = 0;
        try
        {
            var charts = new List<ChartInfo>();
            foreach (var song in songs)
                foreach (var chart in song.Charts)
                    if (NeedsWork(chart)) charts.Add(chart);

            if (charts.Count == 0) return;

            progressId = notify ? BeginProgressThreadSafe(Loc.T("notify.diffWarmupTitle")) : 0;
            UpdateProgress(progressId, 0f, Loc.T("notify.diffFound", charts.Count),
                Loc.T("notify.diffWarmupTitle"));
            MarkChanged();

            var pending = new Dictionary<string, List<StoredChartStar>>(StringComparer.OrdinalIgnoreCase);
            int pendingCount = 0;
            for (int i = 0; i < charts.Count; i++)
            {
                try
                {
                    var star = ChartDifficulty.Recompute(charts[i], NoMods,
                        persistIfVanilla: false, force: true);
                    pendingCount += AddPending(pending, charts[i], star);
                    computed++;
                }
                catch (Exception e)
                {
                    failed++;
                    GD.PushWarning($"难度预计算失败 {charts[i].ChartPath}: {e.Message}");
                }

                if (pendingCount >= 64)
                {
                    FlushPending(pending);
                    pendingCount = 0;
                }

                if ((i & 31) == 31)
                {
                    MarkChanged();
                    UpdateProgress(progressId, (i + 1) / (float)charts.Count, "",
                        Loc.T("notify.diffWarmupTitle"));
                }
                if (ChartDifficulty.BackgroundLowPriority) Thread.Sleep(3);
            }

            FlushPending(pending);
            MarkChanged();
            string message = failed > 0
                ? Loc.T("notify.diffDoneWithErrors", computed, failed)
                : Loc.T("notify.diffDone", computed);
            FinishProgress(progressId, message, failed > 0 ? "error" : "success", 5.0);
        }
        catch (Exception e)
        {
            GD.PushWarning($"难度预计算任务失败：{e.Message}");
            FinishProgress(progressId, Loc.T("notify.diffFailed", e.Message), "error", 6.0);
        }
        finally
        {
            bool rerun;
            lock (Gate)
            {
                _warmupTask = null;
                rerun = _warmupDirty;
                _warmupDirty = false;
            }

            if (rerun)
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        ChartLibrary.InvalidateCache();
                        var fresh = ChartLibrary.Scan();
                        Callable.From(() => StartWarmup(fresh, notify: true)).CallDeferred();
                    }
                    catch (Exception e)
                    {
                        GD.PushWarning($"导入后难度预计算重扫失败：{e.Message}");
                    }
                });
            }
        }
    }

    private static void MarkChanged() => ChartDifficulty.MarkDataChanged();

    /// <summary>歌曲文件夹列表右侧的「重算难度库」。返回 false 表示该文件夹已经在计算。</summary>
    public static bool RecalculateFolder(SongFolder folder, IReadOnlyList<SongSet> songs)
    {
        if (folder == null || !SongFolders.IsSupported(folder.Type)) return false;
        string source = DifficultyDatabase.NormalizeSource(folder.Path);
        string key = "folder:" + source;

        lock (Gate)
        {
            if (FolderTasks.TryGetValue(key, out var running) && running is { IsCompleted: false })
                return false;

            string title = folder.IsDefault ? Loc.T("folders.defaultTitle") : folder.DisplayName;
            int progressId = BeginProgress(Loc.T("notify.diffFolderTitle", title));
            var charts = songs.Where(s => string.Equals(
                    DifficultyDatabase.NormalizeSource(s.SourceFolderPath),
                    source, StringComparison.OrdinalIgnoreCase))
                .SelectMany(s => s.Charts)
                .ToList();

            var task = Task.Run(() => RunFolderRecalc(charts, progressId, title, key));
            FolderTasks[key] = task;
            return true;
        }
    }

    private static void RunFolderRecalc(List<ChartInfo> charts, int progressId, string title, string key)
    {
        int computed = 0, failed = 0;
        try
        {
            if (charts.Count == 0)
            {
                FinishProgress(progressId, Loc.T("notify.diffFolderEmpty", title), "info", 3.0);
                return;
            }

            UpdateProgress(progressId, 0f, Loc.T("notify.diffFound", charts.Count),
                Loc.T("notify.diffFolderTitle", title));
            var pending = new Dictionary<string, List<StoredChartStar>>(StringComparer.OrdinalIgnoreCase);
            int pendingCount = 0;
            for (int i = 0; i < charts.Count; i++)
            {
                try
                {
                    var star = ChartDifficulty.Recompute(charts[i], NoMods,
                        persistIfVanilla: false, force: true);
                    pendingCount += AddPending(pending, charts[i], star);
                    computed++;
                }
                catch (Exception e)
                {
                    failed++;
                    GD.PushWarning($"难度库重算失败 {charts[i].ChartPath}: {e.Message}");
                }

                if (pendingCount >= 64)
                {
                    FlushPending(pending);
                    pendingCount = 0;
                }

                if ((i & 15) == 15)
                {
                    MarkChanged();
                    UpdateProgress(progressId, (i + 1) / (float)charts.Count, "",
                        Loc.T("notify.diffFolderTitle", title));
                }
                if (ChartDifficulty.BackgroundLowPriority) Thread.Sleep(3);
            }

            FlushPending(pending);
            MarkChanged();
            string message = failed > 0
                ? Loc.T("notify.diffDoneWithErrors", computed, failed)
                : Loc.T("notify.diffDone", computed);
            FinishProgress(progressId, message, failed > 0 ? "error" : "success", 5.0);
        }
        catch (Exception e)
        {
            GD.PushWarning($"难度库重算任务失败：{e.Message}");
            FinishProgress(progressId, Loc.T("notify.diffFailed", e.Message), "error", 6.0);
        }
        finally
        {
            lock (Gate) FolderTasks.Remove(key);
        }
    }

    /// <summary>
    /// 选中一首歌后重算当前谱包。会取消上一个“选中重算”任务，避免快速切歌堆积。
    /// 无 Mod 的结果写 SQLite；有 Mod 的结果只进内存缓存，不落库。
    /// </summary>
    public static void RecalculateSelectedSong(SongSet song, GameMods mods, bool force)
    {
        if (song == null || song.Charts.Count == 0) return;

        CancellationToken token;
        lock (Gate)
        {
            _selectedCts?.Cancel();
            _selectedCts?.Dispose();
            _selectedCts = new CancellationTokenSource();
            token = _selectedCts.Token;
        }

        var charts = new List<ChartInfo>(song.Charts);
        var modsSnapshot = mods.Clone();
        bool persist = modsSnapshot.IsVanilla;

        _ = Task.Run(() =>
        {
            int sinceRefresh = 0;
            var pending = new Dictionary<string, List<StoredChartStar>>(StringComparer.OrdinalIgnoreCase);
            int pendingCount = 0;
            foreach (var chart in charts)
            {
                if (token.IsCancellationRequested) break;
                try
                {
                    var star = ChartDifficulty.Recompute(chart, modsSnapshot,
                        persistIfVanilla: false, force);
                    if (persist) pendingCount += AddPending(pending, chart, star);
                }
                catch (Exception e)
                {
                    GD.PushWarning($"选中谱包难度重算失败 {chart.ChartPath}: {e.Message}");
                }

                sinceRefresh++;
                if (sinceRefresh >= 4 || pendingCount >= 32)
                {
                    sinceRefresh = 0;
                    FlushPending(pending);
                    pendingCount = 0;
                    MarkChanged();
                }
                if (ChartDifficulty.BackgroundLowPriority) Thread.Sleep(2);
            }
            FlushPending(pending);
            MarkChanged();
        }, token);
    }

    private static int AddPending(Dictionary<string, List<StoredChartStar>> pending,
        ChartInfo chart, ChartStar star)
    {
        string source = DifficultyDatabase.ResolveSource(chart);
        if (source.Length == 0) return 0;
        if (!pending.TryGetValue(source, out var rows))
            pending[source] = rows = new List<StoredChartStar>();
        rows.Add(ChartDifficulty.MakeStored(chart, star));
        return 1;
    }

    private static void FlushPending(Dictionary<string, List<StoredChartStar>> pending)
    {
        foreach (var pair in pending)
            DifficultyDatabase.PutMany(pair.Key, pair.Value, overwrite: true);
        pending.Clear();
    }

    /// <summary>导入完成后调用（可从任意线程）：重扫曲库并增量补齐新谱面的难度库。</summary>
    public static void ScheduleImportedWarmup()
    {
        _ = Task.Run(() =>
        {
            try
            {
                ChartLibrary.InvalidateCache();
                var songs = ChartLibrary.Scan();
                ChartDifficulty.PreloadAsync(songs).GetAwaiter().GetResult();
                Callable.From(() => StartWarmup(songs, notify: true, queueIfRunning: true)).CallDeferred();
            }
            catch (Exception e)
            {
                GD.PushWarning($"导入后难度预计算调度失败：{e.Message}");
            }
        });
    }
}
