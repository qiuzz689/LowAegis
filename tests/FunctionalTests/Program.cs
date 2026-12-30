// 功能单元测试: 抽帧解析数学 + 核心区间语法 + 规则校验
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using LowAegis.App.Pages;
using LowAegis.Core;

int fails = 0;
void Check(string name, bool cond, string detail = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")}  {name}  {detail}");
    if (!cond) fails++;
}

// ---- 1) 抽帧解析: 500 帧 = 450×16.0 + 47×20.0 + 3×50.0 ----
{
    string csv = Path.GetTempFileName();
    var rows = new System.Text.StringBuilder();
    rows.AppendLine("Application,ProcessID,SwapChainAddress,msBetweenPresents,msUntilDisplayed");
    var vals = new System.Collections.Generic.List<double>();
    for (int i = 0; i < 450; i++) { rows.AppendLine($"a,1,0,16.0,8.0"); vals.Add(16.0); }
    for (int i = 0; i < 47; i++) { rows.AppendLine($"a,1,0,20.0,10.0"); vals.Add(20.0); }
    for (int i = 0; i < 3; i++) { rows.AppendLine($"a,1,0,50.0,25.0"); vals.Add(50.0); }
    File.WriteAllText(csv, rows.ToString());
    try
    {
        var s = FrameCapture.Parse(csv);
        double expAvg = (450 * 16.0 + 47 * 20.0 + 3 * 50.0) / 500.0;
        Check("帧数=500", s.Frames == 500, $"got {s.Frames}");
        Check("平均帧时间精确", Math.Abs(s.Avg - expAvg) < 0.01, $"got {s.Avg:F4} expect {expAvg:F4}");
        Check("卡顿=3 (>2×avg)", s.Stutters == 3, $"got {s.Stutters} 2×avg={(2 * expAvg):F2}");
        Check("1%Low 在 [38,50] (最差5帧均值=38)", s.P1Low >= 38 - 0.01 && s.P1Low <= 50 + 0.01, $"got {s.P1Low:F2}");
        Check("0.1%Low = 50 (最差1帧)", Math.Abs(s.P01Low - 50.0) < 0.01, $"got {s.P01Low:F2}");
    }
    catch (Exception ex)
    {
        Check("解析数学", false, ex.Message);
    }
    File.Delete(csv);
}

// ---- 2) 帧数门槛 ----
{
    string csv = Path.GetTempFileName();
    File.WriteAllText(csv, "Application,msBetweenPresents\n" + string.Join("\n", Enumerable.Range(0, 10).Select(_ => "a,16.6")));
    try
    {
        FrameCapture.Parse(csv);
        Check("少于300帧应拒绝", false, "未抛异常");
    }
    catch (InvalidOperationException ex)
    {
        Check("少于300帧应拒绝", ex.Message.Contains("300"), ex.Message);
    }
    File.Delete(csv);
}

// ---- 3) 区间语法 ----
{
    var lps = LpSyntax.Parse("2,3,4-7, 10");
    Check("区间解析", lps.Length == 7 && lps.Contains(2) && lps.Contains(7) && lps.Contains(10), string.Join(',', lps));
    var fmt = LpSyntax.Format(new[] { 2, 3, 4, 5, 6, 7, 10, 12 });
    Check("区间格式化", fmt == "2-7,10,12", fmt);
    var rt = LpSyntax.Parse(LpSyntax.Format(new[] { 0, 1, 2, 3, 4, 5, 8, 9, 14, 15 }));
    Check("往返一致", rt.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 8, 9, 14, 15 }), string.Join(',', rt));
}

// ---- 4) 规则校验边界 ----
{
    var t = CpuTopology.Capture();
    var ok1 = new Rule { Cpus = new[] { 2, 3, 4, 5 }, First = 2, Second = 4 };
    var (v1, e1) = ok1.Validate(t);
    Check("有效规则通过", v1, e1);
    var bad = new Rule { Cpus = new[] { 200 } };
    var (v2, e2) = bad.Validate(t);
    Check("超范围 LP 拒绝", !v2, e2);
    var noAnchor = new Rule { Cpus = new[] { 2, 3 }, First = 2, Second = 2 };
    var (v3, e3) = noAnchor.Validate(t);
    Check("重复锚定拒绝", !v3, e3);
}

