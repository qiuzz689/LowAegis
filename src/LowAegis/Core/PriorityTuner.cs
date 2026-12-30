using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LowAegis.Core;

/// <summary>
/// EX 动态优先级接管（模块 C）。
/// Start: NoBoost 为 true 时对所有线程关闭动态优先级提升(先读现值, 幂等);
/// Tick(每秒): 按 ThreadTimes 增量计算窗口, 热点线程(增量 &gt; 窗口50%)调 THREAD_PRIORITY_HIGHEST,
///             非热点回落 THREAD_PRIORITY_NORMAL, 主线程最低保持 THREAD_PRIORITY_ABOVE_NORMAL;
/// Stop: 逆序恢复 boost 与优先级(记撤销列表), 线程已消失则跳过, 恢复失败记告警(含 TID)。
/// </summary>
public sealed class PriorityTuner
{
    private const int THREAD_PRIORITY_ERROR_RETURN = 0x7FFFFFFF;

    private sealed class ThreadStat
    {
        public long LastKernel, LastUser;
        public bool HasTimes;
        public int OrigPriority = int.MinValue; // 首次改优先级前的原始值
        public bool BoostDisabledByUs;
    }

    // 撤销项: Kind 0=优先级(Value=原优先级) 1=boost(Value=原禁用状态 0/1)
    private sealed record Undo(uint Tid, int Kind, int Value);

    private readonly object _lock = new();
    private readonly Dictionary<uint, ThreadStat> _stats = new();
    private readonly List<Undo> _undo = new();
    private Process? _proc;
    private bool _noBoost;
    private int _mainTid = -1;
    private bool _started;

    public void Start(Process p, Rule r)
    {
        if (p == null || r == null) return;
        if (_started) Stop(); // 重复 Start: 先恢复旧状态
        lock (_lock)
        {
            _proc = p;
            _noBoost = r.NoBoost;
            _mainTid = -1;
            _stats.Clear();
            _undo.Clear();
            _started = true;
        }

        try
        {
            var roles = ThreadRoles.Classify(p, r.Cpus);
            if (roles.Length > 0) lock (_lock) _mainTid = roles[0];
        }
        catch { /* 分类失败不阻断 */ }

        if (_noBoost)
        {
            try { DisableBoostForAll(); }
            catch (Exception ex) { L.Error($"关闭动态提升阶段异常 (PID={p.Id}): {ex.Message}"); }
        }
        SnapshotTimes();
    }

    /// <summary>每秒调用: 读 ThreadTimes 增量, 热点线程调高优先级, 非热点回落。</summary>
    public void Tick()
    {
        Process? p;
        lock (_lock)
        {
            if (!_started) return;
            p = _proc;
        }
        if (p == null) return;
        try
        {
            var tids = EnumerateTids(p.Id);
            if (tids.Length == 0) return;

            // 主线程消失则重判
            lock (_lock)
            {
                if (_mainTid <= 0 || Array.IndexOf(tids, (uint)_mainTid) < 0)
                {
                    try
                    {
                        var roles = ThreadRoles.Classify(p, Array.Empty<int>());
                        _mainTid = roles.Length > 0 ? roles[0] : -1;
                    }
                    catch { }
                }
            }

            // 读增量, 计算窗口
            var deltas = new Dictionary<uint, long>();
            long window = 0;
            foreach (var tid in tids)
            {
                var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, tid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (N.GetThreadTimes(h, out _, out _, out long k, out long u))
                    {
                        long delta = 0;
                        lock (_lock)
                        {
                            if (!_stats.TryGetValue(tid, out var s)) { s = new ThreadStat(); _stats[tid] = s; }
                            if (s.HasTimes) delta = k + u - s.LastKernel - s.LastUser;
                            s.LastKernel = k; s.LastUser = u; s.HasTimes = true;
                        }
                        if (delta > 0) { deltas[tid] = delta; window += delta; }
                    }
                }
                catch { }
                finally { N.CloseHandle(h); }
            }

            // 应用优先级(写前读现值, 幂等)
            int mainTid;
            lock (_lock) mainTid = _mainTid;
            foreach (var tid in tids)
            {
                try
                {
                    if (!deltas.TryGetValue(tid, out long d)) d = 0;
                    bool hot = window > 0 && d * 2 > window; // 增量 > 窗口 50%
                    int desired = hot ? N.THREAD_PRIORITY_HIGHEST
                        : (tid == (uint)mainTid ? N.THREAD_PRIORITY_ABOVE_NORMAL : N.THREAD_PRIORITY_NORMAL);

                    var h = N.OpenThread(N.THREAD_QUERY_INFORMATION | N.THREAD_SET_INFORMATION, false, tid);
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        int cur = N.GetThreadPriority(h);
                        if (cur == THREAD_PRIORITY_ERROR_RETURN || cur == desired) continue;
                        if (N.SetThreadPriority(h, desired))
                        {
                            lock (_lock)
                            {
                                if (!_stats.TryGetValue(tid, out var s)) { s = new ThreadStat(); _stats[tid] = s; }
                                if (s.OrigPriority == int.MinValue)
                                {
                                    s.OrigPriority = cur;
                                    _undo.Add(new Undo(tid, 0, cur));
                                }
                            }
                        }
                    }
                    finally { N.CloseHandle(h); }
                }
                catch (Exception ex)
                {
                    L.Error($"调整线程优先级异常 TID={tid} (PID={p.Id}): {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            L.Error($"动态优先级轮询异常 (PID={p.Id}): {ex.Message}");
        }
    }

    /// <summary>逆序恢复 boost 与优先级(撤销列表), 线程消失则跳过。</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (!_started) return;
            _started = false;
        }
        Process? p;
        lock (_lock) p = _proc;

