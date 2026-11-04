# R-002：.NET 插件加载、卸载与隔离限制

## 调研范围与证据口径

- 问题：现代 .NET 动态程序集加载、托管/原生依赖解析、可回收卸载、热更新、故障隔离及安全边界。
- 项目基线：依据只读的 [architecture.md](../../../architecture.md)，Windows 核心采用 C#/.NET；插件独立交付及动态安装方向已确认；具体 .NET 版本、进程拓扑、权限模型和热更新要求均未决定。本文建议不构成选型决策。
- **官方事实**指实际读取的一手文档明确说明的行为；**推论**指由这些事实得到的项目影响；**建议**指可供后续决策采用的设计约束。来源编号均链接到文末实际查阅的官方 URL。
- 核验方式：尝试 `web_access.fetch` 时工具报错；`web_access.search/get` 可用但只提供检索摘要。随后通过 Python 标准库 HTTPS 请求读取 Microsoft Learn 的 `?accept=text/markdown` 正文，并分段补读截断内容。本文结论来自正文，不以搜索摘要替代证据。API 页面使用 `view=net-10.0` 作为查阅视图，**不代表本项目选择 .NET 10**；版本敏感项仍须按最终目标版本复核。
- 本次仅保存本研究文件；未运行构建、测试、格式化或 linter，未创建实现/原型，未访问凭据或仓库外备份。

## 一、结论摘要

1. **独立插件包不等于独立进程。** 官方插件教程在宿主进程内用自定义 `AssemblyLoadContext`（下称 ALC）加载插件和依赖；ALC 支持同一应用中不同依赖版本并存。另行使用独立进程，才获得不同进程的地址空间及终止单元。前半为官方机制，后半为结合 Windows 进程定义的推论。[S1]、[S2]、[S9]
2. **ALC 不等于安全沙箱。** 官方明确说明 ALC 之间没有二进制隔离；教程明确警告不能把不可信代码安全加载进可信 .NET 进程。CAS、部分信任也不能作为替代安全边界；不可信代码需要额外 OS/虚拟化安全措施。[S1]、[S2]、[S6]
3. **“无需重编译宿主”“可卸载”“可热更新”“可强制终止”是四项独立能力。** 兼容契约和完整部署可以支持动态加载；可卸载还要求 collectible ALC、无执行栈/强引用残留；热更新还需要应用自行完成调用切换、资源释放和状态处理；不合作代码的强停应放到单独进程，不是调用 `Unload()` 或 `Thread.Abort()`。[S1]、[S3]、[S4]、[S7]
4. **可回收不是即时、强制或必定成功。** `Unload()` 仅发起协作式异步卸载；只要线程仍执行插件方法，或宿主、回调、反射缓存、强/固定 GC handle 等仍引用插件内容，卸载就可能无法完成。完成与否不能用 `Unload()` 返回来判定。[S3]、[S4]
5. **托管代码回收不等于原生资源清理，更不等于外部状态回滚。** 原生依赖可参与解析，但 DLL 句柄、回调、线程、窗口和其他资源仍需要生命周期管理；GC 不知道如何清理任意原生资源。进程强杀也可能损失数据/资源，不保证业务清理。资源管理要求是官方事实；对自动化外部状态不能自动回滚的判断是推论。[S1]、[S5]、[S8]、[S11]、[S12]、[S13]

### 四种能力的前提对照

| 能力 | 必要条件/准确含义 | 不随之成立的保证 | 事实与推论依据 |
|---|---|---|---|
| 无需重编译宿主加载新插件 | **推论**：宿主已具备发现/加载入口，插件针对兼容的共享契约与运行时编译，包内依赖可解析；插件本身仍需构建 | 自动发现、版本协商、热卸载、安全执行并非加载 API 自动提供；新共享框架不能由插件任意引入 | 教程的接口分离、复制构建产物、依赖及 framework references 章节 [S1] |
| 可卸载 | **官方事实**：在 `isCollectible: true` 的 ALC 中加载目标程序集；停止执行并释放相关引用；GC/终结处理允许完成 | 普通 ALC、自定义 ALC 或禁用开关不自动具备卸载能力；不承诺完成时限 | [S3]、[S4]、[S16] |
| 可热更新 | **推论**：同进程可采用新 ALC 加载新版本，但完整更新还要求兼容性校验、停止旧调用、切换路由、处理状态/配置及旧资源；进程外也需相应切换协议 | 同名 DLL 覆盖不等于原地替换运行中程序集；新版本就绪不证明旧版本已释放；零中断不是 ALC 承诺 | 单 ALC 每简单名仅一版本、多 ALC 可并存及卸载条件 [S2]、[S3] |
| 可强制终止 | **官方事实**：现代 .NET 对不合作的第三方代码，官方建议独立进程并使用 `Process.Kill()`；需有可终止目标的权限并确认退出 | 无法只凭 ALC 强停其中一个插件；若多个插件共用一个工作进程，杀进程会一并终止；不保证清理、状态回滚或所有后代均退出 | [S7]、[S8]、[S9]；共享工作进程的影响为推论 |

