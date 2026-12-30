// LowAegis 引擎集成测试: 启动假游戏 → 引擎应用 → 断言 → 停止 → 断言还原
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using LowAegis.Core;

int fails = 0;
void Check(string name, bool cond, string detail = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")}  {name}  {detail}");
    if (!cond) fails++;
}

AppPath.Ensure();
N.EnablePrivilege("SeIncreaseBasePriorityPrivilege");
N.EnablePrivilege("SeDebugPrivilege");
var topo = CpuTopology.Capture();
Console.WriteLine($"拓扑: {topo.Cpus.Length} LP");
if (topo.Cpus.Length < 16)
{
    Console.WriteLine("SKIP  本集成测试使用固定 LP 4..15 规则，需要至少 16 个逻辑处理器");
    return 0;
}

// 启动独立的测试目标进程（主线程 + 15 个工作线程）
string? envTarget = Environment.GetEnvironmentVariable("LOWAEGIS_TEST_TARGET");
string targetPath = new[]
{
    envTarget,
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TestTarget", "bin", "Debug", "net8.0-windows", "LowAegis.TestTarget.exe")),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TestTarget", "bin", "Release", "net8.0-windows", "LowAegis.TestTarget.exe")),
}.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
    ?? throw new FileNotFoundException("找不到 LowAegis.TestTarget.exe；请先构建 tests/TestTarget（或设置 LOWAEGIS_TEST_TARGET）");
