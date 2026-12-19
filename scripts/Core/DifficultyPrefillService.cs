using Godot;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HelloVSRG.Core;

/// <summary>
/// 难度预计算/重算的后台调度。
///
/// 断点续传：
/// - 每算完一批（64 张）先提交 SQLite，再把「最后一张已落库的谱面路径」写入同一 SQLite 的 meta 表；
/// - 关闭游戏只会丢失最后一个未提交批次，下一次启动会重新计算该批次；
/// - 下次启动会自动扫描断点并继续，无需重新点选歌曲；
/// - «停止计算» 只取消 CPU 任务，断点保留，下次启动继续。
///
/// Mod 规则：预计算/重算只使用无 Mod 结果写库；选中歌曲的 Mod 结果只在内存里临时显示。
/// </summary>
public static class DifficultyPrefillService
{
    private const int BatchSize = 64;

    private static readonly object Gate = new();
    private static Task? _warmupTask;
    private static CancellationTokenSource? _warmupCts;
    private static bool _warmupDirty;
    private static readonly Dictionary<string, FolderJob> FolderJobs = new(StringComparer.OrdinalIgnoreCase);
    private static CancellationTokenSource? _selectedCts;
    private static long _selectedGeneration;
    private static readonly object SelectedQueueGate = new();
    private static SelectedRecalcRequest? _pendingSelected;
    private static bool _selectedWorkerRunning;

    private static readonly GameMods NoMods = new();

    /// <summary>
    /// 游玩期间完全暂停后台难度计算：这个线程只让出 CPU 还不够，
    /// 它持续分配对象会触发进程级 GC，在主线程表现为 20~50ms 的音符顿挫。
    /// 退出游玩后自动继续。
    /// </summary>
    private static void WaitWhileGamePlaying()
    {
        while (ChartDifficulty.BackgroundLowPriority)
            Thread.Sleep(50);
    }

    private sealed class FolderJob
    {
        public Task Work = null!;
    }

    private sealed class SelectedRecalcRequest
    {
        public long Generation;
        public List<ChartInfo> Charts = null!;
        public GameMods Mods = null!;
        public bool Persist;
        public bool Force;
    }

    private static int BeginProgress(string title)
        => Game.Instance?.BeginProgress(title) ?? 0;

    private static void UpdateProgress(int id, float ratio, string detail, string? message = null)
    {
        if (id != 0) Game.Instance?.UpdateProgress(id, ratio, detail, message);
    }

    private static void FinishProgress(int id, string message, string kind, double life,
        List<HelloVSRG.UI.NotificationChild>? children = null)
    {
        if (id == 0) return;
        if (Game.Instance == null || !GodotObject.IsInstanceValid(Game.Instance)) return;
        Callable.From(() =>
        {
            var game = Game.Instance;
            if (game == null) return;
            game.FinishProgress(id, message, kind, life);
            if (children != null && children.Count > 0) game.AttachNotificationChildren(id, children);
        }).CallDeferred();
    }

    /// <summary>后台线程请求主线程创建可停止的进度通知。没有游戏实例时返回 0（静默计算）。</summary>
    private static int BeginProgressThreadSafe(string title, Action? onCancel)
    {
        if (Game.Instance == null || !GodotObject.IsInstanceValid(Game.Instance)) return 0;
        int id = 0;
        using var signal = new ManualResetEventSlim(false);
        Callable.From(() =>
        {
            var game = Game.Instance;
            if (game != null && GodotObject.IsInstanceValid(game))
                id = game.BeginProgress(title, "info", onCancel);
            signal.Set();
        }).CallDeferred();
        signal.Wait(3000);
        return id;
    }

    /// <summary>当前难度设置下，这个谱面是否需要（重新）计算。</summary>
    public static bool NeedsWork(ChartInfo chart)
    {
        var star = ChartDifficulty.GetPersisted(chart);
        if (star == null) return true;
        if (Settings.RequiresSunnyStar && chart.KeyCount <= SunnyStarRating.MaxKeys
            && star.SunnyApplicable && !star.HasSunny)
            return true;
        return false;
    }

