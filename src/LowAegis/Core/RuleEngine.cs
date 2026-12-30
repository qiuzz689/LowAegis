using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LowAegis.Core;

/// <summary>
/// 规则引擎（模块 C）。
/// 后台循环(1s): Toolhelp32 发现进程 → 匹配规则(Image/Path, Children 匹配父链) → 应用 → 回读复核 → 修复重放 → 主线程复核;
/// 状态机: Timing 0=持续 1=游戏时段 2=仅手动(ApplyNow); DelaySeconds 启动延迟; VerifySeconds 复核周期。
/// 所有写入先读现值(幂等); 撤销表 ConcurrentDictionary&lt;(pid,tid), UndoRecord&gt;(句柄按需重开);
/// 进程退出/规则失效/Pause/Stop/退出时逆序回滚全部撤销记录。每步 try/catch, 异常只影响该进程/线程。
/// </summary>
public sealed class RuleEngine : IDisposable
{
    // Cpu: 0低 1下 2中 3上 4高 5实时 → 进程优先级类
    private static readonly uint[] CpuClassMap =
        { N.IDLE_PRIORITY_CLASS, N.BELOW_NORMAL_PRIORITY_CLASS, N.NORMAL_PRIORITY_CLASS,
          N.ABOVE_NORMAL_PRIORITY_CLASS, N.HIGH_PRIORITY_CLASS, N.REALTIME_PRIORITY_CLASS };

    // ---- 类型 ----
    private enum UndoKind : byte
    {
        ProcessPriorityClass, ProcessIoPriority, ProcessMemoryPriority, ProcessGpuPriority,
        ProcessPowerThrottling,
        ProcessAffinityMask, ProcessDefaultCpuSets,
        ThreadSelectedCpuSets, ThreadIdealProcessor, ThreadHardAffinity
    }

    private sealed class UndoAction
    {
        public UndoKind Kind;
        public int OrigValue;    // 优先级类/Io/Memory/Gpu 原值; Gpu 原值未知时为 -1(回滚置 Normal=0)
        public ulong OrigMask;   // 亲和掩码原值
        public uint[]? OrigSets; // CPU 集原值(空数组=清除选择)
        public N.PROCESSOR_NUMBER OrigIdeal;
        public uint OrigPowerControl; // 效率模式原 ControlMask
        public uint OrigPowerState;   // 效率模式原 StateMask
    }

    private sealed class UndoRecord
    {
        public long Seq;
        public int Pid;
        public int Tid; // 0 = 进程级记录
        public readonly List<UndoAction> Actions = new();
    }

    private sealed class ProcessState
    {
        public int Pid;
        public string Image = "";
        public Rule? Rule;
        public string RuleSignature = "";
        public DateTime DiscoveredAt;
        public bool Applied;
        public int MainTid = -1, SecondTid = -1, ThirdTid = -1, FourthTid = -1;
        public int MainLp = -1, SecondLp = -1, ThirdLp = -1, FourthLp = -1;
        public int PrevMainTid = -1; // 防抖: 上次被替换掉的主线程 TID
        public PriorityTuner? Tuner;
        public DateTime LastVerify, LastReview;
        public bool HasVerify, VerifyOk;   // 回读校验状态（UI 显示）
        public int MismatchCount;
        public DateTime VerifyAt;
        public HashSet<uint> KnownTids = new();
    }

    /// <summary>规则运行态回读快照（供 UI 显示"已生效/待复核/不一致"）。</summary>
    public sealed record LiveStatus(string Image, int Pid, int MainTid, int MainLp,
        bool HasVerify, bool VerifiedOk, int MismatchCount, DateTime VerifyAt);

    /// <summary>当前所有已匹配进程的回读状态（按进程）。</summary>
    public List<LiveStatus> GetLiveStatus()
    {
        // UI 只读快照，不拿引擎的 _gate。否则引擎一轮调度持锁期间，页面刷新/切页会被整段阻塞。
        var snapshot = _liveSnapshot;
        return new List<LiveStatus>(snapshot);
    }

    /// <summary>在持有 _gate 时（引擎状态不变期间）发布一份不可变的状态快照给 UI。</summary>
    private void PublishLiveStatus()
    {
        var list = new List<LiveStatus>(_states.Count);
        foreach (var st in _states.Values)
        {
            if (st.Rule == null) continue;
            list.Add(new LiveStatus(st.Image, st.Pid, st.MainTid, st.MainLp,
                st.HasVerify, st.VerifyOk, st.MismatchCount, st.VerifyAt));
        }
        _liveSnapshot = list.ToArray();
    }

    private sealed class ProcEntry
    {
        public int Pid;
        public int ParentPid;
        public string Image = "";
    }

    private sealed class LogItem
    {
        public string Text = "";
        public int Level; // 0=Info 1=Warn 2=Error
    }

    // ---- 字段 ----
    private readonly CpuTopology _topology;
    private readonly RuleStore _store;
    private readonly ConcurrentDictionary<(int Pid, int Tid), UndoRecord> _undo = new();
    private readonly ConcurrentDictionary<int, ProcessState> _states = new();
    private volatile LiveStatus[] _liveSnapshot = Array.Empty<LiveStatus>();
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private volatile bool _paused;
    private volatile bool _gameRunningNow;
    private bool _disposed;
    private long _seq;

    /// <summary>应用/修复/回滚/告警事件(中文消息; 在锁外分发, 回调中可安全调用本类方法)。</summary>
    public event Action<string>? Message;

    /// <summary>当前是否有游戏进程运行(Timing=1 规则的时段门; 供 IsolationService 生命周期参考)。</summary>
    public bool GameRunning => _gameRunningNow;

