namespace LowAegis.Core;

/// <summary>
/// 逻辑处理器（LP）。Index 为全局 LP 编号（= 处理器组号 × 64 + 组内编号），
/// 与 64 位亲和掩码位序一致；CpuSetId 是 CPU Set API 使用的 ID。
/// SchedulingClass 为 CPPC 优选核排序（实测：值越大越好，0=最差；本机金核 core3/银核 core0=6）。
/// </summary>
public sealed record LogicalCpu(
    int Index, uint CpuSetId, int Group, int CoreIndex, int LlcIndex,
    int NumaIndex, byte EfficiencyClass, bool Sibling, bool Parked, bool Allocated,
    byte SchedulingClass, int CcdIndex);

/// <summary>系统 CPU 拓扑快照。</summary>
public sealed record CpuTopology(LogicalCpu[] Cpus, int PhysicalCores, int CcdCount, int Groups)
{
    /// <summary>是否为单 CCD（CcdCount==1）。</summary>
    public bool IsSingleCcd => CcdCount == 1;

    /// <summary>
    /// 采集当前系统拓扑：
    /// GetSystemCpuSetInformation 拿全部 CPU Set（组/核/L3/NUMA/效率/停驻/分配/CPPC 优选级），
    /// GetLogicalProcessorInformationEx(0xFFFF) 拿物理核、L3 域、Package 关系。
    /// CcdIndex 判定：同一 Package 下按 L3 域枚举顺序分组，第 k 个 L3 域 = CCD k；无 L3 信息时回退 CCD=Package 序号。
    /// Allocated 语义（供热隔离 journal 恢复检测，与模块 D 约定）：
    /// 系统集条目（Id==0）的 Allocated 位被置 1（NtSetSystemInformation(168) 设置摘核掩码后）时，
    /// 全部 LP 的 Allocated 记为 true；否则取各 LP 条目自身的 Allocated 位。
    /// </summary>
    public static CpuTopology Capture()
    {
        byte[]? raw = N.QuerySystemCpuSets();
        if (raw == null || raw.Length == 0)
            throw new InvalidOperationException("GetSystemCpuSetInformation 失败：无法枚举系统 CPU Set");

        var recs = N.DecodeCpuSets(raw);

        // 系统集条目（Id==0，通常为第一个）：其 Allocated 位表示系统 CPU 集掩码被约束
        // （NtSetSystemInformation(168) 设置摘核掩码后置 1）。
        bool systemAllocated = recs.Any(r => r.Id == 0 && r.Allocated);
        var lpRecs = recs.Where(r => r.Id != 0).ToList();
        if (lpRecs.Count == 0)
            throw new InvalidOperationException("系统未返回任何逻辑处理器 CPU Set");

        var info = N.QueryLogicalProcessorInfo();

        // LP（全局编号）→ 物理核序号 / L3 域序号 / Package 序号
        var coreOfLp = new Dictionary<int, int>();
        var llcOfLp = new Dictionary<int, int>();
        var pkgOfLp = new Dictionary<int, int>();
        if (info != null)
        {
            for (int ci = 0; ci < info.Cores.Length; ci++)
                foreach (int lp in info.Cores[ci]) coreOfLp[lp] = ci;
            for (int li = 0; li < info.L3Slices.Length; li++)
                foreach (int lp in info.L3Slices[li]) llcOfLp[lp] = li;
            for (int pi = 0; pi < info.Packages.Length; pi++)
                foreach (int lp in info.Packages[pi]) pkgOfLp[lp] = pi;
        }

        // CCD 判定：同一 Package 内按 L3 域枚举顺序分组，第 k 个 L3 域 = CCD k。
        var ccdOfLp = new Dictionary<int, int>();
        if (llcOfLp.Count > 0 && pkgOfLp.Count > 0)
        {
            var pkgL3s = new Dictionary<int, List<int>>();
            foreach (var kv in llcOfLp)
            {
                int p = pkgOfLp.TryGetValue(kv.Key, out int pp) ? pp : 0;
                if (!pkgL3s.TryGetValue(p, out var lst)) pkgL3s[p] = lst = new List<int>();
                if (!lst.Contains(kv.Value)) lst.Add(kv.Value);
            }
            foreach (var kv in pkgL3s) kv.Value.Sort();
            foreach (var kv in llcOfLp)
            {
                int p = pkgOfLp.TryGetValue(kv.Key, out int pp) ? pp : 0;
                ccdOfLp[kv.Key] = pkgL3s[p].IndexOf(kv.Value);
            }
        }
        else if (pkgOfLp.Count > 0)
        {
            foreach (var kv in pkgOfLp) ccdOfLp[kv.Key] = kv.Value;
        }

        var list = new List<LogicalCpu>();
        foreach (var r in lpRecs)
        {
            int lp = r.Group * 64 + r.LogicalProcessor;
            if (list.Any(c => c.Index == lp)) continue; // 防御重复条目
            int core = coreOfLp.TryGetValue(lp, out int c) ? c : r.CoreIndex;
            int llc = llcOfLp.TryGetValue(lp, out int l) ? l : r.LastLevelCacheIndex;
            int ccd = ccdOfLp.TryGetValue(lp, out int cd) ? cd : 0;
            list.Add(new LogicalCpu(lp, r.Id, r.Group, core, llc, r.NumaNodeIndex, r.EfficiencyClass,
                false, r.Parked, systemAllocated || r.Allocated, r.SchedulingClass, ccd));
        }
        if (list.Count == 0)
            throw new InvalidOperationException("未能构建任何逻辑处理器条目");

        list.Sort((a, b) => a.Index.CompareTo(b.Index));

        // Sibling：同一物理核内按 LP 编号升序，第二个及以后的 LP 记 Sibling=true（同核 SMT 同胞）
        var siblingOf = new Dictionary<int, bool>();
        foreach (var g in list.GroupBy(c => c.CoreIndex))
        {
            int n = 0;
            foreach (var c in g.OrderBy(c => c.Index)) siblingOf[c.Index] = n++ > 0;
        }
        var cpus = list.Select(c => c with { Sibling = siblingOf[c.Index] }).ToArray();

        int physicalCores = info != null && info.Cores.Length > 0
            ? info.Cores.Length
            : Math.Max(1, cpus.Select(c => c.CoreIndex).Distinct().Count());
        int ccdCount = cpus.Max(c => c.CcdIndex) + 1;
        int groups = Math.Max(1, Math.Max(info?.GroupCount ?? 1, cpus.Max(c => c.Group) + 1));

        return new CpuTopology(cpus, physicalCores, ccdCount, groups);
    }

