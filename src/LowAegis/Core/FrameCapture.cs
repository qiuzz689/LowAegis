using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace LowAegis.Core;

/// <summary>
/// 抽帧诊断: 集成 PresentMon (Intel GameTechDev) 采集帧时间，
/// 统计平均帧时间 / 1% Low / 0.1% Low / 卡顿次数 (帧时间 &gt; 2×avg)。
/// </summary>
public sealed class FrameCapture
{
    /// <summary> PresentMon 可执行文件路径: %LOCALAPPDATA%\LowAegis\tools\PresentMon-x64.exe。 </summary>
    public string PresentMonExe { get; } = Path.Combine(AppPath.ToolsDir, "PresentMon-x64.exe");

    private const string GitHubLatestUrl = "https://api.github.com/repos/GameTechDev/PresentMon/releases/latest";

    // ==================== 工具准备 ====================

    /// <summary> 检查 PresentMon，缺失时从 GitHub Release 下载 win-x64 zip 并解压出 PresentMon-x64.exe。 </summary>
    public (bool ok, string msg) EnsureTool()
    {
        try
        {
            if (File.Exists(PresentMonExe))
                return (true, "PresentMon 已就绪: " + PresentMonExe);

            L.Info("PresentMon 缺失，开始从 GitHub Release 下载…");
            Directory.CreateDirectory(AppPath.ToolsDir);
            string tempDir = Path.Combine(AppPath.ToolsDir, "dl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                (string url, string name, bool isZip) = FindLatestAsset();
                if (url.Length == 0)
                    return (false, "未在 GitHub 最新 Release 中找到可用资产");

                string dlPath = Path.Combine(tempDir, name);
                Download(url, dlPath);

                if (isZip)
                {
                    ZipFile.ExtractToDirectory(dlPath, tempDir);
                    string? exe = Directory.EnumerateFiles(tempDir, "PresentMon-x64.exe", SearchOption.AllDirectories)
                        .FirstOrDefault();
                    if (exe == null)
                        return (false, "压缩包中未找到 PresentMon-x64.exe");
                    File.Copy(exe, PresentMonExe, overwrite: true);
                }
                else
                {
                    // 独立 exe 资产 (PresentMon-x.y.z-x64.exe)
                    File.Copy(dlPath, PresentMonExe, overwrite: true);
                }
                L.Info("PresentMon 已下载并安装到 " + PresentMonExe);
                return (true, "PresentMon 已就绪");
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
        catch (Exception ex)
        {
            L.Error("准备 PresentMon 失败: " + ex.Message);
            return (false, "准备 PresentMon 失败: " + ex.Message);
        }
    }

    private static (string url, string name, bool isZip) FindLatestAsset()
    {
        using var client = CreateHttpClient(TimeSpan.FromMinutes(2));
        string json = client.GetStringAsync(GitHubLatestUrl).GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(json);
        var assets = doc.RootElement.GetProperty("assets");
        string? zipUrl = null, zipName = null;
        foreach (var a in assets.EnumerateArray())
        {
            string name = a.GetProperty("name").GetString() ?? "";
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            // 优先: 独立 x64 exe 资产 (如 PresentMon-2.6.1-x64.exe)
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                name.Contains("x64", StringComparison.OrdinalIgnoreCase))
                return (url, name, false);
            // 备选: win-x64 zip
            if (zipUrl == null && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                name.Contains("x64", StringComparison.OrdinalIgnoreCase))
            {
                zipUrl = url;
                zipName = name;
            }
        }
        if (zipUrl != null)
            return (zipUrl, zipName!, true);
        return ("", "", false);
    }

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LowAegis/0.1");
        return client;
    }