        for (int i = _undo.Count - 1; i >= 0; i--)
        {
            var u = _undo[i];
            try
            {
                var h = N.OpenThread(N.THREAD_QUERY_INFORMATION | N.THREAD_SET_INFORMATION, false, u.Tid);
                if (h == IntPtr.Zero) continue; // 线程已退出, 无需恢复
                try
                {
                    bool ok = u.Kind == 1
                        ? N.SetThreadPriorityBoost(h, u.Value != 0)
                        : N.SetThreadPriority(h, u.Value);
                    if (!ok)
                        L.Warn($"恢复线程失败 TID={u.Tid} (PID={p?.Id}): {(u.Kind == 1 ? "boost" : "优先级")}");
                }
                finally { N.CloseHandle(h); }
            }
            catch (Exception ex)
            {
                L.Error($"恢复线程异常 TID={u.Tid} (PID={p?.Id}): {ex.Message}");
            }
        }

        lock (_lock)
        {
            _undo.Clear();
            _stats.Clear();
            _proc = null;
            _mainTid = -1;
        }
    }

    /// <summary>NoBoost: 对全部线程 SetThreadPriorityBoost(disable=true), 先读现值跳过已关闭的。</summary>
    private void DisableBoostForAll()
    {
        Process? p;
        lock (_lock) p = _proc;
        if (p == null) return;
        foreach (var tid in EnumerateTids(p.Id))
        {
            try
            {
                var h = N.OpenThread(N.THREAD_QUERY_INFORMATION | N.THREAD_SET_INFORMATION, false, tid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (!N.GetThreadPriorityBoost(h, out bool disabled)) continue;
                    if (!disabled)
                    {
                        if (N.SetThreadPriorityBoost(h, true))
                        {
                            lock (_lock)
                            {
                                if (!_stats.TryGetValue(tid, out var s)) { s = new ThreadStat(); _stats[tid] = s; }
                                s.BoostDisabledByUs = true;
                                _undo.Add(new Undo(tid, 1, 0));
                            }
                        }
                        else
                        {
                            L.Error($"关闭线程动态提升失败 TID={tid} (PID={p.Id})");
                        }
                    }
                }
                finally { N.CloseHandle(h); }
            }
            catch (Exception ex)
            {
                L.Error($"处理线程动态提升异常 TID={tid} (PID={p.Id}): {ex.Message}");
            }
        }
    }

    private void SnapshotTimes()
    {
        Process? p;
        lock (_lock) p = _proc;
        if (p == null) return;
        foreach (var tid in EnumerateTids(p.Id))
        {
            try
            {
                var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, tid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (N.GetThreadTimes(h, out _, out _, out long k, out long u))
                    {
                        lock (_lock)
                        {
                            if (!_stats.TryGetValue(tid, out var s)) { s = new ThreadStat(); _stats[tid] = s; }
                            s.LastKernel = k; s.LastUser = u; s.HasTimes = true;
                        }
                    }
                }
                finally { N.CloseHandle(h); }
            }
            catch { }
        }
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
}
