# R-003：JSON Schema 与 Expo 动态界面的实际边界

- 核验日期：2026-11-03（UTC）。
- 对应工单：`../tickets/R-003-schema-expo-dynamic-ui.md`。
- 项目基线：[`docs/architecture.md`](../../../architecture.md)，特别是第 1、2.4、6 节；当前是架构规划，Expo 工作流、原生扩展与界面协议尚未定稿。
- 性质：事实调研与设计建议，不是选型决议；不选择控件框架，不提供实现或原型。
- 核验方法：实际获取并阅读下列官方页面正文；`web_access.fetch` 报内部错误后，改用 HTTPS GET（curl / Python urllib）读取官方 HTML 并提取正文。本任务由独立后台调研代理完成，主代理随后回读并抽查关键来源。仅写本文件，未运行构建、测试、格式化或 linter。

## 1. 结论摘要

1. **【官方事实】JSON Schema 提供数据结构约束、子模式组合、引用和元数据注解；元数据能辅助生成 UI，但标准没有定义完整的页面布局、控件选择或交互运行时。** Validation §9 明确说明基础注解并非完整功能集，可通过额外词汇表扩展。因此“JSON Schema 驱动”可以成立，但不能等同于“只要一个标准 Schema 就具备全部动态界面语义”。[S1] [S2]
2. **【项目推论】本项目需要额外约定 UI 描述与能力/状态绑定协议。** 同一个数值范围可以呈现为输入框或滑杆，`enum` 可以呈现为不同选择控件；Schema 验证的是值，具体映射由客户端约定。动作 ID、参数映射、状态订阅、提交时机、进度、错误和危险操作确认，也需要项目定义。[S1] [S2] 项目已有方向与此一致，见架构第 2.4、4、6 节。
3. **【官方事实】Expo Go、development build 和生产应用更新是不同概念。** Expo Go 带固定的原生库；development build 是自己的开发用原生 App，可以纳入所需原生库与配置，但新增原生依赖后仍须重建。开发中的 JS 热重载并不等于生产端已配置应用更新。[S4] [S5] [S6] [S7] [S9]
4. **【官方事实】EAS/Expo Update 可交付 JS、样式、图片等非原生部分，前提是与已安装二进制的原生 runtime 兼容。** 原生代码变化要构建新二进制；仅把 `runtimeVersion` 改成相同字符串不会创造兼容性。官方文档给出了版本未变、却新增原生库导致旧构建加载失败的反例。[S8] [S9]
5. **【项目推论】“新 Windows 插件无需重打包 App”的准确范围是：插件只增加客户端现有通用运行时能够解释的数据、能力与界面描述，并复用已支持的通信及交互语义。** 这类变化是业务数据刷新，不要求发布 App 代码更新；新的 JS 渲染能力可能通过兼容 runtime 的应用更新交付，新的 Android 原生能力则需要新二进制。三者必须分开描述。[S1] [S6] [S8] [S9] [S10]

## 2. JSON Schema：已核实的一手证据与 API 事实

本节使用官方 Draft 2020-12 Core / Validation 文本作为核验基准；这不代表项目已选择该方言或某个验证器。

