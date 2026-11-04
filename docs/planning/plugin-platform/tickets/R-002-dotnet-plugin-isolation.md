---
id: R-002
type: Research
mode: AFK
status: done
labels: []
parent: ../map.md
---

# R-002：.NET 插件加载、卸载与隔离限制

## 问题

核验 .NET 动态程序集加载、依赖解析、可回收卸载、故障隔离与安全边界。

## 前置依赖

无，可独立并行调研。

## 一手来源范围

Microsoft Learn .NET plugin tutorial、AssemblyLoadContext、assembly unloadability、.NET 安全与进程文档；必要时 dotnet/runtime 官方源码。

## 预期产出

已交付：[调研结论](../research/R-002-dotnet-plugin-isolation.md)。

内容包括结论摘要、一手证据、边界风险、项目建议、未核实事项。建议不是项目已确认决策。

## 验收条件

- [x] 明确独立插件包不等于独立进程；AssemblyLoadContext 不等于安全沙箱。
- [x] 区分无需重编译、可卸载、可热更新及可强制终止的前提。
- [x] 列出托管/原生依赖、线程与资源引用造成的卸载限制，所有核心结论附一手来源。
- [x] 简体中文结论文档已实际保存，主代理已读取并核验关键引用。

## 执行与结论

后台调研已完成，Agent ID：`678c6e6f-cea5-427`。

已读取完整结论文档，并抽查 Microsoft 官方插件教程正文。独立插件包可以由同一宿主进程加载，依赖通过 AssemblyLoadContext / AssemblyDependencyResolver 组织；包独立不决定进程数量。具体运行模型仍由决策工单确定。

仅允许子代理写指定研究文件；源码、配置和其他工单只读。跳过构建、测试、格式化，不读取本机凭据或仓库外敏感备份。