    public RuleEngine(CpuTopology t, RuleStore store)
    {
        _topology = t ?? throw new ArgumentNullException(nameof(t));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>启动后台 1s 循环。</summary>
    public void Start()
    {
        if (_disposed) return;
        if (!_store.Watching) return;   // 总开关关闭：不启动循环（暂停时不会应用任何规则）
        lock (_gate)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => Loop(token));
        }
    }

    /// <summary>停止循环并逆序回滚全部撤销。</summary>
    public void Stop()
    {
        if (_disposed) return;
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            cts = _cts;
            loop = _loop;
        }
        if (cts == null) return;
        cts.Cancel();
        if (loop != null && Task.CurrentId != loop.Id) // 避免从 Message 回调内重入自等待
        {
            try { loop.Wait(TimeSpan.FromSeconds(10)); }
            catch { }
        }
        lock (_gate)
        {
            if (_cts == cts) { _cts = null; _loop = null; }
        }
        RollbackAll("调度停止");
    }

    /// <summary>暂停(true: 停止调度并逆序撤销全部; false: 恢复, 下一轮重新发现与应用)。</summary>
    public void Pause(bool p)
    {
        if (_disposed) return;
        lock (_gate)
        {
            if (_paused == p) return;
            _paused = p;
        }
        if (p) RollbackAll("调度暂停");
    }

    /// <summary>
    /// 立即全量应用一轮（忽略 Timing/DelaySeconds 门槛，手动档也应用）。
    /// 总开关 Store.Watching 关闭时不做任何事并返回 false —— 所有应用入口都受总开关限制。
    /// </summary>
    public bool ApplyNow()
    {
        if (_disposed || !_store.Watching) return false;
        RunOnePass(manual: true);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    // ---- 后台循环 ----
    private void Loop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!_paused) RunOnePass(manual: false);
                try { Task.Delay(1000, token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { break; }
            }
        }
        catch (Exception ex)
        {
            L.Error($"引擎循环异常: {ex.Message}");
        }
        finally
        {
            try { RollbackAll("引擎循环退出"); }
            catch { }
        }
    }

    private void RunOnePass(bool manual)
    {
        var log = new List<LogItem>();
        lock (_gate)
        {
            if (_disposed) return;
            PassCore(manual, log);
            PublishLiveStatus();
        }
        Flush(log);
    }

    private void PassCore(bool manual, List<LogItem> log)
    {
        if (!_store.Watching) return;   // 总开关关闭时，即使有残留轮次也不应用
        try
        {
            var procs = SnapshotProcesses();
            var byId = procs.ToDictionary(e => e.Pid);
            var live = procs.Select(e => e.Pid).ToHashSet();

            // 1) 清理已退出进程(回滚 + 清理状态表)
            foreach (var pid in _states.Keys.Where(p => !live.Contains(p)).ToList())
                RollbackProcess(pid, "进程已退出", log);

            // 2) 游戏时段(Timing=1 的门)
            bool gameRunning = DetectGameRunning(procs, byId);
            if (gameRunning != _gameRunningNow)
            {
                _gameRunningNow = gameRunning;
                log.Add(new LogItem
                {
                    Text = gameRunning ? "检测到游戏进程运行, 进入游戏时段" : "游戏进程已全部退出, 结束游戏时段",
                    Level = 0
                });
            }

            // 3) 逐进程匹配与应用/复核/修复/复核主线程
            bool needPath = AnyRuleNeedsPath();
            var pathCache = new Dictionary<int, string?>();
            foreach (var e in procs)
            {
                try
                {
                    Rule? rule = MatchRule(e, byId, pathCache, needPath);
                    if (rule == null)
                    {
                        if (_states.TryRemove(e.Pid, out _))
                            RollbackProcess(e.Pid, "规则不再匹配", log);
                        continue;
                    }
                    if (!manual)
                    {
                        if (rule.Timing == 2) continue; // 手动模式: 仅 ApplyNow 应用
                        if (rule.Timing == 1 && !gameRunning)
                        {
                            if (_states.TryRemove(e.Pid, out _))
                                RollbackProcess(e.Pid, "非游戏时段", log);
                            continue;
                        }
                    }
                    TickProcess(e, rule, manual, log);
                }
                catch (Exception ex)
                {
                    log.Add(new LogItem { Text = $"处理进程 {e.Image}(PID={e.Pid}) 异常: {ex}", Level = 2 });
                }
            }
        }
        catch (Exception ex)
        {
            log.Add(new LogItem { Text = $"引擎轮询异常: {ex.Message}", Level = 2 });
        }
    }

    // ---- 单进程状态机 ----
    private void TickProcess(ProcEntry e, Rule rule, bool manual, List<LogItem> log)
    {
        var st = _states.GetOrAdd(e.Pid, _ => new ProcessState { Pid = e.Pid, DiscoveredAt = DateTime.UtcNow });
        st.Image = e.Image;

        string sig = RuleSignature(rule);
        if (!ReferenceEquals(st.Rule, rule) || st.RuleSignature != sig)
        {
            // 规则变化: 回滚旧记录, 重置状态重新走延迟与应用
            RollbackProcess(e.Pid, "规则已变更", log);
            st = _states.GetOrAdd(e.Pid, _ => new ProcessState { Pid = e.Pid });
            st.Image = e.Image;
            st.Rule = rule;
            st.RuleSignature = sig;
            st.DiscoveredAt = DateTime.UtcNow;
        }

        if (!st.Applied)
        {
            // DelaySeconds 启动延迟; ApplyNow 跳过
            if (manual || DateTime.UtcNow - st.DiscoveredAt >= TimeSpan.FromSeconds(Math.Max(0, rule.DelaySeconds)))
            {
                ApplyProcess(e, rule, st, log);
                st.Applied = true;
                st.LastVerify = st.LastReview = DateTime.UtcNow;
            }
            return;
        }

        var now = DateTime.UtcNow;

        // Verify: 每 VerifySeconds 回读比对, 不符告警 + RepairGame 重放
        if (rule.VerifyGame && now - st.LastVerify >= TimeSpan.FromSeconds(Math.Max(1, rule.VerifySeconds)))
        {
            VerifyProcess(e, rule, st, log);
            st.LastVerify = now;
        }

        // ReviewLeads: 每 VerifySeconds 或检测到新线程时重判主线程
        if (NeedsLeadReview(rule))
        {
            bool newThreads = HasNewThreads(e.Pid, st);
            if (newThreads || now - st.LastReview >= TimeSpan.FromSeconds(Math.Max(1, rule.VerifySeconds)))
            {
                ReviewLeadsProcess(e, rule, st, log);
                st.LastReview = now;
            }
        }

        // 动态优先级接管(每秒)
        try { st.Tuner?.Tick(); }
        catch (Exception ex) { log.Add(new LogItem { Text = $"动态优先级异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
    }

    /// <summary>
    /// 只有真正配置了锚点/自动副核的规则才需要复核主线程与钉核线程。
    /// 后台分流规则没有锚点也没有钉核；默认 ReviewLeads=true 会每秒为每个后台进程
    /// （及其子进程）枚举系统全部线程，纯属浪费，并拖慢 UI 的状态回读。
    /// </summary>
    private static bool NeedsLeadReview(Rule rule) =>
        rule.ReviewLeads
        && (rule.First >= 0 || rule.Second >= 0 || rule.Third >= 0 || rule.Fourth >= 0 || rule.AutoSecond);

    // ---- 应用 ----
    private void ApplyProcess(ProcEntry e, Rule rule, ProcessState st, List<LogItem> log)
    {
        Process? p;
        try { p = Process.GetProcessById(e.Pid); }
        catch (Exception ex)
        {
            log.Add(new LogItem { Text = $"获取进程对象失败 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 });
            return;
        }

        IntPtr h = N.OpenProcess(N.PROCESS_SET_INFORMATION | N.PROCESS_SET_LIMITED_INFORMATION
                                 | N.PROCESS_QUERY_INFORMATION | N.PROCESS_QUERY_LIMITED_INFORMATION, false, e.Pid);
        if (h == IntPtr.Zero)
        {
            log.Add(new LogItem { Text = $"无法打开进程句柄 {e.Image}(PID={e.Pid})，跳过应用(可能权限不足)", Level = 1 });
            return;
        }
        try
        {
            int wrote = 0;

            // 1) 优先级类 (SetPriorityClass, 写前读现值)
            if (rule.Cpu >= 0 && rule.Cpu < CpuClassMap.Length)
            {
                try
                {
                    uint desired = CpuClassMap[rule.Cpu];
                    uint cur = N.GetPriorityClass(h);
                    if (cur == 0)
                        log.Add(new LogItem { Text = $"读取优先级类失败, 跳过该步 {e.Image}(PID={e.Pid})", Level = 1 });
                    else if (cur != desired)
                    {
                        if (N.SetPriorityClass(h, desired))
                        {
                            AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessPriorityClass, OrigValue = (int)cur });
                            wrote++;
                        }
                        else log.Add(new LogItem { Text = $"设置优先级类失败 {e.Image}(PID={e.Pid})", Level = 1 });
                    }
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置优先级类异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 2) Io 优先级 (NtSetInformationProcess, ProcessIoPriority=33)
            if (rule.Io >= 0 && rule.Io <= 3)
            {
                try
                {
                    if (N.NtQueryInformationProcess(h, N.ProcessIoPriority, out uint cur))
                    {
                        if (cur != (uint)rule.Io)
                        {
                            if (N.SetProcessIoPriority(h, (uint)rule.Io) == 0)
                            {
                                AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessIoPriority, OrigValue = (int)cur });
                                wrote++;
                            }
                            else log.Add(new LogItem { Text = $"设置 Io 优先级失败 {e.Image}(PID={e.Pid})", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"读取 Io 优先级失败, 跳过该步(幂等保护) {e.Image}(PID={e.Pid})", Level = 1 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置 Io 优先级异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 3) Memory 优先级 (SetProcessInformation, ProcessMemoryPriority=39)
            if (rule.Memory >= 0 && rule.Memory <= 5)
            {
                try
                {
                    if (N.GetProcessInformation(h, N.ProcessMemoryPriority, out uint cur))
                    {
                        if (cur != (uint)rule.Memory)
                        {
                            if (N.SetProcessMemoryPriority(h, (uint)rule.Memory))
                            {
                                AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessMemoryPriority, OrigValue = (int)cur });
                                wrote++;
                            }
                            else log.Add(new LogItem { Text = $"设置 Memory 优先级失败 {e.Image}(PID={e.Pid})", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"读取 Memory 优先级失败, 跳过该步(幂等保护) {e.Image}(PID={e.Pid})", Level = 1 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置 Memory 优先级异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 4) Gpu 优先级 (D3DKMT); Gpu=-1 跳过且不阻断其它步骤
            if (rule.Gpu >= 0 && rule.Gpu <= 5)
            {
                try
                {
                    if (N.D3DKMTGetProcessSchedulingPriorityClass(h, out uint cur) == 0)
                    {
                        if ((int)cur != rule.Gpu)
                        {
                            if (N.D3DKMTSetProcessSchedulingPriorityClass(h, (uint)rule.Gpu) == 0)
                            {
                                AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessGpuPriority, OrigValue = (int)cur });
                                wrote++;
                            }
                            else log.Add(new LogItem { Text = $"设置 Gpu 优先级失败 {e.Image}(PID={e.Pid})", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"GPU 调度优先级不可用（该进程没有 GPU 上下文或驱动不支持），跳过 {e.Image}(PID={e.Pid})", Level = 0 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置 Gpu 优先级异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 4b) 效率模式 EcoQoS (SetProcessInformation, ProcessPowerThrottling=4)
            // 后台成员默认开启；游戏规则默认关闭（应用时若发现开着会恢复为关闭）。
            {
                try
                {
                    if (N.GetProcessPowerThrottling(h, out uint ctrl, out uint state))
                    {
                        bool curOn = (ctrl & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0
                                  && (state & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0;
                        if (curOn != rule.EcoQoS)
                        {
                            if (N.SetProcessEcoQoS(h, rule.EcoQoS))
                            {
                                AddUndo(e.Pid, 0, new UndoAction
                                {
                                    Kind = UndoKind.ProcessPowerThrottling,
                                    OrigPowerControl = ctrl,
                                    OrigPowerState = state,
                                });
                                wrote++;
                            }
                            else log.Add(new LogItem { Text = $"设置效率模式失败 {e.Image}(PID={e.Pid})", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"读取效率模式失败, 跳过该步(幂等保护) {e.Image}(PID={e.Pid})", Level = 1 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置效率模式异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 5) 亲和: Strong → SetProcessAffinityMask(mask); 否则 → SetProcessDefaultCpuSets(Cpus 的 CPU set Id)
            if (rule.Cpus is { Length: > 0 })
            {
                try
                {
                    if (rule.Strong)
                    {
                        ulong mask = MaskOf(rule.Cpus);
                        if (mask != 0 && N.GetProcessAffinityMask(h, out UIntPtr procMask, out UIntPtr sysMask))
                        {
                            ulong expected = mask & sysMask.ToUInt64();
                            if (procMask.ToUInt64() != expected)
                            {
                                if (N.SetProcessAffinityMask(h, (UIntPtr)mask))
                                {
                                    AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessAffinityMask, OrigMask = procMask.ToUInt64() });
                                    wrote++;
                                }
                                else log.Add(new LogItem { Text = $"设置进程亲和失败 {e.Image}(PID={e.Pid})", Level = 1 });
                            }
                        }
                        else log.Add(new LogItem { Text = $"读取进程亲和失败, 跳过该步 {e.Image}(PID={e.Pid})", Level = 1 });
                    }
                    else
                    {
                        uint[] desired = DesiredSets(rule.Cpus);
                        if (desired.Length > 0 && N.GetProcessDefaultCpuSets(h, out uint[] curSets))
                        {
                            if (!SetsEqual(curSets, desired))
                            {
                                if (N.SetProcessDefaultCpuSets(h, desired))
                                {
                                    AddUndo(e.Pid, 0, new UndoAction { Kind = UndoKind.ProcessDefaultCpuSets, OrigSets = curSets });
                                    wrote++;
                                }
                                else log.Add(new LogItem { Text = $"设置进程默认 CPU 集失败 {e.Image}(PID={e.Pid})", Level = 1 });
                            }
                        }
                        else log.Add(new LogItem { Text = $"读取/计算进程默认 CPU 集失败, 跳过该步 {e.Image}(PID={e.Pid})", Level = 1 });
                    }
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置亲和异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 6) 钉线程(主 + 第二/三/四)
            PinLeads(e, rule, st, p, log);

            // 7) 动态优先级接管(仅首次；只给 NoBoost 规则开启)
            // v0.1.35: 旧版给每条规则（包括 22 个后台成员及其子进程）都创建 PriorityTuner。
            // 它的 Tick 每秒为每个进程枚举一次整机线程快照（实测一次约 45ms），叠加后把引擎线程
            // 推到约 60% 单核。后台规则不需要每秒调整线程优先级；只有 "关动态提升 + 热点线程动态调优"
            // 的 NoBoost 规则才应启用。
            if (rule.NoBoost && st.Tuner == null)
            {
                var tuner = new PriorityTuner();
                try
                {
                    tuner.Start(p, rule);
                    st.Tuner = tuner;
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"启动动态优先级接管失败 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
            }

            // 8) 记录当前线程集合(新线程检测)
            RefreshKnownTids(e.Pid, st);

            log.Add(new LogItem
            {
                Text = $"已应用规则 [{rule.Name}] → {e.Image}(PID={e.Pid})，主线程 TID={st.MainTid}"
                       + (wrote > 0 ? $"，写入 {wrote} 项" : "，全部一致无需写入"),
                Level = 0
            });
            st.HasVerify = false;     // 刚应用/修复 → 等下一次回读复核
            st.MismatchCount = 0;
        }
        finally { N.CloseHandle(h); }
    }

    // ---- 钉线程 ----
    private void PinLeads(ProcEntry e, Rule rule, ProcessState st, Process p, List<LogItem> log)
    {
        if (rule.First < 0 && rule.Second < 0 && rule.Third < 0 && rule.Fourth < 0 && !rule.AutoSecond) return;
        int[] roles;
        try { roles = ThreadRoles.Classify(p, rule.Cpus); }
        catch (Exception ex)
        {
            log.Add(new LogItem { Text = $"线程角色分类失败 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 });
            return;
        }

        st.MainTid = roles.Length > 0 ? roles[0] : -1;
        st.SecondTid = roles.Length > 1 ? roles[1] : -1;
        st.ThirdTid = roles.Length > 2 ? roles[2] : -1;
        st.FourthTid = roles.Length > 3 ? roles[3] : -1;

        // 主线程 → First (Pin=false 也做 CPU 集 + Ideal 软钉, Pin=true 额外硬绑)
        st.MainLp = -1;
        if (st.MainTid > 0 && LpOk(rule, rule.First))
        {
            if (PinThread(e.Pid, st.MainTid, rule.First, rule.Pin, rule.IdealOnly, log))
                st.MainLp = rule.First;
        }

        // AutoSecond: Second 未指定时自动取最优的另一物理核
        int secondLp = rule.Second;
        if (rule.AutoSecond && secondLp < 0 && rule.First >= 0)
            secondLp = AutoSecondLp(rule.First);

        // 第二/三/四线程 → Second/Third/Fourth (PinSecondary 才钉)
        st.SecondLp = -1; st.ThirdLp = -1; st.FourthLp = -1;
        if (rule.PinSecondary)
        {
            PinLead(e.Pid, st.SecondTid, secondLp, rule, ref st.SecondLp, log);
            PinLead(e.Pid, st.ThirdTid, rule.Third, rule, ref st.ThirdLp, log);
            PinLead(e.Pid, st.FourthTid, rule.Fourth, rule, ref st.FourthLp, log);
        }
        else if (rule.IdealSecondary)
        {
            // v0.1.25: 不钉核，只设 Ideal 软提示（SetThreadIdealProcessorEx）；主线程的硬钉不受影响
            PinIdealLead(e.Pid, st.SecondTid, secondLp, rule, ref st.SecondLp, log);
            PinIdealLead(e.Pid, st.ThirdTid, rule.Third, rule, ref st.ThirdLp, log);
            PinIdealLead(e.Pid, st.FourthTid, rule.Fourth, rule, ref st.FourthLp, log);
        }
    }

    /// <summary>只设 Ideal（软提示）：不设 CPU 集、不设硬亲和。用于「副/三/四 只设 Ideal」。</summary>
    private void PinIdealLead(int pid, int tid, int lp, Rule rule, ref int stLp, List<LogItem> log)
    {
        if (tid <= 0 || !LpOk(rule, lp)) return;
        if (PinThread(pid, tid, lp, hard: false, idealOnly: true, log))
            stLp = lp;
    }

    private void PinLead(int pid, int tid, int lp, Rule rule, ref int stLp, List<LogItem> log)
    {
        if (tid <= 0 || !LpOk(rule, lp)) return;
        if (PinThread(pid, tid, lp, rule.PinSecondary, rule.IdealOnly, log))
            stLp = lp;
    }

    private bool LpOk(Rule rule, int lp)
    {
        if (lp < 0 || lp >= _topology.Cpus.Length) return false;
        if (rule.Cpus is { Length: > 0 } && Array.IndexOf(rule.Cpus, lp) < 0) return false;
        return true;
    }

    /// <summary>
    /// 钉线程: SetThreadSelectedCpuSets({setId}) → SetThreadIdealProcessorEx(PROCESSOR_NUMBER) →
    /// hard 时 SetThreadAffinityMask(1&lt;&lt;lp)。每步成功记撤销(原值), 失败逆序回滚本次步骤并告警(含 TID)。
    /// </summary>
    private bool PinThread(int pid, int tid, int lp, bool hard, bool idealOnly, List<LogItem> log)
    {
        var done = new List<UndoAction>();
        IntPtr h = N.OpenThread(N.THREAD_SET_INFORMATION | N.THREAD_SET_LIMITED_INFORMATION | N.THREAD_QUERY_LIMITED_INFORMATION, false, (uint)tid);
        if (h == IntPtr.Zero)
        {
            log.Add(new LogItem { Text = $"钉线程失败: 无法打开线程 PID={pid} TID={tid}", Level = 2 });
            return false;
        }
        try
        {
            var cpu = CpuOf(lp);
            if (cpu == null)
            {
                log.Add(new LogItem { Text = $"钉线程失败: LP{lp} 不在拓扑内 PID={pid} TID={tid}", Level = 2 });
                return false;
            }

            // 1) 选中 CPU 集
            if (!idealOnly)
            {
                try
                {
                    if (N.GetThreadSelectedCpuSets(h, out uint[] cur))
                    {
                        uint[] desired = { cpu.CpuSetId };
                        if (!SetsEqual(cur, desired))
                        {
                            if (N.SetThreadSelectedCpuSets(h, desired))
                                done.Add(new UndoAction { Kind = UndoKind.ThreadSelectedCpuSets, OrigSets = cur });
                            else log.Add(new LogItem { Text = $"设置线程 CPU 集失败 PID={pid} TID={tid}", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"读取线程 CPU 集失败, 跳过该步 PID={pid} TID={tid}", Level = 1 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置线程 CPU 集异常 PID={pid} TID={tid}: {ex.Message}", Level = 2 }); }
            }

            // 2) Ideal 处理器
            try
            {
                var desired = new N.PROCESSOR_NUMBER { Group = (ushort)cpu.Group, Number = (byte)(cpu.Index % 64) };
                if (N.GetThreadIdealProcessorEx(h, out var curPn))
                {
                    if (curPn.Group != desired.Group || curPn.Number != desired.Number)
                    {
                        if (N.SetThreadIdealProcessorEx(h, ref desired, out var prev))
                            done.Add(new UndoAction { Kind = UndoKind.ThreadIdealProcessor, OrigIdeal = prev });
                        else log.Add(new LogItem { Text = $"设置线程 Ideal 处理器失败 PID={pid} TID={tid}", Level = 1 });
                    }
                }
                else log.Add(new LogItem { Text = $"读取线程 Ideal 处理器失败, 跳过该步 PID={pid} TID={tid}", Level = 1 });
            }
            catch (Exception ex) { log.Add(new LogItem { Text = $"设置线程 Ideal 处理器异常 PID={pid} TID={tid}: {ex.Message}", Level = 2 }); }

            // 3) 硬绑 (hard → SetThreadAffinityMask(1<<lp))
            if (hard && !idealOnly)
            {
                try
                {
                    if (cpu.Group != 0)
                    {
                        log.Add(new LogItem { Text = $"多处理器组暂不支持硬绑, 跳过该步 PID={pid} TID={tid}", Level = 1 });
                    }
                    else if (N.GetThreadGroupAffinity(h, out var ga))
                    {
                        ulong desiredMask = 1UL << (cpu.Index % 64);
                        if (ga.Mask.ToUInt64() != desiredMask)
                        {
                            if (N.SetThreadAffinityMask(h, (UIntPtr)desiredMask) != UIntPtr.Zero)
                                done.Add(new UndoAction { Kind = UndoKind.ThreadHardAffinity, OrigMask = ga.Mask.ToUInt64() });
                            else log.Add(new LogItem { Text = $"设置线程硬绑亲合失败 PID={pid} TID={tid}", Level = 1 });
                        }
                    }
                    else log.Add(new LogItem { Text = $"读取线程组亲和失败, 跳过该步 PID={pid} TID={tid}", Level = 1 });
                }
                catch (Exception ex) { log.Add(new LogItem { Text = $"设置线程硬绑亲和异常 PID={pid} TID={tid}: {ex.Message}", Level = 2 }); }
            }

            if (done.Count > 0)
            {
                var rec = _undo.GetOrAdd((pid, tid), _ => new UndoRecord { Pid = pid, Tid = tid });
                lock (rec)
                {
                    rec.Seq = Interlocked.Increment(ref _seq);
                    rec.Actions.AddRange(done);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            RollbackActions(pid, tid, done, log); // 失败逆序回滚本次已成功步骤
            log.Add(new LogItem { Text = $"钉线程失败 PID={pid} TID={tid}: {ex.Message}", Level = 2 });
            return false;
        }
        finally { N.CloseHandle(h); }
    }

    // ---- 复核 ----
    private void VerifyProcess(ProcEntry e, Rule rule, ProcessState st, List<LogItem> log)
    {
        var mismatches = new List<string>();

        IntPtr h = N.OpenProcess(N.PROCESS_QUERY_INFORMATION | N.PROCESS_QUERY_LIMITED_INFORMATION, false, e.Pid);
        if (h == IntPtr.Zero)
        {
            log.Add(new LogItem { Text = $"复核跳过: 无法打开进程 {e.Image}(PID={e.Pid})", Level = 1 });
            return;
        }
        try
        {
            if (rule.Cpu >= 0 && rule.Cpu < CpuClassMap.Length)
            {
                uint cur = N.GetPriorityClass(h);
                if (cur != 0 && cur != CpuClassMap[rule.Cpu])
                    mismatches.Add($"优先级类 期望0x{CpuClassMap[rule.Cpu]:X} 实际0x{cur:X}");
            }
            if (rule.Io >= 0 && rule.Io <= 3)
            {
                if (N.NtQueryInformationProcess(h, N.ProcessIoPriority, out uint v))
                {
                    if (v != (uint)rule.Io) mismatches.Add($"Io优先级 期望{rule.Io} 实际{v}");
                }
                else mismatches.Add("Io优先级 无法读取");
            }
            if (rule.Memory >= 0 && rule.Memory <= 5)
            {
                if (N.GetProcessInformation(h, N.ProcessMemoryPriority, out uint v))
                {
                    if (v != (uint)rule.Memory) mismatches.Add($"Memory优先级 期望{rule.Memory} 实际{v}");
                }
                else mismatches.Add("Memory优先级 无法读取");
            }
            if (rule.Gpu >= 0 && rule.Gpu <= 5)
            {
                if (N.D3DKMTGetProcessSchedulingPriorityClass(h, out uint v) == 0)
                {
                    if ((int)v != rule.Gpu) mismatches.Add($"Gpu优先级 期望{rule.Gpu} 实际{v}");
                }
                // 读不到（C000000D 等）= 该进程没有 GPU 上下文 / 驱动不支持此查询，属正常情况：
                // 不记为不一致，避免每轮复核触发无意义的修复重放与日志刷屏。
            }
            {
                if (N.GetProcessPowerThrottling(h, out uint ctrl, out uint state))
                {
                    bool curOn = (ctrl & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0
                              && (state & N.PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0;
                    if (curOn != rule.EcoQoS)
                        mismatches.Add($"效率模式 期望{(rule.EcoQoS ? "开" : "关")} 实际{(curOn ? "开" : "关")}");
                }
                else mismatches.Add("效率模式 无法读取");
            }
            if (rule.Cpus is { Length: > 0 })
            {
                if (rule.Strong)
                {
                    ulong mask = MaskOf(rule.Cpus);
                    if (mask != 0 && N.GetProcessAffinityMask(h, out UIntPtr pm, out UIntPtr sm))
                    {
                        ulong expected = mask & sm.ToUInt64();
                        if (pm.ToUInt64() != expected)
                            mismatches.Add($"进程亲和 期望0x{expected:X} 实际0x{pm.ToUInt64():X}");
                    }
                    else mismatches.Add("进程亲和 无法读取");
                }
                else
                {
                    uint[] desired = DesiredSets(rule.Cpus);
                    if (desired.Length > 0 && N.GetProcessDefaultCpuSets(h, out uint[] cur))
                    {
                        if (!SetsEqual(cur, desired)) mismatches.Add("进程默认CPU集 与期望不符");
                    }
                    else mismatches.Add("进程默认CPU集 无法读取");
                }
            }
        }
        finally { N.CloseHandle(h); }

        // 钉线程回读: GetThreadSelectedCpuSets / GetThreadIdealProcessorEx / GetThreadGroupAffinity
        VerifyLead(e.Pid, st.MainTid, st.MainLp, rule.Pin, rule.IdealOnly, "主", mismatches);
        if (rule.PinSecondary)
        {
            VerifyLead(e.Pid, st.SecondTid, st.SecondLp, rule.PinSecondary, rule.IdealOnly, "第二", mismatches);
            VerifyLead(e.Pid, st.ThirdTid, st.ThirdLp, rule.PinSecondary, rule.IdealOnly, "第三", mismatches);
            VerifyLead(e.Pid, st.FourthTid, st.FourthLp, rule.PinSecondary, rule.IdealOnly, "第四", mismatches);
        }
        else if (rule.IdealSecondary)
        {
            // v0.1.25: 只复核 Ideal（不查 CPU 集/硬亲和）
            VerifyLead(e.Pid, st.SecondTid, st.SecondLp, false, true, "第二", mismatches);
            VerifyLead(e.Pid, st.ThirdTid, st.ThirdLp, false, true, "第三", mismatches);
            VerifyLead(e.Pid, st.FourthTid, st.FourthLp, false, true, "第四", mismatches);
        }

        st.HasVerify = true;
        st.VerifyOk = mismatches.Count == 0;
        st.MismatchCount = mismatches.Count;
        st.VerifyAt = DateTime.UtcNow;

        if (mismatches.Count == 0) return;

        foreach (var m in mismatches)
            log.Add(new LogItem { Text = $"复核不一致 [{rule.Name}] {e.Image}(PID={e.Pid}): {m}", Level = 1 });

        if (rule.RepairGame)
        {
            log.Add(new LogItem { Text = $"执行修复重放 [{rule.Name}] {e.Image}(PID={e.Pid})", Level = 1 });
            try { ApplyProcess(e, rule, st, log); }
            catch (Exception ex) { log.Add(new LogItem { Text = $"修复重放异常 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 }); }
        }
    }

    private void VerifyLead(int pid, int tid, int lp, bool hard, bool idealOnly, string role, List<string> mismatches)
    {
        if (tid <= 0 || lp < 0) return;
        var cpu = CpuOf(lp);
        if (cpu == null) return;
        var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, (uint)tid);
        if (h == IntPtr.Zero)
        {
            mismatches.Add($"{role}线程 TID={tid} 已消失");
            return;
        }
        try
        {
            if (!idealOnly)
            {
                if (N.GetThreadSelectedCpuSets(h, out uint[] sets))
                {
                    if (!SetsEqual(sets, new[] { cpu.CpuSetId })) mismatches.Add($"{role}线程 TID={tid} CPU集不符");
                }
                else mismatches.Add($"{role}线程 TID={tid} CPU集无法读取");
            }
            if (N.GetThreadIdealProcessorEx(h, out var pn))
            {
                var expected = new N.PROCESSOR_NUMBER { Group = (ushort)cpu.Group, Number = (byte)(cpu.Index % 64) };
                if (pn.Group != expected.Group || pn.Number != expected.Number)
                    mismatches.Add($"{role}线程 TID={tid} Ideal不符 期望({expected.Group},{expected.Number}) 实际({pn.Group},{pn.Number})");
            }
            else mismatches.Add($"{role}线程 TID={tid} Ideal无法读取");
            if (hard && !idealOnly && cpu.Group == 0)
            {
                if (N.GetThreadGroupAffinity(h, out var ga))
                {
                    ulong want = 1UL << (cpu.Index % 64);
                    if (ga.Mask.ToUInt64() != want) mismatches.Add($"{role}线程 TID={tid} 硬绑亲合不符");
                }
                else mismatches.Add($"{role}线程 TID={tid} 硬绑亲和无法读取");
            }
        }
        finally { N.CloseHandle(h); }
    }

    // ---- 主线程复核(ReviewLeads) ----
    private void ReviewLeadsProcess(ProcEntry e, Rule rule, ProcessState st, List<LogItem> log)
    {
        Process? p;
        try { p = Process.GetProcessById(e.Pid); }
        catch { return; }
        int[] roles;
        try { roles = ThreadRoles.Classify(p, rule.Cpus); }
        catch (Exception ex)
        {
            log.Add(new LogItem { Text = $"主线程复核分类失败 {e.Image}(PID={e.Pid}): {ex.Message}", Level = 2 });
            return;
        }
        if (roles.Length == 0) return;

        int adjustments = 0;

        // 主线程漂移: TID 变化 → 撤销旧钉, 重钉新主线程
        int newMain = roles[0];
        if (newMain != st.MainTid)
        {
            bool mainAlive = st.MainTid > 0 && ThreadAlive(e.Pid, st.MainTid);
            if (mainAlive && newMain == st.PrevMainTid)
            {
                log.Add(new LogItem
                {
                    Text = $"主线程复核: {e.Image}(PID={e.Pid}) 主线程在 TID={st.MainTid} 与 TID={newMain} 间反复, 本轮不调整(防抖)",
                    Level = 1
                });
            }
            else
            {
                int old = st.MainTid;
                UndoTid(e.Pid, old, log);
                if (st.MainLp >= 0 && PinThread(e.Pid, newMain, st.MainLp, rule.Pin, rule.IdealOnly, log))
                {
                    st.PrevMainTid = old;
                    log.Add(new LogItem
                    {
                        Text = $"主线程漂移: {e.Image}(PID={e.Pid}) 主线程 TID {old}→{newMain} 已重钉到 LP{st.MainLp}",
                        Level = 0
                    });
                }
                else
                {
                    log.Add(new LogItem { Text = $"主线程漂移: {e.Image}(PID={e.Pid}) 主线程 TID {old}→{newMain} 重钉失败, 下轮再试", Level = 1 });
                }
                st.MainTid = newMain;
                adjustments++;
            }
        }

        // 被钉线程消失 → 从分类结果挑替补重钉; 每阶段最多调整一条(防抖动)
        if (adjustments == 0 && TryReplaceLead(e.Pid, rule, st, roles, log))
            adjustments++;
    }

    private bool TryReplaceLead(int pid, Rule rule, ProcessState st, int[] roles, List<LogItem> log)
    {
        var leads = new (int Tid, int Lp, string Role)[]
        {
            (st.SecondTid, st.SecondLp, "第二"),
            (st.ThirdTid, st.ThirdLp, "第三"),
            (st.FourthTid, st.FourthLp, "第四"),
        };
        for (int i = 0; i < leads.Length; i++)
        {
            var (tid, lp, role) = leads[i];
            if (tid <= 0 || lp < 0) continue;
            if (ThreadAlive(pid, tid)) continue; // 还在, 本轮不动
            UndoTid(pid, tid, log);
            int replacement = roles.Skip(1)
                .FirstOrDefault(t => t > 0 && t != st.MainTid && t != st.SecondTid && t != st.ThirdTid && t != st.FourthTid);
            if (replacement > 0 && PinThread(pid, replacement, lp, rule.PinSecondary,
                    rule.IdealOnly || (!rule.PinSecondary && rule.IdealSecondary), log))
            {
                SetLeadField(st, i, replacement);
                log.Add(new LogItem
                {
                    Text = $"线程复核: {st.Image}(PID={pid}) {role}线程 TID {tid} 消失, 替补 TID={replacement} 已重钉到 LP{lp}",
                    Level = 0
                });
            }
            else
            {
                SetLeadField(st, i, -1);
                log.Add(new LogItem
                {
                    Text = $"线程复核: {st.Image}(PID={pid}) {role}线程 TID={tid} 已消失{(replacement > 0 ? ", 替补钉失败" : ", 无可用替补")}",
                    Level = 1
                });
            }
            return true; // 每阶段最多调整一条
        }
        return false;
    }

    private static void SetLeadField(ProcessState st, int index, int tid)
    {
        switch (index)
        {
            case 0: st.SecondTid = tid; break;
            case 1: st.ThirdTid = tid; break;
            case 2: st.FourthTid = tid; break;
        }
    }

    // ---- 回滚 ----
    private void RollbackProcess(int pid, string reason, List<LogItem> log)
    {
        _states.TryGetValue(pid, out var st);
        var records = _undo.Where(kv => kv.Key.Pid == pid).ToList();
        int n = 0;
        foreach (var kv in records.OrderByDescending(kv => kv.Value.Seq))
        {
            RollbackRecord(kv.Value, log);
            _undo.TryRemove(kv.Key, out _);
            n++;
        }
        try { st?.Tuner?.Stop(); }
        catch (Exception ex) { log.Add(new LogItem { Text = $"停止动态优先级接管异常 PID={pid}: {ex.Message}", Level = 2 }); }
        _states.TryRemove(pid, out _);
        if (n > 0 || st != null)
            log.Add(new LogItem { Text = $"回滚 {st?.Image ?? "PID=" + pid}(PID={pid})：{reason}，撤销 {n} 条记录", Level = 0 });
    }

    private void RollbackAll(string reason)
    {
        var log = new List<LogItem>();
        lock (_gate)
        {
            foreach (var pid in _states.Keys.ToList())
                RollbackProcess(pid, reason, log);
            PublishLiveStatus();
        }
        Flush(log);
    }

    private void UndoTid(int pid, int tid, List<LogItem> log)
    {
        if (tid <= 0) return;
        if (_undo.TryGetValue((pid, tid), out var rec))
        {
            RollbackRecord(rec, log);
            _undo.TryRemove((pid, tid), out _);
            log.Add(new LogItem { Text = $"撤销线程 TID={tid} 的钉核记录 (PID={pid})", Level = 0 });
        }
    }

    private void RollbackRecord(UndoRecord rec, List<LogItem> log)
    {
        for (int i = rec.Actions.Count - 1; i >= 0; i--)
        {
            var a = rec.Actions[i];
            try
            {
                if (rec.Tid == 0)
                {
                    ApplyUndoToProcess(rec.Pid, a, log);
                }
                else
                {
                    var h = N.OpenThread(N.THREAD_SET_INFORMATION | N.THREAD_SET_LIMITED_INFORMATION | N.THREAD_QUERY_INFORMATION, false, (uint)rec.Tid);
                    if (h == IntPtr.Zero)
                    {
                        log.Add(new LogItem { Text = $"回滚跳过: 线程不可用 PID={rec.Pid} TID={rec.Tid}", Level = 1 });
                        continue;
                    }
                    try { ApplyUndoToThread(h, a, rec.Pid, rec.Tid, log); }
                    finally { N.CloseHandle(h); }
                }
            }
            catch (Exception ex)
            {
                log.Add(new LogItem { Text = $"回滚异常 PID={rec.Pid} TID={rec.Tid} 步骤={a.Kind}: {ex.Message}", Level = 2 });
            }
        }
    }

    private void ApplyUndoToProcess(int pid, UndoAction a, List<LogItem> log)
    {
        var h = N.OpenProcess(N.PROCESS_SET_INFORMATION | N.PROCESS_SET_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero)
        {
            log.Add(new LogItem { Text = $"回滚跳过: 进程句柄不可用 PID={pid}", Level = 1 });
            return;
        }
        try
        {
            bool ok = true;
            switch (a.Kind)
            {
                case UndoKind.ProcessPriorityClass:
                    ok = N.SetPriorityClass(h, (uint)a.OrigValue);
                    break;
                case UndoKind.ProcessIoPriority:
                    ok = N.SetProcessIoPriority(h, (uint)a.OrigValue) == 0;
                    break;
                case UndoKind.ProcessMemoryPriority:
                    ok = N.SetProcessMemoryPriority(h, (uint)a.OrigValue);
                    break;
                case UndoKind.ProcessGpuPriority:
                    ok = N.D3DKMTSetProcessSchedulingPriorityClass(h, (uint)(a.OrigValue >= 0 ? a.OrigValue : 0)) == 0;
                    break;
                case UndoKind.ProcessPowerThrottling:
                    ok = N.SetProcessPowerThrottling(h, a.OrigPowerControl, a.OrigPowerState);
                    break;
                case UndoKind.ProcessAffinityMask:
                    ok = N.SetProcessAffinityMask(h, (UIntPtr)a.OrigMask);
                    break;
                case UndoKind.ProcessDefaultCpuSets:
                    if (a.OrigSets != null)
                        ok = N.SetProcessDefaultCpuSets(h, a.OrigSets); // 空数组 = 恢复系统默认
                    else
                        log.Add(new LogItem { Text = $"回滚跳过: 无原 CPU 集可回滚 PID={pid}", Level = 1 });
                    break;
            }
            if (!ok) log.Add(new LogItem { Text = $"回滚失败 PID={pid} 步骤={a.Kind}", Level = 2 });
        }
        finally { N.CloseHandle(h); }
    }

    private void ApplyUndoToThread(IntPtr h, UndoAction a, int pid, int tid, List<LogItem> log)
    {
        bool ok = true;
        switch (a.Kind)
        {
            case UndoKind.ThreadSelectedCpuSets:
                if (a.OrigSets != null)
                    ok = N.SetThreadSelectedCpuSets(h, a.OrigSets); // 空数组 = 清除选择
                else
                    log.Add(new LogItem { Text = $"回滚跳过: 无原线程 CPU 集可回滚 PID={pid} TID={tid}", Level = 1 });
                break;
            case UndoKind.ThreadIdealProcessor:
            {
                var pn = a.OrigIdeal;
                ok = N.SetThreadIdealProcessorEx(h, ref pn, out _);
                break;
            }
            case UndoKind.ThreadHardAffinity:
                ok = N.SetThreadAffinityMask(h, (UIntPtr)a.OrigMask) != UIntPtr.Zero;
                break;
        }
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            string extra = a.Kind == UndoKind.ThreadHardAffinity ? $" mask=0x{a.OrigMask:X}" : "";
            log.Add(new LogItem { Text = $"回滚失败 PID={pid} TID={tid} 步骤={a.Kind}{extra} Win32Err={err}", Level = 2 });
        }
    }

    private void RollbackActions(int pid, int tid, List<UndoAction> actions, List<LogItem> log)
    {
        for (int i = actions.Count - 1; i >= 0; i--)
        {
            var a = actions[i];
            var h = N.OpenThread(N.THREAD_SET_INFORMATION | N.THREAD_SET_LIMITED_INFORMATION | N.THREAD_QUERY_INFORMATION, false, (uint)tid);
            if (h == IntPtr.Zero)
            {
                log.Add(new LogItem { Text = $"钉线程回滚跳过: 线程句柄不可用 PID={pid} TID={tid}", Level = 1 });
                continue;
            }
            try { ApplyUndoToThread(h, a, pid, tid, log); }
            catch (Exception ex) { log.Add(new LogItem { Text = $"钉线程回滚失败 PID={pid} TID={tid} 步骤={a.Kind}: {ex.Message}", Level = 2 }); }
            finally { N.CloseHandle(h); }
        }
    }

    private void AddUndo(int pid, int tid, UndoAction action)
    {
        var rec = _undo.GetOrAdd((pid, tid), _ => new UndoRecord { Pid = pid, Tid = tid });
        lock (rec)
        {
            rec.Seq = Interlocked.Increment(ref _seq);
            rec.Actions.Add(action);
        }
    }

    // ---- 进程发现与规则匹配 ----
    private static List<ProcEntry> SnapshotProcesses()
    {
        var list = new List<ProcEntry>();
        var snap = N.CreateToolhelp32Snapshot(N.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return list;
        try
        {
            var pe = new N.PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<N.PROCESSENTRY32>() };
            if (N.Process32First(snap, ref pe))
            {
                do
                {
                    if (pe.th32ProcessID == 0) continue;
                    list.Add(new ProcEntry
                    {
                        Pid = (int)pe.th32ProcessID,
                        ParentPid = (int)pe.th32ParentProcessID,
                        Image = pe.szExeFile ?? ""
                    });
                } while (N.Process32Next(snap, ref pe));
            }
        }
        catch { }
        finally { N.CloseHandle(snap); }
        return list;
    }

    private Rule? MatchRule(ProcEntry e, Dictionary<int, ProcEntry> byId, Dictionary<int, string?> pathCache, bool needPath)
    {
        Rule? r = FirstMatch(_store.Games, e, byId, pathCache, needPath);
        return r ?? FirstMatch(_store.Background, e, byId, pathCache, needPath);
    }

    private static Rule? FirstMatch(List<Rule> rules, ProcEntry e, Dictionary<int, ProcEntry> byId,
        Dictionary<int, string?> pathCache, bool needPath)
    {
        List<Rule> snapshot;
        try { snapshot = rules.Where(r => r != null && r.Enabled).OrderBy(r => r.Order).ToList(); }
        catch { snapshot = new List<Rule>(); }

        foreach (var rule in snapshot)
        {
            if (DirectMatch(rule, e, pathCache, needPath)) return rule;
            if (rule.Children)
            {
                // 子进程匹配父链
                var visited = new HashSet<int> { e.Pid };
                int cur = e.ParentPid;
                while (cur != 0 && visited.Add(cur) && byId.TryGetValue(cur, out var parent))
                {
                    if (DirectMatch(rule, parent, pathCache, needPath)) return rule;
                    cur = parent.ParentPid;
                }
            }
        }
        return null;
    }

    private static bool DirectMatch(Rule rule, ProcEntry e, Dictionary<int, string?> pathCache, bool needPath)
    {
        if (rule.Image.Length > 0 && NormImage(rule.Image) == NormImage(e.Image)) return true;
        if (rule.Path.Length > 0 && needPath)
        {
            if (!pathCache.TryGetValue(e.Pid, out var full))
            {
                try { full = N.QueryFullProcessImageName(e.Pid); }
                catch { full = null; }
                pathCache[e.Pid] = full;
            }
            if (full != null && PathMatch(full, rule.Path)) return true;
        }
        return false;
    }

    private static string NormImage(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        string n = Path.GetFileName(s.Trim());
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.ToLowerInvariant();
    }

    private static bool PathMatch(string full, string want)
    {
        if (string.IsNullOrWhiteSpace(want)) return false;
        string w = want.Trim();
        if (w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return string.Equals(full, w, StringComparison.OrdinalIgnoreCase);
        string dir = w.EndsWith("\\") || w.EndsWith("/") ? w : w + "\\";
        return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
    }

    private bool DetectGameRunning(List<ProcEntry> procs, Dictionary<int, ProcEntry> byId)
    {
        try
        {
            List<Rule> games;
            try { games = _store.Games.Where(r => r != null && r.Enabled).ToList(); }
            catch { return _gameRunningNow; }
            if (games.Count == 0) return false;
            var pathCache = new Dictionary<int, string?>();
            bool needPath = games.Any(g => g.Path.Length > 0);
            foreach (var e in procs)
                if (FirstMatch(games, e, byId, pathCache, needPath) != null)
                    return true;
        }
        catch { }
        return false;
    }

    private bool AnyRuleNeedsPath()
    {
        try
        {
            return _store.Games.Any(r => r != null && r.Enabled && r.Path.Length > 0)
                || _store.Background.Any(r => r != null && r.Enabled && r.Path.Length > 0);
        }
        catch { return false; }
    }

    private static string RuleSignature(Rule r)
    {
        return string.Join("|",
            r.Id, r.Name, r.Image, r.Path, r.Enabled, r.Children, r.Order,
            string.Join(",", r.Cpus),
            r.First, r.Second, r.Third, r.Fourth,
            r.Cpu, r.Memory, r.Io, r.Gpu,
            r.Pin, r.PinSecondary, r.Strong, r.NoBoost, r.IdealOnly, r.AutoSecond, r.IdealSecondary, r.EcoQoS,
            r.Mode, r.Timing, r.DelaySeconds, r.VerifySeconds, r.VerifyGame, r.RepairGame, r.ReviewLeads);
    }

    // ---- 拓扑/工具辅助 ----
    private LogicalCpu? CpuOf(int lp)
    {
        try { return _topology.Cpus.FirstOrDefault(c => c.Index == lp); }
        catch { return null; }
    }

    private uint[] DesiredSets(int[] lps)
    {
        var ids = new List<uint>();
        foreach (var lp in lps)
        {
            var cpu = CpuOf(lp);
            if (cpu != null) ids.Add(cpu.CpuSetId);
        }
        return ids.Distinct().OrderBy(x => x).ToArray();
    }

    private static ulong MaskOf(int[] lps)
    {
        ulong m = 0;
        foreach (var lp in lps)
            if (lp >= 0 && lp < 64) m |= 1UL << lp;
        return m;
    }

    private static bool SetsEqual(uint[] a, uint[] b)
    {
        if (a == null || b == null) return false;
        if (a.Length != b.Length) return false;
        var sa = new HashSet<uint>(a);
        return b.All(sa.Contains);
    }

    private int AutoSecondLp(int firstLp)
    {
        try
        {
            int[] best = _topology.BestPhysicalCores(2, new[] { firstLp });
            if (best.Length > 0)
            {
                int[] lps = _topology.PhysicalCoreLps(best[0]);
                if (lps.Length > 0) return lps[0];
            }
        }
        catch { }
        return -1;
    }

    private static bool ThreadAlive(int pid, int tid)
    {
        if (pid <= 0 || tid <= 0) return false;
        var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, (uint)tid);
        if (h == IntPtr.Zero) return false;
        N.CloseHandle(h);
        return true;
    }

    private static uint[] EnumerateTids(int pid)
    {
        var list = new List<uint>();
        var snap = N.CreateToolhelp32Snapshot(N.TH32CS_SNAPTHREAD, (uint)pid);
        if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return Array.Empty<uint>();
        try
        {
            var te = new N.THREADENTRY32 { dwSize = (uint)Marshal.SizeOf<N.THREADENTRY32>() };
            if (N.Thread32First(snap, ref te))
            {
                do
                {
                    if (te.th32OwnerProcessID == (uint)pid && te.th32ThreadID != 0) list.Add(te.th32ThreadID);
                } while (N.Thread32Next(snap, ref te));
            }
        }
        catch { }
        finally { N.CloseHandle(snap); }
        return list.ToArray();
    }

    private static void RefreshKnownTids(int pid, ProcessState st)
    {
        try { st.KnownTids = new HashSet<uint>(EnumerateTids(pid)); }
        catch { }
    }

    private static bool HasNewThreads(int pid, ProcessState st)
    {
        try
        {
            var cur = EnumerateTids(pid);
            bool isNew = st.KnownTids.Count > 0 && cur.Any(t => !st.KnownTids.Contains(t));
            st.KnownTids = new HashSet<uint>(cur);
            return isNew;
        }
        catch { return false; }
    }

    private void Flush(List<LogItem> log)
    {
        foreach (var item in log)
        {
            try
            {
                switch (item.Level)
                {
                    case 0: L.Info(item.Text); break;
                    case 1: L.Warn(item.Text); break;
                    default: L.Error(item.Text); break;
                }
                Message?.Invoke(item.Text);
            }
            catch { }
        }
    }
}