## 二、一手证据与 API 事实

### 2.1 动态加载与依赖解析

**官方事实：**

- ALC 是定位、加载、缓存依赖的运行时机制；同一个 ALC 对每个程序集简单名只能加载一个版本。已加载程序集参与解析时，其版本须等于或高于所请求版本。该解析规则不等于 API/行为兼容性证明。[S2]（Versioning rules）
- 多个 ALC 可以在**同一应用中**加载有版本冲突的依赖，按模块分组并为后续卸载提供边界。官方原文：`There's no binary isolation between these dependencies.` 隔离的是按名称查找的范围与类型定义身份。[S2]（How are dynamic dependencies isolated?）
- 教程使用 `AssemblyDependencyResolver(string pluginPath)`，根据插件 `.deps.json` 将托管程序集和原生库解析为路径；在 `Load(AssemblyName)` 中调用 `ResolveAssemblyToPath()` / `LoadFromAssemblyPath()`，在 `LoadUnmanagedDll(string)` 中调用 `ResolveUnmanagedDllToPath()` / `LoadUnmanagedDllFromPath()`。[S1]（Load plugins）
- 原生 P/Invoke 加载还涉及缓存、`DllImportResolver`、当前 ALC 的 `LoadUnmanagedDll`、AppDomain 缓存/默认探测与 `ResolvingUnmanagedDll`。因此“每包一个目录”本身不等于原生库获得完整隔离。[S5]（末句为推论）
- `NativeLibrary.Load(string)` 是 OS loader 包装，返回原生库 OS 句柄；找不到库或无效库会出现 `DllNotFoundException` / `BadImageFormatException`。带 `Assembly` 的重载从 .NET 5 起会调用 ALC 原生加载扩展点，但不调用 `SetDllImportResolver` 注册的 resolver；不能把不同加载 API 的解析行为视为完全相同。[S11]

**共享契约及运行时限制：**

- 同名类型若来自不同 `Assembly` 实例，就不是同一个类型。教程特意防止插件复制并自行加载契约 `PluginBase.dll`，否则插件实现的接口不再是宿主看到的接口，`IsAssignableFrom` 检查会失败。示例使用 `Private=false`、`ExcludeAssets=runtime`；这些是示例中的打包方式，不是本项目已批准的配置。[S1]（Simple plugin with no dependencies）；[S2]（Type-conversion issues）
- 运行时程序集，以及 ASP.NET/WPF/WinForms 等框架的相应共享程序集要求在 Default ALC 中加载；官方建议共享依赖放在 Default。共享程序集不会因为某一插件的 ALC 卸载而自动跟随卸载。[S2]（Shared dependencies；末句为按加载归属得到的推论）
- 教程建议插件针对具体运行时而非仅 .NET Standard，以避免 `.deps.json` 解析到错误的实现/引用程序集；插件目前不能向已运行进程新增共享 framework，宿主须事先声明所需 framework references。[S1]（Plugin target framework recommendations / Plugin framework references）
- 教程的自定义 ALC 加载示例未启用 collectible。构造函数 `AssemblyLoadContext(string? name, bool isCollectible = false)` 默认不启用卸载；不能把“已实现教程”当作“已实现热卸载”。[S1]、[S16]

**项目推论：** 稳定、可版本化的契约、完整插件包、明确共享依赖和平台兼容性检查，是“不重编译宿主”的前提；ALC 不会代替插件发现、安装事务、信任校验或契约兼容策略。[S1]、[S2]

### 2.2 可回收卸载的条件与完成判据

**官方事实：**

