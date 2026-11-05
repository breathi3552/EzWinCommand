# 18 — EzWin.Host 真实 Kestrel 端口绑定（0.0.0.0:8080）与 /api/v3/identity 局域网 IP/端口真实暴露

- **角色标签：** `status:ready-for-agent`

**要实现的行为：** 用户直接启动 EzWin.Host 可执行文件时，宿主默认绑定 http://0.0.0.0:8080（支持通过 appsettings.json、环境变量 EZWIN_PORT 或命令行 --urls 覆盖），不再回退至 127.0.0.1:5000；请求 GET /api/v3/identity 时返回真实监听端口（如 8080）以及本机有效局域网 IPv4 地址列表（addresses 字段），消除 port: null。

**前置依赖：** 无——可以立即开始

**状态：** ready-for-agent

- [ ] 新增 `src/EzWin.Host/appsettings.json`（配置 CopyToOutputDirectory=PreserveNewest），并在 `Program.cs` 中配置默认 Kestrel/WebHost 监听地址为 `http://0.0.0.0:8080`（当外部未显式指定 `Urls` 或测试服务器环境时生效，兼容 `EZWIN_PORT` 环境变量与 `WebApplicationFactory` 测试宿主）。
- [ ] 在 `ServerIdentityResponse`（`src/EzWin.Protocol/IdentityDtos.cs`）中新增 `List<string> Addresses { get; set; } = new();` 字段，并在 `/api/v3/identity` 端点中填充真实解析出的监听端口（默认 `8080`，绝不为 `null`）与 `MdnsAdvertiser.GetValidLanIPv4Addresses()` 获取的本机局域网 IPv4 地址列表。
- [ ] 新增自动化测试并在真实进程拉起时验证 `GET http://127.0.0.1:8080/api/v3/identity` 返回 `port: 8080` 及非空 `serverId`。
