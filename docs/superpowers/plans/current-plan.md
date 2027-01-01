# OrbiReach 实时实施计划

**更新于 2027-01-01（北京时间）** · 整体 10/36 项已验收，G0 为 3/3，G1 为 6/6，G2 为 1/6。按完成项计数，不代表剩余工时比例。

## 接手指南

在本机打开仓库根目录，使用 `feature/art_base_20261231_v1`。先运行 `git status -sb` 和 `git log -3 --oneline` 核对工作区。交接时本地代码提交为 `d5d0390`，其后的文档提交包含本页。上次推送的开发分支提交为 `cdeae1c`，本机 main 为 `488e8b2`。本次只提交到本地，其他机器单独拉取远端分支会缺少这批改动。

**当前任务为 G2-02 / R7-B1，验证荣耀 V9 与 Windows 的原生设备目录连接。** [按时间查阅真机记录](2026-12-31-OrbiReach-lan-acceptance-preflight.md)。最后一次实机证据来自 2026-12-31，接手时需重新核对环境。

- 已验证手机与 PC 曾经在指定网络上通过一次受限 HTTP 测试。手机已导入临时公开配置。服务开放期间点击连接仍有超时，Hub 未记录该设备的认证请求。已有证据不足以确定超时发生在哪个阶段。
- 三轮临时服务均已结束，旧配置已过期。最后一份手机报告显示没有 Wi-Fi 私有 IPv4，最近连接为“尚未尝试”。这份报告来自覆盖安装后，不能还原之前的超时。
- 真机已看到第 15 版诊断页。第 16 版在本地完成打包，尚无真机安装证据。保留手机原有应用数据，旧设备身份是否保留仍需核对。

### 下一步怎么做

1. 先让手机回到约定的同一授权 Wi-Fi，查看“设备检测”中的版本、默认网络、Wi-Fi IPv4 和前缀、配置状态与 UTC 时间。用当前两端信息做离线预检，参见 `scripts/lan_preflight.py`。不沿用旧地址，不把原始报告、证书、私钥或真实地址写入仓库。
2. 只有在明确授权本轮真实设备登记与限时服务后，才重新核对设备身份和有效配置并在限定范围内重试。过期材料不能复用。不要自动修改防火墙、网络类别或系统信任。没有真机条件时可以先跑下方宿主测试。
3. 在同一个有效监听窗口里点击连接，保留该次尝试的时间、阶段和耗时，对照 Hub 同一时间段的日志。TCP 超时先查目标和可达性，TLS 超时查服务名、证书和时间，登录超时查设备准入，目录超时查首个回执。测试结束核对服务退出、监听关闭、锁释放。
4. 仅当两个原生客户端实际显示正确的在线和断开状态、故障提示可辨认时，再更新 G2-02 验收。之后进入 G2-03，验证独立配对确认、拒绝和过期。真实画面、远程输入和公网访问仍未开放。

**另一条待评审工作是无文件首登。** 普通用户无需管理证书和配置文件的要求已确认。[扫码添加方案](../specs/2026-12-31-OrbiReach-fileless-onboarding-design.md)和[实施计划](2026-12-31-OrbiReach-fileless-onboarding-plan.md)已写好，U1 方案完成，U2 邀请生命周期和接口分工待评审。尚未实现扫码入口，未新增摄像头权限。按约定先确认方案再改业务代码。

### 定位代码和本机产物

| 要查的内容 | 从哪里看 |
| --- | --- |
| 手机诊断与超时 | `clients/android/app/src/main/java/org/orbireach/mobile/` 下的 `DeviceCheckReport.java`、`AndroidDirectoryConnector.java`、`DirectoryFailure.java` 和 `core/PrivateDirectoryClient.java` |
| 服务端准入、连接与诊断 | `server/signaling-server/cmd/remote-hub/` 下的 `identity_issue.go`、`identity_deployment.go`、`identity_diagnostics.go` |
| Android 候选包 | `releases/android/universal/dist-v6.12.31.16-dev-brand-icon.apk`，versionCode 11，沿用第 15 版诊断。具备 INTERNET 和 ACCESS_NETWORK_STATE 权限 |
| Windows 候选包 | `releases/windows/x64/dist-v6.12.31.10-dev-go-service-quality.zip`。直接运行 `artifacts/windows/x64/dist-v6.12.31.10-dev-go-service-quality/RemoteLink.exe`。根目录启动器的默认指针仍为 12 月 30 日第 13 版 |