- 现代 .NET 只有单个默认 AppDomain；不能沿用 .NET Framework 的自定义 AppDomain 强制卸载模型。ALC 的卸载明确是 `cooperative`。[S3]（开篇）
- 启用方式是自定义 ALC 调用 `base(isCollectible: true)` 等 collectible 构造形式；`public void Unload()` 仅发起卸载，非 collectible ALC 不允许卸载，API 列出 `InvalidOperationException`。[S3]、[S4]、[S16]
- 卸载完成要求所有线程栈上都没有该 ALC 中程序集的方法；类型、对象和程序集不能再被 ALC 外的强引用持有（弱引用例外），内外的 strong/pinned GC handles 也不能继续保留它们。[S3]（开篇）
- 局部变量、JIT 暂存引用/寄存器、静态字段、`Assembly`、`Type`、`MethodInfo`、对象实例、`RegisteredWaitHandle` 回调、内部创建的非 collectible 自定义 ALC，都可能保活目标。当前官方文档还特别要求清空自定义 ALC 子类中引用插件程序集/类型/对象的字段，因为卸载期间运行时持有 ALC 的强 handle。[S3]（Troubleshoot unloadability issues）
- `Unloading` 事件用于发起清理，例如停止线程、释放强 GC handles；它不是强制打断运行或卸载完成通知。[S3]（The Unloading event；后半结合该文的协作条件）
- 官方示例通过 ALC 的 `WeakReference` 检测回收；把执行/卸载放在不内联的方法中以减少栈/JIT 引用影响。示例中的有限次 `GC.Collect()` / `GC.WaitForPendingFinalizers()` 循环用于检查，不保证复杂插件一定在固定次数内卸载。诊断可用 SOS 检查 `LoaderAllocator`、`gcroot` 和线程栈。[S3]
- collectible ALC 不支持 C++/CLI 程序集，ReadyToRun 生成代码会被忽略。反射动态可回收程序集文档中的 COM/PInvoke 限制有明确的 **.NET Framework** 范围，不能笼统解释为现代 .NET collectible ALC 禁止所有 COM/PInvoke；其中 `FixedAddressValueTypeAttribute` 另有 .NET 9 以前的版本限制。[S3]（Limitations）；[S14]（Restrictions on collectible assemblies）

**卸载阻碍与资源风险清单：**

| 类别 | 核实事实 | 对本项目的推论/需验证点 |
|---|---|---|
| 托管加载归属 | 只能卸载 collectible ALC 所拥有的程序集组；Default 中共享依赖不属于该组 [S2]、[S3] | 将插件私有依赖误放到 Default，会破坏按插件回收的预期；跨插件直接引用也可能延长寿命 |
| 外部强引用 | 实例、反射对象、宿主静态字段、GC handle、栈引用可阻止回收 [S3] | 宿主能力目录、DI 单例、日志/异常缓存、委托及事件订阅如果强引用插件对象，会形成同类保活链；这些具体容器是推论，不是已发现的代码缺陷 |
| 线程与异步工作 | 任一线程栈仍有插件方法、等待回调持有插件方法都可能阻止卸载 [S3] | 正在运行的任务、阻塞原生调用、定时器/线程池回调必须纳入停止与解除注册；`CancellationToken` 请求不等于已停止 |
| ALC 自身 | ALC 引用及其子类字段、内部非 collectible ALC 可妨碍卸载 [S3]、[S4] | 停用时仅从插件列表移除实例不充分；须审查加载器缓存与字段 |
| 原生库与 handle | 有原生解析路径；显式 `NativeLibrary.Load` 返回 OS handle，`NativeLibrary.Free(IntPtr)` 释放给定 handle [S5]、[S11]、[S12] | 必须记录谁加载、谁释放及何时不再执行/回调；不能假设 ALC 自动接管任意第三方显式加载句柄；不同原生加载方式的自动释放范围本次未核实 |
| COM/WinRT、窗口、设备/文件资源 | GC 不能自行知道如何清理任意原生资源，官方要求显式清理并推荐 Dispose/SafeHandle [S13] | 音频通知、媒体会话、Raw Input、窗口消息线程及第三方 SDK 需要逐项确认线程所有权和撤销方式；不把“无托管根”当作“所有平台资源已安全释放” |
| 原生回调/委托 | 强/固定 GC handle 与正在执行的方法都会保活插件 [S3] | 为原生回调保留的委托/handle 若未解除会阻止回收；若提前释放但原生侧仍回调则另有生命周期风险，具体组件行为待核实 |

### 2.3 热更新：加载能力之上的协议

**官方事实：** 单个 ALC 对同一程序集简单名只能加载一个版本；多 ALC 能并存不同版本；旧 ALC 卸载是协作式异步过程。官方也以“需要删除已加载程序集文件”为需要确认卸载完成的例子。[S2]、[S3]

**项目推论：**

