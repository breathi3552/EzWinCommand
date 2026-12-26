# EzWinCommand

讨论架构或准备实现时，先读取 `docs/architecture.md`，区分已确定、初步共识、建议与待设计。
确定功能范围或修改产品行为前，读取 `docs/product.md`。审阅架构决策前，沿 `docs/adr/README.md` 查阅相关 ADR。

## 测试

相关改动完成后，主代理统一用 `pwsh -File ./test.ps1 -Suite <套件>` 验证。按影响选 Host、Desktop、Plugins、Mobile，逗号分隔；可加 `-Filter 测试名`。同一工作区的脚本会排队。验证期间暂停相关编辑，不绕过脚本另行构建、测试或发布。

## Agent skills

### Issue tracker

重构阶段使用纳入 Git 的本地 Markdown；重构合入后切换到 GitHub Issues。
处理工单、决策地图及阶段切换前，读取 `docs/agents/issue-tracker.md`。

### Triage labels

使用标准五角色标签。分诊前读取 `docs/agents/triage-labels.md`。

### Domain docs

采用多上下文组织。命名领域概念、划分上下文或记录架构决策前，读取 `docs/agents/domain.md`。
