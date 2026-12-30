# 架构说明

本文描述 LowAegis v0.1.37 的代码结构、调度管线、数据文件与安全边界，面向希望阅读源码或提交改动的开发者。

## 技术栈

- 语言 / 运行时：C#、.NET 8（`net8.0-windows`）
- UI：Windows Forms（无第三方 UI 库）
- 诊断库：`Microsoft.Diagnostics.Tracing.TraceEvent` 4.0.2（NuGet，MIT）
- 目标平台：Windows 10 / 11 x64
- 发布形态：`win-x64`、自包含、单文件 exe
- 需要管理员权限：`app.manifest` 声明 `requireAdministrator`

LowAegis 不安装驱动、不注册系统服务、不创建计划任务。开启「开机自启」时仅在当前用户 `HKCU` 的 `Run` 键写入一条启动项。

## 目录结构

```text
src/LowAegis/
├─ Program.cs                 入口、单实例 Mutex、特权启用、组件装配
├─ app.manifest               管理员权限与 Windows 10/11 兼容性声明
├─ App/
│  ├─ MainForm.cs             主窗体、侧栏导航、托盘、关闭到托盘
│  ├─ Theme.cs                递归深色主题与 DataGridView 样式
│  ├─ ProcessSampler.cs       进程 CPU% 采样（用于列表显示）
│  ├─ IsolationWatcher.cs     根据标记游戏生命周期触发动态隔离
│  ├─ Controls/
│  │  ├─ CoreSelector.cs      物理核卡片、SMT/CCD 快捷选择、优选核徽标
│  │  └─ BufferedDataGridView.cs
│  └─ Pages/
│     ├─ ProcessRulesPage.cs  进程列表、核心选择、规则 CRUD 与预设
│     ├─ BackgroundPage.cs    后台分流成员与核心设置
│     ├─ IsolationPage.cs     引导预留与动态热隔离
│     ├─ InterruptPage.cs     硬件分流（设备白名单）
│     ├─ FramePage.cs         抽帧诊断
│     ├─ DpcIsrPage.cs        延迟诊断
│     ├─ HelpPage.cs          软件内使用说明
│     ├─ SettingsPage.cs      计时器分辨率、开机自启、托盘行为
│     └─ LogPage.cs           日志查看/导出
└─ Core/
   ├─ NativeApi.cs            所有 P/Invoke、常量和结构体定义（静态类 N）
   ├─ Topology.cs             CPU Set / 处理器关系 / CCD / CPPC 拓扑
   ├─ CoreAdvisor.cs          网游 / 3A 核心建议与锚点排序
   ├─ PresetCatalog.cs        通用 5 档 + CS2 / 异环特调 4 档
   ├─ Rule.cs                 规则模型与校验
   ├─ RuleStore.cs            settings.json 持久化、备份与迁移
   ├─ RuleEngine.cs           进程发现、应用、复核、修复、回滚
   ├─ PriorityTuner.cs        NoBoost 规则的热点线程优先级调优
   ├─ ThreadRoles.cs          关键线程角色分类
   ├─ PriorityOptions.cs      CPU/GPU/内存/IO 优先级选项映射
   ├─ IsolationService.cs     动态 CPU 集掩码、引导预留与 journal
   ├─ InterruptService.cs     中断路由/MSI 注册表写入与备份
   ├─ FrameCapture.cs         PresentMon 获取、录制、CSV 统计
   ├─ DpcIsrDiagnostics.cs    ETW DPC/ISR 统计
   ├─ TimerResolutionControl.cs
   ├─ LpSyntax.cs             LP 区间文本解析/格式化
   ├─ AppPath.cs              %LOCALAPPDATA%\LowAegis 路径
   └─ Log.cs                  日志事件与文件输出
```

## 启动流程

1. `Program.Main` 初始化 WinForms 字体与单实例 Mutex。
2. 创建 `%LOCALAPPDATA%\LowAegis`，启用 `SeSystemProfilePrivilege`、`SeIncreaseBasePriorityPrivilege`、`SeDebugPrivilege`（不可用时记录并走回退）。
3. `CpuTopology.Capture()` 枚举 CPU Sets、物理核、L3/CCD 域和 CPPC 调度等级。
4. `RuleStore.Load()` 读取 `settings.json`（失败时回退 `.bak`，必要时重建默认配置并保留损坏副本）。
5. 若 `TimerOn` 为真，按保存的目标值请求计时器分辨率。
6. 构造 `IsolationService`（调用 `RecoverFromJournal()`）、`InterruptService`、`FrameCapture`、`RuleEngine`。
7. 打开 `MainForm`；规则引擎只有在调度总开关开启时才真正运行循环。

## 核心组件关系