| 核验点 | 官方事实与证据位置 | 对本项目的边界解释（推论） |
|---|---|---|
| 数据约束与注解不同 | Core §4.3.1 区分 assertions、annotations、applicators 等；Validation §3 说明 validation 对实例结构施加约束，非断言信息以注解提供。[S1] [S2] | 参数、结果、状态及 UI 描述本身都可以用 Schema 校验结构；通过校验不等于描述能被客户端执行。 |
| 类型、值域与必填 | Validation §6.1 定义 `type`、`enum`、`const`；§6.2 定义 `minimum`、`maximum`、`multipleOf`；§6.5.3 的 `required` 约束对象属性存在。[S2] | 能声明“0–100 的整数且必填”；不会因此标准化滑杆样式、单位、拖动节流或提交动作。 |
| UI 辅助信息 | Validation §9 称基础元数据用于文档及 UI 展示，但“not intended to form a comprehensive set of features”；§9.1 允许用 `title`、`description` 装饰 UI。[S2] | 可以复用标题、说明等信息；布局、顺序、分组、控件变体仍需额外语义。不能声称 JSON Schema 完全不涉及 UI，也不能声称其已规定完整 UI。 |
| 默认值 | Validation §9.2 把 `default` 定义为元数据；官方 Annotations 指南明确写道：该值不在验证过程中填补缺失值。[S2] [S3] | 初始化表单、缺省参数补齐、空值与缺失值的区别，以及默认值由谁应用，均须另行约定。 |
| 只读/只写 | Validation §9.4 将 `readOnly`、`writeOnly` 定义为注解；可辅助 UI，例如应用可以选择隐藏输入内容的控件。[S2] | 注解不是权限校验器、加密机制或自动脱敏器；宿主仍应执行授权与数据裁剪，客户端明确禁用/隐藏行为。 |
| 格式 | Validation §7.2.1 的 Format-Annotation 默认不执行格式断言；可选开启的实现须说明支持程度。§7.2.2 的 Format-Assertion 要求支持相应断言，且只涉及语法，不保证实体存在或可访问。[S2] | `format` 既不保证控件选型，也不能单独证明 URI 可访问或设备 ID 当前有效。两端必须约定格式验证行为。 |
| 条件与引用 | Core §10.2.2 的 `if` / `then` / `else` 决定哪些子模式参与求值；§8.2.3.1 的 `$ref` 引用另一个 Schema。[S1] | 条件校验不是标准的控件显隐/启用协议；`$ref` 也不是对实时状态源或远端动作的绑定。复用这些结构辅助 UI 是客户端额外约定。 |
| 方言与扩展 | Core §8.1.1：`$schema` 标识方言及元模式，缺失时行为由实现决定。§6.5：自定义关键词不能假设其他实现支持；未知关键词 SHOULD 被作为注解处理。[S1] | 在 Schema 中放入 `widget`、`layout`、`action` 一类项目字段，不会让通用验证器或 App 自动理解它们。 |
| 必需词汇表 | Core §8.1.2：元模式可通过 `$vocabulary` 声明必需词汇表；不认识其中值为 `true` 的词汇表时，实现 MUST 拒绝处理。该关键词在非元模式处理场景中 MUST 被忽略。[S1] | 若选择自定义方言，应验证工具链支持；不能在普通插件数据中随意加入 `$vocabulary`，就认为完成了 App 兼容协商。 |

### 2.1 仍需额外约定的内容

以下是**设计建议**，依据上述标准职责边界及项目架构第 4、6 节提出；不是 JSON Schema 或 Expo 已提供的项目协议。[S1] [S2]

| 协议面 | 至少需要回答的问题 |
|---|---|
| UI 结构与呈现 | 页面/区块/控件树、排列与分组、控件类型及参数、单位和标签、图标/资源引用、本地化与无障碍信息如何表达？同一数据类型怎样选择呈现？ |
| 动作绑定 | 控件事件对应哪个稳定能力/动作 ID？参数从哪些输入取值、如何映射？点击、拖动中、拖动结束分别是否提交？ |
| 状态绑定 | 状态源与字段路径是什么？快照、变化通知、缺失/过期值如何处理？动态设备列表从何处取得，选中项失效怎么办？ |
| 交互与反馈 | 本地草稿/预览与服务端权威值如何协调？请求中、成功、拒绝、超时、长任务进度怎样展示？是否允许重复提交、取消和重试？ |
| 条件与安全操作 | 显示/启用条件依赖哪些状态？条件表达式的可用操作与求值规则是什么？危险操作如何确认，如何防止描述绕过授权？ |
| 兼容与生命周期 | UI 协议版本、必需/可选客户端特性怎样协商？未知控件能否安全降级？插件禁用、更新、卸载及断线时如何撤销界面、订阅和在途编辑？ |
| 验证行为 | Schema 方言、支持的关键词/格式、默认值策略、验证时机、服务端错误到字段的映射如何统一？ |

**【建议】先定义逻辑职责，再决定序列化组织。** “数据 Schema + 独立 UI 描述”与“含自定义 UI 词汇表的方言”都可继续评估；也可以用 JSON Schema 校验 UI 描述文档本身。无论放在几个 JSON 文件中，语法校验与渲染/绑定语义都应分别定义。这里不选择表单库、控件库或渲染框架。[S1]（§6.5、§8.1.2）、[S2]（§9）

