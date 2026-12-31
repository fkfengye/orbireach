# RemoteLink Windows 独立桌面客户端 v0.2

## 当前构建规则

详见[构建目录与日期版本规则](../../docs/superpowers/specs/2026-12-30-OrbiReach-build-layout-and-versioning.md)。

## 启动
新版在根目录 `artifacts/windows/x64/dist-vY.MM.DD.NN-dev-feature/RemoteLink.exe`。双击根目录「打开开发客户端.cmd」打开最新成功构建。旧 `clients/desktop/dist-*` 按原名完整归档到 `artifacts/windows/x64/archive/`。
保留 dist 整个目录（本机服务、WebView2 SDK 与媒体适配资源必须同目录）。
不需要打开 Chrome/Edge 浏览器，不需要复制 localhost 地址。客户端打开后为当前窗口创建临时本机组并生成设备识别码。

## 界面
C# WinForms 原生窗口：本机设备、完整识别码复制、连接远程设备、设备组信息及加入组、在线设备列表、授权邀请、会话状态、停止会话。
会话使用单独的 WinForms 窗口，仅在媒体区域嵌入微软 WebView2 运行时承载 WebRTC。主界面为原生控件，非浏览器壳；无地址栏、无任意网站访问、外部导航及新窗口被禁止。媒体资源从本地可信映射加载；仅结构化媒体事件通过桥接；不会把设备令牌或组密钥交给媒体脚本。

## 本地验证
1. 启动客户端后，点击「打开第二测试端」。两窗口加入同一个本机临时组。
2. 第一窗口从列表选择第二个窗口设备，点击「请求观看」。
3. 第二窗口点击「允许观看」，在独立会话窗口点击「选择并共享画面」，由系统选择器明确确认一个测试窗口（不要选择含敏感信息的窗口）。
4. 第一窗口应打开独立只读会话窗口。任何一端都可以结束会话，关闭本机组拥有者时停止本地服务。
并非已完成公网跨机验证。现阶段另一个物理终端需加入已经配置好、双方信任的 HTTPS 测试设备组；不可将开发验证版部署公网。

## 分层
- src/Model.cs 领域数据契约
- src/HubApi.cs API/序列化与认证
- src/LocalHub.cs 本机服务生命周期
- src/MainForm.cs 原生用户界面与会话编排
- src/MediaWindow.cs 只承载本地媒体引擎的原生会话窗口
- media/ WebRTC 技术适配层（本地资源）
- src/SelfTest.cs 两个真实 WebView2 会话窗口的合成媒体测试
- tests/UiProbe.cs 独立原生界面测试与布局渲染
- 原 Go 领域核心、应用服务及适配器保留在父目录

## 测试与范围
2026-12-29：Windows x64 原生 EXE 编译成功，媒体脚本语法检查通过；8 项原生媒体/授权检查通过（实际 WebRTC 合成画布，未采集用户桌面）；原生主窗口启动、自有设备登记及布局渲染通过。
尚未验证真实物理设备屏幕选择器、系统键鼠控制、跨公网/TURN、macOS/Android/iOS。设备组密钥是临时开发组密钥，不是生产账号/设备 PKI 身份。默认本机回环监听，无永久驻留；关闭拥有本机组的客户端会关闭其服务。

微软 WebView2 SDK 固定版本 1.0.4402.50，官方 NuGet 包位于 vendor，系统已存在 WebView2 运行时。技术依据：
- https://learn.microsoft.com/microsoft-edge/webview2/get-started/winforms
- https://learn.microsoft.com/microsoft-edge/webview2/concepts/security
- https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50

### Rust 共享核心
Windows 29 起，构建需要可用的 x64 Windows Rust 工具链，由 `scripts/build/rust-windows.ps1` 编译 Rust DLL。必须完整解压开发包，勿单独复制 EXE；缺失、不兼容的 DLL 会阻止启动。历史 schema 1/2 包保留兼容，新包使用 schema 3。

