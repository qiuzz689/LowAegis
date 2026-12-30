using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace LowAegis.Core;

/// <summary>v0.1.32: 一个驱动在一段采集窗口内的 DPC/ISR 统计（时间单位：总耗时/最大值为 ms）。</summary>
public sealed class DpcIsrDriverStat
{
    public string Driver = "";
    public long DpcCount, IsrCount;
    public double DpcTotalMs, DpcMaxMs, IsrTotalMs, IsrMaxMs;
    public double TotalMs => DpcTotalMs + IsrTotalMs;
    public double DpcAvgUs => DpcCount > 0 ? DpcTotalMs * 1000.0 / DpcCount : 0;
    public double IsrAvgUs => IsrCount > 0 ? IsrTotalMs * 1000.0 / IsrCount : 0;
}

/// <summary>一条最慢的单次 DPC/ISR（用于和卡顿时刻对照）。</summary>
public sealed class DpcIsrSlowEvent
{
    public DateTime Time;
    public bool IsIsr;
    public string Driver = "";
    public double DurationMs;
}

/// <summary>采集过程中的实时快照（用于界面进度显示）。</summary>
public sealed class DpcIsrSnapshot
{
    public double ElapsedSeconds;
    public long DpcCount, IsrCount;
    public double DpcTotalMs, IsrTotalMs;
}

/// <summary>DPC/ISR 诊断结果。</summary>
public sealed class DpcIsrResult
{
    public bool Ok;
    public string Error = "";
    public double DurationSeconds;
    public long DpcCount, IsrCount;
    public double DpcTotalMs, IsrTotalMs;
    public long UnattributedEvents;
    public int ModuleCount;
    public int CpuCount;
    public List<DpcIsrDriverStat> Drivers = new();
    public List<DpcIsrSlowEvent> Slowest = new();
    public double TotalMs => DpcTotalMs + IsrTotalMs;
}

/// <summary>
/// LatencyMon 式 DPC/ISR 诊断：用 ETW 内核 PerfInfo 的 DPC/ISR 事件统计每个驱动占用的高 IRQL 时间。
/// 使用 TraceEvent 的实时内核会话（不需要 WPR/xperf）；事件里的 Routine 地址按系统已加载内核模块
/// （NtQuerySystemInformation SystemModuleInformation）归因到驱动（.sys）。
/// 用法：后台线程调用 Capture()，进度通过 IProgress 报告到 UI 线程。
/// </summary>
public static class DpcIsrDiagnostics
{
    private sealed class RoutineAcc
    {
        public long DpcCount, IsrCount;
        public double DpcTotalMs, DpcMaxMs, IsrTotalMs, IsrMaxMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModuleInfo
    {
        public IntPtr Section;
        public IntPtr MappedBase;
        public IntPtr ImageBase;
        public uint ImageSize;
        public uint Flags;
        public ushort LoadOrderIndex;
        public ushort InitOrderIndex;
        public ushort LoadCount;
        public ushort OffsetToFileName;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] FullPathName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModuleListHeader
    {
        public uint NumberOfModules;
        public ModuleInfo First;
    }

    private readonly struct KernelModule
    {
        public readonly ulong Start, End;
        public readonly string Name;
        public KernelModule(ulong start, ulong end, string name) { Start = start; End = end; Name = name; }
    }

    private static readonly (ulong start, ulong end, string name)[] NoModules = Array.Empty<(ulong, ulong, string)>();