## 3. Expo：开发、原生模块和应用更新边界

### 3.1 官方事实

| 场景 | 已核实事实 | 一手来源 |
|---|---|---|
| Expo Go | 是预构建的体验/学习环境，原生库集合固定；JS 只能使用已包含的原生 API。安装一个未内置的原生库到项目依赖中，不会把它的原生代码加入 Expo Go。[S5] | FAQ 的 “Difference between Expo Go and development builds” 及 “Use libraries with native code that aren't in Expo Go”。 |
| Development build | 是自己的开发用原生 App，可改变原生库和原生配置；官方通常使用 `expo-dev-client` 增强开发工具、启动器和调试体验。它不是生产分发包的同义词。[S4] [S5] | Introduction to development builds；FAQ。 |
| 开发阶段只改 JS/TS | 底层原生代码不变时，无需再次执行原生构建，可以连接开发服务器加载 JS。[S4] [S7] | Introduction 的 “Rebuild when native code changes”；Use a development build。 |
| 新增/更新原生库 | 需要把原生代码纳入新构建。官方流程是安装库、必要时配置 config plugin，再创建新的 development build；Use a development build 用 `expo-secure-store` 举例说明必须重建。[S6] [S7] | Add custom native code；“Rebuild a development build”。 |
| 原生配置与 SDK | Introduction 把安装/更新含原生代码的库、App 配置变化、Expo SDK 升级列入原生目录再生成及重建的工作流。Add custom native code 说明 config plugin 可修改 `AndroidManifest.xml` / `Info.plist` 等原生配置。[S4] [S6] | **【项目推论】**这是原生项目生成/构建阶段的变化，不能把 config plugin 当作设备端动态插件加载器。 |
| 应用更新 | EAS/Expo Update 服务通过 `expo-updates` 交付 JS、样式、图片等非原生内容；官方快速开始要求先创建包含该库的新构建。[S9] | Expo Update 的简介与 Quick start。 |
| 原生 runtime | 二进制中的原生层不能通过应用更新更换；更新层必须与其兼容。原生代码改变时，需要新构建，并维护正确的 runtime 版本。[S8] | Runtime versions and updates 的开篇及 “Avoiding incompatible updates”。 |
| 更新路由 | 对普通发布构建，更新的目标平台与 `runtimeVersion` 必须分别精确匹配；channel 连接到包含更新的 branch。[S10] | How Expo Update works 的 “Matching updates and builds”。 |
| 开发环境例外 | Updates API 在 Expo Go 中不可用；`Updates.channel` 文档说明 Expo Go 和 development builds 不固定到某一 channel，可运行与自身原生 runtime 兼容的更新。[S11] | **【建议】**不应直接把开发客户端的加载能力当作生产 channel 路由验证。 |

这里的“原生模块”指 **Android/iOS App 内的原生代码与视图**。Windows 上的 .NET 插件是项目另一端的执行单元；按当前架构第 2.4 节，不复制到 Android 执行。两者不能因为都叫“插件/模块”而混同。

### 3.2 `runtimeVersion` 是兼容标签，不是自动安全证明

- **【官方事实】手动管理时，开发者负责在安装或更新原生代码后调整 `runtimeVersion`。** 官方反例是二进制仍为 `1.0.0`，后续 JS 引入新增原生库却未变版本：旧构建会认为更新兼容，并可能因缺少原生代码失败，错误恢复机制可能尝试回退。[S8]
- **【官方事实】`appVersion` 策略跟随 App 版本变化。** 改原生 runtime 却忘记提升 App 版本，仍可能造成不兼容；`fingerprint` 策略依据项目指纹计算 runtime，覆盖 SDK 升级、添加自定义原生代码等变化，代价可能是更频繁地构建。[S8] [S11]
- **【项目推论】Expo runtime 与本项目 UI/能力协议是两套兼容维度。** 前者描述 JS—原生接口；后者决定 App 是否理解 Windows 发来的控件、动作和状态语义。runtime 相同不代表认识某个新控件或新插件协议。[S10] [S1] [S2]
- **【建议】未来分别维护 Schema 方言、UI/能力协议及客户端特性、Expo 原生 runtime 的兼容关系。** 不把 `runtimeVersion` 当作所有协议的总版本号；runtime 策略本次不作选择。[S1] [S8] [S10]

