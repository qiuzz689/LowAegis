using System;
using System.Collections.Generic;
using LowAegis.Core;

namespace LowAegis.App;

/// <summary>
/// 进程 CPU 占用采样：GetProcessTimes 两次差值 / 墙钟时间（单核满载 = 100%）。
/// v0.1.24: 用 N.SnapshotProcessStats 一次快照同时拿 名称/路径/kernel+user 时间（每个进程只 OpenProcess 一次，旧版两次）。
/// </summary>
public sealed class ProcessSampler
{
    public sealed record Entry(string Name, int Pid, string Path, double CpuPercent);

    private readonly Dictionary<int, (long k, long u)> _prev = new();
    private long _prevTicks;

    public List<Entry> Sample()
    {
        long now = DateTime.UtcNow.Ticks;
        long delta = Math.Max(1, now - _prevTicks);
        _prevTicks = now;

        var snap = N.SnapshotProcessStats();
        var list = new List<Entry>(snap.Count);
        var seen = new HashSet<int>(snap.Count);
        foreach (var (pid, name, path, k, u) in snap)
        {
            double pct = 0;
            if (_prev.TryGetValue(pid, out var p))
                pct = Math.Round((k + u - p.k - p.u) / (double)delta * 100.0, 1);
            _prev[pid] = (k, u);
            seen.Add(pid);
            list.Add(new Entry(name, pid, path, Math.Max(0, pct)));
        }

        // 清掉已退出进程的采样状态（免得字典只增不减）
        if (_prev.Count > seen.Count)
        {
            var dead = new List<int>();
            foreach (var key in _prev.Keys) if (!seen.Contains(key)) dead.Add(key);
            foreach (var d in dead) _prev.Remove(d);
        }
        return list;
    }
}
