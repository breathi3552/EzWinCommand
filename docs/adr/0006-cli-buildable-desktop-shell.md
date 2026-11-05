# 桌面管理端采用纯 CLI SDK 可编译的代码式 Microsoft.WindowsDesktop.App 独立进程宿主

- **状态：** Accepted

EzWinCommand 的 Windows 端采用“常驻轻量后台宿主（`EzWin.Host`）+ 按需启动独立桌面管理进程（`EzWin.Desktop`）”双进程拓扑，且 `EzWin.Desktop` 采用纯 C# 代码构建的 `Microsoft.WindowsDesktop.App`（`net8.0-windows`）视图层承载四大管理页面与 11 组件 `DeclarativeUiEngine`，而不依赖仅在完整 Visual Studio 安装下可用的 WinUI 3 `XamlCompiler.exe` MSBuild 任务。这样既保证了在纯 CLI `.NET 8 SDK` 环境下全解决方案 `dotnet build` 与 `dotnet test` 100% 独立编译通过，又维持了关闭管理窗口即彻底退出桌面进程、常驻后台零 UI 内存开销的体验。

## Consequences

`EzWin.Desktop` 严禁直接链接插件 DLL 或绕过宿主读写内部状态，必须 100% 通过本机 Loopback `HTTP + SSE`（`http://127.0.0.1:8080/api/v3/*`）与 `EzWin.Host` 通信；当用户直接双击启动 `EzWin.Desktop` 且检测到后台宿主未运行时，由 `HostProcessSupervisor` 在后台自动拉起 `EzWin.Host` 并等待就绪。
