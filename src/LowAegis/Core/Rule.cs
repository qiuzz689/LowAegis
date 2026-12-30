using System;
using System.Collections.Generic;
using System.Linq;

namespace LowAegis.Core;

/// <summary>
/// 调度规则模型（规格书第2节）。全公开字段，与 settings.json 直接对应；
/// 序列化使用 System.Text.Json 默认大小写策略（公开字段默认参与序列化，字段名即 JSON 名）。
/// </summary>
public sealed class Rule
{
    // ---- Mode 常量（规格书第2节）----
    public const string ModeBalance = "lowaegis.balance";
    public const string ModeBoost = "lowaegis.boost";
    public const string ModeSteady = "lowaegis.steady";
    public const string ModeQuad = "lowaegis.quad";
    public const string ModeAnchor = "lowaegis.anchor";
    public const string ModeCustom = "lowaegis.custom";
    public const string ModeCs2Single = "lowaegis.cs2.single";
    public const string ModeCs2Dual = "lowaegis.cs2.dual";
    public const string ModeEndfieldSingle = "lowaegis.endfield.single";
    public const string ModeEndfieldDual = "lowaegis.endfield.dual";

    // ---- 字段（严格按规格书第2节顺序）----
    public string Id = Guid.NewGuid().ToString("N");
    public string Name = "", Image = "", Path = "";
    public bool Enabled;
    public bool Children = true;
    public int Order;
    public int[] Cpus = Array.Empty<int>();        // 运行范围(LP 索引)
    public int First = -1, Second = -1, Third = -1, Fourth = -1;
    // Cpu: 0空闲1低于正常2正常3高于正常4高5实时(仅旧配置兼容, 界面不再提供实时);
    // Gpu: 0空闲1低于正常2正常3高于正常4高5实时(同上); Io: 0极低1低2正常3高(需权限);
    // Memory: 1极低2低3中4低于正常5正常。 -1 = 保持原值(不设置)。
    public int Cpu = 4, Memory = -1, Io = -1, Gpu = -1;
    public bool Pin, PinSecondary, Strong, NoBoost, IdealOnly, AutoSecond;
    /// <summary>v0.1.25: 副核/第三/第四只设 Ideal 软提示（SetThreadIdealProcessorEx，不设 CPU 集/硬亲和）。
    /// PinSecondary=false 时生效；主线程的钉核方式不受影响。</summary>
    public bool IdealSecondary;
    /// <summary>v0.1.32: 效率模式(EcoQoS, PROCESS_POWER_THROTTLING_EXECUTION_SPEED)。后台成员默认启用；游戏规则默认关闭。
    /// false = 应用时确保该进程未处于 EcoQoS（会撤销之前由本软件开启的状态）。</summary>
    public bool EcoQoS;
    public string Mode = ModeBalance;
    public int Timing;
    public int DelaySeconds = 10;
    public int VerifySeconds = 10;
    public bool VerifyGame = true, RepairGame = true, ReviewLeads = true;

    /// <summary>
    /// 校验规则与当前拓扑的相容性。规则：
    /// Cpus 必须为拓扑内的 LP 索引且无重复；
    /// First/Second/Third/Fourth（LP 索引，模块 A 语义: 所选物理核的首 LP）必须在 Cpus 内且互不相同；
    /// VerifySeconds∈[5,60]、DelaySeconds∈[1,120]、Cpu∈[-1,5]、Io∈[-1,3]、Memory/Gpu≥-1。
    /// （Cpu/Gpu 的 5=实时 只为兼容旧配置保留，界面只提供到 4=高。）
    /// </summary>
    public (bool ok, string err) Validate(CpuTopology t)
    {
        if (t == null || t.Cpus.Length == 0)
            return (false, "CPU 拓扑为空，无法校验");

        var valid = new HashSet<int>(t.Cpus.Select(c => c.Index));
        var cpus = Cpus ?? Array.Empty<int>();

        foreach (var lp in cpus)
            if (!valid.Contains(lp))
                return (false, $"Cpus 含无效逻辑处理器 {lp}（不在拓扑 LP 集合中）");
        if (cpus.Distinct().Count() != cpus.Length)
            return (false, "Cpus 存在重复逻辑处理器");

        // First/Second/Third/Fourth: LP 索引, 必须在 Cpus 范围内且互不相同
        var anchors = new[] { First, Second, Third, Fourth }.Where(v => v >= 0).ToArray();
        if (anchors.Distinct().Count() != anchors.Length)
            return (false, "First/Second/Third/Fourth 必须互不相同");
        foreach (var v in anchors)
            if (!cpus.Contains(v))
                return (false, $"锚定逻辑处理器 {v} 不在 Cpus 范围内");

        if (VerifySeconds < 5 || VerifySeconds > 60)
            return (false, $"VerifySeconds 必须在 5..60 之间（当前 {VerifySeconds}）");
        if (DelaySeconds < 1 || DelaySeconds > 120)
            return (false, $"DelaySeconds 必须在 1..120 之间（当前 {DelaySeconds}）");
        if (Cpu < -1 || Cpu > 5)
            return (false, $"Cpu 枚举越界（当前 {Cpu}，允许 -1..5）");
        if (Io < -1 || Io > 3)
            return (false, $"Io 枚举越界（当前 {Io}，允许 -1..3）");
        if (Memory < -1)
            return (false, $"Memory 枚举越界（当前 {Memory}）");
        if (Gpu < -1)
            return (false, $"Gpu 枚举越界（当前 {Gpu}）");

        return (true, "");
    }

}