安装包只保留在本机。交接时复核了两个包的 SHA-256 与 ZIP CRC，未重新打包或安装。Android 摘要见下方 12 月 31 日记录，Windows 摘要见 [G1-06 验收](archive/2026-12-31-OrbiReach-quality-gate-implementation.md)。

### 交接时复验

2027-01-01 在 Windows 运行完整宿主质量门禁，退出码 0。147 个生产源文件通过基线检查，10 个历史债务文件仍保留。Go 测试、格式和 vet 通过，domain / application / ports 语句覆盖率分别为 88.27% / 82.77% / 98.28%。Rust 测试、fmt 和 Clippy 通过。四语言目录契约 54 条、会话契约 33 场景 101 步、四阶段超时、Wi-Fi、界面对比度、JNI、默认 TLS 和 Conscrypt 两套 JVM 回环回归均通过。本次未做真机联调或远端 CI 验证。

在仓库根目录用 PowerShell 复跑，使用本机已有 JDK 和已校验测试依赖。确认当前进程未设置 `ORBIREACH_LAN_TEST_IP`，使测试保持在回环环境。

```powershell
$jdk = "$HOME/Desktop/DevSpace/software/ideaIU-2025.1.win/jbr"
$json = "$HOME/.m2/repository/com/vaadin/external/google/android-json/0.0.20131108.vaadin1/android-json-0.0.20131108.vaadin1.jar"
$provider = '.cache/android-toolchain/conscrypt-2.10.0/conscrypt-openjdk-uber-2.10.0.jar'
powershell -NoProfile -File scripts/test-quality-gate.ps1 -JavaHome $jdk -AndroidJsonJar $json -ConscryptJar $provider
```

## 任务状态与验收