    /// <summary>
    /// 打开选歌界面/启动游戏时调用（主线程）：增量补齐整库。
    /// 若已有任务在跑，queueIfRunning=true 时会在结束后再扫一次，避免漏掉新谱。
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

            // 文件夹全量重算正在进行：等它结束再扫整库，避免两个全量任务抢同一个库。
            if (HasRunningFolderLocked())
            {
                _warmupDirty = true;
                return;
            }

            var snapshot = songs.ToList();
            var cts = new CancellationTokenSource();
            _warmupCts = cts;
            _warmupTask = Task.Run(() => RunCalculation(
                snapshot,
                forceAll: false,
                notify: notify,
                progressTitle: Loc.T("notify.diffWarmupTitle"),
                checkpointPrefix: "warmup",
                cts: cts,
                emptyMessage: null,
                onFinished: null));
        }
    }

    /// <summary>取消当前整库预计算；断点已持续落盘，之后启动会继续。</summary>
    public static bool CancelWarmup()
    {
        lock (Gate)
        {
            if (_warmupCts == null) return false;
            _warmupCts.Cancel();
            return true;
        }
    }

    /// <summary>歌曲文件夹列表右侧的「重算难度库」。返回 false 表示该文件夹已经在计算或整库正在计算。</summary>
    public static bool RecalculateFolder(SongFolder folder, IReadOnlyList<SongSet> songs)
    {
        if (folder == null || !SongFolders.IsSupported(folder.Type)) return false;
        string source = DifficultyDatabase.NormalizeSource(folder.Path);
        string key = "folder:" + source;

        lock (Gate)
        {
            if (_warmupTask is { IsCompleted: false }) return false;
            if (FolderJobs.TryGetValue(key, out var running) && running.Work is { IsCompleted: false })
                return false;
        }

        var filtered = songs.Where(s => string.Equals(
                DifficultyDatabase.NormalizeSource(s.SourceFolderPath),
                source, StringComparison.OrdinalIgnoreCase))
            .ToList();
        int chartCount = filtered.Sum(s => s.Charts.Count);
        if (chartCount == 0)
        {
            ClearCheckpoint(source, "folder");
            Game.Instance?.Notify(Loc.T("notify.diffFolderEmpty",
                folder.IsDefault ? Loc.T("folders.defaultTitle") : folder.DisplayName), "info", 3.0);
            return true;
        }

        var cts = new CancellationTokenSource();
        var job = new FolderJob();
        string title = folder.IsDefault ? Loc.T("folders.defaultTitle") : folder.DisplayName;

        lock (Gate)
        {
            // 双重检查，避免两个点击同时通过上面的检查。
            if (_warmupTask is { IsCompleted: false } ||
                (FolderJobs.TryGetValue(key, out var again) && again.Work is { IsCompleted: false }))
                return false;

            job.Work = Task.Run(() => RunCalculation(
                filtered,
                forceAll: true,
                notify: true,
                progressTitle: Loc.T("notify.diffFolderTitle", title),
                checkpointPrefix: "folder",
                cts: cts,
                emptyMessage: Loc.T("notify.diffFolderEmpty", title),
                onFinished: () => OnFolderJobFinished(key)));
            FolderJobs[key] = job;
        }
        return true;
    }

    private static void OnFolderJobFinished(string key)
    {
        lock (Gate) FolderJobs.Remove(key);
        TryStartQueuedWarmup();
    }

    private static void TryStartQueuedWarmup()
    {
        bool start;
        lock (Gate)
        {
            start = _warmupDirty
                    && _warmupTask is not { IsCompleted: false }
                    && !HasRunningFolderLocked();
            if (start) _warmupDirty = false;
        }
        if (start) ScheduleLibraryWarmup(resumeFolders: false, queueIfRunning: false);
    }

    /// <summary>
    /// 选中一首歌后重算当前谱包。只更新这个谱包，其它歌曲继续显示难度库里的已有缓存。
    /// 计算由独立后台线程执行，主线程切歌立即返回；连续切歌只保留最后一次请求。
    /// </summary>
    public static void RecalculateSelectedSong(SongSet song, GameMods mods, bool force)
    {
        if (song == null || song.Charts.Count == 0) return;

        List<ChartInfo> charts = force
            ? new List<ChartInfo>(song.Charts)
            : song.Charts.Where(chart => !ChartDifficulty.HasCompleteCurrent(chart, mods)).ToList();
        var modsSnapshot = mods.Clone();
        var request = new SelectedRecalcRequest
        {
            Generation = Interlocked.Increment(ref _selectedGeneration),
            Charts = charts,
            Mods = modsSnapshot,
            Persist = modsSnapshot.IsVanilla && ChartDifficulty.IsBaselineOdActive,
            Force = force,
        };

        if (charts.Count == 0)
        {
            lock (SelectedQueueGate)
            {
                _pendingSelected = null;
                lock (Gate) _selectedCts?.Cancel();
            }
            return;
        }

        bool startWorker = false;
        lock (SelectedQueueGate)
        {
            _pendingSelected = request;
            lock (Gate)
            {
                // 取消上一轮：它最多算完当前一张谱就退出，不会让新选中的歌排队等整包算完。
                _selectedCts?.Cancel();
            }
            if (!_selectedWorkerRunning)
            {
                _selectedWorkerRunning = true;
                startWorker = true;
            }
        }

        if (!startWorker) return;

        _ = Task.Factory.StartNew(SelectedWorkerLoop,
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void SelectedWorkerLoop()
    {
        try
        {
            Thread.CurrentThread.IsBackground = true;
            Thread.CurrentThread.Name = "HelloVSRG-SelectedDifficulty";
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        }
        catch { /* 某些平台不支持 */ }

        while (true)
        {
            SelectedRecalcRequest? request;
            lock (SelectedQueueGate)
            {
                request = _pendingSelected;
                _pendingSelected = null;
                if (request == null)
                {
                    _selectedWorkerRunning = false;
                    return;
                }
            }

            var cts = new CancellationTokenSource();
            lock (Gate)
            {
                _selectedCts?.Dispose();
                _selectedCts = cts;
            }

            RunSelectedChartRecalc(request, cts.Token);

            lock (Gate)
            {
                if (ReferenceEquals(_selectedCts, cts))
                {
                    _selectedCts.Dispose();
                    _selectedCts = null;
                }
            }
        }
    }

    private static void RunSelectedChartRecalc(SelectedRecalcRequest request, CancellationToken token)
    {
        var pending = new Dictionary<string, List<StoredChartStar>>(StringComparer.OrdinalIgnoreCase);
        int parallel = Math.Clamp(System.Environment.ProcessorCount - 2, 1, 4);

        try
        {
            Parallel.ForEach(request.Charts,
                new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = token },
                chart =>
                {
                    if (request.Generation != Volatile.Read(ref _selectedGeneration) || token.IsCancellationRequested)
                        throw new OperationCanceledException(token);

                    WaitWhileGamePlaying();

                    try
                    {
                        var star = ChartDifficulty.Recompute(chart, request.Mods,
                            persistIfVanilla: false, request.Force);
                        if (request.Persist)
                        {
                            lock (pending)
                                AddPending(pending, chart, star);
                        }

                        // 每算完一张就递增一次数据版本：UI 下一帧就能只刷新这张谱面。
                        ChartDifficulty.MarkDataChanged();
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        GD.PushWarning($"选中谱包难度重算失败 {chart.ChartPath}: {e.Message}");
                    }

                    if (ChartDifficulty.BackgroundLowPriority) Thread.Sleep(2);
                });
        }
        catch (OperationCanceledException)
        {
            // 用户已经切到别的谱包：保留已算完的结果，直接退出。
        }
        finally
        {
            FlushPending(pending);
            ChartDifficulty.MarkDataChanged();
        }
    }

    /// <summary>
    /// 导入完成后调用（可从任意线程）：增量补齐新谱面的难度库。
    /// 调用方需先 SongLibraryCache.Invalidate()，让选歌快照重新扫描。
    /// </summary>
    public static void ScheduleImportedWarmup() => ScheduleLibraryWarmup(resumeFolders: false, queueIfRunning: true);

    /// <summary>难度算法相关设置变化后重查曲库；若任务正在运行，完成后再按新签名检查。</summary>
    public static void ScheduleSettingsWarmup() => ScheduleLibraryWarmup(resumeFolders: false, queueIfRunning: true);

    /// <summary>
    /// 启动时调用：先等 lazer 曲库预热完，再自动从各 SQLite 的断点续算。
    /// </summary>
    public static void ScheduleStartupResume() => ScheduleLibraryWarmup(resumeFolders: true, queueIfRunning: false);

    private static void ScheduleLibraryWarmup(bool resumeFolders, bool queueIfRunning)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                // 曲库由 SongLibraryCache 统一预热；这里只等它给出快照，不重复扫盘。
                var songs = await SongLibraryCache.GetAsync();

                if (Game.Instance == null || !GodotObject.IsInstanceValid(Game.Instance)) return;
                Callable.From(() =>
                {
                    if (resumeFolders) ResumeInterruptedFolderJobs(songs);
                    StartWarmup(songs, notify: true, queueIfRunning);
                }).CallDeferred();
            }
            catch (Exception e)
            {
                GD.PushWarning($"启动难度断点恢复调度失败：{e.Message}");
            }
        });
    }

    /// <summary>上次在「重算难度库」过程中关闭/停止的文件夹，启动时自动重新接上。</summary>
    private static void ResumeInterruptedFolderJobs(IReadOnlyList<SongSet> songs)
    {
        foreach (var folder in SongFolders.Entries)
        {
            if (!SongFolders.IsSupported(folder.Type)) continue;
            string source = DifficultyDatabase.NormalizeSource(folder.Path);
            var cp = ReadCheckpoint(source, "folder");
            if (cp == null || !cp.Running ||
                !string.Equals(cp.Signature, ChartDifficulty.SettingsSignature, StringComparison.Ordinal))
                continue;
            RecalculateFolder(folder, songs);
        }
    }

    /// <summary>核心计算循环。所有结果只写无 Mod；每批成功写库后才推进断点。</summary>
    private static void RunCalculation(
        List<SongSet> songs,
        bool forceAll,
        bool notify,
        string progressTitle,
        string checkpointPrefix,
        CancellationTokenSource cts,
        string? emptyMessage,
        Action? onFinished)
    {
        int progressId = 0;
        int computed = 0;
        int failed = 0;
        bool stopped = false;
        var computedCharts = new List<ChartInfo>();
        var token = cts.Token;

        try
        {
            try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; }
            catch { /* 某些平台不支持 */ }

            WaitWhileGamePlaying();

            var groups = GroupBySource(songs);
            var work = new List<(string Source, List<ChartInfo> Charts)>();
            foreach (var (source, all) in groups)
            {
                if (token.IsCancellationRequested) { stopped = true; break; }
                var charts = (forceAll ? all : all.Where(NeedsWork))
                    .OrderBy(c => c.ChartPath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (charts.Count == 0)
                {
                    ClearCheckpoint(source, checkpointPrefix);
                    continue;
                }
                work.Add((source, charts));
            }

            if (work.Count == 0)
            {
                if (!stopped && emptyMessage != null)
                    Game.Instance?.Notify(emptyMessage, "info", 3.0);
                return;
            }

            int total = work.Sum(w => w.Charts.Count);
            progressId = notify
                ? BeginProgressThreadSafe(progressTitle, () => cts.Cancel())
                : 0;
            UpdateProgress(progressId, 0f, Loc.T("notify.diffProgress", 0, total), progressTitle);
            ChartDifficulty.MarkDataChanged();

            // 先标记所有待处理来源为 running，保证在任何位置关掉游戏都知道这里还没完。
            foreach (var (source, charts) in work)
            {
                var cp = ReadCheckpoint(source, checkpointPrefix);
                bool resume = cp != null
                              && cp.Running
                              && string.Equals(cp.Signature, ChartDifficulty.SettingsSignature, StringComparison.Ordinal)
                              && !string.IsNullOrEmpty(cp.Cursor);
                string cursor = resume ? cp!.Cursor : "";
                SetCheckpoint(source, checkpointPrefix, running: true, cursor: cursor,
                    totalAll: forceAll ? charts.Count : 0);
            }

            int processed = 0;
            foreach (var (source, charts) in work)
            {
                if (token.IsCancellationRequested) { stopped = true; break; }

                int start = StartIndexForResume(source, checkpointPrefix, charts, forceAll);
                if (start >= charts.Count)
                {
                    ClearCheckpoint(source, checkpointPrefix);
                    continue;
                }

                var pending = new List<StoredChartStar>(BatchSize);
                for (int i = start; i < charts.Count; i++)
                {
                    if (token.IsCancellationRequested) { stopped = true; break; }

                    WaitWhileGamePlaying();

                    try
                    {
                        var star = ChartDifficulty.ComputeForDatabase(charts[i]);
                        pending.Add(ChartDifficulty.MakeStored(charts[i], star));
                        computed++;
                        if (computedCharts.Count < 100) computedCharts.Add(charts[i]);
                    }
                    catch (Exception e)
                    {
                        failed++;
                        GD.PushWarning($"难度预计算失败 {charts[i].ChartPath}: {e.Message}");
                    }

                    processed++;
                    if (pending.Count >= BatchSize)
                    {
                        FlushBatch(source, checkpointPrefix, pending, forceAll ? charts.Count : 0);
                        MarkAndUpdate(progressId, (float)processed / total, progressTitle, processed, total);
                    }
                    if (ChartDifficulty.BackgroundLowPriority) Thread.Sleep(3);
                }

                FlushBatch(source, checkpointPrefix, pending, forceAll ? charts.Count : 0);
                if (stopped) break;
                ClearCheckpoint(source, checkpointPrefix);
                MarkAndUpdate(progressId, (float)processed / total, progressTitle, processed, total);
            }

            ChartDifficulty.MarkDataChanged();
            if (stopped)
            {
                FinishProgress(progressId, Loc.T("notify.diffStopped"), "info", 5.0);
            }
            else
            {
                string message = failed > 0
                    ? Loc.T("notify.diffDoneWithErrors", computed, failed)
                    : Loc.T("notify.diffDone", computed);
                FinishProgress(progressId, message, failed > 0 ? "error" : "success", 5.0,
                    BuildComputedChildren(computedCharts, songs));
            }
        }
        catch (Exception e)
        {
            bool cancelled = token.IsCancellationRequested;
            GD.PushWarning($"难度计算任务中断：{e.Message}");
            FinishProgress(progressId,
                cancelled ? Loc.T("notify.diffStopped") : Loc.T("notify.diffFailed", e.Message),
                cancelled ? "info" : "error", 6.0);
        }
        finally
        {
            lock (Gate)
            {
                if (ReferenceEquals(_warmupCts, cts)) _warmupCts = null;
            }

            onFinished?.Invoke();
            bool rerun;
            lock (Gate)
            {
                rerun = _warmupDirty && !HasRunningFolderLocked();
                if (rerun) _warmupDirty = false;
            }
            if (rerun) ScheduleLibraryWarmup(resumeFolders: false, queueIfRunning: false);
        }
    }

    private static void MarkAndUpdate(int progressId, float ratio, string title, int processed, int total)
    {
        ChartDifficulty.MarkDataChanged();
        UpdateProgress(progressId, Mathf.Clamp(ratio, 0f, 1f),
            Loc.T("notify.diffProgress", processed, total), title);
    }

    private static List<HelloVSRG.UI.NotificationChild> BuildComputedChildren(
        List<ChartInfo> charts, IReadOnlyList<SongSet> songs)
    {
        var songByChart = new Dictionary<string, SongSet>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
            foreach (var chart in song.Charts)
                songByChart[chart.ChartPath] = song;

        var children = new List<HelloVSRG.UI.NotificationChild>(charts.Count);
        foreach (var chart in charts)
        {
            string folder = songByChart.TryGetValue(chart.ChartPath, out var song) ? song.FolderPath : "";
            children.Add(new HelloVSRG.UI.NotificationChild
            {
                Text = Loc.T("notify.diffChild", chart.DisplayLine, chart.DiffTag),
                ActionLabel = folder.Length > 0 ? Loc.T("notify.jump") : "",
                Action = folder.Length > 0 ? () => Game.Instance?.JumpToSongFolder(folder) : null,
            });
        }
        return children;
    }

    private static void FlushBatch(string source, string prefix, List<StoredChartStar> pending, int totalAll)
    {
        if (pending.Count == 0) return;
        if (!DifficultyDatabase.PutMany(source, pending, overwrite: true))
            throw new IOException($"难度 SQLite 写入失败：{DifficultyDatabase.FileFor(source)}");

        // 数据提交成功后才推进断点；中途崩溃最多重算这一批。
        SetCheckpoint(source, prefix, running: true, cursor: pending[^1].ChartPath, totalAll: totalAll);
        pending.Clear();
    }

    private static List<(string Source, List<ChartInfo> Charts)> GroupBySource(List<SongSet> songs)
    {
        var result = new List<(string, List<ChartInfo>)>();
        var map = new Dictionary<string, List<ChartInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
        {
            foreach (var chart in song.Charts)
            {
                string source = DifficultyDatabase.ResolveSource(chart);
                if (source.Length == 0) continue;
                if (!map.TryGetValue(source, out var charts))
                {
                    map[source] = charts = new List<ChartInfo>();
                    result.Add((source, charts));
                }
                charts.Add(chart);
            }
        }
        return result;
    }

    private static int StartIndexForResume(string source, string prefix, List<ChartInfo> charts, bool forceAll)
    {
        var cp = ReadCheckpoint(source, prefix);
        if (cp == null || !cp.Running || string.IsNullOrWhiteSpace(cp.Cursor)) return 0;
        if (!string.Equals(cp.Signature, ChartDifficulty.SettingsSignature, StringComparison.Ordinal)) return 0;
        if (forceAll && cp.TotalAll > 0 && cp.TotalAll != charts.Count) return 0;

        // warmup 的工作列表只包含“未完成”，游标本身通常已不在列表里；
        // folder 重算的工作列表包含全部谱面，游标指向最后一个已落库项。
        int cursorIndex = charts.FindIndex(c =>
            string.Equals(c.ChartPath, cp.Cursor, StringComparison.OrdinalIgnoreCase));
        if (forceAll)
            return cursorIndex >= 0 ? cursorIndex + 1 : 0;

        if (cursorIndex >= 0) return cursorIndex;
        // 断点之后还有未完成项：从断点后继续；若有更早的新缺失项，从头补齐。
        bool hasEarlier = charts.Any(c => string.CompareOrdinal(c.ChartPath, cp.Cursor) < 0);
        if (hasEarlier) return 0;
        int after = charts.FindIndex(c => string.CompareOrdinal(c.ChartPath, cp.Cursor) > 0);
        return after >= 0 ? after : charts.Count;
    }

    private static CalcCheckpoint? ReadCheckpoint(string source, string prefix)
    {
        string key = prefix == "folder" ? FolderCheckpointKey : WarmupCheckpointKey;
        if (!DifficultyDatabase.TryGetMeta(source, key, out string raw) || string.IsNullOrWhiteSpace(raw))
            return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<CalcCheckpoint>(raw); }
        catch { return null; }
    }

    private sealed class CalcCheckpoint
    {
        public bool Running { get; set; }
        public string Signature { get; set; } = "";
        public string Cursor { get; set; } = "";
        public int TotalAll { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }

    private const string WarmupCheckpointKey = "calc_warmup";
    private const string FolderCheckpointKey = "calc_folder";

    private static void SetCheckpoint(string source, string prefix, bool running, string cursor, int totalAll)
    {
        var cp = new CalcCheckpoint
        {
            Running = running,
            Signature = ChartDifficulty.SettingsSignature,
            Cursor = cursor,
            TotalAll = totalAll,
            UpdatedUtc = DateTime.UtcNow,
        };
        string key = prefix == "folder" ? FolderCheckpointKey : WarmupCheckpointKey;
        DifficultyDatabase.SetMeta(source, key, System.Text.Json.JsonSerializer.Serialize(cp));
    }

    private static void ClearCheckpoint(string source, string prefix)
    {
        SetCheckpoint(source, prefix, running: false, cursor: "", totalAll: 0);
    }

    private static bool HasRunningFolderLocked()
    {
        foreach (var job in FolderJobs.Values)
            if (job.Work is { IsCompleted: false }) return true;
        return false;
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
}
