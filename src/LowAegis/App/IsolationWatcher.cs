using System;
using System.Linq;
using System.Windows.Forms;
using LowAegis.Core;

namespace LowAegis.App;

/// <summary>
/// 热隔离生命周期：仅当【总开关 Watching 开启】且"标记游戏"名单里某个进程【正在运行】且热隔离已启用（IsoArmed）时，
/// 才把 Store.IsoCores 保存的核心从系统 CPU 集摘除（class168）；标记进程全部退出 / 总开关暂停 → 自动释放。
/// 没游戏运行 → 绝不隔离。核心选择由热隔离页的「保存并应用」持久化（暂停时只保存，不会激活）。
/// </summary>
public sealed class IsolationWatcher : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private bool _active;
    private int[] _lastReserved = Array.Empty<int>();

    public IsolationWatcher()
    {
        _timer.Tick += (_, _) => Tick();
    }

    public void Start() => _timer.Start();

    public void Tick()
    {
        try
        {
            var iso = Program.Isolation;
            if (iso == null) return;

            var marked = (Program.Store.Marked ?? "")
                .Split(new[] { ',', '，', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();

            var reserved = Program.Store.IsoCores ?? Array.Empty<int>();
            // 总开关 Watching 是总闸：暂停时绝不摘核（已激活的会在 else 分支立即释放）
            bool armed = Program.Store.Watching && Program.Store.IsoArmed && reserved.Length > 0;

            // 只有 armed 时才查进程（未武装/暂停的常见情况跳过枚举）。
            // v0.1.24: 只用 Toolhelp 进程名（不 OpenProcess），命中即停。
            bool anyGame = false;
            if (armed && marked.Length > 0)
            {
                var wanted = new HashSet<string>(marked, StringComparer.OrdinalIgnoreCase);
                foreach (var nm in N.EnumerateProcessNames())
                {
                    if (wanted.Contains(nm)) { anyGame = true; break; }
                }
            }

            if (armed && anyGame)
            {
                if (!_active || !reserved.SequenceEqual(_lastReserved))
                {
                    var (ok, msg) = iso.ActivateDynamic(reserved);
                    if (ok)
                    {
                        _active = true;
                        _lastReserved = reserved;
                        L.Info($"动态隔离已自动激活（保留 {reserved.Length} 个逻辑处理器；标记名单 {marked.Length} 项）");
                    }
                    else
                    {
                        L.Warn("动态隔离自动激活失败: " + msg);
                    }
                }
            }
            else if (_active || iso.IsDynamicActive)
            {
                // 标记进程全部退出 / 已关闭热隔离 → 释放
                var (ok, msg) = iso.ReleaseDynamic();
                L.Info(ok ? "动态隔离已自动释放" : "动态隔离释放失败: " + msg);
                _active = false;
                _lastReserved = Array.Empty<int>();
            }
        }
        catch (Exception ex)
        {
            L.Warn("隔离生命周期检查异常: " + ex.Message);
        }
    }

    public void Dispose() => _timer.Dispose();
}