## Rust 会话数值预算（2026-12-31 构建 01）

构建 `dist-v6.12.31.01-dev-session-budget` 的运行时已接入 Rust 阶段时限、信令新鲜度和剩余预算。保持原 C# 授权身份、时区及亚毫秒精度、状态判定、停止与媒体释放。启动验证独立预算 ABI，不兼容即拒绝。运行 `scripts/test-session-contract.ps1 -OutputName dist-v6.12.31.01-dev-session-budget` 验证实际包内 DLL。旧包和默认指针未改。详见[方案和验收](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-session-budget-ffi.md)。

## Rust 会话观察决策（2026-12-31 构建 02）

独立 observation ABI 统一纯快照观察顺序和期限操作；身份、时钟精度、状态存储和媒体清理依然由原平台流程负责。运行 `scripts/test-session-contract.ps1 -OutputName dist-v6.12.31.02-dev-session-observation` 复验实际包内 DLL。[设计](../../docs/superpowers/specs/2026-12-31-OrbiReach-session-observation-design.md) · [验收](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-session-observation-implementation.md)。

## 登录窗口职责拆分（2026-12-31 构建 03）

公开输入校验、布局和登录编排独立；34 项原生登录、配对及输入/诊断回归通过，DPI 168 原布局快照一致。详见[技术方案](../../docs/superpowers/specs/2026-12-31-OrbiReach-identity-login-refactor-design.md)和[验收记录](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-identity-login-refactor-implementation.md)。

## 证书中心职责拆分（2026-12-31 构建 04）

公开文档状态、布局与本地实验流程独立；44 项证书/审批检查及 DPI 168 原布局快照一致。仍须显式审批和单独保存，不安装信任根。运行 `clients/desktop/test-local-identity.ps1 -OutputName dist-v6.12.31.04-dev-certificate-center-refactor` 复验包内助手。[设计](../../docs/superpowers/specs/2026-12-31-OrbiReach-certificate-center-refactor-design.md) · [验收](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-certificate-center-refactor-implementation.md)。

## 本地实验进程生命周期（2026-12-31 构建 05）

独立有界 I/O、退出确认及异步回收；匹配回复但无干净退出不发放结果。52 项证书/审批/故障回归通过。运行 `clients/desktop/test-local-identity.ps1 -OutputName dist-v6.12.31.05-dev-lab-lifecycle` 复验已校验包内助手与独立故障夹具（不纳入发布包）。[方案](../../docs/superpowers/specs/2026-12-31-OrbiReach-local-lab-lifecycle-design.md) · [验收](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-local-lab-lifecycle-implementation.md)。

### 审批窗口职责回归（G1-01）

运行 `powershell -NoProfile -File clients/desktop/test-approval-dialogs.ps1`，验证纯时限、默认拒绝、回退失效及固定合成身份的三种审批布局。详见[验收记录](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-approval-dialog-refactor-implementation.md)。

### 媒体适配职责回归（G1-02）

运行 `powershell -NoProfile -File clients/desktop/test-media-startup.ps1 -OutputName dist-v6.12.31.08-dev-media-lifecycle-ui`，验证双阶段启动关闭、期限、协议及 UI 回调；实际合成媒体仍以既有 watchdog/认证观看测试为准。[验收记录](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-media-adapter-refactor-implementation.md)。

### 诊断与服务信任职责回归（G1-03）

运行 `powershell -NoProfile -File clients/desktop/test-diagnostic-boundary.ps1` 验证 UI 错误/取消、公共回执、有界子进程和隐私。真实回环验收运行 `test-status-diagnostic.ps1` 与 `test-service-trust.ps1`，可用 `-OutputName dist-v6.12.31.09-dev-diagnostic-trust` 核验指定包的实际辅助程序。详见[验收记录](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-diagnostic-trust-refactor-implementation.md)。