| 编号 | 任务 | 状态 | 已验证结果或验收条件 |
| --- | --- | --- | --- |
| R0 | Monorepo 工程迁移 | 已完成 | core、clients、server、docs 分层；Go/Rust/Windows/Android 构建回归。[记录](archive/2026-12-30-OrbiReach-rust-first-monorepo-migration.md) |
| R1 | Windows/Android 共享设备码规则 | 已完成 | Windows 29、Android 30 接入 Rust；APK 四 ABI、签名和权限核验。[Windows](archive/2026-12-30-OrbiReach-windows-rust-core-integration.md) · [Android](archive/2026-12-30-OrbiReach-android-rust-jni-integration.md) |
| R2 | 四语言共享协议契约 | 已完成 | 54 条向量、229 项判定，Go/Rust/C#/Java 一致。[契约](archive/2026-12-30-OrbiReach-shared-protocol-contract.md) |
| R3 | 会话租约契约与数值预算迁移 | 已完成 | 24 场景、78 步；Windows 01 实际 DLL、延迟响应、亚毫秒边界、13 合成媒体、8 观看、21 登录/配对回归。[基线](archive/2026-12-31-OrbiReach-shared-session-contract.md) · [FFI 验收](archive/2026-12-31-OrbiReach-session-budget-ffi.md) |
| R4 | 统一会话状态转换纯业务规则 | 已完成 | 33 场景/101 步迁移前后及真实 DLL 一致；独立 ABI 拒绝旧库。平台身份/时钟/期限存储/资源不迁移。[方案](../specs/2026-12-31-OrbiReach-session-observation-design.md) · [验收](archive/2026-12-31-OrbiReach-session-observation-implementation.md) |
| R5 | Windows 本阶段代码质量整改 | 已完成 | R5-A 登录窗口（34 项）、R5-B 证书中心（44 项）、R5-C 本地实验进程（52 项）、R5-D 审批窗口（20 项）、R5-E1 媒体适配（42 项）、R5-E2 诊断与服务信任（24 项）已完成；当时全仓 84 超长行/8 标记。[登录验收](archive/2026-12-31-OrbiReach-identity-login-refactor-implementation.md) · [证书验收](archive/2026-12-31-OrbiReach-certificate-center-refactor-implementation.md) · [进程验收](archive/2026-12-31-OrbiReach-local-lab-lifecycle-implementation.md) · [审批验收](archive/2026-12-31-OrbiReach-approval-dialog-refactor-implementation.md) · [媒体验收](archive/2026-12-31-OrbiReach-media-adapter-refactor-implementation.md) · [诊断验收](archive/2026-12-31-OrbiReach-diagnostic-trust-refactor-implementation.md)。剩余债务仍需清理。 |
| R6 | Go/Android 其余模块治理 | 已完成（阶段） | R6-A Go 服务端职责整改完成，56 个 Go 生产文件严格门禁、全量 test/vet/gofmt 通过；18 目录响应 + 2 资源红绿回归。全仓 38 超长行/8 标记。[验收](archive/2026-12-31-OrbiReach-go-service-refactor-implementation.md)；R6-B Android 界面、连接、协议和生命周期整改完成，22 Java 源门禁与 11 四 ABI APK 核验通过。[Android 验收](archive/2026-12-31-OrbiReach-android-lifecycle-refactor-implementation.md)。全仓 36 超长行/7 标记；R6-C 门禁与本地 Windows / Linux 实测通过，核心覆盖率达标（Go domain 88.27%、application 82.77%、ports 98.28%；Rust protocol 94.74%、session 97.25%）。[验收](archive/2026-12-31-OrbiReach-quality-gate-implementation.md)。远端 CI 尚未运行，既有债务未清零。 |
| R7 | 真实 Windows/Honor V9 互联验收 | 进行中 | [G2-01 启动自检](archive/2026-12-31-OrbiReach-honor-v9-installation-preflight.md)已通过。手机曾通过 HTTP 访问电脑，原生目录连接尚未通过，详见[诊断记录](2026-12-31-OrbiReach-lan-acceptance-preflight.md)。 |
| R8 | 其他平台、公网穿透、中继及高阶功能 | 冻结 | 当前接口和工程边界不等于完整实现；恢复开发前按优先级评审。 |

## 2026-12-31 架构验收记录

- 源码提交 `488e8b2` 已合入主干。Go 全量/vet、Rust 16 单测 + 2 共享集成、fmt/Clippy、四语言回归与运行时清单通过。
- R4 增量：Rust 19 单测 + 2 共享集成、fmt/Clippy、Go 全量/vet、Android 四目标检查、宿主 JVM 与原生合成媒体回归通过。R5-A/B/C/D/E1/E2 与 R6-A Go 服务端职责整改完成，最新 Windows ZIP：`releases/windows/x64/dist-v6.12.31.10-dev-go-service-quality.zip`；同名 `artifacts/windows/x64/` 子目录内有可运行 EXE。
- G1 验收时的 Android APK：`releases/android/universal/dist-v6.12.31.11-dev-android-quality.apk`（versionCode 6）。与 30 同一签名、包名和仅 INTERNET 权限；四 ABI、v2/v3 签名和 64 位 ELF/ZIP 16 KB 静态检查通过；未安装、未验证真机运行。

- 设备交互说明：新增[跨平台设备交互模式图解（HTML）](../specs/2026-12-31-OrbiReach-跨平台设备交互模式图解.html)，8 张图，区分当前验证与未来目标；不改变研发计划和功能冻结范围。

- 12:00 提交前复验：Go 全量/vet、Rust 19 单测与 2 集成、33 场景/101 步共享会话契约、Windows 52 证书/实验、34 登录、24 租约、13 合成媒体与 8 认证观看测试全部通过；实际手机互联仍未验证。

## 后续研发分组排期（2026-12-31）

以 G0 基线为起点，按依赖顺序推进。估算为单人开发的有效工程工作日，包含该组的实现、回归和验收，不是交付承诺；外部设备、平台、网络和部署条件可能延长自然时间。每完成一个小任务更新本文件，组成功后再调整下一组估算，不按时间强行跨越验收门槛。