    private static void Download(string url, string destPath)
    {
        using var client = CreateHttpClient(TimeSpan.FromMinutes(10));
        using var resp = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"下载失败: HTTP {(int)resp.StatusCode}");
        using var src = resp.Content.ReadAsStream();
        using var dst = File.Create(destPath);
        src.CopyTo(dst);
    }

    // ==================== 录制 ====================

    /// <summary> 启动 PresentMon 采集指定进程的帧数据到 CSV (工具缺失时抛中文异常)。 </summary>
    public Process Start(string processName, string csvPath, int seconds = 0)
    {
        var (ok, msg) = EnsureTool();
        if (!ok)
            throw new InvalidOperationException(msg);

        string? dir = Path.GetDirectoryName(csvPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var psi = new ProcessStartInfo
        {
            FileName = PresentMonExe,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--stop_existing_session");
        if (!string.IsNullOrWhiteSpace(processName))
        {
            psi.ArgumentList.Add("--process_name");
            psi.ArgumentList.Add(processName);
        }
        psi.ArgumentList.Add("--output_file");
        psi.ArgumentList.Add(csvPath);
        psi.ArgumentList.Add("--terminate_on_proc_exit");
        if (seconds > 0)
        {
            // PresentMon 仅优雅退出时落盘 CSV; --timed 停止录制, --terminate_after_timed 随后退出进程
            psi.ArgumentList.Add("--timed");
            psi.ArgumentList.Add(seconds.ToString());
            psi.ArgumentList.Add("--terminate_after_timed");
        }

        Process p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 PresentMon 进程");
        L.Info($"PresentMon 已启动: 目标进程 {processName}, 输出 {csvPath} (PID {p.Id})");
        return p;
    }

    /// <summary> 停止 PresentMon (整进程树 Kill)。 </summary>
    public void Stop(Process p)
    {
        try
        {
            if (p == null) return;
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
            L.Info("PresentMon 已停止");
        }
        catch (Exception ex)
        {
            L.Error("停止 PresentMon 失败: " + ex.Message);
        }
    }

    // ==================== 解析统计 ====================

    /// <summary>
    /// 解析 PresentMon CSV 的 msBetweenPresents 列:
    /// Avg=均值, P1Low=最慢 1% 帧时间均值, P01Low=最慢 0.1% 均值,
    /// Stutters=帧时间 &gt; 2×avg 的次数。有效帧数不足 300 抛中文异常。
    /// </summary>
    public static FrameStats Parse(string csvPath)
    {
        if (!File.Exists(csvPath))
            throw new InvalidOperationException($"CSV 文件不存在: {csvPath}");

        int col = -1;
        var values = new List<double>();
        foreach (var line in File.ReadLines(csvPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] cells = line.Split(',');
            if (col < 0)
            {
                col = Array.FindIndex(cells, c =>
                    c.Trim().Trim('"').Equals("msBetweenPresents", StringComparison.OrdinalIgnoreCase));
                continue;
            }
            if (col >= cells.Length) continue;
            string cell = cells[col].Trim().Trim('"');
            if (double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                values.Add(v);
        }

        if (col < 0)
            throw new InvalidOperationException("CSV 中未找到 msBetweenPresents 列");
        if (values.Count < 300)
            throw new InvalidOperationException($"有效帧数不足 300 (当前 {values.Count})，无法进行可靠统计");

        values.Sort();
        double avg = values.Average();
        int n1 = Math.Max(1, (int)Math.Ceiling(values.Count * 0.01));
        int n01 = Math.Max(1, (int)Math.Ceiling(values.Count * 0.001));
        double p1 = values.Skip(values.Count - n1).Average();   // 最慢 1% 帧时间均值
        double p01 = values.Skip(values.Count - n01).Average(); // 最慢 0.1% 帧时间均值
        int stutters = values.Count(v => v > avg * 2.0);

        return new FrameStats(Math.Round(avg, 4), Math.Round(p1, 4), Math.Round(p01, 4), stutters, values.Count);
    }

    /// <summary> 帧统计结果。 </summary>
    public sealed record FrameStats(double Avg, double P1Low, double P01Low, int Stutters, int Frames);
}
