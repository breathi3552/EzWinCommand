---
id: R-001
type: Research
mode: AFK
status: done
labels: []
parent: ../map.md
---

# R-001：Windows 会话、后台运行与 WinUI 3 限制

## 问题

核验用户会话、锁屏/注销、Session 0、交互式系统调用及 WinUI 3 部署限制。

## 前置依赖

无，可独立并行调研。

## 一手来源范围

Microsoft Learn Windows Services / interactive services、Windows 会话与桌面文档、WinUI 3 / Windows App SDK 官方文档，必要时官方 API 定义。

## 预期产出

已交付：[调研结论](../research/R-001-windows-session-runtime.md)。

内容包括结论摘要、一手证据、边界风险、项目建议、未核实事项。建议不是项目已确认决策。

## 验收条件

- [x] 区分锁屏、注销、未登录、多个会话；明确桌面能力是否可由系统级运行环境直接实现。
- [x] 核验 WinUI 3 运行与部署前提，不替用户决定进程方案。
- [x] 每项核心结论附一手来源；未核实项独立列出。
- [x] 简体中文结论文档已实际保存，主代理已读取并核验关键引用。

## 执行与结论

后台调研已完成，Agent ID：`d903e361-ab66-4fa`。

已读取结论文档，并抽查 Microsoft Interactive Services 与 WinUI 3 官方正文。交互桌面与系统服务属于不同执行环境；WinUI 3 支持 C# 桌面应用及多种部署方式。上述事实供运行拓扑和 UI 选型使用，具体采用方案仍待确认。

仅允许子代理写指定研究文件；源码、配置和其他工单只读。跳过构建、测试、格式化，不读取本机凭据或仓库外敏感备份。
