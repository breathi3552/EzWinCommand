# EzWinCommand

讨论架构或准备实现时，先读取 `docs/architecture.md`，区分已确定、初步共识、建议与待设计。
确定功能范围或修改产品行为前，读取 `docs/product.md`。审阅架构决策前，沿 `docs/adr/README.md` 查阅相关 ADR。

## 测试

相关改动完成后，主代理统一用 `pwsh -File ./test.ps1 -Suite <套件>` 验证。按影响选 Host、Desktop、Plugins、Mobile，逗号分隔；可加 `-Filter 测试名`。同一工作区的脚本会排队。验证期间暂停相关编辑，不绕过脚本另行构建、测试或发布。

新增或修改跨端消息时，按 `docs/architecture.md` 的开发验证约定更新 `tests/contracts/` 共享样本，用 `pwsh -File ./test.ps1 -Contracts` 验证。

## Agent skills

### Issue tracker

处理工单前，读取 `docs/agents/issue-tracker.md`。

### Triage labels

使用标准五角色标签。分诊前读取 `docs/agents/triage-labels.md`。

### Domain docs

采用多上下文组织。命名领域概念、划分上下文或记录架构决策前，读取 `docs/agents/domain.md`。
