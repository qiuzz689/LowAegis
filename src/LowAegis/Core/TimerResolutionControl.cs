using System;

namespace LowAegis.Core;

/// <summary>
/// 系统计时器分辨率（100ns 单位）：NtQueryTimerResolution 读回当前 / NtSetTimerResolution 请求或释放。
/// NtSetTimerResolution(desired, TRUE) 是"请求"：系统取所有请求里最细的值作为 CurrentResolution；
/// 想改成更粗的值必须先释放本进程旧请求（FALSE）再请求新的。
/// </summary>
public static class TimerResolutionControl
{
    /// <summary>本进程当前持有的请求（100ns）；0 = 未持有。</summary>
    public static uint CurrentRequestU { get; private set; }

    /// <summary>读当前系统计时器分辨率：finest = 可请求的最细值，coarsest = 最粗值，current = 现在生效的值（都是 100ns）。</summary>
    public static (uint finestU, uint coarsestU, uint currentU) Query()
    {
        int st = N.NtQueryTimerResolution(out uint maxU, out uint minU, out uint curU);
        if (st != 0)
            throw new InvalidOperationException($"NtQueryTimerResolution 失败 NTSTATUS=0x{st:X8}");
        // 实测: MaximumResolution=156250 (15.625ms 最粗), MinimumResolution=5000 (0.5ms 最细)
        return (minU, maxU, curU);
    }

    public static uint QueryCurrent() => Query().currentU;

    /// <summary>
    /// 应用目标分辨率（100ns；0 = 释放本进程请求，回到系统默认）。
    /// 先释放旧请求，再请求新值，最后 NtQueryTimerResolution 回读并返回 current。
    /// 目标 == 当前已持有的请求时直接回读。
    /// </summary>
    public static uint Apply(uint desiredU)
    {
        if (desiredU == CurrentRequestU)
            return QueryCurrent();

        if (CurrentRequestU != 0)
        {
            N.NtSetTimerResolution(CurrentRequestU, false, out _);
            CurrentRequestU = 0;
        }
        if (desiredU != 0)
        {
            int st = N.NtSetTimerResolution(desiredU, true, out _);
            if (st != 0)
                throw new InvalidOperationException($"NtSetTimerResolution 失败 NTSTATUS=0x{st:X8}");
            CurrentRequestU = desiredU;
        }
        return QueryCurrent();
    }

    /// <summary>释放本进程的计时器请求（0 = 不请求）。</summary>
    public static uint Release() => Apply(0);
}
