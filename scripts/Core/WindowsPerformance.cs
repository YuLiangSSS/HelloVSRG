using Godot;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

using Microsoft.Win32;

namespace HelloVSRG.Core;

/// <summary>
/// Windows 游玩性能调度：在系统允许的范围内尽量把 CPU / GPU 调度权交给游戏进程。
///
/// 做四件事：
/// 1. 进程优先级提到 High（Godot 默认只到 Above Normal），主线程再提到 Highest；
/// 2. 主线程注册到 MMCSS 的 Games 任务，降低被桌面合成、后台程序抢占的概率；
/// 3. 关闭 Windows 11 的 EcoQoS 能效节流，并把系统计时器精度临时提到 1ms；
/// 4. 给当前 exe 写入「高性能 GPU」首选项，双显卡笔记本不会误跑核显。
///
/// 这不是 Ring-0 抢占：Windows 不允许普通进程硬性保留 CPU/GPU 时间片，
/// 但高优先级 + 独占全屏 + 降低透明合成开销，能把副屏动图造成的帧时间尖刺压到最小。
/// </summary>
public static class WindowsPerformance
{
    private const int ThreadPriorityHighest = 2;
    private const int ThreadPriorityNormal = 0;
    private const int ProcessPowerThrottlingClass = 4;
    private const uint ProcessPowerThrottlingExecutionSpeed = 0x1;

    private static bool _applied;
    private static bool _threadPriorityRaised;
    private static bool _timerResolutionRaised;
    private static IntPtr _mmcssHandle = IntPtr.Zero;

    /// <summary>启用高性能调度。必须从主线程调用。</summary>
    public static void Apply()
    {
        if (_applied || !OperatingSystem.IsWindows()) return;
        _applied = true;

        bool priority = TryRaiseProcessPriority();
        bool threadPriority = TryRaiseMainThreadPriority();
        bool mmcss = TryEnterMmcss();
        bool throttling = TryDisablePowerThrottling();
        bool timer = TryRaiseTimerResolution();
        bool gpu = TrySetHighPerformanceGpu();

        GD.Print($"[Perf] Windows scheduling: priority={priority}, mainThread={threadPriority}, " +
                 $"mmcss={mmcss}, ecoQosOff={throttling}, timer1ms={timer}, highPerformanceGpu={gpu}");
    }

    /// <summary>恢复进程/线程优先级与计时器精度。退出或关闭性能模式时调用。</summary>
    public static void Shutdown()
    {
        if (!_applied) return;
        _applied = false;

        if (_mmcssHandle != IntPtr.Zero)
        {
            try { AvRevertMmThreadCharacteristics(_mmcssHandle); }
            catch { /* 进程退出阶段忽略 */ }
            _mmcssHandle = IntPtr.Zero;
        }

        if (_timerResolutionRaised)
        {
            try { timeEndPeriod(1); }
            catch { /* 进程退出阶段忽略 */ }
            _timerResolutionRaised = false;
        }

        if (_threadPriorityRaised)
        {
            try { SetThreadPriority(GetCurrentThread(), ThreadPriorityNormal); }
            catch { /* 进程退出阶段忽略 */ }
            _threadPriorityRaised = false;
        }

        try
        {
            using var process = Process.GetCurrentProcess();
            // Godot 自己会把游戏进程设到 Above Normal；关闭性能模式时回到这个基线，
            // 不要反而降到 Normal。
            process.PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch
        {
            // 进程正在退出时可能已经没有修改权限，忽略即可。
        }
    }

    private static bool TryRaiseProcessPriority()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.High;
            return process.PriorityClass == ProcessPriorityClass.High;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] 进程优先级设置失败：{e.Message}");
            return false;
        }
    }

    private static bool TryRaiseMainThreadPriority()
    {
        try
        {
            _threadPriorityRaised = SetThreadPriority(GetCurrentThread(), ThreadPriorityHighest);
            return _threadPriorityRaised;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] 主线程优先级设置失败：{e.Message}");
            return false;
        }
    }

    private static bool TryEnterMmcss()
    {
        try
        {
            uint taskIndex = 0;
            _mmcssHandle = AvSetMmThreadCharacteristicsW("Games", ref taskIndex);
            if (_mmcssHandle == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                // 1552 = ERROR_MMCSS_THREAD_ALREADY_JOINING_A_TASK。
                // Godot 已经替主线程注册过 MMCSS，这时不需要再注册一次。
                if (error == 1552) return true;

                GD.PushWarning($"[Perf] MMCSS 注册失败，错误码：{error}");
                return false;
            }

            // AVRT_PRIORITY_HIGH = 2。比 CRITICAL 温和，避免反过来饿死输入/音频线程。
            // 即使优先级提升被系统拒绝，MMCSS 任务本身仍然有效，不要丢掉 handle。
            if (!AvSetMmThreadPriority(_mmcssHandle, 2))
                GD.PushWarning($"[Perf] MMCSS 优先级设置失败，错误码：{Marshal.GetLastWin32Error()}");

            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] MMCSS 注册失败：{e.Message}");
            return false;
        }
    }

    private static bool TryDisablePowerThrottling()
    {
        try
        {
            var state = new ProcessPowerThrottlingState
            {
                Version = 1,
                ControlMask = ProcessPowerThrottlingExecutionSpeed,
                StateMask = 0, // 清除 EXECUTION_SPEED 节流位 = 关闭 EcoQoS
            };

            return SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottlingClass,
                ref state, (uint)Marshal.SizeOf<ProcessPowerThrottlingState>());
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] 关闭能效节流失败：{e.Message}");
            return false;
        }
    }

    private static bool TryRaiseTimerResolution()
    {
        try
        {
            _timerResolutionRaised = timeBeginPeriod(1) == 0;
            return _timerResolutionRaised;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] 提高计时器精度失败：{e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 在 HKCU 写入 Windows 图形设置里的「高性能」GPU 首选项。
    /// 只对导出的 exe 生效，编辑器里不污染 Godot 自己的配置。
    /// </summary>
    private static bool TrySetHighPerformanceGpu()
    {
        try
        {
            if (!OperatingSystem.IsWindows() || OS.HasFeature("editor")) return false;

            string exePath = OS.GetExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\DirectX\UserGpuPreferences", writable: true);
            if (key == null) return false;

            string current = key.GetValue(exePath) as string ?? "";
            var tokens = current
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(token => !token.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase))
                .ToList();
            tokens.Add("GpuPreference=2"); // 2 = 高性能
            string updated = string.Join(';', tokens) + ";";

            if (!string.Equals(current, updated, StringComparison.Ordinal))
                key.SetValue(exePath, updated, RegistryValueKind.String);

            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[Perf] 高性能 GPU 首选项写入失败：{e.Message}");
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetThreadPriority(IntPtr hThread, int nPriority);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int processInformationClass,
        ref ProcessPowerThrottlingState processInformation, uint processInformationSize);

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);

    [DllImport("avrt.dll", SetLastError = true)]
    private static extern bool AvSetMmThreadPriority(IntPtr avrtHandle, int priority);

    [DllImport("avrt.dll", SetLastError = true)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr avrtHandle);

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern uint timeBeginPeriod(uint uPeriod);

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern uint timeEndPeriod(uint uPeriod);
}
