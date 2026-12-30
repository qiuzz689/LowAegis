using System.Runtime.InteropServices;
using System.Text;

namespace LowAegis.Core;

/// <summary>
/// 全部 P/Invoke 与 Win32 常量的集中地（静态类 N）。
/// 规则（规格书 §0）：其它模块一律不得自行 DllImport；所有函数附中文 XML 注释。
/// 除原始入口外提供若干便捷重载（读回/简化调用），各模块按各自签名调用即可。
/// </summary>
public static class N
{
    // ════════════════════════════════ 常量 ════════════════════════════════

    // ── 进程访问权限（OpenProcess dwDesiredAccess） ──
    /// <summary>PROCESS_TERMINATE：终止进程。</summary>
    public const uint PROCESS_TERMINATE = 0x0001;
    /// <summary>PROCESS_CREATE_THREAD：创建远程线程。</summary>
    public const uint PROCESS_CREATE_THREAD = 0x0002;
    /// <summary>PROCESS_VM_OPERATION：虚拟内存操作。</summary>
    public const uint PROCESS_VM_OPERATION = 0x0008;
    /// <summary>PROCESS_VM_READ：读进程内存。</summary>
    public const uint PROCESS_VM_READ = 0x0010;
    /// <summary>PROCESS_VM_WRITE：写进程内存。</summary>
    public const uint PROCESS_VM_WRITE = 0x0020;
    /// <summary>PROCESS_DUP_HANDLE：复制句柄。</summary>
    public const uint PROCESS_DUP_HANDLE = 0x0040;
    /// <summary>PROCESS_SET_QUOTA：设置配额。</summary>
    public const uint PROCESS_SET_QUOTA = 0x0100;
    /// <summary>PROCESS_SET_INFORMATION：设置进程信息（SetProcessInformation 所需）。</summary>
    public const uint PROCESS_SET_INFORMATION = 0x0200;
    /// <summary>PROCESS_QUERY_INFORMATION：查询进程信息。</summary>
    public const uint PROCESS_QUERY_INFORMATION = 0x0400;
    /// <summary>PROCESS_SUSPEND_RESUME：挂起/恢复进程。</summary>
    public const uint PROCESS_SUSPEND_RESUME = 0x0800;
    /// <summary>PROCESS_QUERY_LIMITED_INFORMATION：受限查询（对受保护进程也可用）。</summary>
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    /// <summary>PROCESS_SET_LIMITED_INFORMATION：受限设置。</summary>
    public const uint PROCESS_SET_LIMITED_INFORMATION = 0x2000;
    /// <summary>PROCESS_ALL_ACCESS：全部权限。</summary>
    public const uint PROCESS_ALL_ACCESS = 0x001FFFFF;

    // ── 线程访问权限（OpenThread dwDesiredAccess） ──
    /// <summary>THREAD_TERMINATE：终止线程。</summary>
    public const uint THREAD_TERMINATE = 0x0001;
    /// <summary>THREAD_SUSPEND_RESUME：挂起/恢复线程。</summary>
    public const uint THREAD_SUSPEND_RESUME = 0x0002;
    /// <summary>THREAD_GET_CONTEXT：读线程上下文。</summary>
    public const uint THREAD_GET_CONTEXT = 0x0008;
    /// <summary>THREAD_SET_CONTEXT：写线程上下文。</summary>
    public const uint THREAD_SET_CONTEXT = 0x0010;
    /// <summary>THREAD_SET_INFORMATION：设置线程信息（SetThreadPriority/SetThreadPriorityBoost 所需）。</summary>
    public const uint THREAD_SET_INFORMATION = 0x0020;
    /// <summary>THREAD_QUERY_INFORMATION：查询线程信息（GetThreadTimes 所需）。</summary>
    public const uint THREAD_QUERY_INFORMATION = 0x0040;
    /// <summary>THREAD_SET_THREAD_TOKEN：设置线程令牌。</summary>
    public const uint THREAD_SET_THREAD_TOKEN = 0x0080;
    /// <summary>THREAD_IMPERSONATE：模拟。</summary>
    public const uint THREAD_IMPERSONATE = 0x0100;
    /// <summary>THREAD_DIRECT_IMPERSONATION：直接模拟。</summary>
    public const uint THREAD_DIRECT_IMPERSONATION = 0x0200;
    /// <summary>THREAD_SET_LIMITED_INFORMATION：受限设置。</summary>
    public const uint THREAD_SET_LIMITED_INFORMATION = 0x0400;
    /// <summary>THREAD_QUERY_LIMITED_INFORMATION：受限查询。</summary>
    public const uint THREAD_QUERY_LIMITED_INFORMATION = 0x0800;
    /// <summary>THREAD_ALL_ACCESS：全部权限。</summary>
    public const uint THREAD_ALL_ACCESS = 0x001FFFFF;

    // ── 进程优先级类（SetPriorityClass；规则模型 0低/1下/2中/3上/4高/5实时 的映射在引擎层） ──
    /// <summary>IDLE_PRIORITY_CLASS（低/空闲）。</summary>
    public const uint IDLE_PRIORITY_CLASS = 0x00000040;
    /// <summary>BELOW_NORMAL_PRIORITY_CLASS（低于正常）。</summary>
    public const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;
    /// <summary>NORMAL_PRIORITY_CLASS（正常）。</summary>
    public const uint NORMAL_PRIORITY_CLASS = 0x00000020;
    /// <summary>ABOVE_NORMAL_PRIORITY_CLASS（高于正常）。</summary>
    public const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x00008000;
    /// <summary>HIGH_PRIORITY_CLASS（高）。</summary>
    public const uint HIGH_PRIORITY_CLASS = 0x00000080;
    /// <summary>REALTIME_PRIORITY_CLASS（实时）。</summary>
    public const uint REALTIME_PRIORITY_CLASS = 0x00000100;

    // ── 线程优先级（SetThreadPriority） ──
    /// <summary>THREAD_PRIORITY_IDLE（-15）。</summary>
    public const int THREAD_PRIORITY_IDLE = -15;
    /// <summary>THREAD_PRIORITY_LOWEST（-2）。</summary>
    public const int THREAD_PRIORITY_LOWEST = -2;
    /// <summary>THREAD_PRIORITY_BELOW_NORMAL（-1）。</summary>
    public const int THREAD_PRIORITY_BELOW_NORMAL = -1;
    /// <summary>THREAD_PRIORITY_NORMAL（0）。</summary>
    public const int THREAD_PRIORITY_NORMAL = 0;
    /// <summary>THREAD_PRIORITY_ABOVE_NORMAL（1）。</summary>
    public const int THREAD_PRIORITY_ABOVE_NORMAL = 1;
    /// <summary>THREAD_PRIORITY_HIGHEST（2）。</summary>
    public const int THREAD_PRIORITY_HIGHEST = 2;
    /// <summary>THREAD_PRIORITY_TIME_CRITICAL（15）。</summary>
    public const int THREAD_PRIORITY_TIME_CRITICAL = 15;

