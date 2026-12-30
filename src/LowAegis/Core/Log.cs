using System.Text;

namespace LowAegis.Core;

/// <summary>
/// 全局日志（静态类 L）。线程安全：
/// 每条日志追加写入 %LOCALAPPDATA%\LowAegis\logs\lowaegis.log（UTF-8 无 BOM），
/// 并通过 <see cref="Message"/> 事件广播（参数为带时间戳与级别的完整行），供 UI 日志页订阅。
/// 文件写入失败时静默降级（仅事件），日志绝不拖垮主流程。
/// </summary>
public static class L
{
    /// <summary>每条日志都会触发；参数为形如 "[2026-01-01 12:00:00.000] [INFO] xxx" 的完整行。</summary>
    public static event Action<string>? Message;

    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>信息日志。</summary>
    public static void Info(string msg) => Write("INFO", msg);

    /// <summary>警告日志。</summary>
    public static void Warn(string msg) => Write("WARN", msg);

    /// <summary>错误日志。</summary>
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {msg}";

        // 1) 写文件（互斥；失败不抛出）
        try
        {
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(AppPath.LogsDir, "lowaegis.log"), line + Environment.NewLine, Utf8NoBom);
            }
        }
        catch
        {
            // 目录/权限异常时降级为仅事件
        }

        // 2) 广播事件（在锁外触发，避免订阅者回调中再写日志造成重入；单个订阅者异常不影响他人）
        try
        {
            Message?.Invoke(line);
        }
        catch
        {
            // 忽略订阅者异常
        }
    }
}
