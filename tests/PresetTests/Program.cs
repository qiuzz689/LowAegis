// LowAegis 预设单元测试: 合成单CCD(8C/16T) 与双CCD(16C/32T) 拓扑, 验证特调预设输出
using System;
using System.Linq;
using LowAegis.Core;

int fails = 0;

void Check(string name, bool cond, string detail = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")}  {name}  {detail}");
    if (!cond) fails++;
}

// ---- 合成拓扑 ----
static CpuTopology Synth(bool dual)
{
    var list = new System.Collections.Generic.List<LogicalCpu>();
    int lpCount = dual ? 32 : 16;
    for (int lp = 0; lp < lpCount; lp++)
    {
        int ccd = dual ? (lp / 16) : 0;
        int coreInCcd = (lp % 16) / 2;                       // 每 CCD 8 物理核
        int coreIdx = ccd * 8 + coreInCcd;
        byte sched = (byte)(ccd * 8 + coreInCcd);            // 优选级: 值越大越好 (core7 最佳, core0 最差); CCD1 高于 CCD0 但双CCD路径仅取 CCD0
        list.Add(new LogicalCpu(
            Index: lp, CpuSetId: (uint)(256 + lp), Group: 0,
            CoreIndex: coreIdx, LlcIndex: ccd, NumaIndex: 0,
            EfficiencyClass: 0, Sibling: lp % 2 == 1,
            Parked: false, Allocated: false,
            SchedulingClass: sched, CcdIndex: ccd));
    }
    return new CpuTopology(list.ToArray(), dual ? 16 : 8, dual ? 2 : 1, 1);
}

var single = Synth(false);
var dual = Synth(true);

// ---- 单CCD 顾问 ----
var on1 = CoreAdvisor.ForOnlineGame(single);
Check("单CCD 网游建议 6C/12T", on1.GameLps.Length == 12, $"got {on1.GameLps.Length}");
Check("单CCD 网游排除核0", !on1.GameLps.Contains(0) && !on1.GameLps.Contains(1), $"lps={string.Join(',', on1.GameLps)}");
Check("单CCD 网游取最优6核(4..15)", on1.GameLps.SequenceEqual(new[] { 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }), $"lps={string.Join(',', on1.GameLps)}");
Check("单CCD 网游主核=最优可用核(core7, LP14)", on1.First == 14, $"first={on1.First}");
Check("单CCD 锚定递减且互异", on1.First > on1.Second && on1.Second > on1.Third && on1.First == 14 && on1.Second == 12 && on1.Third == 10, $"f{on1.First} s{on1.Second} t{on1.Third}");

var aaBest = CoreAdvisor.ForAaaGameBest(single);
Check("单CCD 3A轻量建议 16LP", aaBest.GameLps.Length == 16 && aaBest.GameLps.Contains(0) && aaBest.GameLps.Contains(15));
Check("双CCD 3A轻量建议仍 14LP", CoreAdvisor.ForAaaGameBest(dual).GameLps.Length == 14);
var aa1 = CoreAdvisor.ForAaaGame(single);
Check("单CCD 3A建议 7C/14T", aa1.GameLps.Length == 14, $"got {aa1.GameLps.Length}");
Check("单CCD 3A 排除核0", !aa1.GameLps.Contains(0) && !aa1.GameLps.Contains(1));

// ---- 双CCD 顾问 ----
var on2 = CoreAdvisor.ForOnlineGame(dual);
Check("双CCD 网游建议 6C/12T", on2.GameLps.Length == 12, $"got {on2.GameLps.Length}");
Check("双CCD 网游全部在 CCD0", on2.GameLps.All(lp => lp < 16), $"lps={string.Join(',', on2.GameLps)}");
Check("双CCD 网游排除核0", !on2.GameLps.Contains(0) && !on2.GameLps.Contains(1));
Check("双CCD 网游主核=CCD0最优可用核(LP14)", on2.First == 14, $"first={on2.First}");

var aa2 = CoreAdvisor.ForAaaGame(dual);
Check("双CCD 3A建议 7C/14T", aa2.GameLps.Length == 14, $"got {aa2.GameLps.Length}");
Check("双CCD 3A 全部在 CCD0", aa2.GameLps.All(lp => lp < 16));
Check("双CCD 3A 排除核0", !aa2.GameLps.Contains(0) && !aa2.GameLps.Contains(1));

