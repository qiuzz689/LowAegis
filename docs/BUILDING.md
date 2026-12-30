# 构建与测试

## 前置条件

- Windows 10 / 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- PowerShell 5.1 或 PowerShell 7
- 运行集成测试时：管理员权限、至少 16 个逻辑处理器（EngineTests 会自动检查并跳过不满足条件的机器）
- 首次还原 NuGet 包时需要网络

> 仓库不包含 `.NET SDK`、编译器、便携工具链、`.exe`、本机配置或日志。开发环境中的 `tools/`、`release/`、`dist/`、`artifacts/`、`logs/` 均被 `.gitignore` 忽略。

## 构建

```powershell
# Debug
.\build.ps1

# Release
.\build.ps1 -Release
```

如果 `dotnet` 不在 `PATH`，可指定完整路径：

```powershell
.\build.ps1 -Dotnet "C:\Program Files\dotnet\dotnet.exe"
```

也可以直接调用 dotnet：

```powershell
dotnet build src\LowAegis\LowAegis.csproj -c Debug
dotnet build src\LowAegis\LowAegis.csproj -c Release
```

输出位于 `src\LowAegis\bin\<Configuration>\net8.0-windows\`。

## 测试

在**以管理员身份运行**的 PowerShell 中执行：

```powershell
.\test.ps1
```

脚本依次执行：

1. `tests\PresetTests`：合成单 CCD / 双 CCD 拓扑，验证核心建议、锚点选择和预设字段。
2. `tests\FunctionalTests`：帧时间统计、LP 区间语法、规则校验、优先级映射、GPU 优先级 API 往返。
3. `tests\IsolationTests`：
   - 运行时 CPU 集掩码的激活 / 释放往返；
   - 引导预留（ReservedCpuSets）测试**默认跳过**。只有显式运行
     `.\test.ps1 -IncludeBoot` 或 `dotnet run --project tests\IsolationTests\IsolationTests.csproj -c Debug -- --include-boot`
     时才会写入临时 BCD 配置并清除。该测试失败时可能留下引导配置，请只在可控环境中启用。
4. `tests\EngineTests`：启动独立的 `tests\TestTarget` 进程（主线程 + 15 个工作线程），对进程和线程施加调度，回读验证，停止后确认还原。该测试使用固定 LP 4..15 规则，需要至少 16 个逻辑处理器；不足时会打印 `SKIP` 并返回成功。

可跳过引擎测试：

```powershell
.\test.ps1 -SkipEngine
```

单独运行：

```powershell
dotnet run --project tests\PresetTests\PresetTests.csproj -c Debug
dotnet run --project tests\FunctionalTests\FunctionalTests.csproj -c Debug
dotnet run --project tests\IsolationTests\IsolationTests.csproj -c Debug
dotnet run --project tests\EngineTests\EngineTests.csproj -c Debug
```

### 测试会临时改动什么

- **PresetTests**：只做内存计算，不修改系统。
- **FunctionalTests**：启动一个短暂的 `powershell.exe` 子进程来测试 GPU 优先级读取/设置/还原；创建并删除临时 CSV 文件。
- **IsolationTests**：动态部分会临时设置系统 CPU 集掩码并恢复；不加 `--include-boot` 时不会触碰 BCD。
- **EngineTests**：启动临时测试目标进程，临时修改它的亲和性、CPU/IO/内存优先级、效率模式和主线程属性，随后停止引擎并断言恢复；测试结束会结束目标进程。

测试失败时请先确认没有其他 CPU 调度工具同时运行、当前终端具备管理员权限、系统支持所需的 CPU Set / GPU 优先级接口。测试使用固定权重的调度场景，可能受系统负载影响；与 LowAegis 正常实例同时运行时，LowAegis 可能看见测试目标进程，但不会匹配它的测试规则。

## 发布

```powershell
.\publish.ps1
```

默认输出到 `artifacts\publish\LowAegis.exe`。发布使用：

- `-c Release`
- `-r win-x64`
- `--self-contained true`
- `/p:PublishSingleFile=true`
- `/p:EnableCompressionInSingleFile=true`
- `/p:DebugType=None /p:DebugSymbols=false`

输出为单文件、自包含 exe，约 65 MB。它不依赖目标机的 .NET 运行时。

发布到 GitHub Releases 时，建议将以下文件一起放入 zip：

- `LowAegis.exe`
- `README.md`
- `docs/USAGE.md`
- `LICENSE`
- `THIRD-PARTY-NOTICES.md`
- `SHA256.txt`

并确认 zip 的 SHA256 记录在 Release 说明和独立校验文件中。

## 依赖与还原

项目只有一个直接 NuGet 依赖：

```xml
<PackageReference Include="Microsoft.Diagnostics.Tracing.TraceEvent" Version="4.0.2" />
```

其余 Microsoft 扩展/系统包由它传递引入；完整列表可在构建后的 `src\LowAegis\obj\project.assets.json` 中查看。首次构建会从 NuGet 还原这些 MIT 许可的包。许可证说明见 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)。

## 常见问题

**提示 `dotnet` 无法识别**  
安装 .NET 8 SDK，或用 `-Dotnet` 传入 `dotnet.exe` 的完整路径，或设置 `DOTNET` 环境变量。

**PowerShell 阻止运行脚本**  
在当前会话临时放宽执行策略：

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned
```

或者直接用 `dotnet build` / `dotnet run` 命令执行。

**EngineTests 显示 SKIP**  
说明逻辑处理器少于 16 个。其余测试仍可运行；可以使用 `-SkipEngine` 显式跳过。

**IsolationTests 的引导预留段显示 SKIP**  
这是有意的默认安全行为。需要测试时以管理员身份加 `--include-boot`，并确认能承受临时 BCD 修改。