    // ── Toolhelp 快照标志（CreateToolhelp32Snapshot） ──
    /// <summary>TH32CS_SNAPPROCESS：进程快照。</summary>
    public const uint TH32CS_SNAPPROCESS = 0x00000002;
    /// <summary>TH32CS_SNAPTHREAD：线程快照。</summary>
    public const uint TH32CS_SNAPTHREAD = 0x00000004;
    /// <summary>TH32CS_SNAPALL：全部快照。</summary>
    public const uint TH32CS_SNAPALL = TH32CS_SNAPPROCESS | TH32CS_SNAPTHREAD;

    // ── 令牌（OpenProcessToken / AdjustTokenPrivileges） ──
    /// <summary>TOKEN_ASSIGN_PRIMARY：分配主令牌。</summary>
    public const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
    /// <summary>TOKEN_DUPLICATE：复制令牌。</summary>
    public const uint TOKEN_DUPLICATE = 0x0002;
    /// <summary>TOKEN_IMPERSONATE：模拟令牌。</summary>
    public const uint TOKEN_IMPERSONATE = 0x0004;
    /// <summary>TOKEN_QUERY：查询令牌。</summary>
    public const uint TOKEN_QUERY = 0x0008;
    /// <summary>TOKEN_QUERY_SOURCE：查询令牌来源。</summary>
    public const uint TOKEN_QUERY_SOURCE = 0x0010;
    /// <summary>TOKEN_ADJUST_PRIVILEGES：调整特权。</summary>
    public const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    /// <summary>TOKEN_ADJUST_GROUPS：调整组。</summary>
    public const uint TOKEN_ADJUST_GROUPS = 0x0040;
    /// <summary>TOKEN_ADJUST_DEFAULT：调整默认 DACL。</summary>
    public const uint TOKEN_ADJUST_DEFAULT = 0x0080;
    /// <summary>TOKEN_ADJUST_SESSIONID：调整会话 ID。</summary>
    public const uint TOKEN_ADJUST_SESSIONID = 0x0100;
    /// <summary>TOKEN_ALL_ACCESS：全部权限。</summary>
    public const uint TOKEN_ALL_ACCESS = 0x000F01FF;
    /// <summary>SE_PRIVILEGE_ENABLED：特权启用属性。</summary>
    public const uint SE_PRIVILEGE_ENABLED = 0x00000002;

    // ── 进程信息类（NtSetInformationProcess / SetProcessInformation / GetProcessInformation） ──
    /// <summary>ProcessIoPriority(33)：设置 IO 优先级（ULONG，0..3）。</summary>
    public const int ProcessIoPriority = 33;
    /// <summary>
    /// ProcessMemoryPriority(0)：Get/SetProcessInformation 的进程信息类（ULONG 值 1..5）。
    /// 注意：39 是 NtQueryInformationProcess 的 ProcessPagePriority，不是内存优先级；v0.1.32 修正为 0。
    /// </summary>
    public const int ProcessMemoryPriority = 0;
    /// <summary>ProcessPowerThrottling(4)：设置效率模式 / 电源节流（PROCESS_POWER_THROTTLING_STATE）。</summary>
    public const int ProcessPowerThrottling = 4;

    // ── 电源节流（效率模式 EcoQoS） ──
    /// <summary>PROCESS_POWER_THROTTLING_CURRENT_VERSION：结构版本。</summary>
    public const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    /// <summary>PROCESS_POWER_THROTTLING_EXECUTION_SPEED：执行速度节流 = 效率模式（EcoQoS）。</summary>
    public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
    /// <summary>PROCESS_POWER_THROTTLING_STATE：Set/GetProcessInformation(ProcessPowerThrottling) 的结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    // ── IO 优先级值（ProcessIoPriority） ──
    /// <summary>IoPriorityVeryLow(0)。</summary>
    public const uint IoPriorityVeryLow = 0;
    /// <summary>IoPriorityLow(1)。</summary>
    public const uint IoPriorityLow = 1;
    /// <summary>IoPriorityNormal(2)。</summary>
    public const uint IoPriorityNormal = 2;
    /// <summary>IoPriorityHigh(3)。</summary>
    public const uint IoPriorityHigh = 3;

    // ── 内存优先级值（ProcessMemoryPriority） ──
    /// <summary>MemoryPriorityLowest(0)。</summary>
    public const uint MemoryPriorityLowest = 0;
    /// <summary>MemoryPriorityVeryLow(1)。</summary>
    public const uint MemoryPriorityVeryLow = 1;
    /// <summary>MemoryPriorityLow(2)。</summary>
    public const uint MemoryPriorityLow = 2;
    /// <summary>MemoryPriorityMedium(3)。</summary>
    public const uint MemoryPriorityMedium = 3;
    /// <summary>MemoryPriorityBelowNormal(4)。</summary>
    public const uint MemoryPriorityBelowNormal = 4;
    /// <summary>MemoryPriorityNormal(5)。</summary>
    public const uint MemoryPriorityNormal = 5;

    // ── NtSetSystemInformation：系统信息类 ──
    /// <summary>
    /// SystemCpuSetInformation(168，未文档化)：设置系统 CPU 集掩码（8 字节位掩码）。
    /// bit=1 表示该 LP 对系统可用，bit=0 表示摘除（停驻/隔离）。需要管理员权限。
    /// </summary>
    public const int SystemCpuSetMaskClass = 168;

    // ── D3DKMT GPU 调度优先级类（gdi32；官方枚举从 IDLE=0 到 REALTIME=5） ──
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_IDLE(0)：空闲。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_IDLE = 0;
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_BELOW_NORMAL(1)：低于正常。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_BELOW_NORMAL = 1;
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_NORMAL(2)：正常。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_NORMAL = 2;
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_ABOVE_NORMAL(3)：高于正常。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_ABOVE_NORMAL = 3;
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_HIGH(4)：高。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_HIGH = 4;
    /// <summary>D3DKMT_SCHEDULINGPRIORITYCLASS_REALTIME(5)：实时（界面不再提供）。</summary>
    public const uint D3DKMT_SCHEDULINGPRIORITYCLASS_REALTIME = 5;

    // ── GetLogicalProcessorInformationEx 关系类型 ──
    /// <summary>RelationProcessorCore(0)：物理核。</summary>
    public const int RelationProcessorCore = 0;
    /// <summary>RelationNumaNode(1)：NUMA 节点。</summary>
    public const int RelationNumaNode = 1;
    /// <summary>RelationCache(2)：缓存（L1/L2/L3）。</summary>
    public const int RelationCache = 2;
    /// <summary>RelationPackage(3)：物理封装（Socket）。</summary>
    public const int RelationPackage = 3;
    /// <summary>RelationGroup(4)：处理器组。</summary>
    public const int RelationGroup = 4;
    /// <summary>RelationAll(0xFFFF)：全部关系。</summary>
    public const int RelationAll = 0xFFFF;

