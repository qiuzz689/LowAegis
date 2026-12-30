using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LowAegis.Core;

/// <summary>
/// 规则仓库（规格书第2节）: Games/Background 规则列表 + 后台分流 Group 规则 + Watching/Marked，
/// 持久化到 settings.json，带 .bak 自愈（损坏读 .bak；都坏新建默认实例并保留损坏副本 .unreadable-时间戳）。
/// 所有文件 IO 用 try/catch，异常经 L.Error 记录。
/// </summary>
public sealed class RuleStore
{
    /// <summary>配置主文件路径（AppPath.SettingsPath），备份为同路径 + ".bak"。</summary>
    public static string ConfigPath { get; } = AppPath.SettingsPath;

    public List<Rule> Games = new();
    public List<Rule> Background = new();
    public Rule Group = DefaultGroup();
    public bool Watching;
    /// <summary>是否启用计时器分辨率请求（持久化，默认关）。</summary>
    public bool TimerOn;
    /// <summary>v0.1.30: 计时器分辨率目标值（100ns；默认 5000 = 0.5ms，自由调整可设 0.5–15.625ms）。
    /// TimerOn=true 时生效；旧配置没有此字段时保留默认 5000。</summary>
    public uint TimerResolutionU = 5000;
    /// <summary>v0.1.32: 配置结构版本（0=旧）。一次性迁移：v1 给现有后台成员补四优先级默认值与效率模式；
    /// v0.1.34: v2 关闭后台成员的线程角色复核（后台规则没有锚点，ReviewLeads 只会让引擎每秒空转枚举线程）。</summary>
    public int SchemaVersion;
    /// <summary>迁移后需要在启动时落盘（不写入 JSON）。</summary>
    [JsonIgnore] public bool NeedsSave;
    /// <summary>热隔离保存的保留核心（LP 索引，持久化）。</summary>
    public int[] IsoCores = Array.Empty<int>();
    /// <summary>动态热隔离是否已启用（"保存并应用"=true；"关闭所有热隔离"=false）。只有标记进程运行时才真正摘核。</summary>
    public bool IsoArmed;
    /// <summary>逗号分隔的标记游戏名单（进程名或路径），用于热隔离自动生命周期。</summary>
    public string Marked = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,   // 公开字段直接参与序列化, 字段名即 JSON 名（默认大小写策略）
        WriteIndented = true,
    };

    /// <summary>默认后台分流 Group 规则（规格书第2节）。</summary>
    public static Rule DefaultGroup() => new()
    {
        Image = "Group.exe",
        Name = "后台分流",
        Cpu = 0,
        Memory = -1,
        Io = -1,
        Gpu = -1,
        Mode = Rule.ModeCustom,
        Cpus = Array.Empty<int>(),
    };

    /// <summary>
    /// 加载配置: 主文件缺失/损坏 → 读 .bak；两者都坏 → 新建默认实例，
    /// 并将损坏文件保留为 &lt;文件&gt;.unreadable-时间戳 副本。
    /// 返回值保证 Games/Background/Group/Marked 均非 null。
    /// </summary>
    public static RuleStore Load()
    {
        var store = TryRead(ConfigPath);
        if (store != null)
            return store;
        PreserveUnreadable(ConfigPath);

        var bakPath = ConfigPath + ".bak";
        store = TryRead(bakPath);
        if (store != null)
        {
            L.Warn($"配置 {ConfigPath} 损坏或缺失，已从备份 {bakPath} 恢复");
            return store;
        }
        PreserveUnreadable(bakPath);

        L.Error("settings.json 与 .bak 均不可用，已新建默认配置");
        return new RuleStore();
    }

    /// <summary>保存配置: 写临时文件 → File.Replace（旧主文件转存 .bak）；首次保存直接落盘。</summary>
    public void Save()
    {
        try
        {
            Normalize();
            var dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            if (File.Exists(ConfigPath))
                File.Replace(tmp, ConfigPath, ConfigPath + ".bak");
            else
                File.Move(tmp, ConfigPath);
            NeedsSave = false;
        }
        catch (Exception ex)
        {
            L.Error($"保存配置失败: {ex.Message}");
        }
    }

    /// <summary>从 .bak 恢复当前内存状态（不直接写回主文件，由后续 Save 落盘）。</summary>
    public void ResetToBackup()
    {
        try
        {
            var store = TryRead(ConfigPath + ".bak");
            if (store == null)
            {
                L.Warn("备份文件不存在或不可用，无法重置");
                return;
            }
            Games = store.Games;
            Background = store.Background;
            Group = store.Group;
            Watching = store.Watching;
            Marked = store.Marked;
            L.Info("已从备份重置配置");
        }
        catch (Exception ex)
        {
            L.Error($"重置配置失败: {ex.Message}");
        }
    }

    /// <summary>读取并反序列化单个文件；缺失/损坏返回 null（异常经 L.Error 记录）。</summary>
    private static RuleStore? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            var store = JsonSerializer.Deserialize<RuleStore>(File.ReadAllText(path), JsonOptions);
            if (store == null)
                return null;
            store.Normalize();
            return store;
        }
        catch (Exception ex)
        {
            L.Error($"读取配置失败 {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>将损坏文件保留为 .unreadable-时间戳 副本。</summary>
    private static void PreserveUnreadable(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            var copy = $"{path}.unreadable-{DateTime.Now:yyyyMMddHHmmssfff}";
            File.Copy(path, copy, true);
            L.Warn($"损坏配置已保留副本: {copy}");
        }
        catch (Exception ex)
        {
            L.Error($"保留损坏配置副本失败 {path}: {ex.Message}");
        }
    }

    /// <summary>修复反序列化可能产生的 null 字段（JSON 显式 null 或缺失成员）。</summary>
    private void Normalize()
    {
        Games ??= new List<Rule>();
        Background ??= new List<Rule>();
        Group ??= DefaultGroup();
        IsoCores ??= Array.Empty<int>();
        Marked ??= "";
        foreach (var r in Games.Concat(Background).Append(Group))
        {
            if (r == null)
                continue;
            r.Id ??= Guid.NewGuid().ToString("N");
            r.Name ??= "";
            r.Image ??= "";
            r.Path ??= "";
            r.Mode ??= Rule.ModeBalance;
            r.Cpus ??= Array.Empty<int>();
        }

        // v0.1.32 一次性迁移：现有后台成员统一补上默认参数
        // CPU 空闲 / GPU 空闲 / 内存 极低 / IO 极低 / 效率模式启用。
        if (SchemaVersion < 1)
        {
            foreach (var r in Background)
            {
                if (r == null) continue;
                r.Cpu = 0;
                r.Gpu = 0;
                r.Memory = 1;
                r.Io = 0;
                r.EcoQoS = true;
            }
            SchemaVersion = 1;
            NeedsSave = true;
        }

        // v0.1.34 迁移：后台分流规则没有主/副/三/四锚点，也没有钉核；ReviewLeads 对它们没有意义。
        // 之前默认 true 会让引擎每个轮询把每个后台进程（和子进程）的全部线程枚举一遍，造成 CPU 白白占用。
        if (SchemaVersion < 2)
        {
            foreach (var r in Background)
            {
                if (r == null) continue;
                r.ReviewLeads = false;
            }
            SchemaVersion = 2;
            NeedsSave = true;
        }
    }
}