```mermaid
flowchart TB
    Program[Program.cs] --> Topo[Topology / CoreAdvisor]
    Program --> Store[RuleStore]
    Program --> Engine[RuleEngine]
    Program --> Iso[IsolationService]
    Program --> Intr[InterruptService]
    Program --> Frame[FrameCapture]
    MainForm[MainForm + Pages] --> Store
    MainForm --> Engine
    MainForm --> Iso
    MainForm --> Intr
    MainForm --> Frame
    Engine --> Tuner[PriorityTuner]
    Engine --> Roles[ThreadRoles]
    Engine --> Native[NativeApi]
    Iso --> Native
    Intr --> Registry[(Registry / cfgmgr32)]
    Frame --> PresentMon[PresentMon-x64.exe]
    DpcIsr[DpcIsrDiagnostics] --> ETW[(ETW via TraceEvent)]
```

## 调度数据模型

`Rule` 描述一个进程匹配条件和一组调度动作：

- 匹配：`Image`（映像名）、`Path`（路径）、`Children`（是否匹配子进程）。
- 核心：`Cpus`（允许的 LP 范围）、`First/Second/Third/Fourth`（主/副/三/四锚点 LP）。
- 线程：`Pin`、`PinSecondary`、`Strong`、`NoBoost`、`IdealOnly`、`AutoSecond`、`ReviewLeads`。
- 优先级：`Cpu`、`Gpu`、`Memory`、`Io`、`EcoQoS`。
- 时机：`Timing`、`DelaySeconds`、`VerifySeconds`、`VerifyGame`、`RepairGame`、`Enabled`。

`RuleStore` 将规则、后台成员、标记游戏、开关、计时器偏好等序列化到 `settings.json`。保存采用「写临时文件 → 替换主文件 → 旧文件保留为 `.bak`」；加载失败时读取 `.bak`。配置结构有 `SchemaVersion`，用于一次性迁移旧字段。

## 调度引擎（RuleEngine）

`RuleEngine` 在后台线程中以约 1 秒间隔运行一轮：

1. 通过 Toolhelp32 快照枚举进程，构造 `Pid → Entry` 映射。
2. 清理已退出进程的状态并撤销其记录。
3. 检测游戏进程是否正在运行（供「仅游戏时段」规则和后台分流使用）。
4. 对每个进程匹配规则：先匹配 `Games`，再匹配 `Background`。
5. 对匹配进程：
   - 计算规则签名；规则变化会先撤销旧记录，再进入延迟计时。
   - 延迟到期后调用 `ApplyProcess`：
     - 进程亲和性：`Strong` 使用硬亲和掩码，否则使用默认 CPU Set。
     - CPU 优先级、IO 优先级、内存优先级、GPU 优先级（可用时）。
     - 效率模式（`SetProcessInformation` 的 ProcessPowerThrottling）。
     - 关键线程定位：按 `ThreadRoles.Classify` 获取主/副/三/四线程，并按 `Pin*`、`IdealOnly` 决定写硬亲和、CPU Set 或 Ideal Processor。
   - `NoBoost` 规则启动 `PriorityTuner`（先关闭动态优先级提升，再按热点调整线程优先级）。
   - 在 `VerifySeconds` 周期回读；不一致时记录并尝试修复。
6. 所有写入都会先读取旧值，并记录可撤销项；停止、暂停、规则变化或进程退出时逆序撤销。

`ThreadRoles.Classify` 以线程创建时间最早者为主线程，其余线程按名称关键词（render/draw/main/game/worker）与 CPU 时间排序，供锚点选择使用。

## 热隔离（IsolationService）

### 运行时动态摘核

`ActivateDynamic(reservedLps)`：

1. 启用 `SeIncreaseBasePriorityPrivilege`。
2. 计算「可用 LP 掩码 = 全部 LP 掩码 ^ 保留 LP 掩码」。
3. 调用 `NtSetSystemInformation(SystemCpuSetMaskClass = 168)` 写入 8 字节掩码。
4. 将保留核心、激活状态写入 `isolation.journal`。

`ReleaseDynamic()` 将掩码恢复为全 LP 掩码并把 journal 标记为未激活。启动时 `RecoverFromJournal()` 只在 journal 指示激活且对应核心的 `Allocated` 标志仍为真时释放；这避免仅有历史 journal 时误动其他程序的状态。

### 引导预留

`WriteBootReservation` / `ClearBootReservation` 使用 `ReservedCpuSets` 启动配置保存核心集合。它与运行时 class 168 是独立轨道；清除引导预留需要显式操作，不会随程序退出自动发生。

> class 168 属于未公开接口；不同 Windows Build 的行为可能变化。请将其视为实验性功能。

## 硬件分流（InterruptService）

`InterruptService` 使用 `cfgmgr32` 枚举设备，并读取/写入以下注册表位置：