    // ── 常见错误码 ──
    /// <summary>ERROR_SUCCESS(0)。</summary>
    public const uint ERROR_SUCCESS = 0;
    /// <summary>ERROR_INSUFFICIENT_BUFFER(122)：缓冲不足（长度查询的标准返回）。</summary>
    public const uint ERROR_INSUFFICIENT_BUFFER = 122;
    /// <summary>ERROR_NOT_ALL_ASSIGNED(1300)：令牌中无请求的特权。</summary>
    public const uint ERROR_NOT_ALL_ASSIGNED = 1300;

    // ── cfgmgr32 返回值（CONFIGRET） ──
    /// <summary>CR_SUCCESS(0)。</summary>
    public const int CR_SUCCESS = 0;
    /// <summary>CR_BUFFER_SMALL(26)：缓冲不足（查询长度时的正常返回）。</summary>
    public const int CR_BUFFER_SMALL = 26;

    // ════════════════════════════════ kernel32 ════════════════════════════════

    /// <summary>打开进程句柄（DWORD PID 版）；失败返回 NULL，可用 Marshal.GetLastWin32Error 取错误码。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    /// <summary>打开进程句柄（int PID 便捷重载，内部转为 DWORD）。</summary>
    public static IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId)
        => OpenProcess(dwDesiredAccess, bInheritHandle, unchecked((uint)dwProcessId));

    /// <summary>打开线程句柄；失败返回 NULL。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenThread(uint dwDesiredAccess, bool bInheritHandle, uint dwThreadId);

    /// <summary>关闭内核对象句柄。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    /// <summary>根据线程句柄取所属进程 PID。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetProcessIdOfThread(IntPtr Thread);

    /// <summary>读线程时间（创建/退出/内核/用户；FILETIME 以 long 表示，单位 100ns）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetThreadTimes(IntPtr hThread, out long lpCreationTime, out long lpExitTime, out long lpKernelTime, out long lpUserTime);

    /// <summary>读进程时间（创建/退出/内核/用户；FILETIME 以 long 表示，单位 100ns）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessTimes(IntPtr hProcess, out long lpCreationTime, out long lpExitTime, out long lpKernelTime, out long lpUserTime);

    /// <summary>创建系统快照（进程/线程）；失败返回 INVALID_HANDLE_VALUE(-1)。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    /// <summary>枚举快照中第一个进程（Unicode，EntryPoint=Process32FirstW）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    /// <summary>枚举快照中下一个进程（Unicode，EntryPoint=Process32NextW）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    /// <summary>枚举快照中第一个线程（kernel32 仅导出 Thread32First，无 W 后缀，EntryPoint 绑定）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Thread32First", SetLastError = true)]
    public static extern bool Thread32First(IntPtr hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>枚举快照中下一个线程（EntryPoint=Thread32Next）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Thread32Next", SetLastError = true)]
    public static extern bool Thread32Next(IntPtr hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>枚举快照中第一个进程（W 命名别名，等价 Process32First）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    /// <summary>枚举快照中下一个进程（W 命名别名，等价 Process32Next）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    /// <summary>枚举快照中第一个线程（W 命名别名，等价 Thread32First）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Thread32First", SetLastError = true)]
    public static extern bool Thread32FirstW(IntPtr hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>枚举快照中下一个线程（W 命名别名，等价 Thread32Next）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "Thread32Next", SetLastError = true)]
    public static extern bool Thread32NextW(IntPtr hSnapshot, ref THREADENTRY32 lpte);

    /// <summary>取进程完整可执行文件路径（原始版；受保护进程会失败）。</summary>
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    /// <summary>取进程完整可执行文件路径（便捷版：按 PID 打开查询后关闭）；失败返回 null。</summary>
    public static string? QueryFullProcessImageName(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint len = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref len) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>查询进程优先级类（读回，幂等用）；失败返回 0。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetPriorityClass(IntPtr hProcess);

    /// <summary>设置进程优先级类（IDLE/NORMAL/HIGH/REALTIME 等常量见上）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

    /// <summary>查询线程优先级（-15..15）；失败返回 0x7FFFFFFF（THREAD_PRIORITY_ERROR_RETURN）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern int GetThreadPriority(IntPtr hThread);

    /// <summary>设置线程优先级（-15..15，常量见上）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetThreadPriority(IntPtr hThread, int nPriority);

    /// <summary>查询线程动态优先级提升（boost）是否已被禁用（true=已禁用）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetThreadPriorityBoost(IntPtr hThread, out bool pbDisablePriorityBoost);

    /// <summary>关闭（true）/开启（false）线程动态优先级提升（boost）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetThreadPriorityBoost(IntPtr hThread, bool bDisablePriorityBoost);

    /// <summary>查询进程亲和（读回，幂等用）：进程掩码 + 系统掩码。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessAffinityMask(IntPtr hProcess, out UIntPtr lpProcessAffinityMask, out UIntPtr lpSystemAffinityMask);

    /// <summary>硬绑进程亲和（64 位掩码，bit 对应 LP 编号）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetProcessAffinityMask(IntPtr hProcess, UIntPtr dwProcessAffinityMask);

    /// <summary>查询线程组亲和（读回，幂等用）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetThreadGroupAffinity(IntPtr hThread, out GROUP_AFFINITY GroupAffinity);

    /// <summary>硬绑线程亲和（64 位掩码）；返回旧掩码（回滚用），失败返回 UIntPtr.Zero。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern UIntPtr SetThreadAffinityMask(IntPtr hThread, UIntPtr dwThreadAffinityMask);

    /// <summary>查询线程理想处理器（读回，幂等用）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetThreadIdealProcessorEx(IntPtr hThread, out PROCESSOR_NUMBER lpIdealProcessor);

    /// <summary>设置线程理想处理器（PROCESSOR_NUMBER 版本，支持 >64 LP 的多组系统）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetThreadIdealProcessorEx(IntPtr hThread, ref PROCESSOR_NUMBER lpIdealProcessor, out PROCESSOR_NUMBER lpPreviousIdealProcessor);

    /// <summary>查询进程信息（原始版，如 ProcessMemoryPriority=39、ProcessPowerThrottling=4）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessInformation(IntPtr hProcess, int ProcessInformationClass, IntPtr ProcessInformation, uint ProcessInformationSize);

    /// <summary>查询进程信息（ULONG 便捷版：读回 4 字节值，幂等用）。</summary>
    public static bool GetProcessInformation(IntPtr hProcess, int ProcessInformationClass, out uint value)
    {
        byte[] buf = new byte[4];
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            if (!GetProcessInformation(hProcess, ProcessInformationClass, pin.AddrOfPinnedObject(), 4))
            {
                value = 0;
                return false;
            }
            value = BitConverter.ToUInt32(buf, 0);
            return true;
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>设置进程信息（原始版，如 ProcessMemoryPriority=39、ProcessPowerThrottling=4）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetProcessInformation(IntPtr hProcess, int ProcessInformationClass, IntPtr ProcessInformation, uint ProcessInformationSize);

    /// <summary>设置进程信息（ULONG 便捷版）。</summary>
    public static bool SetProcessInformation(IntPtr hProcess, int ProcessInformationClass, uint value)
    {
        byte[] buf = BitConverter.GetBytes(value);
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            return SetProcessInformation(hProcess, ProcessInformationClass, pin.AddrOfPinnedObject(), 4);
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>枚举系统 CPU Set（Information 传 NULL 时返回所需长度，错误码 122 属正常）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemCpuSetInformation(IntPtr Information, uint BufferLength, out uint ReturnedLength, IntPtr Process, uint Flags);

    /// <summary>枚举逻辑处理器关系（0xFFFF=全部关系，同上两段式查询）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetLogicalProcessorInformationEx(int RelationshipType, IntPtr Buffer, ref uint ReturnedLength);

    // ── CPU Set 原始入口（私有；公开包装见下方，避免 null 参数重载歧义） ──

    [DllImport("kernel32.dll", EntryPoint = "SetProcessDefaultCpuSets", SetLastError = true)]
    private static extern bool SetProcessDefaultCpuSetsNative(IntPtr Process, [In] uint[]? CpuSetIds, uint CpuSetIdCount);

    [DllImport("kernel32.dll", EntryPoint = "SetThreadSelectedCpuSets", SetLastError = true)]
    private static extern bool SetThreadSelectedCpuSetsNative(IntPtr Thread, [In] uint[]? CpuSetIds, uint CpuSetIdCount);

    [DllImport("kernel32.dll", EntryPoint = "GetThreadSelectedCpuSets", SetLastError = true)]
    private static extern bool GetThreadSelectedCpuSetsNative(IntPtr Thread, [In, Out] uint[]? CpuSetIds, uint CpuSetIdCount, out uint RequiredCpuSetIdCount);

    [DllImport("kernel32.dll", EntryPoint = "GetProcessDefaultCpuSets", SetLastError = true)]
    private static extern bool GetProcessDefaultCpuSetsNative(IntPtr Process, [In, Out] uint[]? CpuSetIds, uint CpuSetIdCount, out uint RequiredCpuSetIdCount);

    /// <summary>释放 LocalAlloc 内存（用于 GetThreadDescription 返回的指针）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr LocalFree(IntPtr hMem);

    // ════════════════════════════════ ntdll ════════════════════════════════

    /// <summary>设置进程信息（原始版，IO 优先级=33、内存优先级=39 等）；返回 NTSTATUS（0=成功）。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtSetInformationProcess(IntPtr ProcessHandle, int ProcessInformationClass, IntPtr ProcessInformation, uint ProcessInformationLength);

    /// <summary>设置进程信息（ULONG 便捷版：ref uint 值）；返回是否成功（NTSTATUS==0）。</summary>
    public static bool NtSetInformationProcess(IntPtr hProcess, int ProcessInformationClass, ref uint value, uint length)
    {
        uint v = value;
        byte[] buf = BitConverter.GetBytes(v);
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            IntPtr p = pin.AddrOfPinnedObject();
            return NtSetInformationProcess(hProcess, ProcessInformationClass, p, length) == 0;
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>查询进程信息（原始版）；返回 NTSTATUS。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtQueryInformationProcess(IntPtr ProcessHandle, int ProcessInformationClass, IntPtr ProcessInformation, uint ProcessInformationLength, out uint ReturnLength);

    /// <summary>查询进程信息（ULONG 便捷版：读回 4 字节值，幂等用）；返回是否成功。</summary>
    public static bool NtQueryInformationProcess(IntPtr hProcess, int ProcessInformationClass, out uint value)
    {
        byte[] buf = new byte[4];
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            if (NtQueryInformationProcess(hProcess, ProcessInformationClass, pin.AddrOfPinnedObject(), 4, out _) != 0)
            {
                value = 0;
                return false;
            }
            value = BitConverter.ToUInt32(buf, 0);
            return true;
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>设置系统信息（class 168 = 系统 CPU 集掩码，8 字节）；返回 NTSTATUS。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtSetSystemInformation(int SystemInformationClass, IntPtr SystemInformation, uint SystemInformationLength);

    /// <summary>查询系统信息；返回 NTSTATUS。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtQuerySystemInformation(int SystemInformationClass, IntPtr SystemInformation, uint SystemInformationLength, out uint ReturnLength);

    /// <summary>设置/查询系统计时器分辨率（单位 100ns；SetResolution=true 时请求持久低分辨率）。返回 NTSTATUS。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtSetTimerResolution(uint DesiredResolution, bool SetResolution, out uint CurrentResolution);

    /// <summary>查询计时器分辨率能力（最大/最小/当前，单位 100ns）。返回 NTSTATUS。</summary>
    [DllImport("ntdll.dll")]
    public static extern int NtQueryTimerResolution(out uint MaximumResolution, out uint MinimumResolution, out uint CurrentResolution);

    // ════════════════════════════════ advapi32 ════════════════════════════════

    /// <summary>打开进程访问令牌。</summary>
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    /// <summary>按名称查特权 LUID（如 "SeSystemProfilePrivilege"）。</summary>
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool LookupPrivilegeValueW(string? lpSystemName, string lpName, out LUID lpLuid);

    /// <summary>调整令牌特权（启用/禁用）；PreviousState/ReturnLength 传 IntPtr.Zero。</summary>
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    // ════════════════════════════════ gdi32（D3DKMT GPU 调度优先级） ════════════════════════════════

    /// <summary>设置进程 GPU 调度优先级类（0 正常 / 1 实时）；返回 NTSTATUS（0=成功）。</summary>
    [DllImport("gdi32.dll")]
    public static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr hProcess, uint PriorityClass);

    /// <summary>查询进程 GPU 调度优先级类；返回 NTSTATUS（0=成功）。</summary>
    [DllImport("gdi32.dll")]
    public static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr hProcess, out uint PriorityClass);

    // ════════════════════════════════ user32（表格重绘控制） ════════════════════════════════

    /// <summary>WM_SETREDRAW：wParam=0 暂停窗口重绘，wParam=1 恢复。</summary>
    public const int WM_SETREDRAW = 0x000B;

    /// <summary>发送同步窗口消息；仅用于 WM_SETREDRAW 抑制表格批量更新的中间态闪烁。</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // ════════════════════════════════ kernelbase（线程描述） ════════════════════════════════

    /// <summary>取线程描述（原始版；返回的指针需 LocalFree 释放；S_OK=0）。</summary>
    [DllImport("kernelbase.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern int GetThreadDescription(IntPtr hThread, out IntPtr ppszThreadDescription);

    /// <summary>取线程描述（便捷版：自动 LocalFree）；失败返回 null。</summary>
    public static string? GetThreadDescription(IntPtr hThread)
    {
        if (GetThreadDescription(hThread, out IntPtr p) < 0 || p == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(p);
        }
        finally
        {
            LocalFree(p);
        }
    }

    /// <summary>取线程描述（GetThreadDescription 的别名，自动 LocalFree）；失败返回 null。</summary>
    public static string? GetThreadDescriptionString(IntPtr hThread) => GetThreadDescription(hThread);

    // ════════════════════════════════ cfgmgr32（设备管理器，中断分流用） ════════════════════════════════

    /// <summary>按设备实例 ID 定位设备节点（DEVINST）；返回 CONFIGRET（CR_SUCCESS=0）。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmLocateDevNodeW(out IntPtr devInst, [MarshalAs(UnmanagedType.LPWStr)] string? deviceId, uint flags);

    /// <summary>取设备节点的第一个子节点；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Child", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmGetChild(out IntPtr child, IntPtr parent, uint flags);

    /// <summary>取设备节点的下一个同级节点；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Sibling", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmGetSibling(out IntPtr sibling, IntPtr devInst, uint flags);

    /// <summary>取设备节点实例 ID（写入 StringBuilder，bufferLen 为字符数）；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmGetDeviceIdW(IntPtr devInst, StringBuilder buffer, int bufferLen, uint flags);

    /// <summary>取设备节点状态（status/problem 位域）；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Status", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmGetDevNodeStatus(out uint status, out uint problem, IntPtr devInst, uint flags);

    /// <summary>禁用设备节点（重启设备以应用新设置前使用）；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Disable_DevNode", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmDisableDevNode(IntPtr devInst, uint flags);

    /// <summary>启用设备节点；返回 CONFIGRET。</summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Enable_DevNode", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmEnableDevNode(IntPtr devInst, uint flags);

    /// <summary>
    /// 读设备节点注册表属性（如 CM_DRP_ADDRESS=1 / CM_DRP_INSTALL_STATE 等）。
    /// buffer 传 IntPtr.Zero 时按 *length 返回所需字节数（CR_BUFFER_SMALL=26 属正常两段式查询）。
    /// 返回 CONFIGRET。
    /// </summary>
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Registry_PropertyW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int CmGetDevNodeRegistryPropertyW(IntPtr devInst, uint property, out uint regDataType, IntPtr buffer, ref int length, uint flags);

    // ════════════════════════════════ 结构体 ════════════════════════════════

    /// <summary>Windows FILETIME（自 1601-01-01 起 100ns 间隔）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    /// <summary>处理器编号（组号 + 组内编号）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESSOR_NUMBER
    {
        public ushort Group;
        public byte Number;
        public byte Reserved;
    }

    /// <summary>
    /// 组亲和。注意: 本机实测 GetThreadGroupAffinity 实际写入布局为【掩码在前】(offset 0 = KAFFINITY Mask)，
    /// 与官方 winnt.h 头文件顺序相反（Win32 常见怪癖），以实测为准。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GROUP_AFFINITY
    {
        public UIntPtr Mask;
        public ushort Group;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
    }

    /// <summary>本地唯一标识（特权 LUID）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    /// <summary>LUID + 属性（SE_PRIVILEGE_ENABLED 等）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LUID_AND_ATTRIBUTES
    {
        public LUID Luid;
        public uint Attributes;
    }

    /// <summary>令牌特权（单特权版，供 AdjustTokenPrivileges 使用）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public LUID_AND_ATTRIBUTES[] Privileges;
    }

    /// <summary>Toolhelp 进程条目（Unicode，对应 PROCESSENTRY32W）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    /// <summary>Toolhelp 进程条目（W 命名别名结构，与 PROCESSENTRY32 布局相同）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    /// <summary>Toolhelp 线程条目。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct THREADENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ThreadID;
        public uint th32OwnerProcessID;
        public int tpBasePri;
        public int tpDeltaPri;
        public uint dwFlags;
    }

    // ════════════════════════════════ 解码类型 ════════════════════════════════

    /// <summary>解码后的单个 CPU Set 条目（Type==CpuSetInformation）。</summary>
    public sealed record CpuSetRec(
        uint Id, ushort Group, byte LogicalProcessor, byte CoreIndex, byte LastLevelCacheIndex,
        byte NumaNodeIndex, byte EfficiencyClass, bool Parked, bool Allocated,
        bool AllocatedToTargetProcess, bool RealTime, byte SchedulingClass, ulong AllocationTag);

    /// <summary>GetLogicalProcessorInformationEx 的最小解析结果（LP 用全局编号 = 组号×64+组内编号）。</summary>
    public sealed record LogicalProcessorInfo(int[][] Cores, int[][] L3Slices, int[][] Packages, int GroupCount);

    // ════════════════════════════════ 解码与查询助手 ════════════════════════════════

    /// <summary>
    /// 解码 GetSystemCpuSetInformation 的原始缓冲区。仅返回 Type==CpuSetInformation(0) 的条目，遍历步长用 Size 字段。
    /// SYSTEM_CPU_SET_INFORMATION 布局（与官方 winnt.h 一致，含 Id==0 的系统集条目）：
    /// +0 Size(DWORD) +4 Type(DWORD) +8 Id(DWORD) +12 Group(WORD) +14 LogicalProcessorIndex(BYTE)
    /// +15 CoreIndex(BYTE) +16 LastLevelCacheIndex(BYTE) +17 NumaNodeIndex(BYTE)
    /// +18 EfficiencyClass(BYTE) +19 Flags(BYTE: bit0 Parked、bit1 Allocated、bit2 AllocatedToTargetProcess、bit3 RealTime)
    /// +20 SchedulingClass(BYTE，与 Reserved DWORD 同 union) +24 AllocationTag(DWORD64，仅在 Size>=32 时有效；
    /// 早期系统返回 Size=24 表示无 AllocationTag）。
    /// </summary>
    public static List<CpuSetRec> DecodeCpuSets(byte[] buffer)
    {
        var result = new List<CpuSetRec>();
        int off = 0;
        while (off + 8 <= buffer.Length)
        {
            uint size = BitConverter.ToUInt32(buffer, off);
            uint type = BitConverter.ToUInt32(buffer, off + 4);
            if (size < 8 || size > buffer.Length - off) break; // 防御损坏数据
            if (type == 0) // CpuSetInformation
            {
                uint id = BitConverter.ToUInt32(buffer, off + 8);
                ushort group = BitConverter.ToUInt16(buffer, off + 12);
                byte lpi = buffer[off + 14];
                byte core = buffer[off + 15];
                byte llc = buffer[off + 16];
                byte numa = buffer[off + 17];
                byte eff = buffer[off + 18];
                byte flags = buffer[off + 19];
                byte sched = buffer[off + 20];
                ulong tag = 0;
                if (size >= 32) tag = BitConverter.ToUInt64(buffer, off + 24);
                result.Add(new CpuSetRec(id, group, lpi, core, llc, numa, eff,
                    (flags & 0x01) != 0,  // bit0 Parked（停驻）
                    (flags & 0x02) != 0,  // bit1 Allocated（已分配）
                    (flags & 0x04) != 0,  // bit2 AllocatedToTargetProcess
                    (flags & 0x08) != 0,  // bit3 RealTime
                    sched, tag));
            }
            off += (int)size;
        }
        return result;
    }

    /// <summary>查询系统全部 CPU Set 的原始缓冲区（GetSystemCpuSetInformation 两段式）；失败返回 null。</summary>
    public static byte[]? QuerySystemCpuSets()
    {
        uint len = 0;
        if (!GetSystemCpuSetInformation(IntPtr.Zero, 0, out len, IntPtr.Zero, 0))
        {
            if ((uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER || len == 0) return null;
        }
        if (len == 0) return null;
        byte[] buf = new byte[len];
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            if (!GetSystemCpuSetInformation(pin.AddrOfPinnedObject(), len, out len, IntPtr.Zero, 0)) return null;
        }
        finally
        {
            pin.Free();
        }
        return buf;
    }

    /// <summary>
    /// 查询逻辑处理器关系（RelationAll）最小解析：
    /// RelationProcessorCore(0) → 物理核；RelationCache(2, Level=3) → L3 域；RelationPackage(3) → Socket；RelationGroup(4) → 组数。
    /// 失败返回 null。
    /// </summary>
    public static LogicalProcessorInfo? QueryLogicalProcessorInfo()
    {
        uint len = 0;
        if (!GetLogicalProcessorInformationEx(RelationAll, IntPtr.Zero, ref len))
        {
            if ((uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER || len == 0) return null;
        }
        if (len == 0) return null;
        byte[] buf = new byte[len];
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationAll, pin.AddrOfPinnedObject(), ref len)) return null;
        }
        finally
        {
            pin.Free();
        }
        return ParseLogicalProcessorInfo(buf, (int)len);
    }

    private static LogicalProcessorInfo? ParseLogicalProcessorInfo(byte[] buf, int length)
    {
        var cores = new List<int[]>();
        var l3 = new List<int[]>();
        var pkgs = new List<int[]>();
        int groups = 1;
        int stride = IntPtr.Size == 8 ? 16 : 12; // GROUP_AFFINITY 大小（x64:16 / x86:12，KAFFINITY 8 字节对齐）
        int off = 0;
        while (off + 8 <= length)
        {
            int rel = BitConverter.ToInt32(buf, off);
            uint size = BitConverter.ToUInt32(buf, off + 4);
            if (size < 8 || size > length - off) break;

            switch (rel)
            {
                case RelationProcessorCore: // 物理核：PROCESSOR_RELATIONSHIP GroupCount@+30, GroupMask[]@+32
                {
                    int gc = BitConverter.ToUInt16(buf, off + 30);
                    var lps = new List<int>();
                    for (int i = 0; i < gc; i++)
                    {
                        // 实测(本机): GROUP_AFFINITY 掩码在前 (offset 0..7 = KAFFINITY Mask, +8 = WORD Group)
                        int m = off + 32 + i * stride;
                        ulong mask = ReadKaffinity(buf, m);
                        ushort grp = BitConverter.ToUInt16(buf, m + 8);
                        for (int b = 0; b < 64; b++)
                            if ((mask & (1UL << b)) != 0) lps.Add(grp * 64 + b);
                    }
                    lps.Sort();
                    cores.Add(lps.ToArray());
                    break;
                }
                case RelationCache: // 缓存：Level@+8, Type@+16, GroupCount@+38, GroupMask[]@+40
                {
                    byte level = buf[off + 8];
                    uint cacheType = BitConverter.ToUInt32(buf, off + 16);
                    if (level == 3 && cacheType == 0 /* CacheUnified */)
                    {
                        int gc = BitConverter.ToUInt16(buf, off + 38);
                        var lps = new List<int>();
                        for (int i = 0; i < gc; i++)
                        {
                            int m = off + 40 + i * stride;
                            ulong mask = ReadKaffinity(buf, m);
                            ushort grp = BitConverter.ToUInt16(buf, m + 8);
                            for (int b = 0; b < 64; b++)
                                if ((mask & (1UL << b)) != 0) lps.Add(grp * 64 + b);
                        }
                        lps.Sort();
                        l3.Add(lps.ToArray());
                    }
                    break;
                }
                case RelationPackage: // 封装（Socket）：PROCESSOR_RELATIONSHIP GroupCount@+30, GroupMask[]@+32
                {
                    int gc = BitConverter.ToUInt16(buf, off + 30);
                    var lps = new List<int>();
                    for (int i = 0; i < gc; i++)
                    {
                        int m = off + 32 + i * stride;
                        ulong mask = ReadKaffinity(buf, m);
                        ushort grp = BitConverter.ToUInt16(buf, m + 8);
                        for (int b = 0; b < 64; b++)
                            if ((mask & (1UL << b)) != 0) lps.Add(grp * 64 + b);
                    }
                    lps.Sort();
                    pkgs.Add(lps.ToArray());
                    break;
                }
                case RelationGroup: // 组：ActiveGroupCount@+10
                {
                    int active = BitConverter.ToUInt16(buf, off + 10);
                    if (active > 0) groups = active;
                    break;
                }
            }
            off += (int)size;
        }
        if (cores.Count == 0) return null;
        return new LogicalProcessorInfo(cores.ToArray(), l3.ToArray(), pkgs.ToArray(), groups);
    }

    /// <summary>按平台指针宽度读 KAFFINITY（ULONG_PTR）掩码。</summary>
    private static ulong ReadKaffinity(byte[] buf, int off)
        => IntPtr.Size == 8 ? BitConverter.ToUInt64(buf, off) : BitConverter.ToUInt32(buf, off);

    // ════════════════════════════════ 特权与系统辅助 ════════════════════════════════

    /// <summary>
    /// 启用当前进程访问令牌中的特权（如 "SeSystemProfilePrivilege"）。
    /// AdjustTokenPrivileges 返回成功但 GetLastError==ERROR_NOT_ALL_ASSIGNED(1300)（令牌缺该特权）时返回 false。
    /// </summary>
    public static bool EnablePrivilege(string name)
    {
        if (!OpenProcessToken(new IntPtr(-1), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out IntPtr token))
            return false;
        try
        {
            if (!LookupPrivilegeValueW(null, name, out LUID luid)) return false;
            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Privileges = new[] { new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = SE_PRIVILEGE_ENABLED } }
            };
            if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero))
                return false;
            return Marshal.GetLastWin32Error() == 0; // 1300 = 令牌中无此特权
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// 设置系统 CPU 集掩码（NtSetSystemInformation class 168，8 字节小端位掩码）。
    /// bit=1 表示该 LP 对系统可用，bit=0 表示摘除（停驻/隔离）。需要管理员权限。
    /// 返回是否成功（NTSTATUS==0）。
    /// </summary>
    public static bool SetSystemCpuSetMask(ulong mask)
    {
        byte[] buf = BitConverter.GetBytes(mask); // 8 字节小端
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            return NtSetSystemInformation(SystemCpuSetMaskClass, pin.AddrOfPinnedObject(), (uint)buf.Length) == 0;
        }
        finally
        {
            pin.Free();
        }
    }

    // ════════════════════════════════ CPU Set 公开包装 ════════════════════════════════

    /// <summary>
    /// 设置进程默认 CPU Set（uint[] 便捷版，现代软亲和，跨组安全）。
    /// setIds 为 CPU Set ID 数组（对应 LogicalCpu.CpuSetId）；空数组 = 恢复系统默认。返回是否成功。
    /// </summary>
    public static bool SetProcessDefaultCpuSets(IntPtr hProcess, uint[] setIds)
    {
        if (setIds == null || setIds.Length == 0)
            return SetProcessDefaultCpuSetsNative(hProcess, null, 0);
        return SetProcessDefaultCpuSetsNative(hProcess, setIds, (uint)setIds.Length);
    }

    /// <summary>
    /// 设置进程默认 CPU Set（ulong[] 三参版，供热隔离服务使用）。
    /// setIds=null 或 count=0 表示恢复系统默认。返回是否成功。
    /// </summary>
    public static bool SetProcessDefaultCpuSets(IntPtr hProcess, ulong[]? setIds, uint count)
    {
        if (setIds == null || count == 0)
            return SetProcessDefaultCpuSetsNative(hProcess, null, 0);
        if (count > setIds.Length) count = (uint)setIds.Length;
        var ids = new uint[count];
        for (int i = 0; i < count; i++) ids[i] = checked((uint)setIds[i]);
        return SetProcessDefaultCpuSetsNative(hProcess, ids, count);
    }

    /// <summary>
    /// 设置线程所选 CPU Set（钉线程）。setIds 为 CPU Set ID 数组；空数组 = 清除选择（恢复线程默认）。
    /// 返回是否成功。
    /// </summary>
    public static bool SetThreadSelectedCpuSets(IntPtr hThread, uint[] setIds)
    {
        if (setIds == null || setIds.Length == 0)
            return SetThreadSelectedCpuSetsNative(hThread, null, 0);
        return SetThreadSelectedCpuSetsNative(hThread, setIds, (uint)setIds.Length);
    }

    /// <summary>
    /// 设置线程所选 CPU Set（ulong[] 三参版）。setIds=null 或 count=0 表示清除选择（恢复线程默认）。
    /// 返回是否成功。
    /// </summary>
    public static bool SetThreadSelectedCpuSets(IntPtr hThread, ulong[]? setIds, uint count)
    {
        if (setIds == null || count == 0)
            return SetThreadSelectedCpuSetsNative(hThread, null, 0);
        if (count > setIds.Length) count = (uint)setIds.Length;
        var ids = new uint[count];
        for (int i = 0; i < count; i++) ids[i] = checked((uint)setIds[i]);
        return SetThreadSelectedCpuSetsNative(hThread, ids, count);
    }

    /// <summary>
    /// 设置线程所选 CPU Set（uint[] 三参版）。setIds=null 或 count=0 表示清除选择（恢复线程默认）。
    /// 返回是否成功。
    /// </summary>
    public static bool SetThreadSelectedCpuSets(IntPtr hThread, uint[]? setIds, uint count)
    {
        if (setIds == null || count == 0)
            return SetThreadSelectedCpuSetsNative(hThread, null, 0);
        if (count > setIds.Length) count = (uint)setIds.Length;
        return SetThreadSelectedCpuSetsNative(hThread, setIds, count);
    }

    /// <summary>读取进程默认 CPU Set（两段式查询，读回验证用）。未设置时返回空数组；失败返回 false。</summary>
    public static bool GetProcessDefaultCpuSets(IntPtr hProcess, out uint[] setIds)
    {
        setIds = Array.Empty<uint>();
        uint required = 0;
        bool ok0 = GetProcessDefaultCpuSetsNative(hProcess, null, 0, out required);
        if (!ok0 && required == 0 && (uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER) return false;
        if (required == 0) return true;
        var buf = new uint[required];
        if (!GetProcessDefaultCpuSetsNative(hProcess, buf, required, out required)) return false;
        setIds = buf;
        return true;
    }

    /// <summary>读取进程默认 CPU Set（ulong[] 版，两段式查询）。未设置时返回空数组；失败返回 null 且 false。</summary>
    public static bool GetProcessDefaultCpuSets(IntPtr hProcess, out ulong[]? setIds)
    {
        uint required = 0;
        bool ok0 = GetProcessDefaultCpuSetsNative(hProcess, null, 0, out required);
        if (!ok0 && required == 0 && (uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
        {
            setIds = null;
            return false;
        }
        if (required == 0) { setIds = Array.Empty<ulong>(); return true; }
        var buf = new uint[required];
        if (!GetProcessDefaultCpuSetsNative(hProcess, buf, required, out required))
        {
            setIds = null;
            return false;
        }
        setIds = new ulong[buf.Length];
        for (int i = 0; i < buf.Length; i++) setIds[i] = buf[i];
        return true;
    }

    /// <summary>读取线程所选 CPU Set（两段式查询，读回验证用）。未设置时返回空数组；失败返回 false。</summary>
    public static bool GetThreadSelectedCpuSets(IntPtr hThread, out uint[] setIds)
    {
        setIds = Array.Empty<uint>();
        uint required = 0;
        bool ok0 = GetThreadSelectedCpuSetsNative(hThread, null, 0, out required);
        if (!ok0 && required == 0 && (uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER) return false;
        if (required == 0) return true;
        var buf = new uint[required];
        if (!GetThreadSelectedCpuSetsNative(hThread, buf, required, out required)) return false;
        setIds = buf;
        return true;
    }

    /// <summary>读取线程所选 CPU Set（ulong[] 版，两段式查询）。未设置时返回空数组；失败返回 null 且 false。</summary>
    public static bool GetThreadSelectedCpuSets(IntPtr hThread, out ulong[]? setIds)
    {
        uint required = 0;
        bool ok0 = GetThreadSelectedCpuSetsNative(hThread, null, 0, out required);
        if (!ok0 && required == 0 && (uint)Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
        {
            setIds = null;
            return false;
        }
        if (required == 0) { setIds = Array.Empty<ulong>(); return true; }
        var buf = new uint[required];
        if (!GetThreadSelectedCpuSetsNative(hThread, buf, required, out required))
        {
            setIds = null;
            return false;
        }
        setIds = new ulong[buf.Length];
        for (int i = 0; i < buf.Length; i++) setIds[i] = buf[i];
        return true;
    }

    // ════════════════════════════════ 其它辅助 ════════════════════════════════

    /// <summary>当前进程伪句柄（-1）。</summary>
    public static IntPtr CurrentProcessHandle => new IntPtr(-1);

    /// <summary>
    /// 枚举系统全部进程：(PID, 名称, 完整路径)。Toolhelp32 快照 + QueryFullProcessImageNameW；
    /// 受保护进程取不到路径时 path 为空串。
    /// </summary>
    public static IEnumerable<(int pid, string name, string path)> EnumerateProcesses()
    {
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == new IntPtr(-1)) yield break;
        try
        {
            var pe = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (!Process32First(snap, ref pe)) yield break;
            do
            {
                int pid = (int)pe.th32ProcessID;
                string path = "";
                IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(512);
                        uint cap = (uint)sb.Capacity;
                        if (QueryFullProcessImageNameW(h, 0, sb, ref cap)) path = sb.ToString();
                    }
                    finally
                    {
                        CloseHandle(h);
                    }
                }
                yield return (pid, pe.szExeFile ?? "", path);
            } while (Process32Next(snap, ref pe));
        }
        finally
        {
            CloseHandle(snap);
        }
    }

    /// <summary>轻量进程名快照：只 Toolhelp 名称、不 OpenProcess（热隔离 watcher 每 2 秒检查用）。</summary>
    public static List<string> EnumerateProcessNames()
    {
        var names = new List<string>(256);
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == new IntPtr(-1)) return names;
        try
        {
            var pe = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (Process32First(snap, ref pe))
            {
                do { names.Add(pe.szExeFile ?? ""); } while (Process32Next(snap, ref pe));
            }
        }
        finally { CloseHandle(snap); }
        return names;
    }

    /// <summary>
    /// 采样器专用的一次性进程快照：每个进程只 OpenProcess 一次，同时拿 名称 / 路径 / kernel+user 时间。
    /// 旧路径 = EnumerateProcesses（每进程 OpenProcess + QueryFullProcessImageName）+ 再 OpenProcess + GetProcessTimes。
    /// </summary>
    public static List<(int pid, string name, string path, long kernel, long user)> SnapshotProcessStats()
    {
        var list = new List<(int, string, string, long, long)>(256);
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == new IntPtr(-1)) return list;
        var sb = new StringBuilder(520);
        try
        {
            var pe = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (!Process32First(snap, ref pe)) return list;
            do
            {
                int pid = (int)pe.th32ProcessID;
                if (pid <= 4) continue;
                string path = "";
                long k = 0, u = 0;
                IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        sb.Clear();
                        uint cap = (uint)sb.Capacity;
                        if (QueryFullProcessImageNameW(h, 0, sb, ref cap)) path = sb.ToString();
                        GetProcessTimes(h, out _, out _, out k, out u);
                    }
                    finally { CloseHandle(h); }
                }
                list.Add((pid, pe.szExeFile ?? "", path, k, u));
            } while (Process32Next(snap, ref pe));
        }
        finally { CloseHandle(snap); }
        return list;
    }

    /// <summary>设置进程 IO 优先级（ProcessIoPriority=33，取值 IoPriorityVeryLow..IoPriorityHigh）；返回 NTSTATUS。</summary>
    public static int SetProcessIoPriority(IntPtr hProcess, uint priority)
    {
        byte[] buf = BitConverter.GetBytes(priority);
        GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            IntPtr p = pin.AddrOfPinnedObject();
            return NtSetInformationProcess(hProcess, ProcessIoPriority, p, (uint)buf.Length);
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>设置进程内存优先级（ProcessMemoryPriority=39，走 SetProcessInformation）；返回是否成功。</summary>
    public static bool SetProcessMemoryPriority(IntPtr hProcess, uint priority)
        => SetProcessInformation(hProcess, ProcessMemoryPriority, priority);

    /// <summary>
    /// 查询进程电源节流（效率模式）状态：GetProcessInformation(ProcessPowerThrottling=4)。
    /// control 含 EXECUTION_SPEED 位且 state 也含该位 = 当前处于 EcoQoS。
    /// 从未设置过的进程返回 Version=1, ControlMask=0, StateMask=0。
    /// </summary>
    public static bool GetProcessPowerThrottling(IntPtr hProcess, out uint controlMask, out uint stateMask)
    {
        int size = Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>();
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            var s = new PROCESS_POWER_THROTTLING_STATE { Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION };
            Marshal.StructureToPtr(s, buf, false);
            if (!GetProcessInformation(hProcess, ProcessPowerThrottling, buf, (uint)size))
            {
                controlMask = 0;
                stateMask = 0;
                return false;
            }
            var r = Marshal.PtrToStructure<PROCESS_POWER_THROTTLING_STATE>(buf);
            controlMask = r.ControlMask;
            stateMask = r.StateMask;
            return true;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>设置进程电源节流状态（原始掩码）；返回是否成功。</summary>
    public static bool SetProcessPowerThrottling(IntPtr hProcess, uint controlMask, uint stateMask)
    {
        int size = Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>();
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            var s = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = controlMask,
                StateMask = stateMask,
            };
            Marshal.StructureToPtr(s, buf, false);
            return SetProcessInformation(hProcess, ProcessPowerThrottling, buf, (uint)size);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>开启/关闭效率模式（EcoQoS = PROCESS_POWER_THROTTLING_EXECUTION_SPEED）。</summary>
    public static bool SetProcessEcoQoS(IntPtr hProcess, bool on)
        => SetProcessPowerThrottling(hProcess,
            PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            on ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0);

    /// <summary>
    /// 设置系统计时器分辨率（单位 100ns；如 5000 = 0.5ms）。set=true 时请求持久低分辨率，false 仅查询当前值。
    /// 失败抛出 InvalidOperationException（含 NTSTATUS）。
    /// </summary>
    public static void SetTimerResolution(uint desiredResolution, bool set)
    {
        int st = NtSetTimerResolution(desiredResolution, set, out _);
        if (st != 0)
            throw new InvalidOperationException($"NtSetTimerResolution 失败 NTSTATUS=0x{st:X8}");
    }
}
