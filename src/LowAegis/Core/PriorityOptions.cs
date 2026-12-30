using System;

namespace LowAegis.Core;

/// <summary>
/// v0.1.32: 优先级/效率模式的界面档位与内部数值映射。
/// 四个优先级均支持「保持原值」= -1（不修改该项）。
/// CPU/GPU: -1 保持原值, 0 空闲, 1 低于正常, 2 正常, 3 高于正常, 4 高（不再提供 5=实时）。
/// 内存: -1 保持原值, 1 极低, 2 低, 3 中, 4 低于正常, 5 正常。
/// IO: -1 保持原值, 0 极低, 1 低, 2 正常, 3 高（需权限）。
/// </summary>
public static class PriorityOptions
{
    public static readonly string[] Cpu = { "保持原值", "空闲", "低于正常", "正常", "高于正常", "高" };
    public static readonly string[] Gpu = { "保持原值", "空闲", "低于正常", "正常", "高于正常", "高" };
    public static readonly string[] Memory = { "保持原值", "极低", "低", "中", "低于正常", "正常" };
    public static readonly string[] Io = { "保持原值", "极低", "低", "正常", "高（需权限）" };

    // ---- 组合框索引 ↔ Rule 字段值 ----
    // CPU/GPU: 索引 0 = 保持原值(-1)，索引 1..5 = 值 0..4。
    public static int CpuToIndex(int value) => value < 0 ? 0 : Math.Min(value, 4) + 1;
    public static int IndexToCpu(int index) => index <= 0 ? -1 : Math.Min(index - 1, 4);
    public static int GpuToIndex(int value) => value < 0 ? 0 : Math.Min(value, 4) + 1;
    public static int IndexToGpu(int index) => index <= 0 ? -1 : Math.Min(index - 1, 4);

    // 内存: 索引 0 = -1；索引 1..5 = 值 1..5。旧配置若为 0 显示为「极低」(Windows 最低档为 1)。
    public static int MemoryToIndex(int value) => value < 1 ? (value == 0 ? 1 : 0) : Math.Min(value, 5);
    public static int IndexToMemory(int index) => index <= 0 ? -1 : Math.Min(index, 5);

    // IO: 索引 0 = -1；索引 1..4 = 值 0..3。
    public static int IoToIndex(int value) => value < 0 ? 0 : Math.Min(value, 3) + 1;
    public static int IndexToIo(int index) => index <= 0 ? -1 : Math.Min(index - 1, 3);

    // ---- 显示文案 ----
    public static string CpuLabel(int value) => Cpu[Math.Clamp(CpuToIndex(value), 0, Cpu.Length - 1)];
    public static string GpuLabel(int value) => Gpu[Math.Clamp(GpuToIndex(value), 0, Gpu.Length - 1)];
    public static string MemoryLabel(int value) => Memory[Math.Clamp(MemoryToIndex(value), 0, Memory.Length - 1)];
    public static string IoLabel(int value) => Io[Math.Clamp(IoToIndex(value), 0, Io.Length - 1)];

    /// <summary>v0.1.33: 四个优先级取“可设置的最高档”：CPU/GPU 高(4)，内存 正常(5)，IO 高=3。</summary>
    public static void ApplyHighest(Rule r)
    {
        r.Cpu = IndexToCpu(Cpu.Length - 1);
        r.Gpu = IndexToGpu(Gpu.Length - 1);
        r.Memory = IndexToMemory(Memory.Length - 1);
        r.Io = IndexToIo(Io.Length - 1);
    }

    /// <summary>后台成员列表里的一行摘要。</summary>
    public static string Summary(Rule r) =>
        $"CPU:{CpuLabel(r.Cpu)} GPU:{GpuLabel(r.Gpu)} 内存:{MemoryLabel(r.Memory)} IO:{IoLabel(r.Io)} 效率:{(r.EcoQoS ? "开" : "关")}";
}