- 动态加载新包不要求热卸载旧包；“禁用”“从能力目录移除”“托管回收完成”“删除安装文件”需要分开描述。[S1]、[S3]
- 无需重启宿主的更新至少要协调旧调用排空、订阅撤销、资源移交/释放、新版本初始化和路由切换。ALC 只能承担加载归属与协作回收，不能保证独占设备资源可同时使用，也不提供配置迁移或失败回滚。[S2]、[S3]、[S13]
- “热更新”应拆成：允许短暂能力不可用、允许旧任务继续旧版本、还是严格零中断。不同要求会改变版本并存及状态兼容约束。本文未证明本项目原生能力能做到其中任何一种。[S2]、[S3]（作为机制边界）

**建议：** 采用不可变版本目录和受控切换，而非覆盖运行中包；规定未能释放旧版本时是延迟清理、拒绝更新还是提示重启。若用工作进程，仍需明确进程退出和新进程就绪之间的能力失效窗口。这些是设计候选，不是已决定的方案。[S2]、[S3]、[S8]

### 2.4 故障隔离与强制终止

**官方事实：**

- 同一进程所有线程共享地址空间和系统资源；每个进程拥有自身地址空间、句柄和安全上下文。[S9]
- ALC 没有二进制隔离；例如插件可调用 `Environment.FailFast()` 终止当前进程，且不执行活动 `try/finally` 或终结器。故宿主在普通调用点捕获异常不能覆盖所有致命路径。[S2]、[S10]（捕获边界为推论）
- `.NET Core`、`.NET 5+` 中 `Thread.Abort()` 在运行时抛 `PlatformNotSupportedException`；.NET 5 起也标记为 obsolete。官方对必须强制终止的第三方代码建议：放入独立进程，调用 `Process.Kill()`。[S7]
- `Process.Kill()` 是强制异常终止，异步执行；应使用 `WaitForExit` 或 `HasExited` 确认目标进程退出，数据/资源可能丢失。[S8]（Remarks）
- `Kill(entireProcessTree: true)` 可请求终止后代，但 `WaitForExit`/`HasExited` 只反映关联进程，不证明所有后代已退出；缺权限查看详情的后代会被静默跳过，且可能出现不能终止/未全部终止的异常。[S8]（Kill(Boolean) / Remarks）

**项目推论：**

- 可以对明确返回到宿主调用边界的普通失败做错误归属；ALC 本身不能保证拦住死锁、不合作线程、致命退出或进程内资源破坏。[S2]、[S3]、[S7]、[S10]
- 若“某插件卡死仍须在期限内停止且其他插件继续运行”是硬要求，应评估单插件工作进程或更细粒度执行单元。把所有插件放进同一个工作进程只能隔离宿主与整个插件组，不能隔离组内插件的强杀影响。[S7]、[S8]、[S9]
- 进程退出不能撤销已发生的音量切换、启动外部应用等效果；重试、补偿和恢复必须由业务契约明确。该判断来自异常终止与外部状态的关系，不是 `Kill()` 的回滚承诺。[S8]

### 2.5 安全边界与部署模式

**官方事实：**

- 教程直接警告：`Untrusted code cannot be safely loaded into a trusted .NET process.` 安全/可靠性边界应考虑 OS 或虚拟化技术。[S1]
- 官方安全指南明确“不使用 CAS、部分信任”，指出 CAS/Security-Transparent Code 不作为部分信任代码的安全边界，并列出虚拟化、AppContainers、OS 用户与权限、Hyper-V containers 等替代措施。[S6]（Securing resource access）
- 原生 AOT 部署不支持动态加载（官方例子为 `Assembly.LoadFile`），因此不能把本文的托管动态插件加载路径直接套入 Native AOT 宿主。[S15]（Limitations of Native AOT deployment）

**项目推论：**

- 插件“权限清单”或只公开受限宿主接口，不会让进程内插件自动失去直接使用文件/网络/原生 API 的能力。若需要强制权限边界，必须另行设计 OS 身份、权限与资源访问控制。[S1]、[S6]、[S9]
- **独立进程也不自动等于最小权限沙箱。** 它提供地址空间和终止边界，能否防止读取用户数据、控制同一桌面或访问其他进程，要看实际运行身份、OS 权限和额外限制；不能把“进程外”单独写成“安全执行不可信插件”。[S6]、[S9]
- 包签名/来源校验可用于信任判断，但不替代执行隔离；本次没有核实具体签名方案及 Windows 限权机制对自动化能力的适配性，须另行调研。[S1]、[S6]（机制边界）