// ---- 特调预设 ----
// CS2 单CCD 轻量：CPU2–15 (14 LP) + 只钉主核；副/三/四锚点保留但不钉；复核 10s
var cs2s = PresetCatalog.Build(single, Rule.ModeCs2Single)!;
Check("cs2.single 14LP = CPU2..15", cs2s.Cpus.Length == 14 && !cs2s.Cpus.Contains(0) && !cs2s.Cpus.Contains(1) && cs2s.Cpus.Contains(15), $"got {string.Join(',', cs2s.Cpus)}");
Check("cs2.single 只主核钉核，副/三/四锚点保留但不钉", cs2s.Pin && !cs2s.PinSecondary && cs2s.Second >= 0 && cs2s.Third >= 0 && cs2s.Fourth >= 0 && cs2s.Second != cs2s.First);
Check("cs2.single 副/三/四只设 Ideal 软提示", cs2s.IdealSecondary && !cs2s.IdealOnly);
Check("cs2.single 锚点都在 Cpus 内", cs2s.First >= 0 && new[] { cs2s.First, cs2s.Second, cs2s.Third, cs2s.Fourth }.All(lp => cs2s.Cpus.Contains(lp)));
Check("cs2.single 开关", cs2s.Strong && cs2s.NoBoost);
Check("cs2.single 优先级/复核", cs2s.Cpu == 4 && cs2s.Io == 3 && cs2s.Gpu == -1 && cs2s.VerifySeconds == 10);
var onLight = CoreAdvisor.ForOnlineGameLight(single);
Check("单CCD 网游轻量建议 14LP 排除核0", onLight.GameLps.Length == 14 && !onLight.GameLps.Contains(0) && !onLight.GameLps.Contains(1) && onLight.GameLps.Contains(15));
Check("双CCD 网游轻量建议仍 12LP", CoreAdvisor.ForOnlineGameLight(dual).GameLps.Length == 12);


var cs2d = PresetCatalog.Build(dual, Rule.ModeCs2Dual)!;
Check("cs2.dual 12LP 且全在CCD0", cs2d.Cpus.Length == 12 && cs2d.Cpus.All(lp => lp < 16), $"got {cs2d.Cpus.Length}");
Check("cs2.dual 主核=CCD0最优可用核(LP14)", cs2d.First == 14, $"first={cs2d.First}");

var efs = PresetCatalog.Build(single, Rule.ModeEndfieldSingle)!;
Check("endfield.single 16LP 全核", efs.Cpus.Length == 16 && efs.Cpus.Contains(0) && efs.Cpus.Contains(15), $"got {efs.Cpus.Length}");
Check("endfield.single 只钉主核 + 副/三/四 Ideal 软提示", efs.Pin && !efs.PinSecondary && efs.IdealSecondary && !efs.IdealOnly && efs.Second >= 0 && efs.Third >= 0 && efs.Fourth >= 0);
Check("endfield.single 复核10s", efs.VerifySeconds == 10);
Check("endfield.single 锚点都在 Cpus 内", efs.First >= 0 && new[] { efs.First, efs.Second, efs.Third, efs.Fourth }.All(lp => efs.Cpus.Contains(lp)));
Check("endfield.single Io=3", efs.Io == 3);

var efd = PresetCatalog.Build(dual, Rule.ModeEndfieldDual)!;
Check("endfield.dual 14LP 全在CCD0", efd.Cpus.Length == 14 && efd.Cpus.All(lp => lp < 16), $"got {efd.Cpus.Length}");


// ---- dual 档在单CCD 上应退化为 single 参数 ----
var cs2d2 = PresetCatalog.Build(single, Rule.ModeCs2Dual)!;
Check("cs2.dual@单CCD 退化为 14LP 轻量单CCD 参数", cs2d2.Cpus.Length == 14 && cs2d2.Cpus.All(lp => lp >= 2) && !cs2d2.PinSecondary);
var efd2 = PresetCatalog.Build(single, Rule.ModeEndfieldDual)!;
Check("endfield.dual@单CCD 退化为 16LP 轻量单CCD 参数", efd2.Cpus.Length == 16 && !efd2.PinSecondary && efd2.IdealSecondary);

// ---- 规则校验 ----
var okRule = cs2s;
var (rok, rerr) = okRule.Validate(single);
Check("特调规则校验通过", rok, rerr);
var bad = new Rule { Cpus = new[] { 0, 1, 99 }, First = 99 };
var (bok, berr) = bad.Validate(single);
Check("无效LP被拒绝", !bok, berr);
var bad2 = new Rule { Cpus = new[] { 2, 3, 4 }, First = 2, Second = 2 };
var (b2, e2) = bad2.Validate(single);
Check("重复锚定被拒绝", !b2, e2);

Console.WriteLine($"\n{(fails == 0 ? "ALL PASS" : fails + " FAILURES")}");
Environment.Exit(fails == 0 ? 0 : 1);
