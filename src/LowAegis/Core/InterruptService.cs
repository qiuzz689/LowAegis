using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace LowAegis.Core;

/// <summary>硬件分流设备条目（中断亲和掩码 / 策略 / MSI / 优先级）。</summary>
public sealed record IntDevice(string InstanceId, string Name, ulong? CurrentMask, uint? CurrentPolicy,
    bool? Msi, int? Priority)
{
    public string MaskText => CurrentMask is ulong m ? $"0x{m:X}" : "默认";
    public string PolicyText => CurrentPolicy switch { null => "默认", 4 => "指定核(4)", uint p => p.ToString() };
    public string MsiText => Msi switch { true => "开", false => "关", null => "—" };
    public string PriorityText => Priority switch
    {
        null => "未设", 1 => "低(1)", 2 => "中(2)", 3 => "高(3)", 4 => "关键(4)", int p => p.ToString()
    };
}

/// <summary>对设备要应用的更改：null = 不改；Priority -1 = 清除；Mask 0 = 清除（恢复默认范围）。</summary>
public sealed record IntApply(bool? Msi, int? Priority, ulong? Mask)
{
    public bool IsEmpty => Msi == null && Priority == null && Mask == null;
}

/// <summary>
/// 硬件分流（设备中断亲和）。
/// 只允许经过保守验证的 7 个设备（白名单）—— 网卡 / NVMe 等设备设中断亲和会导致设备"消失"，绝不列出。
/// 支持：MSI 开关（MessageSignaledInterruptProperties\MSISupported）、中断优先级（Affinity Policy\DevicePriority）、
/// 核心范围（DevicePolicy=4 + AssignmentSetOverride）。写入后禁用/启用设备节点生效。
/// </summary>
public sealed class InterruptService
{
    private const string EnumKey = @"SYSTEM\CurrentControlSet\Enum";
    private const string AffinityRel = @"Device Parameters\Interrupt Management\Affinity Policy";
    private const string MsiRel = @"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";

    private static readonly (string Prefix, string Name)[] Whitelist =
    {
        ("PCI\\VEN_1002&DEV_13C0", "AMD Radeon(TM) 610M 核显"),
        ("PCI\\VEN_10DE&DEV_2D58&SUBSYS_3CF81043", "NVIDIA GeForce RTX 5070 Laptop GPU"),
        ("PCI\\VEN_1022&DEV_15B6", "AMD USB 3.10 可扩展主机控制器 (1)"),
        ("PCI\\VEN_1022&DEV_15B7", "AMD USB 3.10 可扩展主机控制器 (2)"),
        ("PCI\\VEN_1022&DEV_15B8", "AMD USB 2.0 可扩展主机控制器"),
        ("USB\\VID_3837&PID_1014", "MCHOSE USB 设备 (VID_3837 PID_1014)"),
        ("USB\\VID_3837&PID_1015", "MCHOSE USB 设备 (VID_3837 PID_1015)"),
    };

    public static string BackupDir => AppPath.InterruptsDir;

