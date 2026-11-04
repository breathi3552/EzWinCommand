---
id: R-003
type: Research
mode: AFK
status: done
labels: []
parent: ../map.md
---

# R-003：JSON Schema 与 Expo 动态界面的实际边界

## 问题

核验 JSON Schema 的职责、描述驱动界面的额外协议，以及 Expo 原生模块与更新边界。

## 前置依赖

无，可独立并行调研。

## 一手来源范围

json-schema.org 官方规范、Expo 官方 development builds / native code / runtime version / updates 文档，必要时 React Native 官方文档。

## 预期产出

已交付：[调研结论](../research/R-003-schema-expo-dynamic-ui.md)。

内容包括结论摘要、一手证据、边界风险、项目建议、未核实事项。建议不是项目已确认决策。

## 验收条件

- [x] 区分数据验证与 UI 布局/控件/绑定；指出需要额外约定的内容。
- [x] 区分 Expo Go、development build、原生模块变更、兼容 runtime 的应用更新。
- [x] 给出支持“新 Windows 插件无需重打包 App”的准确范围，不替项目选控件框架；核心结论附一手来源。
- [x] 简体中文结论文档已实际保存，主代理已读取并核验关键引用。

## 执行与结论

后台调研已完成，Agent ID：`ce7b1f95-448d-49e`。

已读取完整结论文档，并抽查 JSON Schema Validation §9 与 Expo development builds 官方正文。JSON Schema 提供数据约束及辅助注解；UI 布局、控件和绑定需要项目约定。Expo 原生模块属于应用构建，插件描述刷新属于业务数据更新。

仅允许子代理写指定研究文件；源码、配置和其他工单只读。跳过构建、测试、格式化，不读取本机凭据或仓库外敏感备份。