| 分组 | 工期估算 | 工作项 | 阶段验收 / 交付物 | 状态 |
| --- | --- | --- | --- | --- |
| G0 基线 | 当天 | 整体提交 R4、R5-A/B/C、文档整理和交互设计；记录分支、测试、产物 | 本地提交可追溯，工作树干净；不默认推送或合并 | 已完成 |
| G1 架构质量收口 | 3–6 工作日 | R5-D 审批窗口；R5-E Windows 剩余媒体和诊断职责；R6-A Go 领域、端口、错误与可观测性；R6-B Android UI/网络、状态与资源清理；R6-C 跨端契约与 CI 质量门禁 | 五维质量审查报告；核心规则覆盖目标 ≥80%；格式、静态检查、契约、构建与回归通过；保留行为与权限边界 | 已完成（6/6；遗留债务跟踪） |
| G2 局域网最小闭环 | 5–10 工作日 | R7-A Honor V9 新版安装兼容验收；R7-B 双端在线发现及独立配对；R7-C 真实经同意的测试画面观看；R7-D 停止、拒绝、断开、复连及性能验收 | 手机与 Windows 真机相互发现；经用户确认的实际非敏感观看、退出和错误反馈可演示；记录实际延迟与兼容性，不用合成测试替代 | 进行中（1/6，G2-01 启动自检通过） |
| G3 普通用户体验与多设备 | 5–10 工作日 | 统一首页、设备码、在线状态和连接反馈；账号与设备生命周期技术方案；设备列表、管理与撤销、独立会话 | 无需普通用户处理证书或 IP；设备归属不等于会话授权；别名、撤销和独立终止验收 | 依赖 G2 |
| G4 合规跨网络连接 | 8–15 工作日 | LAN/VPN/P2P/Relay 路径设计；受控测试环境的跨网可用性、端到端保护、断网回退与服务端运维；部署和成本验收 | 仅在自有或已授权网络和设备中验证；跨网络与中继不可用时明确失败；对端身份与本次授权不变 | 依赖 G3 |
| G5 平台与能力扩展 | 12–25 工作日 | Windows/Android 主控与被控能力评审；macOS、Linux、iOS/iPadOS 平台适配规划；按平台能力独立批准的共享与操作、触控体验；功能矩阵和可用性回归 | 各端依据真实系统权限验收；iOS 不承诺系统级反向控制；未支持能力清楚标识，控制要求独立的明确用户授权 | 依赖 G4 |
| G6 发布与持续维护 | 5–10 工作日 | 弱网、稳定性、日志与性能评估；包签名、版本兼容、更新/回滚、文档、CI、开源合规和版本发布审核 | 产物可验证、安装升级可靠、已知限制公开；预发布验收通过后再发布 | 依赖 G5 |

**预计：** G1–G6 共 38–76 个有效工程工作日（不包含等待真机、审核及部署环境）。首个优先可用里程碑是 G2（G1+G2 约 8–16 个工作日）。后续阶段先完成设计评审，再确定具体实施日期，不允许依据排期自动扩张功能或权限。

### 小任务明细：逐项执行与验收

编号可直接作为后续任务、技术方案及验收记录的关联键。工作日是估算区间；每一行完成后更新状态与实际工时，新增工作先评审、再插入依赖顺序。G2 至 G6 的行均为规划任务，保持冻结直至获得相应确认。

