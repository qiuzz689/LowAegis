using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace LowAegis.Core;

/// <summary>
/// 热隔离双轨服务:
/// 轨1 引导预留 ReservedCpuSets (HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel);
/// 轨2 运行时动态摘核 NtSetSystemInformation(168) + isolation.journal 崩溃恢复;
/// 回退轨 (标准用户/无特权): 枚举系统进程 SetProcessDefaultCpuSets(非保留核集)。
/// </summary>
public sealed class IsolationService
{
    private const string KernelKeyPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    private const string ReservedValueName = "ReservedCpuSets";

    private static readonly string BackupPath = Path.Combine(AppPath.Root, "reservedcpusets.backup");
    private static readonly string JournalPath = AppPath.IsolationJournalPath;

    private static readonly JsonSerializerOptions JournalJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly CpuTopology _t;
    private readonly RuleStore _store;
    private readonly Dictionary<int, string> _excludedProcesses = new(); // pid -> 进程名|路径

    public IsolationService(CpuTopology t, RuleStore store)
    {
        _t = t ?? throw new ArgumentNullException(nameof(t));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary> 动态摘核当前是否激活 (以 isolation.journal 为准)。 </summary>
    public bool IsDynamicActive
    {
        get
        {
            var j = ReadJournal();
            return j != null && j.Active;
        }
    }

    // ==================== 轨1: 引导预留 ====================

    /// <summary> 写 ReservedCpuSets (8 字节小端 ulong 掩码)，写前备份原值；&gt;64LP 拒绝。 </summary>
    public (bool ok, string msg) WriteBootReservation(int[] lps)
    {
        try
        {
            if (lps == null || lps.Length == 0)
                return (false, "未选择任何逻辑处理器");
            if (lps.Any(x => x < 0 || x > 63))
                return (false, "逻辑处理器编号超出 64 位掩码范围 (0-63)");
            if (_t.Cpus.Length > 64)
                return (false, $"系统共有 {_t.Cpus.Length} 个逻辑处理器，超过 ReservedCpuSets 的 64 位掩码上限");

            ulong mask = BuildMask(lps);
            using var key = Registry.LocalMachine.CreateSubKey(KernelKeyPath, writable: true)
                ?? throw new InvalidOperationException("无法打开注册表项 " + KernelKeyPath);

            // 仅首次备份，保留真正的原始值
            if (!File.Exists(BackupPath))
            {
                Directory.CreateDirectory(AppPath.Root);
                if (key.GetValue(ReservedValueName, null) is byte[] oldBytes)
                {
                    File.WriteAllBytes(BackupPath, oldBytes);
                    L.Info("已备份原 ReservedCpuSets 值到 " + BackupPath);
                }
                else
                {
                    File.WriteAllText(BackupPath, "none", Encoding.UTF8);
                    L.Info("原 ReservedCpuSets 不存在，备份记录为 none");
                }
            }

            key.SetValue(ReservedValueName, BitConverter.GetBytes(mask), RegistryValueKind.Binary);
            string desc = string.Join(",", lps);
            L.Info($"已写入引导预留 ReservedCpuSets: LP[{desc}] 掩码 0x{mask:X16} (重启后生效)");
            return (true, $"已写入引导预留: LP {desc} (掩码 0x{mask:X16})，重启后生效");
        }
        catch (Exception ex)
        {
            L.Error("写入引导预留失败: " + ex.Message);
            return (false, "写入引导预留失败: " + ex.Message);
        }
    }

    /// <summary> 清除引导预留: 有备份则恢复原值，无备份则删值。 </summary>
    public (bool ok, string msg) ClearBootReservation()
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(KernelKeyPath, writable: true)
                ?? throw new InvalidOperationException("无法打开注册表项 " + KernelKeyPath);

            if (File.Exists(BackupPath))
            {
                byte[] bytes = File.ReadAllBytes(BackupPath);
                bool isNone = bytes.Length == 4
                    && bytes[0] == (byte)'n' && bytes[1] == (byte)'o'
                    && bytes[2] == (byte)'n' && bytes[3] == (byte)'e';
                if (isNone)
                {
                    key.DeleteValue(ReservedValueName, throwOnMissingValue: false);
                    L.Info("已删除 ReservedCpuSets (原值本就不存在)");
                }
                else
                {
                    key.SetValue(ReservedValueName, bytes, RegistryValueKind.Binary);
                    L.Info("已从备份恢复 ReservedCpuSets 原值");
                }
                File.Delete(BackupPath);
                return (true, "已清除引导预留 (已恢复原值)，重启后生效");
            }

            key.DeleteValue(ReservedValueName, throwOnMissingValue: false);
            return (true, "未找到备份，已直接删除 ReservedCpuSets，重启后生效");
        }
        catch (Exception ex)
        {
            L.Error("清除引导预留失败: " + ex.Message);
            return (false, "清除引导预留失败: " + ex.Message);
        }
    }

    /// <summary> 读取当前 ReservedCpuSets，返回被置位的 LP 索引；值不存在或无效返回 null。 </summary>
    public int[]? ReadBootReservation()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KernelKeyPath, writable: false);
            if (key == null) return null;
            if (key.GetValue(ReservedValueName, null) is not byte[] data || data.Length < 8) return null;
            ulong mask = BitConverter.ToUInt64(data, 0);
            var list = new List<int>();
            for (int i = 0; i < 64; i++)
                if ((mask & (1UL << i)) != 0)
                    list.Add(i);
            return list.ToArray();
        }
        catch (Exception ex)
        {
            L.Error("读取引导预留失败: " + ex.Message);
            return null;
        }
    }

    // ==================== 轨2: 运行时动态摘核 ====================

    /// <summary>
    /// 激活动态摘核: 启用 SeIncreaseBasePriorityPrivilege 后调用 NtSetSystemInformation(168)，
    /// 参数为系统【可用】LP 掩码 (全LP掩码 ^ 保留掩码, 超出实际 LP 数的位必须为 0)。成功写 journal。
    /// </summary>
    public (bool ok, string msg) ActivateDynamic(int[] reservedLps)
    {
        try
        {
            if (reservedLps == null || reservedLps.Length == 0)
                return (false, "未选择保留核");
            if (reservedLps.Any(x => x < 0 || x > 63))
                return (false, "逻辑处理器编号超出 64 位掩码范围 (0-63)");

            ulong mask = BuildMask(reservedLps);
            // 实测: class168 要求 SeIncreaseBasePriorityPrivilege (仅 SeSystemProfilePrivilege 会被拒 0xC0000022)
            if (!N.EnablePrivilege("SeIncreaseBasePriorityPrivilege"))
                return (false, "无法启用 SeIncreaseBasePriorityPrivilege 特权 (需要管理员权限)");
            // 关键语义(实测): class168 参数 = 系统【可用】LP 掩码, 超出实际 LP 数的位必须为 0
            // (实测传 0xFC3F = 全LP掩码 ^ 保留掩码; 按位取反会因高位为1被拒)
            ulong allLp = _t.AllMask();
            ulong avail = allLp & ~mask;
            if (!N.SetSystemCpuSetMask(avail))
                return (false, "NtSetSystemInformation(168) 调用失败 (需要管理员权限)");

            WriteJournal(reservedLps, active: true);
            string desc = string.Join(",", reservedLps);
            L.Info($"已激活动态摘核: 系统可用掩码 0x{avail:X} (保留 LP[{desc}])");
            return (true, $"动态摘核已激活: 保留 LP {desc}，系统进程已被排除");
        }
        catch (Exception ex)
        {
            L.Error("激活动态摘核失败: " + ex.Message);
            return (false, "激活动态摘核失败: " + ex.Message);
        }
    }

    /// <summary> 释放动态摘核: 系统 CPU 集掩码恢复为按 LP 数的全掩码；journal 置 active:false。 </summary>
    public (bool ok, string msg) ReleaseDynamic()
    {
        try
        {
            int lpCount = _t.Cpus.Length;
            ulong full = lpCount >= 64 ? ulong.MaxValue : (1UL << lpCount) - 1;
            if (!N.EnablePrivilege("SeIncreaseBasePriorityPrivilege"))
                return (false, "无法启用 SeIncreaseBasePriorityPrivilege 特权");
            if (!N.SetSystemCpuSetMask(full))
                return (false, "恢复系统 CPU 集掩码失败 (NtSetSystemInformation 168)");

            WriteJournal(Array.Empty<int>(), active: false);
            L.Info("已释放动态摘核，系统 CPU 集掩码恢复为全掩码");
            return (true, "动态摘核已释放");
        }
        catch (Exception ex)
        {
            L.Error("释放动态摘核失败: " + ex.Message);
            return (false, "释放动态摘核失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 启动时恢复: journal.active 且实测系统仍处摘核态 (保留核 Allocated 标志为真) → 自动 ReleaseDynamic。
    /// </summary>
    public (bool ok, string msg) RecoverFromJournal()
    {
        try
        {
            var j = ReadJournal();
            if (j == null)
                return (true, "无隔离 journal，无需恢复");
            if (!j.Active)
                return (true, "journal 显示摘核未激活，无需恢复");
            if (j.Reserved.Length == 0)
            {
                WriteJournal(Array.Empty<int>(), active: false);
                return (true, "journal 无保留核记录，已复位 active 标记");
            }

            if (DetectStillIsolated(j.Reserved))
            {
                var (ok, msg) = ReleaseDynamic();
                if (!ok)
                    return (false, msg);
                L.Warn($"启动恢复: 检测到系统仍处摘核态，已自动释放 (原保留 LP[{string.Join(",", j.Reserved)}])");
                return (true, "已自动清除上次会话残留的动态摘核");
            }

            WriteJournal(Array.Empty<int>(), active: false);
            return (true, "journal 已失效 (系统未处摘核态)，已复位 active 标记");
        }
        catch (Exception ex)
        {
            L.Error("启动恢复检查失败: " + ex.Message);
            return (false, "启动恢复检查失败: " + ex.Message);
        }
    }

    /// <summary> 实测摘核态: 重新采集拓扑，保留核任一 LP 的 Allocated 标志为真即认为仍处摘核态。 </summary>
    private static bool DetectStillIsolated(int[] reservedLps)
    {
        try
        {
            var fresh = CpuTopology.Capture();
            foreach (var lp in reservedLps)
            {
                var cpu = fresh.Cpus.FirstOrDefault(c => c.Index == lp);
                if (cpu != null && cpu.Allocated)
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            L.Error("检测摘核状态失败: " + ex.Message);
            return false;
        }
    }

    // ==================== 回退轨: 默认 CPU 集排除 ====================

    /// <summary>
    /// 回退轨 (标准用户): 枚举系统进程，跳过受保护/系统进程与豁免名单 (自身 + 规则命中游戏)，
    /// 对其余进程 SetProcessDefaultCpuSets(非保留核集)；记录被改进程供 ReleaseExclusion 撤销。
    /// </summary>
    public (bool ok, string msg) ActivateExclusion(int[] reservedLps)
    {
        try
        {
            if (reservedLps == null || reservedLps.Length == 0)
                return (false, "未选择保留核");
            if (reservedLps.Any(x => x < 0 || x > 63))
                return (false, "逻辑处理器编号超出 64 位掩码范围 (0-63)");

            ulong[] allowedSetIds = NonReservedCpuSetIds(reservedLps);
            if (allowedSetIds.Length == 0)
                return (false, "保留核覆盖了全部核心，无可用 CPU 集，已取消");

            var exempt = BuildExemptList();
            int selfPid = Environment.ProcessId;
            int selfSession = 0;
            try { selfSession = Process.GetCurrentProcess().SessionId; } catch { }

            int applied = 0, skipped = 0, failed = 0;
            lock (_excludedProcesses) _excludedProcesses.Clear();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == selfPid || p.Id == 0 || p.Id == 4) continue; // 自身豁免 / Idle / System
                    if (p.HasExited) continue;
                    try { if (p.SessionId != selfSession) continue; } catch { } // 跳过其他会话与服务进程

                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { /* 受保护进程 */ }
                    if (path != null && IsExempt(path, p.ProcessName, exempt)) continue;

                    IntPtr h;
                    try { h = p.Handle; } catch { skipped++; continue; } // 受保护/无权限进程跳过
                    if (!N.SetProcessDefaultCpuSets(h, allowedSetIds, (uint)allowedSetIds.Length))
                    {
                        failed++;
                        L.Warn($"设置默认 CPU 集失败: {p.ProcessName} ({p.Id})");
                        continue;
                    }
                    lock (_excludedProcesses) _excludedProcesses[p.Id] = $"{p.ProcessName}|{path}";
                    applied++;
                }
                catch
                {
                    failed++;
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            string summary = $"回退轨排除已应用: 改进程 {applied}，跳过 {skipped}，失败 {failed}";
            L.Info(summary);
            return (true, summary);
        }
        catch (Exception ex)
        {
            L.Error("应用回退轨排除失败: " + ex.Message);
            return (false, "应用回退轨排除失败: " + ex.Message);
        }
    }

    /// <summary> 撤销回退轨排除: 对被改进程 SetProcessDefaultCpuSets(null, 0) 恢复系统默认。 </summary>
    public void ReleaseExclusion()
    {
        int[] pids;
        lock (_excludedProcesses) pids = _excludedProcesses.Keys.ToArray();
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.HasExited) continue;
                if (!N.SetProcessDefaultCpuSets(p.Handle, null, 0))
                    L.Warn($"恢复默认 CPU 集失败: {p.ProcessName} ({pid})");
            }
            catch (Exception ex)
            {
                L.Warn($"恢复进程 {pid} 默认 CPU 集失败: {ex.Message}");
            }
            finally
            {
                lock (_excludedProcesses) _excludedProcesses.Remove(pid);
            }
        }
        L.Info($"回退轨排除已撤销 ({pids.Length} 个进程)");
    }

    // ==================== 内部 ====================

    /// <summary> 非保留核的 CPU 集 ID 列表 (按物理核去重)。 </summary>
    private ulong[] NonReservedCpuSetIds(int[] reservedLps)
    {
        var reservedCores = new HashSet<int>();
        foreach (var lp in reservedLps)
        {
            var cpu = _t.Cpus.FirstOrDefault(c => c.Index == lp);
            if (cpu != null)
                reservedCores.Add(cpu.CoreIndex);
        }
        return _t.Cpus
            .Where(c => !reservedCores.Contains(c.CoreIndex))
            .Select(c => (ulong)c.CpuSetId)
            .Distinct()
            .ToArray();
    }

    /// <summary> 豁免名单: LowAegis 自身 + 规则命中游戏 (Games 中启用且 Path/Image 非空) + Marked 名单。 </summary>
    private List<string> BuildExemptList()
    {
        var list = new List<string>();
        try
        {
            var self = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(self))
                list.Add(self);
        }
        catch { }

        if (_store.Games != null)
        {
            foreach (var g in _store.Games)
            {
                if (g == null || !g.Enabled) continue;
                if (!string.IsNullOrWhiteSpace(g.Path)) list.Add(g.Path.Trim());
                if (!string.IsNullOrWhiteSpace(g.Image)) list.Add(g.Image.Trim());
            }
        }

        if (!string.IsNullOrWhiteSpace(_store.Marked))
        {
            foreach (var part in _store.Marked.Split(new[] { ';', ',', '|', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var s = part.Trim();
                if (s.Length > 0)
                    list.Add(s);
            }
        }
        return list;
    }

    private static bool IsExempt(string path, string name, List<string> exempt)
    {
        foreach (var e in exempt)
        {
            if (e.Length == 0) continue;
            if (path.Equals(e, StringComparison.OrdinalIgnoreCase)) return true;
            if (path.StartsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
            if (name.Equals(e, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static ulong BuildMask(int[] lps)
    {
        ulong mask = 0;
        foreach (var lp in lps)
            mask |= 1UL << lp;
        return mask;
    }

    // ---- journal ----

    private sealed class JournalData
    {
        public int[] Reserved { get; set; } = Array.Empty<int>();
        public bool Active { get; set; }
        public string LastWrite { get; set; } = "";
    }

    private static void WriteJournal(int[] reserved, bool active)
    {
        Directory.CreateDirectory(AppPath.Root);
        var j = new JournalData
        {
            Reserved = reserved,
            Active = active,
            LastWrite = DateTime.Now.ToString("O")
        };
        File.WriteAllText(JournalPath, JsonSerializer.Serialize(j, JournalJson), Encoding.UTF8);
    }

    private static JournalData? ReadJournal()
    {
        try
        {
            if (!File.Exists(JournalPath)) return null;
            return JsonSerializer.Deserialize<JournalData>(File.ReadAllText(JournalPath), JournalJson);
        }
        catch (Exception ex)
        {
            L.Error("读取隔离 journal 失败: " + ex.Message);
            return null;
        }
    }
}