// ---- 5) v0.1.32: 四优先级选项与映射（含「保持原值」= -1，CPU/GPU 无实时） ----
{
    Check("CPU 选项=保持原值+5档", PriorityOptions.Cpu.Length == 6 && PriorityOptions.Cpu[0] == "保持原值", string.Join('/', PriorityOptions.Cpu));
    Check("CPU 选项不含实时", !PriorityOptions.Cpu.Any(x => x.Contains("实时")), "");
    Check("GPU 选项=保持原值+空闲..高", string.Join('/', PriorityOptions.Gpu) == "保持原值/空闲/低于正常/正常/高于正常/高", string.Join('/', PriorityOptions.Gpu));
    Check("内存选项=保持原值+极低..正常", string.Join('/', PriorityOptions.Memory) == "保持原值/极低/低/中/低于正常/正常", string.Join('/', PriorityOptions.Memory));
    Check("IO 选项=保持原值+极低..高(需权限)", string.Join('/', PriorityOptions.Io) == "保持原值/极低/低/正常/高（需权限）", string.Join('/', PriorityOptions.Io));
    Check("CPU 映射 -1 保持/0 空闲/4 高", PriorityOptions.IndexToCpu(PriorityOptions.CpuToIndex(-1)) == -1
        && PriorityOptions.IndexToCpu(PriorityOptions.CpuToIndex(0)) == 0
        && PriorityOptions.IndexToCpu(PriorityOptions.CpuToIndex(4)) == 4, "");
    Check("GPU 映射 0 空闲/4 高/-1 保持", PriorityOptions.IndexToGpu(PriorityOptions.GpuToIndex(0)) == 0
        && PriorityOptions.IndexToGpu(PriorityOptions.GpuToIndex(4)) == 4
        && PriorityOptions.IndexToGpu(PriorityOptions.GpuToIndex(-1)) == -1, "");
    Check("内存映射 极低=1/正常=5/-1 保持", PriorityOptions.IndexToMemory(PriorityOptions.MemoryToIndex(1)) == 1
        && PriorityOptions.IndexToMemory(PriorityOptions.MemoryToIndex(5)) == 5
        && PriorityOptions.IndexToMemory(PriorityOptions.MemoryToIndex(-1)) == -1, "");
    Check("IO 映射 极低=0/高=3/-1 保持", PriorityOptions.IndexToIo(PriorityOptions.IoToIndex(0)) == 0
        && PriorityOptions.IndexToIo(PriorityOptions.IoToIndex(3)) == 3
        && PriorityOptions.IndexToIo(PriorityOptions.IoToIndex(-1)) == -1, "");
    var bg = new Rule { Cpu = 0, Gpu = 0, Memory = 1, Io = 0, EcoQoS = true };
    Check("后台默认摘要", PriorityOptions.Summary(bg) == "CPU:空闲 GPU:空闲 内存:极低 IO:极低 效率:开", PriorityOptions.Summary(bg));
    var hi = new Rule();
    PriorityOptions.ApplyHighest(hi);
    Check("新建自定义规则四优先级默认最高", hi.Cpu == 4 && hi.Gpu == 4 && hi.Memory == 5 && hi.Io == 3,
        $"CPU={hi.Cpu} GPU={hi.Gpu} Memory={hi.Memory} IO={hi.Io}");

    // Get/SetProcessInformation 的真实类编号（v0.1.32 修正 Memory 39→0）
    Check("ProcessInformation 类编号", N.ProcessMemoryPriority == 0 && N.ProcessPowerThrottling == 4,
        $"Memory={N.ProcessMemoryPriority} Power={N.ProcessPowerThrottling}");

    // GPU 调度优先级 API：用一次性 sleep 进程实测「读 → 设空闲(0) → 回读 → 还原」
    System.Diagnostics.Process? sleep = null;
    try
    {
        sleep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -Command Start-Sleep 20",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        });
        if (sleep != null)
        {
            System.Threading.Thread.Sleep(600);
            IntPtr h = N.OpenProcess(N.PROCESS_SET_INFORMATION | N.PROCESS_QUERY_INFORMATION | N.PROCESS_QUERY_LIMITED_INFORMATION, false, sleep.Id);
            if (h != IntPtr.Zero)
            {
                int st0 = N.D3DKMTGetProcessSchedulingPriorityClass(h, out uint before);
                Check("GPU 优先级可读取", st0 == 0, $"st=0x{st0:X} val={before}");
                if (st0 == 0)
                {
                    int sst = N.D3DKMTSetProcessSchedulingPriorityClass(h, N.D3DKMT_SCHEDULINGPRIORITYCLASS_IDLE);
                    uint after = 99;
                    int st1 = N.D3DKMTGetProcessSchedulingPriorityClass(h, out after);
                    Check("GPU 优先级设空闲并回读=0", sst == 0 && st1 == 0 && after == 0, $"set=0x{sst:X} read=0x{st1:X} val={after}");
                    int rst = N.D3DKMTSetProcessSchedulingPriorityClass(h, before);
                    N.D3DKMTGetProcessSchedulingPriorityClass(h, out uint back);
                    Check("GPU 优先级已还原", rst == 0 && back == before, $"restore=0x{rst:X} now={back} before={before}");
                }
                N.CloseHandle(h);
            }
        }
    }
    catch (Exception ex) { Check("GPU 优先级 API 测试", false, ex.Message); }
    finally { try { sleep?.Kill(); } catch { } }
}

Console.WriteLine($"\n{(fails == 0 ? "ALL PASS" : fails + " FAILURES")}");
return fails == 0 ? 0 : 1;