    /// <summary>CCD0 的全部逻辑处理器索引（升序）。</summary>
    public int[] Ccd0Lps()
        => Cpus.Where(c => c.CcdIndex == 0).Select(c => c.Index).OrderBy(i => i).ToArray();

    /// <summary>
    /// 按 SchedulingClass 降序（每核取其 LP 中最大 SchedulingClass；实测值越大越好，
    /// 平局按 CoreIndex 降序——本机金核 core3 与银核 core0 同为 6，取 core3 优先，与 HWiNFO 一致）
    /// 选取前 count 个物理核，返回这些核的全部 LP 索引（升序）。
    /// excludeLps 中的 LP 会从结果剔除；若某物理核的全部 LP 都被排除，则该核整体不参与选取
    /// （排除核0 的用法：传 PhysicalCoreLps(0)）。
    /// 双 CCD（CcdCount>=2）时仅在 CCD0 内选取（规格书 §3 约定）。
    /// </summary>
    public int[] BestPhysicalCores(int count, int[] excludeLps)
    {
        var excl = new HashSet<int>(excludeLps ?? Array.Empty<int>());
        bool dual = CcdCount >= 2;
        var cores = Cpus
            .GroupBy(c => c.CoreIndex)
            .Where(g => !g.All(c => excl.Contains(c.Index)))    // 整核被排除 → 不参与选取
            .Where(g => !dual || g.Any(c => c.CcdIndex == 0))   // 双 CCD：仅 CCD0
            .Select(g => (Core: g.Key, Best: g.Max(c => c.SchedulingClass)))
            .OrderByDescending(x => x.Best)
            .ThenByDescending(x => x.Core)
            .Take(Math.Max(0, count))
            .Select(x => x.Core)
            .ToHashSet();
        return Cpus
            .Where(c => cores.Contains(c.CoreIndex) && !excl.Contains(c.Index))
            .Select(c => c.Index)
            .OrderBy(i => i)
            .ToArray();
    }

    /// <summary>
    /// 全部物理核按优选度排序（SchedulingClass 降序，平局 CoreIndex 降序），
    /// 返回 CoreIndex 数组；供钉核建议与 UI 金/银核标注共用。
    /// 双 CCD 时先返回 CCD0 的核（游戏域），再 CCD1。
    /// </summary>
    public int[] PreferredCoreOrder()
    {
        var cores = Cpus
            .GroupBy(c => c.CoreIndex)
            .Select(g => (Core: g.Key, Best: g.Max(c => c.SchedulingClass), Ccd: g.Min(c => c.CcdIndex)))
            .OrderByDescending(x => x.Best)
            .ThenByDescending(x => x.Core)
            .OrderBy(x => x.Ccd)      // 稳定排序：双CCD 时 CCD0 整体在前
            .Select(x => x.Core)
            .ToArray();
        return cores;
    }

    /// <summary>指定物理核（CoreIndex）的全部 LP 索引（升序）；无此核返回空数组。</summary>
    public int[] PhysicalCoreLps(int coreIndex)
        => Cpus.Where(c => c.CoreIndex == coreIndex).Select(c => c.Index).OrderBy(i => i).ToArray();

    /// <summary>全部 LP 的 64 位亲和掩码；LP 数 >64 时抛 InvalidOperationException。</summary>
    public ulong AllMask()
    {
        if (Cpus.Length > 64)
            throw new InvalidOperationException($"LP 数 {Cpus.Length} 超过 64，无法用单亲和掩码表示");
        ulong m = 0;
        foreach (var c in Cpus) m |= 1UL << c.Index;
        return m;
    }

    /// <summary>指定 LP 索引数组的 64 位亲和掩码（索引越界 0..63 抛 ArgumentOutOfRangeException）。</summary>
    public ulong MaskOf(int[] lps)
    {
        ulong m = 0;
        foreach (int i in lps)
        {
            if (i < 0 || i > 63)
                throw new ArgumentOutOfRangeException(nameof(lps), $"LP 索引 {i} 超出 64 位掩码范围");
            m |= 1UL << i;
        }
        return m;
    }
}
