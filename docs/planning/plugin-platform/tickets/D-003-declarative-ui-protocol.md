---
id: D-003
type: Grilling
mode: HITL
status: done
labels: []
parent: ../map.md
---

# D-003：声明式动态 UI 协议与通用组件模型

## 前置依赖

- [D-001](D-001-host-plugin-contract.md)（已完成）
- [D-002](D-002-plugin-package-and-lifecycle.md)（已完成）

## 核心问题

插件如何向客户端描述自己的界面，才能做到：
1. **真正通用**：不把“媒体播放器卡片”这类特定插件的专属界面硬编码成基础组件，而是用通用原语拼出来；
2. **表达力丰富**：支持文本/数字输入框（`Input`）、开关（`Switch`）、下拉单选（`Select`）、滑块（`Slider`）、按钮（`Button`）、图文状态等常见交互，让客户端既能展示丰富信息，也能主动向服务端回传用户输入的参数或直接承载关键配置；
3. **视觉统一**：插件只管逻辑结构与数据绑定，不写死像素/颜色/字体，由 Android 与 WinUI 3 客户端按各自原生设计规范渲染。

## 最终确立方案：3 种轻量布局容器 + 8 种通用基础组件（v1 基础组件库）

参考 Adaptive Cards / Raycast 的声明式 UI 思路，将动态界面统一为一套**“轻量布局容器 + 通用展示/交互组件”**模型，不再单独搞第二套手机端设置表单系统：

### 1. 三种轻量布局容器（只管排列方向与分组，不写像素 CSS）
- **`Section`**：区块/分组容器（支持标题，以及可选的 `collapsible: true` 折叠面板，非常适合在手机卡片里折叠放置“房间号/默认设备”等低频关键配置）。
- **`Row`**：水平排列容器（支持对齐方式与间距等级 `sm / md / lg`，如“左图右文”、“一排图标按钮”、“左标签右开关”）。
- **`Column`**：垂直排列容器。

### 2. 三种通用展示组件（绑定 `$state.xxx` 实时数据）
- **`Text`**：通用文本，通过 `variant` 区分语义（`title` 主标题、`subtitle` 副标题、`body` 正文、`caption` 辅助说明、`badge` 状态胶囊）。
- **`Image`**：图片或矢量图标（支持绑定服务端二进制资源 `$state.coverHash` 或标准图标名 `icon: "play"`，支持尺寸等级 `sm / md / lg` 与圆角样式）。
- **`Progress`**：进度条或状态指示条（适合展示倒计时进度、硬件占用率等）。

### 3. 五种通用交互与输入组件（向服务端发送命令与参数）
- **`Button`**：通用按钮（支持文字、图标、`primary / secondary / danger` 样式、可选二次确认 `confirmText`；点击触发 `command`，执行期间自动处于 loading 防重态）。
- **`Input`**：文本 / 数字输入框（客户端主动向服务端传参的核心组件）：
  - 支持 `inputType: "text" | "number" | "password"`、占位提示 `placeholder`、默认值绑定 `$state.xxx`。
  - **两种传参用法**：
    1. **独立提交**：输入框自带提交动作（回车或右侧内联动作按钮），直接将输入值作为参数调用指定 `command`（例如直接在卡片上修改 YY 房间号、发送一段文本/网址到电脑）。
    2. **表单联动提交**：给 `Input` / `Select` / `Switch` 声明字段名 `field`，点击同一容器内的提交 `Button` 时，自动收集各输入控件的当前值打包成 JSON `args` 一次性发给服务端 `command`。
- **`Switch`**：布尔开关（绑定 `$state.xxx` 布尔值，切换时携带新布尔值调用 `command`）。
- **`Select`**：通用选择器（选项列表既可写死静态 `options`，也可绑定动态数组 `$state.outputDevices`；选中后携带目标 `value` 调用 `command`）。
- **`Slider`**：通用连续数值滑块（支持 `min / max / step` 与单位显示，绑定 `$state.xxx`；客户端统一内置拖动实时预览、100ms 节流发包与失败自动回滚能力，可用于音量、屏幕亮度、定时时长等任意连续值场景）。

### 4. 用通用组件还原复杂卡片的验证（以 `Media` 插件为例）
客户端**不需要**内置任何 `MediaTransportCard` 特例组件，`Media` 插件只需用上述通用组件拼装：
```json
{
  "type": "Column",
  "children": [
    {
      "type": "Row",
      "children": [
        { "type": "Image", "source": "$state.coverHash", "size": "md" },
        {
          "type": "Column",
          "children": [
            { "type": "Text", "value": "$state.title", "variant": "title" },
            { "type": "Text", "value": "$state.artist", "variant": "caption" }
          ]
        }
      ]
    },
    {
      "type": "Row",
      "justify": "space-around",
      "children": [
        { "type": "Button", "icon": "skip-prev", "command": "prev" },
        { "type": "Button", "icon": "$state.playIcon", "command": "play_pause", "variant": "primary" },
        { "type": "Button", "icon": "skip-next", "command": "next" }
      ]
    }
  ]
}
```

### 5. 配置承载策略
- **重度本机配置归桌面端**：涉及本机文件系统浏览（如找 `steam.exe` 路径）、应用白名单管理等，放在桌面 WinUI 3 管理端。
- **手机端直接通过卡片组件承载关键配置**：像“修改 YY 房间号”、“选择电竞目标音频设备”这类可能需要在手机上随手改的轻量配置，插件只需在自己的 `UiDescriptor` 里放一个可折叠的 `Section`（内含 `Input` 或 `Select`），就能直接在遥控卡片上查看和修改，无需在手机端另外设计独立的“插件设置页”机制。