## 三、风险与尚未核实事项

| 未决事项 | 已核实的约束 | 仍需回答的问题 |
|---|---|---|
| 运行时与发布 | ALC 面向现代 .NET；Native AOT 不支持该动态加载路径；C++/CLI/ReadyToRun 有 collectible 限制 [S2]、[S3]、[S15] | 目标 .NET/Windows/CPU 架构、JIT 发布方式、裁剪/单文件策略；本次未验证裁剪/单文件兼容性 |
| 原生依赖卸载 | 支持解析与显式 Free API，但任意原生资源需清理 [S5]、[S11]、[S12]、[S13] | 不同 P/Invoke/显式加载/第三方 SDK 的库引用计数、自动释放范围、同名不同版本 DLL 共存与文件锁；本次未读取 runtime 原生加载器源码或作平台实测 |
| COM/WinRT 和桌面资源 | 不能把 Framework 专有限制套到现代 .NET；资源需明确释放 [S13]、[S14] | 首批音频/媒体/显示器插件的 apartment、消息泵、事件撤销、原生回调和设备释放要求；通用 ALC 文档不足以证明其安全热卸载 |
| 热更新等级 | 协作卸载无确定完成时限 [S3]、[S4] | 是否必须不停宿主、是否允许短暂能力失效、何时允许重启、旧任务如何归属、配置/状态迁移与回退 |
| 故障与进程树 | Kill 可用于强停但异步且权限/后代有边界 [S7]、[S8] | 工作进程粒度、监督者权限、后代进程归属及清理策略；Job Object 等机制本次仅见概念入口，未核验其具体保证 |
| 不可信插件 | ALC 不是安全边界，安全须借助 OS 等措施 [S1]、[S6] | 插件来源/信任等级、宿主是否提权、是否允许不可信代码、AppContainer/受限用户等与桌面自动化是否相容 |

以上未决项均没有通过实验验证；本次调研没有把“文档允许的机制”写成“本项目已经可用的实现”。

## 四、针对 EzWinCommand 的建议（待用户决策）

1. **先明确保证，再选进程拓扑。** 对每个插件要求分别记录：是否可信、是否含原生依赖、是否必须独立强停、是否必须无需重启更新、失败能否影响其他插件。不要从“独立包”直接推出进程数量。[S1]、[S3]、[S7]、[S9]
2. **保留候选方案及边界，不代替选型。**
   - 可信插件进程内 + 按插件 collectible ALC：可提供依赖分组与协作回收，接受无法强杀单个不合作插件及宿主故障波及风险。[S2]、[S3]、[S7]、[S10]
   - 插件工作进程：可建立独立终止单元；仍需 IPC、崩溃恢复、运行身份与最小权限设计；共用工作进程则共用故障/终止范围。[S6]、[S7]、[S8]、[S9]
   - 按风险混合：可作为候选，但信任分类、跨边界契约和运维成本尚需评估；不是已经确认的折中方案。[S1]、[S6]、[S7]
3. **契约不泄露插件实现对象。** 共享、版本化的契约类型与插件私有实现分开，宿主目录/界面/工作流优先保留稳定能力 ID 和明确数据结构，避免长期缓存插件类型、反射对象和委托。即使共享 DTO 实例，也要检查其字段是否引用插件对象。这同时服务类型身份一致与可回收性。[S1]、[S2]、[S3]
4. **把停止、卸载、更新完成分开验收。** 建议停止协议先阻止新调用，再取消/排空任务、撤销订阅与原生回调、释放资源、清除宿主引用；进程内随后发起卸载并观察回收，进程外确认退出。设置超时后的显式策略，不把“请求取消/Unload/Kill 已返回”当作完成。[S3]、[S4]、[S8]、[S13]
5. **包协议明确依赖与共享规则。** 记录主程序集、`.deps.json`、托管/原生依赖、契约版本、目标运行时/架构、额外共享框架需求；完整复制后再受控加载。安装完成的判据及信任校验属于另行设计。[S1]、[S2]、[S5]
6. **后续验证聚焦真实高风险资源。** 若用户批准实施/原型阶段，再验证泄漏引用、事件/计时回调、阻塞原生调用、COM/WinRT 撤销、原生库多版本、升级失败和工作进程退出；以“能力不可用时间、资源释放、旧版本是否回收、其他插件是否存活”分别记录结果。本次未运行这些验证。[S3]、[S7]、[S8]、[S13]

## 五、已实际查阅的一手来源

以下为正文引用表；`[Sx]` 均解析到具体 URL。章节名用于快速复核。

