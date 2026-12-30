# 第三方组件与许可证

LowAegis 使用或依赖以下第三方组件。此处列出主要组件与许可证；发布包中的 .NET 运行时及相关程序集由 Microsoft 按 MIT 许可证提供。

## 运行时与 NuGet 依赖

| 组件 | 版权方 | 许可证 | 来源 |
|---|---|---|---|
| .NET 8 Runtime / Windows Forms | .NET Foundation and Contributors | MIT | https://github.com/dotnet/runtime |
| Microsoft.Diagnostics.Tracing.TraceEvent 4.0.2 | Microsoft Corporation | MIT | https://github.com/microsoft/perfview |
| Microsoft.Diagnostics.NETCore.Client 0.2.661903 | Microsoft Corporation | MIT | NuGet |
| Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2 | Microsoft Corporation | MIT | NuGet |
| Microsoft.Extensions.Logging.Abstractions 8.0.3 | Microsoft Corporation | MIT | NuGet |
| Microsoft.NETCore.Platforms 5.0.0 | Microsoft Corporation | MIT | NuGet |
| Microsoft.Win32.Registry 5.0.0 | Microsoft Corporation | MIT | NuGet |
| System.Collections.Immutable 10.0.7 | Microsoft Corporation | MIT | NuGet |
| System.IO.Pipelines 10.0.3 | Microsoft Corporation | MIT | NuGet |
| System.Reflection.Metadata 9.0.8 | Microsoft Corporation | MIT | NuGet |
| System.Reflection.TypeExtensions 4.7.0 | Microsoft Corporation | MIT | NuGet |
| System.Runtime.CompilerServices.Unsafe 6.1.2 | Microsoft Corporation | MIT | NuGet |
| System.Security.AccessControl 5.0.0 | Microsoft Corporation | MIT | NuGet |
| System.Security.Principal.Windows 5.0.0 | Microsoft Corporation | MIT | NuGet |
| System.Text.Encodings.Web 10.0.3 | Microsoft Corporation | MIT | NuGet |
| System.Text.Json 10.0.3 | Microsoft Corporation | MIT | NuGet |

## 可选下载工具

| 组件 | 版权方 | 许可证 | 说明 |
|---|---|---|---|
| PresentMon | Intel Corporation | MIT | 不随本仓库或 LowAegis 发布包分发；仅在用户使用「抽帧诊断」时从 https://github.com/GameTechDev/PresentMon 官方 Release 下载。 |

PresentMon 的许可证原文版权行为 `Copyright (C) 2017-2024 Intel Corporation`，许可证正文与下方 MIT 文本一致。其官方许可证文件见 https://github.com/GameTechDev/PresentMon/blob/main/LICENSE.txt。

## MIT License

```
MIT License

Copyright (c) the respective copyright holders listed above

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

对于 .NET 运行时及其他 Microsoft 组件，版权声明以其发布包内声明为准；如与上表冲突，以对应组件自身的许可证文件为准。
