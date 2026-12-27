# EzWinCommand 架构地图

Windows 宿主管理授权、插件和状态。桌面管理端与 Android 通过同一套控制协议使用插件。产品范围见[产品契约](product.md)，选型理由见[架构决策](adr/README.md)，业务用词见[领域索引](../GLOSSARY-MAP.md)。

## 运行边界

```mermaid
flowchart LR
    A[Android] <-->|局域网 HTTP + SSE| H
    D[Windows 桌面管理端] <-->|本机 HTTP + SSE| H
    subgraph Windows 宿主进程
        H[宿主] <-->|命令与状态| P[可信插件]
    end
    P <--> W[Windows 系统能力]
```

宿主随当前 Windows 用户会话运行，持有托盘图标。桌面端按需启动，关闭窗口不影响手机控制。从托盘退出时，宿主通知桌面端关闭并停止插件。

| 修改目标 | 代码入口 | 职责边界 |
|---|---|---|
| 启动与本机管理 | `src/EzWin.Launcher`、`src/EzWin.Desktop` | 启动器提供统一入口；WinUI 3 桌面端连接或拉起宿主，通过本机接口管理配置和插件。 |
| 发现、授权和调度 | `src/EzWin.Host` | 发布局域网服务、核实设备身份、加载插件、分发命令并汇总状态。具体自动化行为留在插件内。 |
| 插件与系统集成 | `plugins/`、`src/EzWin.PluginAbstractions` | 插件通过共享契约声明能力和界面，管理各自的 Windows 资源。电竞模式通过宿主调用音频和应用控制能力。 |
| 协议与移动控制 | `src/EzWin.Protocol`、`mobile/src/` | Windows 端共享协议模型；Android 使用 React Native 与 Expo，独立读取协议数据、保存配对信息并渲染控制界面。 |

## 从连接到控制

1. **定位电脑。** 手机通过 mDNS 发现或手填地址，读取 `/api/v3/identity` 核对电脑身份。配对后使用设备密钥访问受保护接口。本机管理接口 `/api/v3/admin/` 只允许回环访问。
2. **生成界面。** 两端从 `/api/v3/catalog` 读取插件目录和控件描述，将控件绑定到插件状态和命令。界面直接消费宿主提供的数据，不加载插件代码。
3. **执行命令。** 客户端向 `/api/v3/commands/{pluginId}/{commandId}` 提交参数。按钮合并所在容器的表单字段与固定参数，同名时固定参数优先。没有参数时可省略请求体，JSON `null` 不等于省略。宿主校验后交给插件，等待最终结果。请求断开不会自动取消已受理的操作。
4. **同步状态。** `/api/v3/state` 提供全量快照，`/api/v3/events` 通过一条服务端事件流（SSE）推送状态和目录变化。客户端按修订号处理更新，重连后重新校准。封面等二进制资源单独获取。

## 部署与数据

发行时只改根目录的 [`VERSION`](../VERSION)，例如 `0.3.0`。Windows 产品版本、Expo 预构建和 CI 产物名共用它。Android 的 `versionCode` 为主版本 × 1,000,000 + 次版本 × 1,000 + 修订号；已有本地原生工程需重新执行 Expo 预构建。插件版本和宿主程序集兼容版本独立维护。

[`publish.ps1`](../publish.ps1) 生成 Windows 发行目录。根目录的 `EzWinCommand.exe` 是启动入口，`host/` 和 `desktop/` 分别放置宿主和桌面端。内置插件位于 `host/bundled-plugins/`，同标识的用户插件优先加载。

| 模式 | 数据目录 | 用户插件目录 |
|---|---|---|
| 常规 | `%LocalAppData%/EzWinCommand/data/` | `%LocalAppData%/EzWinCommand/plugins/` |
| 便携（发布时指定 `-Portable`） | 发行目录下的 `data/` | `data/plugins/` |
| 指定 `EZWIN_DATA_DIR` | 指定目录 | 指定目录下的 `plugins/` |

数据目录内的 `config/` 保存宿主和插件配置，`state/` 保存电脑身份及配对记录，`logs/` 保存诊断日志。路径解析规则见 [InstallationPaths.cs](../src/EzWin.Protocol/InstallationPaths.cs)。

## 开发验证

- **跨端契约**：新增或修改消息时，先在 [共享样本](../tests/contracts/) 中复用或新增一份最小 JSON，只列客户端依赖的字段。Host 或插件测试用真实输出和请求处理验证样本，Android 测试用同一份样本驱动控件、核对实际请求或界面状态。测试名以 `WireContract_样本文件名` 开头（不含 `.json`）。`pwsh -File ./test.ps1 -Contracts` 与推送、PR 检查按通过记录核对两端覆盖。
- **局域网发现**：两项真实组播测试默认跳过。在允许组播且 UDP 5353 可用的可信局域网中，设置环境变量 `EZWIN_TEST_MULTICAST=1` 后运行 `pwsh -File ./test.ps1 -Suite Host -Filter MdnsDnsSdProtocolTests`，验证服务公告、下线通知和查询响应。手机能否发现电脑仍须跨设备验证。
- **实机验收**：分别在目标环境验证 Android 安全存储、Windows 托盘与窗口、登录自启、权限提升与防火墙、显示器关屏与键鼠唤醒、声卡与播放器、YY 进房和 Steam 启动。测试替身只能证明请求与响应处理；未实际观察到的外部效果应标为未验证。