| ID | 小任务 | 工程工作日 | 前置依赖 | 完成标准 | 状态 |
| --- | --- | --- | --- | --- | --- |
| G0-01 | 核对分支、工作树、文件范围 | 0.1 | 无 | 仅源码、测试、文档；旧文档迁移完整 | 已完成 |
| G0-02 | 重跑 Go、Rust、Windows 回归 | 0.2–0.5 | G0-01 | 全量 Go/vet、Rust、会话与 UI 验收记录 | 已完成 |
| G0-03 | 统一提交与建立实时排期 | 0.1 | G0-02 | 中文提交、工作树干净、可定位基线 | 已完成 |
| G1-01 / R5-D | 审批窗口布局和确认状态拆分 | 0.5–1 | G0-03 | 两类审批保留明确确认、拒绝、过期；布局对照 | 已完成：20 检查、3 布局一致 |
| G1-02 / R5-E1 | 整理 Windows 媒体适配职责 | 0.5–1 | G1-01 | 合成媒体行为等价、生命周期测试通过 | 已完成：42 检查及 08 包回归 |
| G1-03 / R5-E2 | 分离 Windows 诊断、服务信任和异常边界 | 0.5–1 | G1-02 | 失败分类、结构化日志、不吞异常；回归通过 | 已完成：24 检查及 09 包回归 |
| G1-04 / R6-A | 梳理 Go 服务端剩余领域/应用/适配器职责 | 0.5–1 | G1-03 | 全量 Go 测试与 vet，无权限变更 | 已完成：56 Go 生产文件严格通过，10 包回归 |
| G1-05 / R6-B | 梳理 Android UI、连接、状态与资源生命周期 | 0.5–1 | G1-04 | 宿主契约、4 ABI、签名及原权限清单通过 | 已完成：22 Java 源门禁、11 APK及宿主回归 |
| G1-06 / R6-C | 统一质量门禁与重构阶段验收 | 0.5–1 | G1-05 | 核心覆盖率、零警告目标、契约与构建证据；明确剩余欠债 | 已完成：核心五项 ≥80%，Windows 门禁与 Linux Rust 覆盖率通过，远端 CI 待运行 |
| G2-01 / R7-A | 梳理 Honor V9 实际环境和安装验收 | 0.5–1 | G1-06、恢复联调批准 | 新版 APK、兼容 API、保留旧设备身份；真机启动 | 已完成：真机启动自检通过；旧身份保留待 G2-02 核验 |
| G2-02 / R7-B1 | 明确 LAN 两端可达和在线状态 | 0.5–1 | G2-01 | 授权 LAN 内正确显示在线/离线、连接失败可读 | 进行中，原生连接超时，需复核当前网络和有效配置 |
| G2-03 / R7-B2 | 真机设备发现、双向配对和拒绝路径 | 1–2 | G2-02 | 真实设备码匹配、双方独立确认、拒绝/过期关闭 | 暂缓 |
| G2-04 / R7-C1 | 落实观看的平台能力及系统许可技术方案 | 1–2 | G2-03 | 单独评审；明确用户可见的共享范围与停止入口 | 暂缓 |
| G2-05 / R7-C2 | 经明确同意的 Windows 与手机实际观看验收 | 1–2 | G2-04 | 非敏感测试内容、实际设备画面和方向；平台限制如实记录 | 暂缓 |
| G2-06 / R7-D | 真机取消、断线、超时、延迟和复连报告 | 1–2 | G2-05 | 实际测量，停止资源与重新授权；可重复验收 | 暂缓 |
| G3-01 | 普通用户交互原型与文案统一 | 0.5–1 | G2-06 | 设备码、连接、确认、错误、结束的统一流程 | 待评审 |
| G3-02 | 账号与设备关系领域设计 | 1–2 | G3-01 | 登录/归属/配对/单次授权分离；评审安全与隐私 | 待评审 |
| G3-03 | 账号服务及设备目录实现/验收 | 1.5–3 | G3-02 | 注册登录和列表契约、数据隔离、撤销及错误测试 | 待评审 |
| G3-04 | 设备管理与多设备 UX | 1–2 | G3-03 | 设备别名、在线/离线、主动连接及退出，UI 不暴露底层细节 | 待评审 |
| G3-05 | 多会话独立权限与整体体验回归 | 1–2 | G3-04 | 不同设备、不同会话授权不串用；用户可见可终止 | 待评审 |
| G4-01 | 合法网络路径与部署方案评审 | 1–2 | G3-05 | LAN/VPN/公网 P2P/Relay 能力矩阵、限制、成本、授权边界 | 冻结 |
| G4-02 | 网络适配端口与信令服务演进评审 | 1–2 | G4-01 | 通用接口、兼容契约、错误与回滚策略可验证 | 冻结 |
| G4-03 | 受控实验的点对点和中继路径验收 | 2–4 | G4-02 | 仅已授权网络；可达时才连接，禁止突破组织策略 | 冻结 |
| G4-04 | 会话保护及跨网断开/失败验收 | 2–3 | G4-03 | 经审查的端到端保护、明确许可、撤销与失败关闭 | 冻结 |
| G4-05 | 信令与中继服务部署/运维验收 | 2–4 | G4-04 | 部署方案、运维及成本审批、故障处置、跨网真机验证 | 冻结 |
| G5-01 | 跨平台能力矩阵及权限规范 | 1–2 | G4-05 | 区分观看/操作；逐平台明确支持与限制 | 冻结 |
| G5-02 | Windows/Android 原生能力评审与兼容验收 | 3–6 | G5-01 | 只有独立明确用户许可才启用能力；系统授权与退出可见 | 冻结 |
| G5-03 | macOS 客户端与权限适配验收 | 2–5 | G5-01、设备环境 | 原生运行及系统许可内的能力验收 | 冻结 |
| G5-04 | Linux 客户端与权限适配验收 | 2–4 | G5-01、设备环境 | 兼容环境验证；无系统授权时清晰拒绝 | 冻结 |
| G5-05 | iOS/iPadOS 客户端目标与验收 | 2–5 | G5-01、设备环境 | 主控/系统允许共享；不承诺第三方系统级反向操作 | 冻结 |
| G5-06 | 移动端手势、适配及端间互通矩阵 | 2–3 | G5-02~05 | 真实平台组合验收及能力降级说明 | 冻结 |
| G6-01 | 弱网与性能测量基线 | 1–2 | G5-06 | 实际延迟、帧率、资源、网络波动及异常退出报告 | 冻结 |
| G6-02 | 剪贴板/文件等高阶功能范围评审 | 0.5–1 | G6-01 | 隐私、许可、可撤销性与优先级评审；不自动纳入实现 | 冻结 |
| G6-03 | 签名、升级、回滚、版本与发布 CI | 1.5–3 | G6-01 | 安装包签名/完整性、升级兼容、可重现构建、回滚验收 | 冻结 |
| G6-04 | 开源合规、用户文档及安全审核 | 1–2 | G6-02、G6-03 | 许可合规、使用说明、风险与限制清单 | 冻结 |
| G6-05 | 预发布验收及正式发布审查 | 1–2 | G6-04 | 各组证据汇总、发布审核通过，不自动发布 | 冻结 |

