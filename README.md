<div align="center">

# LowAegis

**把关键游戏线程放到正确的 CPU 核心上**

面向 Windows 10/11 x64 的游戏 CPU 调度、核心隔离与延迟诊断工具

![Windows](https://img.shields.io/badge/Windows-10%2F11%20x64-0078D6?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square)
![WinForms](https://img.shields.io/badge/UI-WinForms-6C4AA0?style=flat-square)
![License](https://img.shields.io/badge/license-MIT-3DA639?style=flat-square)

</div>

> **English** — LowAegis is a lightweight Windows CPU scheduling and diagnostics toolkit for gaming. It offers process/thread affinity and priority control, optional CPU-set isolation, background routing, interrupt-routing helpers, PresentMon frame-time analysis and ETW DPC/ISR diagnostics. It requires administrator privileges and is not affiliated with Microsoft, AMD, NVIDIA, Intel or any game vendor.

> [!WARNING]
> LowAegis 会修改进程/线程的调度属性；部分功能还会写入设备中断路由或 Windows 启动配置。请在了解风险后使用，并先阅读下面的「安全与风险」以及 [使用说明](docs/USAGE.md)。

## 项目定位

LowAegis 是一个面向**游戏场景**的 Windows CPU 调度工具，重点是在 CPU 核心很多、游戏又只依赖少数关键线程的环境里，把主线程、渲染线程和辅助线程放到更合适的位置，并观察调度后的实际帧时间。

它**不是**一键系统清理器，也不安装内核驱动。所有调度都通过 Windows 用户态 API 完成（进程/线程亲和性、CPU Sets、优先级、效率模式等）；配置、规则和执行日志都留在本机。软件默认处于「调度已暂停」状态，不会在首次运行时自动套用任何规则。

## 功能特性

| 模块 | 能做什么 |
|---|---|
| **进程与规则** | 枚举进程与 CPU 拓扑；选择游戏进程，使用通用预设或 CS2 / 异环特调预设，也可以逐项自定义主/副/三/四线程锚点、核心范围、优先级、启动延迟、复核周期等。 |
| **规则引擎** | 每秒发现匹配规则的游戏进程；按启动延迟应用设置；持续回读实际值，偏差时告警并尝试修复；停止、规则变更或进程退出时按逆序撤销。 |
| **CPU 拓扑与优选核** | 通过 CPU Sets 与处理器关系获取物理核、SMT 同胞、L3/CCD 域和 CPPC 调度等级；AMD CPPC 平台上显示「金核 / 银核」参考。 |
| **优先级控制** | 进程 CPU 优先级、IO 优先级、内存优先级、GPU 调度优先级；规则可启用「关动态提升 + 热点线程调优」与效率模式（EcoQoS）。 |
| **后台分流** | 把后台进程加入后台组，限制到指定核心范围；默认「仅游戏运行时启用」，游戏不运行时不会主动干扰后台。 |
| **热隔离** | 运行时用系统 CPU 集掩码（`NtSetSystemInformation` class 168）把保留核心从系统调度中摘出；也支持写入重启后生效的 `ReservedCpuSets` 引导预留。带 `isolation.journal` 崩溃残留检测。 |
| **硬件分流（实验性）** | 为白名单内的设备设置 MSI 开关、中断优先级和中断核心范围，写入前备份并可在界面恢复。**当前只支持作者测试机的少量设备 ID，详见「已知限制」。** |
| **抽帧诊断** | 集成 PresentMon 采集帧时间，输出平均帧时间、1% Low、0.1% Low 和卡顿次数，并保留最近两次结果做对比。 |
| **延迟诊断** | 使用 Windows 内置 ETW 采集 DPC / ISR 延迟，按驱动汇总次数、总耗时、最大单次耗时，并列出最慢事件，用于定位延迟尖峰。 |
| **计时器分辨率** | 读取并请求系统计时器分辨率（0.5–15.625 ms 可调，含一键 0.5 ms）。 |
| **安全与恢复** | 配置 JSON 带 `.bak` 自愈；调度修改维护撤销记录；动态隔离有 journal；中断路由写入前备份。退出时可恢复进程/线程调度改动与动态隔离。 |

## 界面与调度流程

```mermaid
flowchart LR
    UI[WinForms UI] --> Store[(settings.json + .bak)]
    UI --> Engine[RuleEngine]
    Engine -->|affinity / priority / ideal CPU / EcoQoS| Proc[Game and background processes]
    UI --> Iso[IsolationService]
    Iso --> Mask[System CPU-set mask + journal]
    UI --> Frame[FrameCapture -> PresentMon]
    UI --> Dpc[DPC / ISR diagnostics -> ETW]
    Engine --> Undo[Undo records / log]
```

左侧导航包含：**进程与规则 / 后台分流 / 热隔离 / 硬件分流 / 抽帧诊断 / 延迟诊断 / 使用说明 / 设置 / 日志**。详细页面操作见 [使用说明](docs/USAGE.md)。

## 下载与运行

1. 前往 [Releases](https://github.com/qiuzz689/LowAegis/releases/latest) 下载 `LowAegis-v0.1.37-win-x64.zip`。
2. 解压到任意目录，右键 `LowAegis.exe` → **以管理员身份运行**。
3. 首次启动时调度默认暂停，规则列表为空。按 [使用说明](docs/USAGE.md) 创建自己的规则后再开启调度。

补充说明：

- 目标机需要 **Windows 10 / 11 x64** 和管理员权限；发布包是单文件自包含 exe，不需要安装 .NET。
- 本程序是绿色软件，不写系统服务、不安装驱动。配置与日志保存在 `%LOCALAPPDATA%\LowAegis`。
- **不要**把其他电脑的 `settings.json`、日志、`isolation.journal` 或中断备份复制到新电脑；首次运行会自动生成新配置。
- exe 未做代码签名，Windows SmartScreen 可能显示「Windows 已保护你的电脑」。如果来源可信，可选择「更多信息 → 仍要运行」。
- 首次使用「抽帧诊断」需要联网：程序会从 PresentMon 官方 GitHub Release 下载 `PresentMon-x64.exe` 到 `%LOCALAPPDATA%\LowAegis\tools\`。离线使用时可手动放置该文件。

## 快速开始

1. 以管理员身份运行 `LowAegis.exe`。
2. 打开「进程与规则」，在左侧列表找到游戏进程（如 `cs2.exe` / `HTGame.exe`）。
3. 在「预设」中选择通用档位或对应特调档位，检查核心选择区，然后点「添加(当前选择)」。
4. 在规则列表确认规则为「启用」，点击左侧顶部 **「● 调度已暂停」→「调度运行中」**。
5. 可选：在「后台分流」配置后台进程核、在「热隔离」为游戏保留核心、在「抽帧诊断 / 延迟诊断」验证效果。
6. 窗口关闭按钮默认只隐藏到托盘。需要退出时，右键托盘图标选择 **「退出并恢复」**。

> 热隔离的**引导预留**、**硬件分流**和**计时器分辨率**有独立的作用范围，不一定会被「退出并恢复」自动撤销；详见 [使用说明 § 数据与恢复](docs/USAGE.md#数据与恢复)。

## 安全与风险

LowAegis 采用用户态 API，但这不表示它是「无副作用」的工具：

- **进程/线程调度**：会修改游戏或后台进程的亲和性、优先级、IO/内存/GPU 优先级、效率模式，以及部分线程的 Ideal CPU 或硬亲和性。正常停止或退出时会逆序撤销；如果程序被强制结束，残留的进程属性通常会随进程对象继续存在，直到对应进程退出。
- **动态热隔离（class 168）**：会把指定 CPU 从系统可用 CPU 集中移除。它使用未公开的 `NtSetSystemInformation(168)` 接口，Windows 更新后行为可能变化。程序正常退出时释放；崩溃残留由 `isolation.journal` 在下一次启动时检测并释放。
- **引导预留（ReservedCpuSets）**：会修改 Windows 启动配置，重启后仍然生效，直到在界面中「清除引导预留」。这是**持久改动**，请在了解 BCD 风险后再使用。
- **硬件分流**：会修改设备的中断路由/MSI 注册表项并重启设备节点。白名单之外设备不被列出；即使在白名单内，错误的设置也可能导致设备异常。应用前程序会备份原值，但**退出程序不会自动恢复这些设备设置**，需要显式点击恢复。
- **计时器分辨率**：请求是进程级持有、退出自动释放，但会改变运行期间的全局计时器节拍；可能增加功耗，也可能影响其他程序的电源行为。
- **游戏与反作弊**：请遵守对应游戏的服务条款。本项目不提供、也不支持绕过反作弊或任何安全机制；不要在不允许修改调度属性的竞赛/联机环境中使用。
- **无担保**：本项目是个人开源项目，仅供学习与个人使用。请在可承受风险的机器上使用；重要工作前先保存数据。

## 已知限制

- **平台**：只支持 Windows 10/11 x64，界面与文档以中文为主；不提供安装器、自动更新或数字签名。
- **硬件适配**：作者主要测试平台是 AMD Ryzen 9 9955HX（8 核 16 线程、单 CCD）+ Windows 11 Build 26100。双 CCD 路径已实现，但作者当前没有双 CCD 实机可供长期验证；其他 CPU 上请把预设当作起点，自行调参验证。CPPC「金核/银核」信息只在支持 CPPC 的 AMD 平台上具有明确意义。
- **中断硬件白名单**：`InterruptService` 当前只识别一组保守的设备白名单（来自作者测试环境）。在大多数其他电脑上，「硬件分流」页可能没有可选设备；这是有意的安全限制，不是故障。
- **CPU 数量**：调度掩码使用 64 位表示，最多支持 64 个逻辑处理器；更大系统、特殊处理器组拓扑未验证。
- **系统 API**：部分功能依赖未公开接口（如 class 168）或厂商扩展（如 D3DKMT GPU 优先级）。不同 Windows 版本、驱动或虚拟机上可能不可用。
- **性能收益**：调度效果取决于 CPU、游戏、画质、帧率上限、驱动和后台负载。软件中的特调预设来自作者在特定平台上的实验，不是通用保证。
- **中文 UI 文案**：部分帮助文本包含开发阶段的具体机器示例，请以自己机器上显示的拓扑与预设结果为准。

## 从源码构建

需要 Windows 10/11 x64 与 **.NET 8 SDK**。仓库的 PowerShell 脚本支持用 `-Dotnet` 指定 dotnet 可执行文件，或通过 `DOTNET` 环境变量覆盖。

```powershell
# 构建 Debug
.\build.ps1

# 运行测试（建议以管理员身份打开 PowerShell；详见 docs/BUILDING.md）
.\test.ps1

# 发布单文件自包含 win-x64 exe 到 artifacts\publish
.\publish.ps1
```

也可以直接使用 dotnet：

```powershell
dotnet build src\LowAegis\LowAegis.csproj -c Release
dotnet run --project tests\PresetTests\PresetTests.csproj -c Debug
```

完整构建、测试和发布步骤见 [构建与测试](docs/BUILDING.md)。

## 项目结构

```text
LowAegis/
├─ src/LowAegis/        应用源码（WinForms + 调度引擎）
│  ├─ App/              页面、控件、主题、托盘主窗体
│  └─ Core/             规则、引擎、拓扑、隔离、中断、诊断与 Native API
├─ tests/
│  ├─ PresetTests/      预设与核心建议单元测试（合成单/双 CCD 拓扑）
│  ├─ FunctionalTests/  帧解析、规则校验、优先级映射与 GPU 优先级 API 测试
│  ├─ IsolationTests/   动态 CPU 集掩码往返测试；引导预留测试需显式开启
│  ├─ EngineTests/      真实进程上的调度施加/回读/还原集成测试
│  └─ TestTarget/       EngineTests 使用的只读测试目标进程
├─ docs/                使用说明、架构说明、构建说明、隐私说明
├─ build.ps1            构建脚本
├─ test.ps1             测试脚本
├─ publish.ps1          单文件发布脚本
├─ CHANGELOG.md         更新记录
├─ THIRD-PARTY-NOTICES.md
├─ SECURITY.md
└─ LICENSE
```

详细模块设计、调度流程、数据文件和已知约束见 [架构说明](docs/ARCHITECTURE.md)。

## 测试

仓库包含 4 套测试，均可在源码目录运行：

| 测试 | 覆盖内容 | 前置条件 |
|---|---|---|
| `PresetTests` | 合成单 CCD / 双 CCD 拓扑下的核心建议与预设 | 无 |
| `FunctionalTests` | 帧时间统计数学、LP 区间语法、规则校验、优先级映射、GPU 优先级 API | 建议管理员；依赖可用的 GPU 调度接口 |
| `IsolationTests` | 动态 CPU 集掩码激活/释放；可选的引导预留往返 | 管理员；动态部分需要可用的 class 168 接口 |
| `EngineTests` | 在独立测试进程上应用并还原亲和性、优先级、IO/内存/GPU 属性、主线程钉核 | 管理员；需要至少 16 个逻辑处理器，否则自动跳过 |

`.\test.ps1` 默认**不会**触碰 BCD；需要测试引导预留时单独执行 `.\test.ps1 -IncludeBoot`（测试会临时写入并清除，仍有风险，请先在可接受的环境中进行）。测试运行细节和结果解读见 [构建与测试](docs/BUILDING.md)。

## 数据与隐私

- 配置：`%LOCALAPPDATA%\LowAegis\settings.json`（带 `.bak`）
- 日志：`%LOCALAPPDATA%\LowAegis\logs\lowaegis.log`
- 隔离 journal：`%LOCALAPPDATA%\LowAegis\isolation.journal`
- 中断备份：`%LOCALAPPDATA%\LowAegis\interrupts\`
- PresentMon 工具：`%LOCALAPPDATA%\LowAegis\tools\PresentMon-x64.exe`
- **无遥测、无账号、无广告、无自动更新**。唯一的网络行为是用户主动使用「抽帧诊断」时向 GitHub 查询并下载 PresentMon 官方发布文件。

完整说明见 [隐私说明](docs/PRIVACY.md)。

## 贡献与问题反馈

- 发现 bug 或兼容性问题时，请提交 Issue，并尽量附上：Windows 版本、CPU 型号与核心数（单/双 CCD）、游戏/程序名、LowAegis 版本、复现步骤和相关日志片段。提交前请删除日志里的个人路径、用户名和进程名等隐私信息。
- 欢迎提交 PR；涉及调度策略、硬件白名单和安全边界的行为改动，请先在 Issue 中讨论。请保持「不安装驱动、不加入遥测、不绕过安全机制」的项目边界。
- 安全问题请按 [SECURITY.md](SECURITY.md) 的方式报告，不要在公开 Issue 中直接披露可利用细节。

## 许可证与致谢

- 本项目以 [MIT License](LICENSE) 发布。
- 第三方组件与许可证见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)：主要依赖 `.NET 8`、Windows Forms（MIT），以及 `Microsoft.Diagnostics.Tracing.TraceEvent`（MIT）。
- 抽帧诊断可选择下载 [PresentMon](https://github.com/GameTechDev/PresentMon)（MIT，Intel）；它不随本仓库或发布包分发。
- 感谢 `.NET`、`WinForms`、`TraceEvent`、`PresentMon` 等开源项目。
- 本项目与 Microsoft、AMD、NVIDIA、Intel、Valve、完美世界及其他游戏厂商均无关联。文中出现的产品名和商标仅用于说明。

## 免责声明

本软件按「现状」提供，不附带任何明示或暗示的担保。作者不对因使用本软件造成的系统不稳定、数据丢失、硬件/驱动异常、游戏账号处罚或其他直接、间接损失承担责任。下载、安装或使用本软件即表示你理解并接受这些风险。
