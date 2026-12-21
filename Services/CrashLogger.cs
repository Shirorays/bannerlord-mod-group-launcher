using System;
using System.IO;
using System.Text;

namespace BannerlordGroupLauncher.Services;

/// <summary>
/// 轻量错误 / 崩溃日志：追加写入
/// <c>%AppData%\BannerlordGroupLauncher\logs\app.log</c>。
/// 写日志本身失败时静默忽略，避免在异常路径上二次崩溃。
/// </summary>
public static class CrashLogger
{
    private static readonly string LogDir = Path.Combine(AppPaths.DataDirectory, "logs");
    private static readonly string LogFile = Path.Combine(LogDir, "app.log");
    private static readonly object _gate = new();

    /// <summary>记录一条异常堆栈与所处上下文。</summary>
    public static void Log(Exception ex, string context)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(LogDir);
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}\n{ex}\n\n";
                File.AppendAllText(LogFile, line, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不再抛出。
        }
    }

    /// <summary>记录一条普通文本信息。</summary>
    public static void Log(string message)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(LogDir);
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n";
                File.AppendAllText(LogFile, line, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不再抛出。
        }
    }
}
