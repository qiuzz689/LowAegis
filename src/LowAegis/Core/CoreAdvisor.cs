namespace LowAegis.Core;

/// <summary>
/// 核心建议：网游（CS2）与 3A（异环）分类，输入拓扑返回建议。
/// GameLps/BackgroundLps 为 LP 索引数组（升序）；First..Fourth 为所选前 4 个物理核的
/// 首 LP 索引（物理核按 SchedulingClass 降序取优先【实测值越大越好】，平局 CoreIndex 降序【金核优先】，首 LP = 该核内 Index 较小的 LP），
/// 不足 4 核时剩余填 -1。永远排除物理核 0（LP0/1 留给系统时钟/DPC/中断默认目标）。
/// 注意：所有字段均为 LP 索引（与规则字段 Cpus/First..Fourth 的语义一致）。
/// </summary>
public static class CoreAdvisor
{
    /// <summary>核心建议：GameLps 游戏亲和、BackgroundLps 后台亲和、First..Fourth 主核钉核 LP（不足 4 核填 -1）。</summary>
    public sealed record CoreAdvice(int[] GameLps, int[] BackgroundLps, int First, int Second, int Third, int Fourth);

    /// <summary>
    /// 网游建议：单 CCD 取最优 6 物理核（排除核0，6C/12T）；双 CCD 取 CCD0 内最优 6 核（排除核0）。
    /// BackgroundLps = 其余全部 LP。
    /// </summary>
    public static CoreAdvice ForOnlineGame(CpuTopology t)
    {
        int[] game = t.BestPhysicalCores(6, t.PhysicalCoreLps(0));
        return Build(t, game);
    }

    /// <summary>
    /// 网游建议·轻量（CS2 单 CCD 实测调整）：单 CCD 取 CCD0 除物理核0外的全部 LP（14 LP，CPU0/1 留给系统）；
    /// 锚点仍由 SchedulingClass 排序（主核=金核，仅主核会钉；副/三/四只设锚点不钉）；
    /// 双 CCD 退回 ForOnlineGame（CCD0 内最优 6 核）。旧建议把单 CCD 限到 6 核 12 LP，CS2 实测会卡顿。
    /// </summary>
    public static CoreAdvice ForOnlineGameLight(CpuTopology t)
    {
        var core0 = new HashSet<int>(t.PhysicalCoreLps(0));
        int[] game = t.IsSingleCcd
            ? t.Ccd0Lps().Where(i => !core0.Contains(i)).ToArray()
            : t.BestPhysicalCores(6, t.PhysicalCoreLps(0));
        return Build(t, game);
    }

    /// <summary>
    /// 3A 建议：单 CCD 取除核0外全部（7C/14T）；双 CCD 取 CCD0 除核0（7C/14T）。
    /// BackgroundLps = 其余全部 LP。
    /// </summary>
    public static CoreAdvice ForAaaGame(CpuTopology t)
    {
        var core0 = new HashSet<int>(t.PhysicalCoreLps(0));
        int[] game = t.Ccd0Lps().Where(i => !core0.Contains(i)).ToArray();
        return Build(t, game);
    }

    /// <summary>
    /// 3A 轻量·实测最优（异环 单 CCD）：单 CCD 时给整个 CCD（全 16 LP，含 CPU0/1）；
    /// 双 CCD 仍按 ForAaaGame（CCD0 除核0 的 14 LP）。
    /// </summary>
    public static CoreAdvice ForAaaGameBest(CpuTopology t)
    {
        if (!t.IsSingleCcd) return ForAaaGame(t);
        return Build(t, t.Ccd0Lps());
    }

    private static CoreAdvice Build(CpuTopology t, int[] gameLps)
    {
        var gameSet = new HashSet<int>(gameLps);
        int[] bg = t.Cpus.Select(c => c.Index).Where(i => !gameSet.Contains(i)).OrderBy(i => i).ToArray();

        // 所选核按（最大 SchedulingClass 降序, CoreIndex 降序）→ 金核优先
        int[] orderedCores = t.Cpus
            .Where(c => gameSet.Contains(c.Index))
            .GroupBy(c => c.CoreIndex)
            .Select(g => (Core: g.Key, Best: g.Max(c => c.SchedulingClass)))
            .OrderByDescending(x => x.Best)
            .ThenByDescending(x => x.Core)
            .Select(x => x.Core)
            .ToArray();

        var pins = new int[4];
        for (int i = 0; i < 4; i++)
        {
            if (i < orderedCores.Length)
            {
                int core = orderedCores[i];
                pins[i] = t.Cpus
                    .Where(c => c.CoreIndex == core)
                    .OrderBy(c => c.Index)   // 首 LP = 该物理核内 Index 较小的 LP
                    .First().Index;
            }
            else
            {
                pins[i] = -1;
            }
        }
        return new CoreAdvice(gameLps, bg, pins[0], pins[1], pins[2], pins[3]);
    }
}
