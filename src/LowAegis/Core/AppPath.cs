namespace LowAegis.Core;

/// <summary>
/// 全局路径常量：程序全部数据位于 %LOCALAPPDATA%\LowAegis 下。
/// 目录类属性懒创建（首次访问时确保目录存在）。
/// </summary>
public static class AppPath
{
    /// <summary>
    /// 程序数据根目录：%LOCALAPPDATA%\LowAegis
    /// （Environment.GetFolderPath(LocalApplicationData)；取不到时回退当前目录）。
    /// </summary>
    public static string Root { get; } = ResolveRoot();

    /// <summary>确保根目录存在（启动时调用；幂等且线程安全）。</summary>
    public static void Ensure() => Directory.CreateDirectory(Root);

    private static readonly Lazy<string> LogsDirLazy = new(() => EnsureDir(Path.Combine(Root, "logs")));
    private static readonly Lazy<string> ToolsDirLazy = new(() => EnsureDir(Path.Combine(Root, "tools")));
    private static readonly Lazy<string> InterruptsDirLazy = new(() => EnsureDir(Path.Combine(Root, "interrupts")));

    /// <summary>日志目录（懒创建）：%LOCALAPPDATA%\LowAegis\logs。</summary>
    public static string LogsDir => LogsDirLazy.Value;

    /// <summary>工具目录（懒创建）：%LOCALAPPDATA%\LowAegis\tools（PresentMon 等外部工具）。</summary>
    public static string ToolsDir => ToolsDirLazy.Value;

    /// <summary>中断分流备份目录（懒创建）：%LOCALAPPDATA%\LowAegis\interrupts。</summary>
    public static string InterruptsDir => InterruptsDirLazy.Value;

    /// <summary>设置文件完整路径：%LOCALAPPDATA%\LowAegis\settings.json（纯路径，不创建目录）。</summary>
    public static string SettingsPath => Path.Combine(Root, "settings.json");

    /// <summary>热隔离 journal 文件完整路径：%LOCALAPPDATA%\LowAegis\isolation.journal。</summary>
    public static string IsolationJournalPath => Path.Combine(Root, "isolation.journal");

    private static string ResolveRoot()
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir)) baseDir = Environment.CurrentDirectory;
        return Path.Combine(baseDir, "LowAegis");
    }

    private static string EnsureDir(string path)
    {
        Directory.CreateDirectory(path); // 幂等且线程安全
        return path;
    }
}
