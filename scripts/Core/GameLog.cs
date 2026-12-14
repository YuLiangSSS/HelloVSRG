using Godot;

using System;
using System.IO;
using System.Text;

namespace HelloVSRG.Core;

/// <summary>
/// 可选的文件日志。设置打开后（默认关闭），每次运行会在游戏目录的 Log/ 下
/// 新建一个 <c>yyyy-MM-dd_HH-mm-ss.runtime.log</c>（时间.日志类型.log）。
/// 通过 Godot 的 Logger 接口接收引擎的 print / 警告 / 错误输出，
/// 同时记录本进程未处理异常。设置关闭时不注册 Logger，不产生任何文件。
/// </summary>
public static class GameLog
{
    private const string LogType = "runtime";

    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string _currentPath = "";
    private static GodotLogSink? _sink;

    /// <summary>日志目录：游戏目录（AppPaths.DataRoot）下的 Log。</summary>
    public static string LogDirectory => AppPaths.LogRoot;

    /// <summary>当前这次运行正在写的日志文件；未开启时为空串。</summary>
    public static string CurrentPath
    {
        get { lock (Gate) return _currentPath; }
    }

    /// <summary>按设置开关启动 / 停止本次运行的日志。</summary>
    public static void SetEnabled(bool enabled)
    {
        if (enabled) StartSession();
        else StopSession();
    }

    /// <summary>退出时关闭当前会话日志。</summary>
    public static void Shutdown() => StopSession();

    private static void StartSession()
    {
        lock (Gate)
        {
            if (_writer != null) return;

            try
            {
                Directory.CreateDirectory(LogDirectory);

                DateTime now = DateTime.Now;
                string stamp = now.ToString("yyyy-MM-dd_HH-mm-ss");
                string path = Path.Combine(LogDirectory, $"{stamp}.{LogType}.log");
                int suffix = 2;
                while (File.Exists(path))
                    path = Path.Combine(LogDirectory, $"{stamp}.{LogType}.{suffix++}.log");

                var stream = new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.Read);
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                _currentPath = path;

                _sink = new GodotLogSink();
                OS.AddLogger(_sink);
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

                _writer.WriteLine($"===== HelloVSRG session {now:yyyy-MM-dd HH:mm:ss} =====");
                _writer.WriteLine($"OS: {OS.GetName()} {OS.GetVersion()}");
                _writer.WriteLine($"Path: {OS.GetExecutablePath()}");
                _writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] 日志输出已启用");
            }
            catch (Exception e)
            {
                try { _writer?.Dispose(); } catch { }
                _writer = null;
                _currentPath = "";
                try { Console.Error.WriteLine($"[GameLog] 日志启动失败: {e.Message}"); } catch { }
            }
        }
    }

    private static void StopSession()
    {
        lock (Gate)
        {
            if (_writer == null) return;

            try
            {
                _writer.WriteLine($"===== HelloVSRG session end {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
                _writer.Flush();
                _writer.Dispose();
            }
            catch { }

            _writer = null;
            _currentPath = "";

            if (_sink != null)
            {
                OS.RemoveLogger(_sink);
                _sink = null;
            }
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        WriteEntry("FATAL", e.ExceptionObject?.ToString() ?? "Unknown unhandled exception");
    }

    private static void WriteEntry(string level, string message)
    {
        lock (Gate)
        {
            if (_writer == null) return;
            try
            {
                string prefix = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] ";
                string text = (message ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
                foreach (string line in text.Split('\n'))
                    _writer.WriteLine(prefix + line);
            }
            catch
            {
                // 日志自身失败不能影响游戏。
            }
        }
    }

    internal static void OnGodotMessage(string message, bool error) => WriteEntry(error ? "ERROR" : "INFO", message);

    internal static void OnGodotError(string function, string file, int line, string code, string rationale,
        bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
    {
        string level = errorType switch
        {
            1 => "WARN",
            2 => "SCRIPT",
            3 => "SHADER",
            _ => "ERROR",
        };
        string detail = string.IsNullOrEmpty(rationale) ? code : rationale;
        if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(rationale))
            detail = $"{code}: {detail}";
        if (!string.IsNullOrEmpty(file) || !string.IsNullOrEmpty(function))
            detail += $" ({file}:{line} {function})";
        WriteEntry(level, detail);
    }
}

/// <summary>Godot Logger 回调的接收器，转交给 <see cref="GameLog"/> 落盘。</summary>
internal sealed partial class GodotLogSink : Logger
{
    public override void _LogMessage(string message, bool error)
        => GameLog.OnGodotMessage(message, error);

    public override void _LogError(string function, string file, int line, string code, string rationale,
        bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        => GameLog.OnGodotError(function, file, line, code, rationale, editorNotify, errorType, scriptBacktraces);
}