### 3.3 应用更新的交付条件

**【官方事实】应用更新需要先在二进制中集成并配置更新能力；下载、检查和应用时机可配置，可能在后续启动或 reload 时生效，并非等同于业务状态的即时推送。** SDK 文档区分宿主服务 Expo Update 与客户端库 `expo-updates`，后者也可对接实现 Expo Updates 协议的其他服务。[S9] [S10] [S11]

**【官方事实】技术上能 OTA 交付，不等于自动满足商店规则。** Expo 官方要求更新遵循对应平台及 App Store / Play Store 的规则，并指出规则会变化。[S9]（FAQ “What guidelines must I follow when publishing updates?”） 本次未另行审阅商店政策，不能据此确认某种插件式扩展一定获准分发。

## 4. “新 Windows 插件无需重打包 App”的准确范围

本节是结合项目架构与官方边界的**条件推论**，不是对尚未实现的客户端能力作保证。

| Windows 插件或平台变化 | 描述刷新是否足够 | App 侧准确边界及依据 |
|---|---|---|
| 新增插件，使用已有按钮、滑杆、表单、状态展示及既有动作/订阅语义 | 在客户端已实现相应协议、控件及绑定时，足够 | 获取描述、状态并重新协调界面即可；不需要新 App 二进制，也不需要为这个插件发布 JS 更新。标准允许应用解释注解/扩展，具体行为由项目运行时提供。[S1] [S2] |
| 插件增加字段、范围或静态选项，仍在已支持的 Schema 与 UI 子集内 | 条件同上 | 数据合法性与客户端可解释性都要满足；仅“Schema 有效”不足以证明 UI 可用。[S1] [S2] |
| 插件要求客户端未认识的新控件/交互，但可完全复用现有原生能力 | 不足够 | 必须先增加 App 代码能力。若更新机制已配置、与现有 runtime 兼容且符合分发规则，可通过 JS 应用更新交付，不一定重建原生二进制；这仍是 App 软件更新，不是单纯装 Windows 插件。[S8] [S9] |
| 插件要求 App 新增未编入的原生模块、原生视图或原生权限/配置 | 不足够 | 需要构建并安装/分发包含该原生能力的新二进制；development build 不能绕过，OTA 也不能补上缺失的原生层。[S4] [S6] [S7] [S8] |
| 插件要求不兼容的 UI/能力协议 | 不足够 | 老 App 需要兼容路径或升级。升级能否只走 JS 更新，继续取决于原生 runtime；不能承诺所有新协议都无需二进制更新。[S1] [S8] [S10] |
| Windows 插件仅改变服务端实现，公开能力和交互契约保持兼容 | 原则上无需 App 更新 | 这是基于项目职责分离的推论；不涵盖 Windows 宿主能否热卸载/热更新 DLL，后者不在本工单核验范围。项目依据：架构第 2、6、7 节。 |

**【建议采用的范围表述】**

> 在客户端已支持的界面描述协议、控件与交互能力、通信契约范围内，新增或更新 Windows 插件通过描述和状态数据刷新呈现，无需修改或重新打包 App。扩展客户端 JS 能力可评估兼容 runtime 的应用更新；新增或改变原生能力需要构建并分发新 App 二进制。

该表述以 JSON Schema 的应用扩展边界及 Expo 的原生/更新分层为依据。[S1] [S2] [S8] [S9] 不应把“无需重新打包”扩大为“客户端永远不升级”“任意控件随插件自动可用”或“Windows 插件可以给 Android 注入原生代码”。

## 5. 风险与未知项

### 5.1 已有证据支持的风险与建议

