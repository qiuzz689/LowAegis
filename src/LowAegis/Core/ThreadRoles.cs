using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LowAegis.Core;

/// <summary>
/// 线程角色分类（模块 C）。
/// 用 Toolhelp32 枚举进程线程: 启动时间(线程创建时间)最早的为主线程;
/// 其余线程按名称关键词加权 + TotalProcessorTime 降序取前 3 个, 作为第二/三/四关键线程。
/// 关键词加权: render/draw(提前, 权重3) &gt; main/game(2) &gt; worker(1) &gt; 无(0);
/// 同权重下 IdealProcessor 落在 candidateLps 内的线程优先, 再按 CPU 时间降序。
/// </summary>
public static class ThreadRoles
{
    private sealed class ThreadInfo
    {
        public uint Tid;
        public long Creation = long.MaxValue; // 100ns; 读取失败时排到最后
        public long TotalTime;               // kernel + user (100ns)
        public string Name = "";
        public int KeywordScore;             // 3=render/draw 2=main/game 1=worker 0=无
        public bool InCandidateSet;
    }

    /// <summary>
    /// 分类线程角色, 返回 [mainTid, secondTid?, thirdTid?, fourthTid?], 最多 4 项按可用性截断;
    /// 只包含仍在进程内的 TID。
    /// </summary>
    public static int[] Classify(Process p, int[] candidateLps)
    {
        if (p == null) return Array.Empty<int>();
        try
        {
            var all = Enumerate(p, candidateLps);
            if (all.Count == 0) return Array.Empty<int>();

            // 主线程: StartTime(创建时间) 最早
            var main = all.OrderBy(t => t.Creation).ThenBy(t => t.Tid).First();
            var result = new List<int>(4) { (int)main.Tid };

            // 第二/三/四关键线程: 关键词加权提前, 同档按候选集/CPU 时间排序
            foreach (var t in all.Where(t => t.Tid != main.Tid)
                                 .OrderByDescending(t => t.KeywordScore)
                                 .ThenByDescending(t => t.InCandidateSet)
                                 .ThenByDescending(t => t.TotalTime)
                                 .ThenBy(t => t.Tid)
                                 .Take(3))
                result.Add((int)t.Tid);

            // 只返回还在进程内的 TID
            return result.Where(tid => IsAlive(p.Id, tid)).ToArray();
        }
        catch
        {
            return Array.Empty<int>();
        }
    }

    private static List<ThreadInfo> Enumerate(Process p, int[] candidateLps)
    {
        var list = new List<ThreadInfo>();
        var snap = N.CreateToolhelp32Snapshot(N.TH32CS_SNAPTHREAD, (uint)p.Id);
        if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return list;
        try
        {
            var te = new N.THREADENTRY32 { dwSize = (uint)Marshal.SizeOf<N.THREADENTRY32>() };
            if (!N.Thread32First(snap, ref te)) return list;
            do
            {
                if (te.th32OwnerProcessID != (uint)p.Id || te.th32ThreadID == 0) continue;
                var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, te.th32ThreadID);
                if (h == IntPtr.Zero) continue;
                try
                {
                    var info = new ThreadInfo { Tid = te.th32ThreadID };
                    if (N.GetThreadTimes(h, out long creation, out _, out long kernel, out long user))
                    {
                        info.Creation = creation;
                        info.TotalTime = kernel + user;
                    }
                    info.Name = N.GetThreadDescription(h) ?? "";
                    info.KeywordScore = KeywordScore(info.Name);
                    if (N.GetThreadIdealProcessorEx(h, out var pn))
                        info.InCandidateSet = candidateLps != null && candidateLps.Length > 0
                            && Array.IndexOf(candidateLps, pn.Group * 64 + pn.Number) >= 0;
                    list.Add(info);
                }
                catch { /* 单线程失败不影响整体 */ }
                finally { N.CloseHandle(h); }
            } while (N.Thread32Next(snap, ref te));
        }
        catch { }
        finally { N.CloseHandle(snap); }
        return list;
    }

    private static int KeywordScore(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        var l = name.ToLowerInvariant();
        if (l.Contains("render") || l.Contains("draw")) return 3; // 渲染类线程提前
        if (l.Contains("main") || l.Contains("game")) return 2;
        if (l.Contains("worker")) return 1;
        return 0;
    }

    private static bool IsAlive(int pid, int tid)
    {
        if (pid <= 0 || tid <= 0) return false;
        var h = N.OpenThread(N.THREAD_QUERY_LIMITED_INFORMATION, false, (uint)tid);
        if (h == IntPtr.Zero) return false;
        N.CloseHandle(h);
        return true;
    }
}
