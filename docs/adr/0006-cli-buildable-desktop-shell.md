# 常驻 Host 与按需运行的 Desktop

Host 在当前 Windows 登录会话中常驻，负责托盘和后台控制。Desktop 只在需要管理窗口时运行。将两者拆成独立进程，关闭窗口即可释放界面资源，手机仍可控制电脑。

代价是桌面端要处理宿主启动、断线和重连。桌面端与手机端共用 [v3 控制协议](0005-plugin-platform-v3-architecture.md)，由宿主维护唯一的控制状态。桌面端通过本机管理接口查看配对码、管理插件，不直接加载插件。

计划重启 Host 时，Desktop 保留窗口并重新连接。从托盘退出时，Host 通知 Desktop 一同关闭。

Desktop 采用 WinUI 3 自包含发布，以更大的发行目录换取免装 Windows App SDK 运行时。