| 风险 | 证据与项目处置建议 |
|---|---|
| 验证通过，却不能渲染或安全调用 | 未知扩展关键词可以作为注解，标准验证不会替客户端实现语义。[S1] **建议：**单独检查客户端必需特性；未知关键控件/绑定应阻止相关操作并显示原因，可选展示才允许安全降级。 |
| 客户端与宿主验证不同 | `default` 不自动补齐，`format` 的断言支持与选项不同。[S2] [S3] **建议：**明确可移植 Schema 子集、格式行为和默认值处理；宿主对调用参数重新验证。 |
| 将只读/隐藏误作安全控制 | `readOnly` / `writeOnly` 是注解，UI 使用方式包含应用自行选择的行为。[S2] **推论与建议：**权限、敏感值裁剪和日志脱敏应由受信任端落实，不能只靠控件隐藏。 |
| 描述/Schema 耗尽资源 | Core §13 明确提醒不可信 Schema/实例、过量注解、无限循环和资源消耗。[S1] **建议：**限制文档大小、嵌套深度、引用解析及资源加载范围；绑定表达式采用受限规则，不执行描述中的任意脚本。具体限额尚待设计。 |
| runtime 标记错误导致故障 | 官方给出新增原生依赖却未变 runtime 的失败例子，回退只是可能的错误恢复。[S8] **建议：**不以回退代替兼容检查，后续验证实际发布二进制与更新组合。 |
| 客户端版本分散、更新时机不同 | 更新按 runtime/platform 路由，获取和应用时机可配置。[S10] [S11] **推论与建议：**Windows 不应假设所有 App 已获得最新渲染器；新描述应携带兼容要求，允许旧客户端明确拒绝。 |
| 技术边界与分发规则混淆 | Expo 要求遵守商店规则。[S9] **建议：**在确定分发渠道后单独核验政策，不把本调研当作商店审核结论。 |

### 5.2 仍未解决／未核实

1. **项目选择未定：**Schema 方言、验证器及一致性子集；独立 UI 描述还是扩展词汇表；控件框架与渲染器均未选择，未进行库级兼容、性能或无障碍实测。
2. **项目协议未定：**首批控件和交互集合、状态/动作绑定语法、资源模型、动态选项、断线恢复、版本协商与安全降级规则。不能据本次规范阅读认定现有方向已覆盖首批插件全部交互。
3. **原生需求未核实：**局域网发现、安全存储、前后台行为等是否需要哪些具体库/权限、它们是否被某版 Expo Go 内置、目标 Android/Expo SDK 的限制，须对选定版本和具体 API 单独调研；本次没有作能力可用性保证。
4. **构建与更新未定：**development build 的采用方式、生产构建和分发渠道、是否集成 `expo-updates`、使用托管还是其他更新服务、runtime 策略、更新签名/信任及回退流程。官方存在这些机制，不代表项目已启用。
5. **分发合规未核实：**未审阅 Play Store / App Store 最新条款，也未验证项目的描述驱动范围在具体分发渠道下的合规性。
6. **资料版本范围：**Expo 页面为核验日的在线文档，`latest` SDK 页面是浮动地址；项目尚未锁定 SDK。落地时应针对选定版本复核 API，不能把此处事实当作所有历史/未来 SDK 的保证。

## 6. 针对本项目的下一步建议

以下均为待讨论建议，不改变现有架构决策。

1. **把“JSON Schema 驱动”细化成三项契约：数据约束、UI 呈现、能力/状态绑定。** 可以共享文档与工具，但分别定义语义及兼容规则；不先决定控件框架。[S1] [S2]
2. **先用首批场景审查协议表达力，再选渲染库。** 用架构已列出的音量拖动预览/权威确认、设备切换等待结果、长任务进度、危险操作确认作设计样例；检查缺失的是控件还是交互契约。样例不自动升级成已批准协议。
3. **把“新增插件无需 App 发布”设为有边界的能力。** 描述仅使用客户端已支持的声明式能力；新特性通过显式协商暴露。将插件描述刷新、App JS 更新、原生二进制发布作为三条独立生命周期。[S1] [S8] [S9] [S10]
4. **按实际原生需求评估 Expo 开发路径。** Expo Go 可用于其能力范围内的探索；若选定功能依赖未内置原生库或配置，应安排 development build 与后续生产构建。不要为满足“无需打包”目标而假设所有设备能力均可由 JS 或 Schema 获得。[S4] [S5] [S6] [S7]
5. **以后分别验收描述兼容与 App 更新兼容。** 前者检查旧客户端面对新插件的行为；后者检查生产式构建、runtime 和更新内容的组合。本次只提出后续验收维度，没有创建原型或运行验证。[S1] [S8] [S10] [S11]

