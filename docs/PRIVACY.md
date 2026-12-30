# 隐私与数据说明

LowAegis 不收集遥测、不要求账号、不包含广告或自动更新程序。所有配置、规则、日志和诊断数据默认保存在本机 `%LOCALAPPDATA%\LowAegis`。

## 本地保存的内容

| 路径（相对 `%LOCALAPPDATA%\LowAegis`） | 内容 | 是否包含敏感信息 |
|---|---|---|
| `settings.json` / `settings.json.bak` | 游戏规则、后台成员、核心选择、标记游戏、开关、计时器偏好等 | 包含本机进程名、路径、用户名目录下的路径和核心偏好 |
| `logs\lowaegis.log` | 启动信息、规则应用/回滚、异常、诊断结果等 | 可能包含本机进程名、PID、路径、硬件信息 |
| `isolation.journal` | 动态热隔离保留的核心与激活状态 | 仅核心编号和时间 |
| `interrupts\*.json` | 硬件分流修改前的设备中断配置备份 | 设备实例 ID 与原注册表值 |
| `captures\`、`monitor\` | 使用诊断/监测功能产生的结果 | 帧时间、CSV 等 |
| `tools\PresentMon-x64.exe` | 抽帧诊断下载的第三方工具 | 无用户数据 |

这些文件只存在于本机；本项目不提供上传、云同步或远程分析功能。分享日志或配置前请自行检查并移除个人路径、用户名、进程名、设备 ID 等信息。`.gitignore` 已排除 `settings.json`、日志和诊断产物，避免误提交。

## 网络访问

LowAegis 唯一会主动访问网络的功能是**首次使用「抽帧诊断」时获取 PresentMon**：

- 访问 `https://api.github.com/repos/GameTechDev/PresentMon/releases/latest` 获取官方 Release 资产列表；
- 从返回的 GitHub URL 下载 PresentMon 可执行文件或压缩包；
- 将解压出的 `PresentMon-x64.exe` 保存到 `%LOCALAPPDATA%\LowAegis\tools\`；
- 请求会携带 `User-Agent: LowAegis/0.1`，不包含用户标识、配置或遥测数据。

GitHub 会按照其自身政策记录一般性的访问信息（如 IP 地址、时间、User-Agent）。如果不想访问网络，可以自行从 PresentMon 官方项目下载对应文件并放到上述路径。程序通过 HTTPS 下载，但没有额外验证下载文件的代码签名或哈希；安全要求高的环境应手动下载并自行校验。

其他功能（延迟诊断的 ETW 采集、调度引擎、热隔离、硬件分流）均在本地运行，不上传数据。

## 权限与系统访问

LowAegis 以管理员身份运行，因为以下操作需要管理员权限：

- 修改其他进程和线程的亲和性、优先级、Ideal CPU、效率模式；
- 调用 `SeIncreaseBasePriorityPrivilege` 设置系统 CPU 集掩码（动态热隔离）；
- 修改设备中断路由相关注册表并禁用/启用设备节点；
- 写入/清除 `ReservedCpuSets` 引导配置（仅在用户点击时）；
- 创建 ETW 实时会话（延迟诊断）。

程序不加载内核驱动、不安装服务、不创建计划任务，也不会自动修改系统优化项（例如电源计划、核心停驻、系统服务、安全设置）。

## 数据删除

1. 退出 LowAegis（托盘菜单「退出并恢复」），并按 [USAGE.md](USAGE.md#数据与恢复) 检查需要手动恢复的硬件分流与引导预留。
2. 删除 LowAegis.exe 所在目录。
3. 删除 `%LOCALAPPDATA%\LowAegis` 即可清除本地配置、日志、备份与缓存的 PresentMon。
4. 如果启用了开机自启，可在设置页取消勾选，或删除 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `LowAegis` 值。

## 第三方组件

发布包包含的第三方运行库与可执行文件由各自作者提供，受各自许可证约束；详见 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)。PresentMon 仅在用户使用抽帧诊断时按需下载，不随仓库或发布包分发。