    /// <summary>
    /// 采集指定时长的 DPC/ISR 事件并按驱动汇总。不会抛出（失败放在 Result.Error）。
    /// </summary>
    public static DpcIsrResult Capture(TimeSpan duration, IProgress<DpcIsrSnapshot>? progress, CancellationToken ct)
    {
        var result = new DpcIsrResult { CpuCount = Environment.ProcessorCount };
        var routines = new Dictionary<ulong, RoutineAcc>();
        var slow = new List<(DateTime time, bool isr, ulong routine, double ms)>();
        var gate = new object();
        long dpcEvents = 0, isrEvents = 0;
        double dpcMs = 0, isrMs = 0;
        const int SlowCap = 30;

        // 启动时取一次模块表；结束时再取一次，取并集（防止采集期间加载/卸载导致归因不了）。
        var modsStart = LoadKernelModules(out _);
        var sw = Stopwatch.StartNew();
        DateTime captureStart = DateTime.Now;
        TraceEventSession? session = null;
        Thread? thread = null;
        Exception? processEx = null;

        void Record(bool isr, double ms, ulong routine, DateTime time)
        {
            if (ms < 0 || double.IsNaN(ms)) ms = 0;
            lock (gate)
            {
                if (isr) { isrEvents++; isrMs += ms; } else { dpcEvents++; dpcMs += ms; }
                if (!routines.TryGetValue(routine, out var a))
                {
                    a = new RoutineAcc();
                    routines[routine] = a;
                }
                if (isr)
                {
                    a.IsrCount++; a.IsrTotalMs += ms; if (ms > a.IsrMaxMs) a.IsrMaxMs = ms;
                }
                else
                {
                    a.DpcCount++; a.DpcTotalMs += ms; if (ms > a.DpcMaxMs) a.DpcMaxMs = ms;
                }
                // 只保留最慢的 N 条单次事件
                if (slow.Count < SlowCap || ms > slow[^1].ms)
                {
                    slow.Add((time, isr, routine, ms));
                    slow.Sort((x, y) => y.ms.CompareTo(x.ms));
                    if (slow.Count > SlowCap) slow.RemoveAt(SlowCap);
                }
            }
        }

        try
        {
            string sessionName = "LowAegis-DpcIsr-" + Environment.ProcessId;
            session = new TraceEventSession(sessionName, TraceEventSessionOptions.Create);
            var keywords = KernelTraceEventParser.Keywords.DeferedProcedureCalls
                         | KernelTraceEventParser.Keywords.Interrupt;
            if (!session.EnableKernelProvider(keywords))
            {
                result.Error = "无法启用 ETW 内核 DPC/ISR 提供程序（请确认以管理员运行，并关闭其它正在占用内核 ETW 会话的程序，如 LatencyMon / WPR）。";
                return result;
            }

            var k = session.Source.Kernel;
            k.PerfInfoDPC += d => Record(false, d.ElapsedTimeMSec, d.Routine, d.TimeStamp.ToLocalTime());
            k.PerfInfoThreadedDPC += d => Record(false, d.ElapsedTimeMSec, d.Routine, d.TimeStamp.ToLocalTime());
            k.PerfInfoTimerDPC += d => Record(false, d.ElapsedTimeMSec, d.Routine, d.TimeStamp.ToLocalTime());
            k.PerfInfoISR += d => Record(true, d.ElapsedTimeMSec, d.Routine, d.TimeStamp.ToLocalTime());

            thread = new Thread(() =>
            {
                try { session.Source.Process(); }
                catch (Exception ex) { processEx = ex; }
            })
            { IsBackground = true, Name = "LowAegis-DpcIsr" };
            thread.Start();

            double lastReport = -1;
            while (!ct.IsCancellationRequested && sw.Elapsed < duration)
            {
                double remainMs = (duration - sw.Elapsed).TotalMilliseconds;
                if (remainMs <= 0) break;
                int wait = (int)Math.Min(250, Math.Max(1, remainMs));
                if (ct.WaitHandle.WaitOne(wait)) break;
                if (progress != null && sw.Elapsed.TotalSeconds - lastReport >= 0.5)
                {
                    lastReport = sw.Elapsed.TotalSeconds;
                    progress.Report(Snapshot());
                }
            }

            try { session.Stop(); } catch { }
            try { thread.Join(3000); } catch { }

            if (processEx != null)
            {
                result.Error = "ETW 事件处理失败: " + processEx.Message;
                return result;
            }
        }
        catch (Exception ex)
        {
            result.Error = ex is UnauthorizedAccessException
                ? "DPC/ISR 诊断需要管理员权限，或内核 ETW 会话被其它程序占用: " + ex.Message
                : "DPC/ISR 诊断失败: " + ex.Message;
            return result;
        }
        finally
        {
            try { session?.Stop(); } catch { }
            try { thread?.Join(500); } catch { }
            try { session?.Dispose(); } catch { }
        }

        var modsEnd = LoadKernelModules(out _);
        var allMods = MergeModules(modsStart, modsEnd);
        result.Ok = true;
        result.DurationSeconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        result.ModuleCount = allMods.Length;

        var byDriver = new Dictionary<string, DpcIsrDriverStat>(StringComparer.OrdinalIgnoreCase);
        long unknown = 0;
        double totalDpcMs = 0, totalIsrMs = 0;
        long totalDpc = 0, totalIsr = 0;

        foreach (var kv in routines)
        {
            var a = kv.Value;
            string driver = FindModule(allMods, kv.Key) ?? "(未知内核模块)";
            if (driver == "(未知内核模块)") unknown += a.DpcCount + a.IsrCount;
            if (!byDriver.TryGetValue(driver, out var d))
            {
                d = new DpcIsrDriverStat { Driver = driver };
                byDriver[driver] = d;
            }
            d.DpcCount += a.DpcCount; d.DpcTotalMs += a.DpcTotalMs; if (a.DpcMaxMs > d.DpcMaxMs) d.DpcMaxMs = a.DpcMaxMs;
            d.IsrCount += a.IsrCount; d.IsrTotalMs += a.IsrTotalMs; if (a.IsrMaxMs > d.IsrMaxMs) d.IsrMaxMs = a.IsrMaxMs;
            totalDpc += a.DpcCount; totalIsr += a.IsrCount;
            totalDpcMs += a.DpcTotalMs; totalIsrMs += a.IsrTotalMs;
        }

        result.DpcCount = totalDpc;
        result.IsrCount = totalIsr;
        result.DpcTotalMs = totalDpcMs;
        result.IsrTotalMs = totalIsrMs;
        result.UnattributedEvents = unknown;
        result.Drivers = byDriver.Values
            .OrderByDescending(d => d.TotalMs)
            .ThenByDescending(d => d.DpcTotalMs)
            .ThenBy(d => d.Driver, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var (time, isr, routine, ms) in slow)
        {
            result.Slowest.Add(new DpcIsrSlowEvent
            {
                Time = time,
                IsIsr = isr,
                Driver = FindModule(allMods, routine) ?? $"(未知 0x{routine:X})",
                DurationMs = ms,
            });
        }
        return result;

        DpcIsrSnapshot Snapshot()
        {
            lock (gate)
            {
                return new DpcIsrSnapshot
                {
                    ElapsedSeconds = sw.Elapsed.TotalSeconds,
                    DpcCount = dpcEvents,
                    IsrCount = isrEvents,
                    DpcTotalMs = dpcMs,
                    IsrTotalMs = isrMs,
                };
            }
        }
    }