| 编号 | 官方页面与阅读重点 |
|---|---|
| S1 | [Create a .NET Core application with plugins](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)：不可信代码警告、接口分离、Load plugins、依赖打包、目标 framework 与 framework references |
| S2 | [About AssemblyLoadContext](https://learn.microsoft.com/en-us/dotnet/core/dependency-loading/understanding-assemblyloadcontext)：Versioning rules、动态依赖隔离、Shared dependencies、Type-conversion issues |
| S3 | [How to use and debug assembly unloadability in .NET](https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability)：协作卸载条件、collectible 构造、WeakReference/GC 示例、Limitations、Unloading、保活引用及 SOS 诊断 |
| S4 | [AssemblyLoadContext.Unload](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.loader.assemblyloadcontext.unload?view=net-10.0)：签名、异常、collectible/异步/引用限制 |
| S5 | [Unmanaged library loading algorithm](https://learn.microsoft.com/en-us/dotnet/core/dependency-loading/loading-unmanaged)：P/Invoke 各解析阶段 |
| S6 | [Secure coding guidelines for .NET](https://learn.microsoft.com/en-us/dotnet/standard/security/secure-coding-guidelines)：Securing resource access；该页也含旧 CAS 叙述，本文只采纳明确反对以 CAS/部分信任作边界的段落 |
| S7 | [Destroying threads](https://learn.microsoft.com/en-us/dotnet/standard/threading/destroying-threads)：现代 .NET 不支持 Thread.Abort；不合作第三方代码用独立进程和 Process.Kill |
| S8 | [Process.Kill](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.kill?view=net-10.0)：强停、异步确认、数据/资源损失、Kill(Boolean) 的后代与权限限制 |
| S9 | [About Processes and Threads](https://learn.microsoft.com/en-us/windows/win32/procthread/about-processes-and-threads)：进程资源/安全上下文、进程内线程共享地址空间与资源 |
| S10 | [Environment.FailFast](https://learn.microsoft.com/en-us/dotnet/api/system.environment.failfast?view=net-10.0)：终止当前进程，不运行 finally/终结器 |
| S11 | [NativeLibrary.Load](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.nativelibrary.load?view=net-10.0)：OS loader/handle、异常、带 Assembly 重载的 resolver 差异 |
| S12 | [NativeLibrary.Free](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.nativelibrary.free?view=net-10.0)：`Free(IntPtr handle)` 的资源释放语义 |
| S13 | [Cleaning up unmanaged resources](https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/unmanaged)：GC 边界、显式清理、Dispose/SafeHandle |
| S14 | [Collectible assemblies for dynamic type generation](https://learn.microsoft.com/en-us/dotnet/fundamentals/reflection/collectible-assemblies)：引用寿命及限制的 .NET Framework/版本适用范围 |
| S15 | [Native AOT deployment overview](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)：Limitations of Native AOT deployment 的禁止动态加载条目 |
| S16 | [AssemblyLoadContext constructors](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.loader.assemblyloadcontext.-ctor?view=net-10.0)：`isCollectible = false` 默认值与启用卸载 |

[S1]: https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support
[S2]: https://learn.microsoft.com/en-us/dotnet/core/dependency-loading/understanding-assemblyloadcontext
[S3]: https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability
[S4]: https://learn.microsoft.com/en-us/dotnet/api/system.runtime.loader.assemblyloadcontext.unload?view=net-10.0
[S5]: https://learn.microsoft.com/en-us/dotnet/core/dependency-loading/loading-unmanaged
[S6]: https://learn.microsoft.com/en-us/dotnet/standard/security/secure-coding-guidelines
[S7]: https://learn.microsoft.com/en-us/dotnet/standard/threading/destroying-threads
[S8]: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.kill?view=net-10.0
[S9]: https://learn.microsoft.com/en-us/windows/win32/procthread/about-processes-and-threads
[S10]: https://learn.microsoft.com/en-us/dotnet/api/system.environment.failfast?view=net-10.0
[S11]: https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.nativelibrary.load?view=net-10.0
[S12]: https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.nativelibrary.free?view=net-10.0
[S13]: https://learn.microsoft.com/en-us/dotnet/standard/garbage-collection/unmanaged
[S14]: https://learn.microsoft.com/en-us/dotnet/fundamentals/reflection/collectible-assemblies
[S15]: https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
[S16]: https://learn.microsoft.com/en-us/dotnet/api/system.runtime.loader.assemblyloadcontext.-ctor?view=net-10.0
