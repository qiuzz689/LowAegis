using System;
using System.Linq;

namespace LowAegis.Core;

/// <summary>
/// 预设目录（规格书第3节）: 通用 5 档 + 特调 4 档，基于 CoreAdvisor 的建议计算。
/// balance/boost/anchor 用 ForOnlineGame；steady/quad 用 ForAaaGame；特调 cs2 用 ForOnlineGame、endfield 用 ForAaaGame。
/// 核0 由 advisor 统一排除；特调 dual 在单CCD 拓扑上自动按 single 参数生成（仅提示）。
/// </summary>
public static class PresetCatalog
{
    /// <summary>与 <see cref="Modes"/> 一一对应的中文显示名（顺序与 Mode 常量一致）。</summary>
    public static string[] ModeNames { get; } =
    {
        "均衡调度",            // lowaegis.balance
        "性能优先",            // lowaegis.boost
        "单CCD稳帧",           // lowaegis.steady
        "双CCD稳帧",           // lowaegis.quad
        "主核锚定",            // lowaegis.anchor
        "手动",                // lowaegis.custom
        "【特调】CS2·单CCD",    // lowaegis.cs2.single
        "【特调】CS2·双CCD",    // lowaegis.cs2.dual
        "【特调】异环·单CCD",    // lowaegis.endfield.single
        "【特调】异环·双CCD",    // lowaegis.endfield.dual
    };

    /// <summary>与 <see cref="ModeNames"/> 一一对应的 Mode 常量字符串。</summary>
    public static string[] Modes { get; } =
    {
        Rule.ModeBalance, Rule.ModeBoost, Rule.ModeSteady, Rule.ModeQuad, Rule.ModeAnchor,
        Rule.ModeCustom, Rule.ModeCs2Single, Rule.ModeCs2Dual, Rule.ModeEndfieldSingle, Rule.ModeEndfieldDual,
    };

    /// <summary>提示事件（如: 特调 dual 在单CCD 拓扑上退化为 single 参数）。</summary>
    public static event Action<string>? Message;

    /// <summary>按模式构建预设规则；custom 及未知模式返回 null。</summary>
    public static Rule? Build(CpuTopology t, string mode)
    {
        if (t == null || t.Cpus.Length == 0)
            return null;
        switch (mode)
        {
            case Rule.ModeBalance:
                return BuildGeneral(t, Rule.ModeBalance, CoreAdvisor.ForOnlineGame(t));
            case Rule.ModeBoost:
                return BuildGeneral(t, Rule.ModeBoost, CoreAdvisor.ForOnlineGame(t));
            case Rule.ModeSteady:
                return BuildGeneral(t, Rule.ModeSteady, CoreAdvisor.ForAaaGame(t));
            case Rule.ModeQuad:
                return BuildGeneral(t, Rule.ModeQuad, CoreAdvisor.ForAaaGame(t));
            case Rule.ModeAnchor:
                return BuildGeneral(t, Rule.ModeAnchor, CoreAdvisor.ForOnlineGame(t));
            case Rule.ModeCs2Single:
            case Rule.ModeCs2Dual:
                return BuildCs2(t, mode);
            case Rule.ModeEndfieldSingle:
            case Rule.ModeEndfieldDual:
                return BuildEndfield(t, mode);
            default:
                return null; // custom 及未知模式
        }
    }

    /// <summary>通用 5 档（名称/Enabled=false/DelaySeconds=10/Timing=0 已统一）。</summary>
    private static Rule BuildGeneral(CpuTopology t, string mode, CoreAdvisor.CoreAdvice a)
    {
        var r = new Rule
        {
            Name = NameOf(mode),
            Mode = mode,
            Enabled = false,
            Children = false,          // 默认不匹配子进程（只对游戏本体生效，避免干扰 conhost/nvngx 等子进程）
            Timing = 0,
            DelaySeconds = 10,
            VerifySeconds = 5,         // 更勤复核（10→5 秒）
            Cpus = a.GameLps ?? Array.Empty<int>(),
        };
        switch (mode)
        {
            case Rule.ModeBalance:   // 均衡: 最佳核 + AutoSecond, 保留动态提升, 不硬绑
                r.First = a.First;
                r.Second = r.Third = r.Fourth = -1;
                r.AutoSecond = true;
                r.NoBoost = false;
                r.Pin = false;
                r.PinSecondary = false;
                r.Strong = false;
                break;
            case Rule.ModeBoost:     // 性能: 硬绑 + 关动态提升 + 强亲和
                r.First = a.First;
                r.Second = r.Third = r.Fourth = -1;
                r.Pin = true;
                r.PinSecondary = true;
                r.NoBoost = true;
                r.Strong = true;
                break;
            case Rule.ModeSteady:    // 单CCD稳帧: 钉最佳两核
                r.First = a.First;
                r.Second = a.Second;
                r.Third = r.Fourth = -1;
                r.Pin = true;
                r.PinSecondary = true;
                r.Strong = true;
                r.NoBoost = true;
                break;
            case Rule.ModeQuad:      // 双CCD稳帧(亦用于单CCD四核): 钉最佳四核
                r.First = a.First;
                r.Second = a.Second;
                r.Third = a.Third;
                r.Fourth = a.Fourth;
                r.Pin = true;
                r.PinSecondary = true;
                r.Strong = true;
                r.NoBoost = true;
                break;
            case Rule.ModeAnchor:    // 主核锚定
                r.First = a.First;
                r.Second = r.Third = r.Fourth = -1;
                r.AutoSecond = true;
                r.Pin = true;
                r.NoBoost = false;
                break;
        }
        return r;
    }