## 7. 已实际查阅的一手来源

以下来源均实际读取正文，而非仅采集 URL 或搜索摘要。短引语保留英文原文，便于复核。

- **[S1] JSON Schema Draft 2020-12 — Core**  
  https://json-schema.org/draft/2020-12/json-schema-core  
  核验章节：§1、§4.3.1–4.3.2、§6.5、§7.6、§8.1.1–8.1.2、§8.2.3.1、§10.2.2、§13。关键语句：扩展支持须显式约定；“Unknown keywords SHOULD be treated as annotations”。
- **[S2] JSON Schema Draft 2020-12 — Validation**  
  https://json-schema.org/draft/2020-12/json-schema-validation  
  核验章节：§3、§6.1–6.2、§6.5.3、§7.2、§9。关键语句：基础 UI/文档注解“not intended to form a comprehensive set of features”。
- **[S3] JSON Schema — Annotations（官方解释性指南）**  
  https://json-schema.org/understanding-json-schema/reference/annotations  
  关键语句：`default` “is not used to fill in missing values during the validation process”。规范性依据仍以 [S1] [S2] 为主。
- **[S4] Expo — Introduction to development builds**  
  https://docs.expo.dev/develop/development-builds/introduction/  
  核验内容：自有开发构建、`expo-dev-client`、仅 JS 更改与原生重建工作流。
- **[S5] Expo — Development builds FAQ**  
  https://docs.expo.dev/develop/development-builds/faq/  
  关键语句：Expo Go “comes with a fixed set of native libraries built in”；只有编入原生 App 的 API/库可被使用。
- **[S6] Expo — Add custom native code**  
  https://docs.expo.dev/workflow/customizing/  
  核验内容：安装原生库后创建新 development build；config plugin 修改原生项目配置。
- **[S7] Expo — Use a development build**  
  https://docs.expo.dev/develop/development-builds/use-development-builds/  
  关键语句：加入含原生 API 的库后，“you will have to rebuild the development client”。
- **[S8] Expo — Runtime versions and updates**  
  https://docs.expo.dev/eas-update/runtime-versions/  
  核验内容：原生层与更新层、相同版本标签但原生库缺失的失败例子、`appVersion` / `fingerprint` / 手动管理责任。
- **[S9] Expo — Expo Update（URL 位于 eas-update）**  
  https://docs.expo.dev/eas-update/introduction/  
  关键语句：更新“non-native pieces (such as JS, styling, and images)”；核验 Quick start、配置/新构建前提、更新时机及平台/商店规则 FAQ。
- **[S10] Expo — How Expo Update works**  
  https://docs.expo.dev/eas-update/how-it-works/  
  核验内容：JS—原生接口、platform 和 runtimeVersion 精确匹配、channel/branch 路由、manifest 与资源下载及应用时机。
- **[S11] Expo SDK — Expo Updates**  
  https://docs.expo.dev/versions/latest/sdk/updates/  
  核验段落：服务与 `expo-updates` 库的区别、配置前提、`fingerprint`、默认更新应用行为、Expo Go 的 Updates API 限制与 `Updates.channel`。属于浮动 `latest` 文档，未作为项目 SDK 选型。

[S1]: https://json-schema.org/draft/2020-12/json-schema-core
[S2]: https://json-schema.org/draft/2020-12/json-schema-validation
[S3]: https://json-schema.org/understanding-json-schema/reference/annotations
[S4]: https://docs.expo.dev/develop/development-builds/introduction/
[S5]: https://docs.expo.dev/develop/development-builds/faq/
[S6]: https://docs.expo.dev/workflow/customizing/
[S7]: https://docs.expo.dev/develop/development-builds/use-development-builds/
[S8]: https://docs.expo.dev/eas-update/runtime-versions/
[S9]: https://docs.expo.dev/eas-update/introduction/
[S10]: https://docs.expo.dev/eas-update/how-it-works/
[S11]: https://docs.expo.dev/versions/latest/sdk/updates/