- `HKLM\SYSTEM\CurrentControlSet\Enum\<InstanceId>\Device Parameters\Interrupt Management\Affinity Policy`
  - `DevicePolicy`、`DevicePriority`、`AssignmentSetOverride`
- `...\MessageSignaledInterruptProperties`
  - `MSISupported`

写入前会把原值与校验信息备份到 `%LOCALAPPDATA%\LowAegis\interrupts\<instanceId>.json`，写入后通过 `CM_Disable_DevNode` / `CM_Enable_DevNode` 重启设备。恢复操作在界面中显式触发。

**限制**：当前实现只枚举一组硬编码的保守设备白名单，来自作者测试机。其他电脑上通常没有可选设备；这是为了避免对网卡、NVMe 等关键设备误写中断亲和。该模块不会在程序退出时自动恢复，使用前请先备份系统并确认设备可恢复。

## 诊断

### 抽帧诊断（FrameCapture）

- 工具路径：`%LOCALAPPDATA%\LowAegis\tools\PresentMon-x64.exe`。
- 缺少工具时通过 GitHub API 查询 `GameTechDev/PresentMon` 最新 Release，优先选择带 `x64` 的独立 exe 或 zip，下载并解压到上述路径。
- 使用 PresentMon 输出 CSV 的 `msBetweenPresents` 列计算平均帧时间、1% Low、0.1% Low、卡顿帧数（> 2×平均帧时间）等指标。
- 只读取 PresentMon 生成的 CSV；不会上传数据。

### DPC / ISR 延迟诊断

`DpcIsrDiagnostics` 使用 TraceEvent 的实时内核 ETW 会话采集 DPC/ISR 事件，按驱动汇总次数、总耗时、最大单次耗时并列出最慢事件。需要管理员权限；不要与其他内核 ETW 工具同时使用。

### 计时器分辨率

`TimerResolutionControl` 封装 `NtQueryTimerResolution` / `NtSetTimerResolution`，用于读取当前系统计时器分辨率并请求目标值（0.5–15.625 ms）。请求随进程退出释放。

## UI 与线程模型

- 主窗体用侧栏按钮切换 `UserControl` 页面；页面懒加载，隐藏时不采样。
- 规则引擎在独立任务中运行，UI 通过每轮发布的不可变状态快照读取运行状态，不直接争用引擎锁。
- 进程列表的定时刷新只在集合/顺序未变化时更新变化单元格；需要整表重绑时用 `WM_SETREDRAW` 暂缓绘制，避免底部白边闪烁。
- 关闭窗口默认隐藏到托盘；托盘菜单提供打开、暂停/开启调度、退出并恢复。退出时由 `Program` 的 `finally` 保存配置并释放动态隔离。

## 数据文件

| 路径（相对 `%LOCALAPPDATA%\LowAegis`） | 说明 |
|---|---|
| `settings.json` / `.bak` | 规则和设置；自动备份 |
| `logs\lowaegis.log` | 运行日志 |
| `isolation.journal` | 动态热隔离状态 |
| `interrupts\<instanceId>.json` | 设备中断配置备份 |
| `tools\PresentMon-x64.exe` | 可选下载的 PresentMon |
| `captures\`、`monitor\` | 诊断与监测数据（若使用） |

## 测试设计

- `tests/PresetTests`：用合成的 16 线程单 CCD 与 32 线程双 CCD 拓扑验证核心建议和预设字段，不依赖真实硬件。
- `tests/FunctionalTests`：帧统计数学、LP 语法、规则校验、优先级选项映射和 GPU 优先级 API 往返。
- `tests/IsolationTests`：运行时 CPU 集掩码往返；引导预留在显式 `--include-boot` 时才测试，默认不会触碰 BCD。
- `tests/EngineTests`：启动独立 `TestTarget` 进程，实际施加和回读进程/线程属性，停止后断言还原。需要至少 16 个逻辑处理器，否则自动跳过。
- 测试需要 Windows 与管理权限；具体命令见 [BUILDING.md](BUILDING.md)。

## 安全边界与已知限制

- 只能在 Windows 10/11 x64 运行；最多支持 64 个逻辑处理器。
- 主要测试环境为 AMD Ryzen 9 9955HX（单 CCD 16 线程）；双 CCD 代码路径缺少长期实机验证。
- CPU 亲和/CPU Set 只能影响调度位置，不能提升 GPU、内存带宽或游戏自身算法性能。
- `NtSetSystemInformation(168)`、部分 D3DKMT 接口、ETW 行为依赖 Windows 版本和驱动。
- 设备中断白名单是保守的、非通用的。 
- 无安装器、无代码签名、无自动更新、无遥测。
- 更多用户侧说明见 [USAGE.md](USAGE.md)；隐私与数据流见 [PRIVACY.md](PRIVACY.md)。
