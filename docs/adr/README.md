# 架构决策

| 决策 | 回答的问题 |
|---|---|
| [0001 单用户信任模型与独立设备授权](0001-per-device-credentials.md) | 谁能控制电脑，哪些权限只留给本机？ |
| [0005 可信插件平台与声明式跨端界面](0005-plugin-platform-v3-architecture.md) | 怎样扩展能力而无需三端同步发布？ |
| [0006 常驻 Host 与按需运行的 Desktop](0006-cli-buildable-desktop-shell.md) | 为什么关闭管理窗口后手机仍能控制电脑？ |
| [0007 命令执行与状态一致性](0007-command-and-state.md) | 断线后如何判断操作结果和电脑的当前状态？ |

产品范围见[产品契约](../product.md)，代码入口见[架构地图](../architecture.md)。