    // ── 内核模块枚举（NtQuerySystemInformation SystemModuleInformation=11） ──
    private static (ulong start, ulong end, string name)[] LoadKernelModules(out int count)
    {
        count = 0;
        try
        {
            uint need = 0;
            N.NtQuerySystemInformation(11, IntPtr.Zero, 0, out need);
            if (need == 0) return NoModules;
            IntPtr buf = Marshal.AllocHGlobal((int)need);
            try
            {
                int st = N.NtQuerySystemInformation(11, buf, need, out need);
                if (st != 0) return NoModules;
                int n = Marshal.ReadInt32(buf);
                int stride = Marshal.SizeOf<ModuleInfo>();
                int firstOff = (int)Marshal.OffsetOf<ModuleListHeader>(nameof(ModuleListHeader.First));
                int nameOff = (int)Marshal.OffsetOf<ModuleInfo>(nameof(ModuleInfo.FullPathName));
                var list = new List<(ulong, ulong, string)>(Math.Max(0, n));
                count = n;
                for (int i = 0; i < n; i++)
                {
                    IntPtr p = IntPtr.Add(buf, firstOff + i * stride);
                    var m = Marshal.PtrToStructure<ModuleInfo>(p);
                    string full = Marshal.PtrToStringAnsi(IntPtr.Add(p, nameOff)) ?? "";
                    string name = full.Length == 0 ? "?" : full[(full.LastIndexOf('\\') + 1)..];
                    ulong start = unchecked((ulong)m.ImageBase.ToInt64());
                    ulong end = start + m.ImageSize;
                    if (end > start) list.Add((start, end, name));
                }
                return list.ToArray();
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return NoModules; }
    }

    private static (ulong start, ulong end, string name)[] MergeModules(
        (ulong start, ulong end, string name)[] a, (ulong start, ulong end, string name)[] b)
    {
        var all = new List<(ulong start, ulong end, string name)>(a.Length + b.Length);
        all.AddRange(a);
        all.AddRange(b);
        return all
            .GroupBy(m => (m.start, m.end, m.name))
            .Select(g => g.First())
            .OrderBy(m => m.start)
            .ToArray();
    }

    /// <summary>在按 start 排序的模块表里二分查找地址所属模块名。</summary>
    private static string? FindModule((ulong start, ulong end, string name)[] mods, ulong addr)
    {
        int lo = 0, hi = mods.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var m = mods[mid];
            if (addr < m.start) hi = mid - 1;
            else if (addr >= m.end) lo = mid + 1;
            else return m.name;
        }
        return null;
    }
}