    // ============ 枚举（只返回白名单设备） ============
    public List<IntDevice> Enumerate()
    {
        var list = new List<IntDevice>();
        try
        {
            foreach (var inst in AllAffinityInstances())
            {
                string? name = null;
                foreach (var (prefix, nm) in Whitelist)
                    if (inst.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { name = nm; break; }
                if (name == null) continue;

                ulong? mask = null; uint? policy = null; int? priority = null; bool? msi = null;
                try
                {
                    using var ap = Registry.LocalMachine.OpenSubKey(EnumKey + "\\" + inst + "\\" + AffinityRel);
                    if (ap != null)
                    {
                        if (ap.GetValue("AssignmentSetOverride") is byte[] bytes && bytes.Length >= 8)
                            mask = BitConverter.ToUInt64(bytes, 0);
                        if (ap.GetValue("DevicePolicy") is int p) policy = (uint)p;
                        if (ap.GetValue("DevicePriority") is int pr) priority = pr;
                    }
                    using var mp = Registry.LocalMachine.OpenSubKey(EnumKey + "\\" + inst + "\\" + MsiRel);
                    if (mp != null && mp.GetValue("MSISupported") is int m) msi = m != 0;
                }
                catch { }
                list.Add(new IntDevice(inst, name, mask, policy, msi, priority));
            }
        }
        catch (Exception ex) { L.Error("枚举设备中断亲和失败: " + ex.Message); }
        return list;
    }

    private static IEnumerable<string> AllAffinityInstances()
    {
        using var root = Registry.LocalMachine.OpenSubKey(EnumKey);
        if (root == null) yield break;
        foreach (var e in root.GetSubKeyNames())
        {
            using var ek = root.OpenSubKey(e);
            if (ek == null) continue;
            foreach (var d in ek.GetSubKeyNames())
            {
                using var dk = ek.OpenSubKey(d);
                if (dk == null) continue;
                foreach (var i in dk.GetSubKeyNames())
                {
                    using var ik = dk.OpenSubKey(i);
                    using var ap = ik?.OpenSubKey(AffinityRel);
                    if (ap != null) yield return $"{e}\\{d}\\{i}";
                }
            }
        }
    }

    // ============ 应用 / 恢复 ============
    /// <summary>应用更改（MSI / 优先级 / 核心范围，null 的项不动），随后重启设备生效。</summary>
    public (bool ok, string msg) Apply(IntDevice d, IntApply s)
    {
        try
        {
            if (s.IsEmpty) return (false, "没有要应用的更改");
            if (s.Mask is ulong m && m == 0 && s.Priority == null && s.Msi == null) { /* 清除掩码允许 */ }

            string apPath = EnumKey + "\\" + d.InstanceId + "\\" + AffinityRel;
            string msiPath = EnumKey + "\\" + d.InstanceId + "\\" + MsiRel;

            using (var ap = Registry.LocalMachine.OpenSubKey(apPath, writable: true))
            {
                if (ap == null) return (false, "找不到设备的 Affinity Policy 注册表键");
                SaveBackup(d.InstanceId, ap);

                if (s.Priority is int pr)
                {
                    if (pr < 0) ap.DeleteValue("DevicePriority", false);
                    else ap.SetValue("DevicePriority", pr, RegistryValueKind.DWord);
                }
                if (s.Mask is ulong mask)
                {
                    if (mask == 0)
                    {
                        ap.DeleteValue("DevicePolicy", false);
                        ap.DeleteValue("AssignmentSetOverride", false);
                    }
                    else
                    {
                        ap.SetValue("DevicePolicy", 4, RegistryValueKind.DWord);
                        ap.SetValue("AssignmentSetOverride", BitConverter.GetBytes(mask), RegistryValueKind.Binary);
                    }
                }
            }

            if (s.Msi is bool msi)
            {
                using var mp = Registry.LocalMachine.OpenSubKey(msiPath, writable: true);
                if (mp == null) return (false, "该设备没有 MessageSignaledInterruptProperties 键（不支持 MSI）");
                mp.SetValue("MSISupported", msi ? 1 : 0, RegistryValueKind.DWord);
            }

            var (_, rmsg) = RestartDevice(d.InstanceId);
            L.Info($"硬件分流已应用: {d.Name} (MSI={s.Msi?.ToString() ?? "-"} 优先级={s.Priority?.ToString() ?? "-"} 掩码={(s.Mask is ulong mm ? $"0x{mm:X}" : "-")}) {rmsg}");
            return (true, $"已应用 {d.Name} · {rmsg}");
        }
        catch (Exception ex)
        {
            L.Error($"硬件分流应用失败 {d.Name}: {ex.Message}");
            return (false, "应用失败: " + ex.Message);
        }
    }

    /// <summary>恢复设备到系统默认（删除 DevicePolicy / AssignmentSetOverride / DevicePriority → 重启设备）。</summary>
    public (bool ok, string msg) ResetToDefault(IntDevice d)
    {
        try
        {
            string apPath = EnumKey + "\\" + d.InstanceId + "\\" + AffinityRel;
            using var ap = Registry.LocalMachine.OpenSubKey(apPath, writable: true);
            if (ap == null) return (false, "找不到设备的 Affinity Policy 注册表键");
            ap.DeleteValue("DevicePolicy", throwOnMissingValue: false);
            ap.DeleteValue("AssignmentSetOverride", throwOnMissingValue: false);
            ap.DeleteValue("DevicePriority", throwOnMissingValue: false);

            var (_, rmsg) = RestartDevice(d.InstanceId);
            L.Info($"设备中断亲和已恢复默认: {d.Name} ({rmsg})");
            return (true, $"已恢复默认 {d.Name} · {rmsg}");
        }
        catch (Exception ex)
        {
            L.Error($"恢复设备中断亲和失败 {d.Name}: {ex.Message}");
            return (false, "恢复失败: " + ex.Message);
        }
    }

    /// <summary>禁用→启用设备节点，让新中断策略生效。</summary>
    private static (bool ok, string msg) RestartDevice(string instanceId)
    {
        int cr = N.CmLocateDevNodeW(out var dev, instanceId, 0);
        if (cr != 0) return (false, $"CM_Locate_DevNode={cr}");
        int rd = N.CmDisableDevNode(dev, 0);
        Thread.Sleep(400);
        int re = N.CmEnableDevNode(dev, 0);
        Thread.Sleep(200);
        return (re == 0, $"禁用={rd} 启用={re}");
    }

    // ============ 备份 ============
    private static string BackupPath(string instanceId)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in instanceId) sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
        return Path.Combine(BackupDir, sb.ToString() + ".json");
    }

    private static void SaveBackup(string instanceId, RegistryKey ap)
    {
        try
        {
            Directory.CreateDirectory(BackupDir);
            var data = new Dictionary<string, object?>
            {
                ["InstanceId"] = instanceId,
                ["Time"] = DateTime.Now.ToString("O"),
                ["DevicePolicy"] = ap.GetValue("DevicePolicy"),
                ["AssignmentSetOverride"] = ap.GetValue("AssignmentSetOverride") is byte[] b ? Convert.ToHexString(b) : null,
                ["DevicePriority"] = ap.GetValue("DevicePriority"),
            };
            File.WriteAllText(BackupPath(instanceId), JsonSerializer.Serialize(data));
        }
        catch { /* 备份失败不阻断应用 */ }
    }
}