string targetImage = Path.GetFileName(targetPath);
Console.WriteLine($"测试目标: {targetPath}");
var game = Process.Start(new ProcessStartInfo
{
    FileName = targetPath,
    UseShellExecute = false,
    CreateNoWindow = true,
    WindowStyle = ProcessWindowStyle.Hidden,
});
if (game == null) { Console.WriteLine("FAIL 无法启动测试目标进程"); return 1; }
try
{
    Thread.Sleep(1500);
    game.Refresh();
    int pid = game.Id;
    Console.WriteLine($"测试目标 PID={pid}");

    // 测试规则: 与特调参数一致的子集
    var rule = new Rule
    {
        Name = "引擎测试",
        Image = targetImage,
        Children = false,  // 只测试目标进程本身，不匹配 conhost 等子进程
        Path = "",
        Enabled = true,
        Cpus = new[] { 4, 5, 10, 11, 12, 13, 14, 15 },
        First = 12, Second = 14, Third = 10, Fourth = 4,
        Cpu = 4, Io = 3, Memory = 1, Gpu = -1, EcoQoS = true,
        Pin = true, PinSecondary = true, Strong = true, NoBoost = true,
        VerifySeconds = 5, DelaySeconds = 1,
        VerifyGame = true, RepairGame = true, ReviewLeads = true,
        Mode = Rule.ModeCs2Single,
    };
    var store = new RuleStore { Watching = true };
    store.Games.Add(rule);

    ulong expectedMask = 0;
    foreach (var lp in rule.Cpus) expectedMask |= 1UL << lp;
    Console.WriteLine($"期望亲和掩码: 0x{expectedMask:X}");

    using var engine = new RuleEngine(topo, store);
    engine.Message += m => Console.WriteLine("  [引擎] " + m);

    // v0.1.32: 记录应用前状态，用于验证 Memory/GPU/EcoQoS 的应用与还原
    uint memBefore = 0, ctrlBefore = 0, stateBefore = 0;
    bool memBeforeRead = false, powerBeforeRead = false;
    {
        IntPtr h0 = N.OpenProcess(0x1000, false, pid);
        if (h0 != IntPtr.Zero)
        {
            memBeforeRead = N.GetProcessInformation(h0, N.ProcessMemoryPriority, out memBefore);
            powerBeforeRead = N.GetProcessPowerThrottling(h0, out ctrlBefore, out stateBefore);
            N.CloseHandle(h0);
        }
    }
    engine.Start();

    // 等待应用
    Thread.Sleep(9000);

    // 断言1: 进程亲和
    const uint QUERY_LIMITED = 0x1000;
    {
        IntPtr h = N.OpenProcess(QUERY_LIMITED, false, pid);
        if (h != IntPtr.Zero)
        {
            if (N.GetProcessAffinityMask(h, out var affP, out var sysP))
                Check("进程亲和已应用", affP.ToUInt64() == expectedMask, $"实际 0x{affP.ToUInt64():X} 期望 0x{expectedMask:X}");
            else
                Check("进程亲和读取", false, "GetProcessAffinityMask 失败");

            uint cls = N.GetPriorityClass(h);
            Check("优先级类=HIGH(0x80)", cls == 0x80, $"实际 0x{cls:X}");

            if (N.NtQueryInformationProcess(h, N.ProcessIoPriority, out uint io))
                Check("Io 优先级=3(High)", io == 3, $"实际 {io}");
            else
                Check("Io 优先级读取", false);
            if (N.GetProcessInformation(h, N.ProcessMemoryPriority, out uint memNow))
                Check("内存优先级=1(极低)", memNow == 1, $"实际 {memNow}");
            else
                Check("内存优先级读取", false);
            if (N.GetProcessPowerThrottling(h, out uint ctrlNow, out uint stateNow))
                Check("效率模式(EcoQoS)开启",
                    (ctrlNow & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0
                    && (stateNow & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0,
                    $"Control=0x{ctrlNow:X} State=0x{stateNow:X}");
            else
                Check("效率模式读取", false);
            N.CloseHandle(h);
        }
        else
            Check("进程打开", false);
    }

    // 断言2: 主线程(启动最早)被钉
    var roles = ThreadRoles.Classify(game, rule.Cpus);
    if (roles.Length >= 1)
    {
        int mainTid = roles[0];
        Console.WriteLine($"  主线程 TID={mainTid}");
        IntPtr ht = N.OpenThread(0x40 | 0x20, false, (uint)mainTid);
        if (ht != IntPtr.Zero)
        {
            if (N.GetThreadIdealProcessorEx(ht, out var pn))
                Check("主线程 Ideal=LP12", pn.Number == 12, $"实际 {pn.Number}");
            else
                Check("主线程 Ideal 读取", false);
            if (N.GetThreadGroupAffinity(ht, out var ga))
                Check("主线程硬亲和=0x1000", ga.Mask.ToUInt64() == 0x1000, $"实际 0x{ga.Mask.ToUInt64():X}");
            else
                Check("主线程硬亲和读取", false);
            N.CloseHandle(ht);
        }
        else
            Check("主线程打开", false);
    }
    else
        Check("线程分类", false, "未识别主线程");

    // 引擎上下文中预检: 停止前手动尝试恢复硬亲和
    {
        IntPtr ht2 = N.OpenThread(0x20 | 0x400 | 0x40, false, (uint)roles[0]);
        if (ht2 != IntPtr.Zero)
        {
            var r = N.SetThreadAffinityMask(ht2, (UIntPtr)0xFC30);
            int e2 = Marshal.GetLastWin32Error();
            Console.WriteLine($"  预检恢复: 返回=0x{r:X} err={e2}");
            N.CloseHandle(ht2);
        }
    }

    // 停止引擎 → 还原
    engine.Stop();
    Thread.Sleep(3000);

        {
            IntPtr h2 = N.OpenProcess(QUERY_LIMITED, false, pid);
            if (h2 != IntPtr.Zero)
            {
                if (N.GetProcessAffinityMask(h2, out var aff2, out var sys2))
                    Check("停止后进程亲和已还原", aff2.ToUInt64() == sys2.ToUInt64(), $"实际 0x{aff2.ToUInt64():X} 系统 0x{sys2.ToUInt64():X}");
                else
                    Check("停止后亲和读取", false);
                if (memBeforeRead && N.GetProcessInformation(h2, N.ProcessMemoryPriority, out uint memAfter))
                    Check("停止后内存优先级已还原", memAfter == memBefore, $"实际 {memAfter} 原 {memBefore}");
                if (powerBeforeRead && N.GetProcessPowerThrottling(h2, out uint ctrlAfter, out uint stateAfter))
                {
                    bool wasOn = (ctrlBefore & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0
                              && (stateBefore & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0;
                    bool nowOn = (ctrlAfter & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0
                              && (stateAfter & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0;
                    Check("停止后效率模式已还原", nowOn == wasOn, $"现在 {(nowOn ? "开" : "关")} 原 {(wasOn ? "开" : "关")}");
                }
                N.CloseHandle(h2);
            }
    }
}
finally
{
    try { game.Kill(); } catch { }
}

Console.WriteLine($"\n{(fails == 0 ? "ALL PASS" : fails + " FAILURES")}");
return fails == 0 ? 0 : 1;
