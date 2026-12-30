// LowAegis 热隔离测试：
//   1) 引导预留 ReservedCpuSets（默认跳过；显式 --include-boot 才会修改 BCD）
//   2) 运行时动态摘核 NtSetSystemInformation(168) 的激活与释放
using System;
using System.Linq;
using LowAegis.Core;

int fails = 0;
void Check(string name, bool cond, string detail = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")}  {name}  {detail}");
    if (!cond) fails++;
}

AppPath.Ensure();
var t = CpuTopology.Capture();
var store = new RuleStore();
var iso = new IsolationService(t, store);
int testLp = t.Cpus[^1].Index;  // 16 LP 机器上为 LP15；其他核心数使用最后一个 LP。
Console.WriteLine($"测试用 LP: {testLp}");

// ---- 轨1: 引导预留（危险，默认不执行）----
Console.WriteLine("== 引导预留 (ReservedCpuSets) ==");
bool includeBoot = args.Any(a => string.Equals(a, "--include-boot", StringComparison.OrdinalIgnoreCase));
if (!includeBoot)
{
    Console.WriteLine("  SKIP  引导预留测试会修改 BCD；如确需测试请以管理员身份加 --include-boot");
}
else
{
    Console.WriteLine("  注意：将写入引导预留并在本测试结束时清除");
    var (wok, wmsg) = iso.WriteBootReservation(new[] { testLp });
    Check("写入引导预留", wok, wmsg);
    var read = iso.ReadBootReservation();
    Check($"回读=LP{testLp}", read != null && read.Contains(testLp), read == null ? "null" : string.Join(',', read));
    var (cok, cmsg) = iso.ClearBootReservation();
    Check("清除引导预留", cok, cmsg);
    var read2 = iso.ReadBootReservation();
    Check("清除后为空", read2 == null || read2.Length == 0, read2 == null ? "null" : string.Join(',', read2));
}

// ---- 轨2: 运行时动态摘核（可逆）----
Console.WriteLine("== 动态摘核 (NtSetSystemInformation 168) ==");
var (aok, amsg) = iso.ActivateDynamic(new[] { testLp });
Check("激活动态隔离", aok, amsg);
// 验证系统态: 重新采集拓扑, 测试 LP 的 Allocated 应为 true
var t2 = CpuTopology.Capture();
var lp = t2.Cpus.FirstOrDefault(c => c.Index == testLp);
Check($"系统态 LP{testLp} Allocated=true", lp != null && lp.Allocated, lp == null ? "缺失" : $"Allocated={lp.Allocated}");
Check("IsDynamicActive", iso.IsDynamicActive);
var (rok, rmsg) = iso.ReleaseDynamic();
Check("释放动态隔离", rok, rmsg);
var t3 = CpuTopology.Capture();
var lpAfter = t3.Cpus.FirstOrDefault(c => c.Index == testLp);
Check($"释放后 LP{testLp} Allocated=false", lpAfter != null && !lpAfter.Allocated, lpAfter == null ? "缺失" : $"Allocated={lpAfter.Allocated}");
Check("释放后 journal 复位", !iso.IsDynamicActive);

Console.WriteLine($"\n{(fails == 0 ? "ALL PASS" : fails + " FAILURES")}");
return fails == 0 ? 0 : 1;