### G1 已完成的工作

1. R5-D：已完成审批窗口布局、确认与期限规则分离。详见[技术方案](../specs/2026-12-31-OrbiReach-approval-dialog-refactor-design.md)和[验收](archive/2026-12-31-OrbiReach-approval-dialog-refactor-implementation.md)。
2. R5-E1：已完成媒体适配、协议和生命周期整改；[方案](../specs/2026-12-31-OrbiReach-media-adapter-refactor-design.md) · [验收](archive/2026-12-31-OrbiReach-media-adapter-refactor-implementation.md)。R5-E2：已完成诊断、服务信任与异常边界整改；[方案](../specs/2026-12-31-OrbiReach-diagnostic-trust-refactor-design.md) · [验收](archive/2026-12-31-OrbiReach-diagnostic-trust-refactor-implementation.md)。
3. R6-A：已完成 Go 服务端职责、资源释放与质量治理，[方案](../specs/2026-12-31-OrbiReach-go-service-refactor-design.md) · [验收](archive/2026-12-31-OrbiReach-go-service-refactor-implementation.md)。
4. R6-B：已完成 Android UI、协议、连接、生命周期，[方案](../specs/2026-12-31-OrbiReach-android-lifecycle-refactor-design.md) · [验收](archive/2026-12-31-OrbiReach-android-lifecycle-refactor-implementation.md)，真机安装不在本组。
5. R6-C（已完成）：统一质量门禁、核心实测覆盖率、真实宿主回归和既有欠债清单。[方案](../specs/2026-12-31-OrbiReach-quality-gate-design.md) · [验收](archive/2026-12-31-OrbiReach-quality-gate-implementation.md)。

**执行约束**  G1 等价重构已验收。G2 实机联调按用户确认的设备、网络和时限执行。其他功能按方案评审结果推进。每项任务保留设计、测试、产物和剩余问题的记录。