    /// <summary>
    /// CS2 特调（实测「轻量」）：单 CCD 核心范围 = 除物理核0外的整个 CCD（CPU2–15，14 LP；0/1 留给系统）。
    /// 只钉主核（First = 金核 CPU6），PinSecondary=false —— 副/三/四锚点（8/2/4）照常写入但只作为参考不钉核；
    /// 硬亲和 + NoBoost + HIGH + IO3；复核 10s。双 CCD 保持原参数（12 LP + 4 线程钉核）。
    /// </summary>
    private static Rule BuildCs2(CpuTopology t, string mode)
    {
        var r = BuildSpecial(t, mode, CoreAdvisor.ForOnlineGameLight(t));
        if (t.IsSingleCcd)
        {
            r.PinSecondary = false;   // 副/三/四 保留锚点(Second/Third/Fourth)但不钉
            r.IdealSecondary = true;  // v0.1.25: 副/三/四 只设 Ideal 软提示（不设 CPU 集/硬亲和）
            r.VerifySeconds = 10;
        }
        return r;
    }

    /// <summary>
    /// 异环特调（实测最优·轻量）：单 CCD 用「全 16 LP + 只钉主核（First 金核 CPU6）+ 副/三/四 8/2/4 只设 Ideal 软提示
    /// （PinSecondary=false, IdealSecondary=true）+ 复核 10s」；其余字段同 BuildSpecial。
    /// 双 CCD 保持原参数（ForAaaGame 14 LP + 4 线程钉核）。
    /// </summary>
    private static Rule BuildEndfield(CpuTopology t, string mode)
    {
        var r = BuildSpecial(t, mode, CoreAdvisor.ForAaaGame(t));
        if (t.IsSingleCcd)
        {
            r.Cpus = t.Ccd0Lps();     // 全 16 LP（含 CPU0/1）
            r.PinSecondary = false;   // 副/三/四 不再硬钉
            r.IdealSecondary = true;  // 但保留 Ideal 软提示（锚点 8/2/4）
            r.VerifySeconds = 10;
        }
        return r;
    }

    /// <summary>特调 4 档（极致固定字段）。</summary>
    private static Rule BuildSpecial(CpuTopology t, string mode, CoreAdvisor.CoreAdvice a)
    {
        if ((mode == Rule.ModeCs2Dual || mode == Rule.ModeEndfieldDual) && t.IsSingleCcd)
        {
            // 单CCD 形态: advisor 已按单CCD 给出建议, 参数与 single 档一致; 仍可创建, 仅提示
            Message?.Invoke("当前为单CCD形态，已按单CCD参数生成");
        }
        return new Rule
        {
            Name = NameOf(mode),
            Mode = mode,
            Enabled = false,
            Children = false,          // 默认不匹配子进程
            Timing = 0,
            DelaySeconds = 10,
            VerifySeconds = 5,
            VerifyGame = true,
            RepairGame = true,
            ReviewLeads = true,
            Cpus = a.GameLps ?? Array.Empty<int>(),
            First = a.First,
            Second = a.Second,
            Third = a.Third,
            Fourth = a.Fourth,
            Pin = true,
            PinSecondary = true,
            Strong = true,
            NoBoost = true,
            Cpu = 4,
            Io = 3,
            Memory = -1,
            Gpu = -1,
        };
    }

    private static string NameOf(string mode) => mode switch
    {
        Rule.ModeBalance => "均衡调度",
        Rule.ModeBoost => "性能优先",
        Rule.ModeSteady => "单CCD稳帧",
        Rule.ModeQuad => "双CCD稳帧",
        Rule.ModeAnchor => "主核锚定",
        Rule.ModeCs2Single => "【特调】CS2·单CCD",
        Rule.ModeCs2Dual => "【特调】CS2·双CCD",
        Rule.ModeEndfieldSingle => "【特调】异环·单CCD",
        Rule.ModeEndfieldDual => "【特调】异环·双CCD",
        _ => mode,
    };
}