## 每轮执行流程

1. 阅读对应 [技术方案](../specs/README.md) 与代码，明确范围、验收和行为基线。
2. 小步可逆重构；确保分层、单一职责、高内聚低耦合、可读性、输入/异常处理、结构化诊断和可测试性。
3. 执行相关单元、契约、静态检查及客户端真实入口回归，不以合成媒体或模拟测试冒充真机。
4. 更新任务状态、证据、产物、Git 状态、阻塞及下一步；详细历史执行记录归档。提交/推送按用户明确要求执行。

最新任务和验收条件见页首[接手指南](#接手指南)。

## 2026-12-31 客户端设计和联调记录

以下为当时的进展快照，提交状态和最新版本以页首交接信息为准。

用户指定 UU 远程作为桌面与移动端交互参考，已查阅官网及官方教程并记录[目标信息架构、视觉系统、操作流程与验收要求](../specs/2026-12-31-OrbiReach-client-ux-reference-design.md)。现阶段不更改功能范围或进度统计；G2 真机联调优先，后续 UI 实施先确认原型。Android 12 仅新增主动设备检测 Wi-Fi IPv4，待用户安装验证；尚未验证两台设备实际连接。G2 1/6，整体 10/36。

- 16:39 客户端原型准备：完成[双端原生客户端交互原型](../specs/2026-12-31-OrbiReach-双端客户端交互原型.html)，5 张可放大界面图、7 个页面概念、状态与验收。采用 single-file-html 模板，严格校验通过，静态盒边界检查通过；本地文件浏览器预览受限制，尚待用户视觉评审。未修改生产代码，G2 仍待真机。

- 16:45 G2 诊断及设计 16 文件已推送至开发分支 cdeae1c；main 未修改。独立 Android 原生视觉基础 [实施记录](2026-12-31-OrbiReach-mobile-visual-baseline.md) 已完成源码与宿主验证，APK 13 候选包，等待真机视觉评审。连接流程与权限未改，增量未提交；整体 10/36，G2 1/6。

- 17:00 G2-02 进展：手机新版设备检测与本机 Wi-Fi 地址确认，限定路径的真实手机到 PC 临时 TCP/HTTP 连通性试验成功且已关闭监听。未修改防火墙。原生 OrbiReach TLS/设备注册/目录仍待验证，G2-02 未完成。

- 17:29 用户反馈首次手动导入不方便；已确认旧测试配置仍有效、服务材料与端点未变，重新交付原公开文件，不自动启动监听，等待确认导入。后续首登 UX 需优先将手动文件流程移至调试入口，设备码或扫码方案单独审核。G2-02 未完成。

- 17:34 用户确认无文件首登为必做产品要求；已新增[技术方案](../specs/2026-12-31-OrbiReach-fileless-onboarding-design.md)与[分组实施计划](2026-12-31-OrbiReach-fileless-onboarding-plan.md)，首期推荐局域网扫码添加，后续设备码与账号目录。方案待详细评审，未变更代码或认证/权限；G2-02 真机登录仍待完成。

- 18:00 G2-02 真实手机同网段、临时 TCP/HTTP 可达已证实，手机已导入批准配置，但实际原生连接活跃窗口仍超时，未收到认证请求；新增 Android 15 一体化设备检测及阶段化故障文案，已构建及宿主回归通过，待真机复制报告，增量未提交。整体 10/36。

- 18:12 Android 15 真机统一设备检测已确认：当前无 Wi-Fi 私有 IPv4、配置过期；三轮限定服务均已关闭、无原生认证结果。G2-02 待恢复授权 Wi-Fi 并复核。
- 18:12 原创品牌图标 Android 16 已构建（版本码 11），自适应图标、五密度、同签名、四 ABI、CRC、质量门禁与图标安全范围检查通过；保留统一诊断。共用 PNG 和 Windows ICO 候选位于 assets/brand，桌面实际资源尚未切换。SHA256 19446d2bcce2d04a0657432b4747092df5f94dd85a6a6eaf8a0149cdd82df681。代码未提交，整体仍10/36。
