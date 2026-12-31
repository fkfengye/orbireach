# OrbiReach P1：荣耀 V9 真机互联与移动端代码治理实施方案

> 状态：待评审、未实施。2026-12-30。基线：`feature/art_base_20261230_v1` / `50a7680`（15 版 Android APK，用户已在荣耀 V9 确认兼容层加载）。
>
> 本方案按项目分层原则和用户全局开发规范编写；先评审，再按任务实施。未经明确要求不提交、合并、推送、重置或丢弃改动。

## 1. 目标与已验证事实

- 首要目标：单台 Windows 电脑和荣耀 V9（HarmonyOS 2.0、Android API 28，arm64-v8a/armeabi-v7a）通过用户授权的同一私有 Wi-Fi 完成真实双向身份认证、设备在线目录、双端明确确认配对。
- 14 版已在手机真实安装、启动；15 版检测显示“TLS 1.3：应用兼容层提供支持”。这仅证明 APK 原生组件可以在此设备加载，不证明网络握手、AndroidKeyStore 客户端签名、媒体或远程控制已成功。
- 本地 Go 全量测试、go vet、系统 Java 及 Conscrypt 2.10.0 的真实 JVM↔Go TLS 1.3 目录访问已有测试；Windows 受控观看在合成画面中验证，不能替代两台真机验收。
- 本期不做公网中继、VPN、自动无人值守、系统级触控注入、文件传输，不要求用户修复 ADB。先连接并观看，经用户明确授权选择无个人信息的测试窗口，后续再分期设计真实远程控制。

## 2. 方案取舍

| 方案 | 价值 | 代价 |
|---|---|---|
| A：复用当前已验证的公共申请/配置交换及认证服务，先做两台真机基线，再治理代码和简化首次添加 | 快速定位真实手机、密钥、网络差异；避免重复造轮子 | 第一轮研发验收仍需要一次公开文件交换 |
| B：先重写自动发现、账号、扫码和一键登录，再测试网络 | 普通用户流程更直观 | 未验证真实端到端链路期间扩大变更面，难以区分平台与设计问题 |
| C：用 USB/ADB 或降低协议级别绕过问题 | 短期操作可能少 | USB 驱动问题与 Wi-Fi 产品目标无关，不能削弱认证 |

推荐 A。文件交换只用于开发验收；正常产品界面只显示设备码、添加设备、连接、停止和状态。技术配置留在管理员侧，不让普通用户学习证书或 TLS。

## 3. 现有架构与改造边界

```
Android 原生 Activity（交互与展示）
    ↓
前台连接协调器（生命周期、命令、状态快照）
    ↓
协议核心（设备目录、命令校验、会话）
    ↓
平台适配（AndroidKeyStore / TLS Provider / 文件）
    ↓
专用私有网络上的 Go 认证服务
    ↓
application（准入、设备信任、目录、会话）→ domain
    ↑
Windows 原生客户端（复用既有 ManagedDevices、CNG、WebRTC）
```

### 现有代码基线

- Android：`mobile/android/app/src/main/java/org/orbireach/mobile/MainActivity.java` 同时负责 UI、文件选择、JSON 校验、连接循环、配对及错误状态；当前 130 行，20 行超过 160 字符，最长 393 字符，3 处以 ignored 命名的异常捕获。需要按职责拆分、统一格式、明确异常，不做无关的全仓重写。
- `core/PrivateDirectoryClient.java` 97 行，其中 11 行超过 160 字符，最长 457 字符；保留现有连接安全语义，分离配置校验、证书校验、连接建立、帧交互和清理。
- `AndroidIdentity.java`、`AndroidTlsProvider.java`、`MobileProfile.java` 是平台能力与公开配置的既有入口，优先复用；不另建重复工具类。
- Go 已有 `internal/application/local_enrollment.go`（`LocalEnrollmentCoordinator.Begin/Decide`）、`certificate_enrollment.go`、`identity_registry.go`、`provisioned_directory.go`，`internal/adapters/certificateissuer`、`persistence`、`identitytls` 已处理签发、持久准入、认证、协议校验和撤销。
- `cmd/remote-hub/identity_deployment.go` 已有 `check/init/admit/revoke/profile/serve` 入口；`internal/adapters/identitytls/lan_scope.go` 支持严格私有 IPv4 和显式 CIDR，但现有 v2 允许同一 CIDR 中多个主体尝试认证。本期测试优先使用用户本人批准的隔离热点，后续新增显式对端集合时不得破坏 v1/v2 配置兼容性。
- Windows 先沿用 `desktop/src/ManagedDeviceProfile.cs`、`LocalIdentityLogin.cs`、`AuthenticatedDirectory.cs`、`ManagedDevicesWindow.cs`、`SecureViewController.cs`。不修改正常登录模式和本地体验路径。

## 4. 安全边界与用户操作

1. 两端均为用户所有，用户选择自己的 Wi-Fi/个人热点；在单位或不确定归属的局域网不启动监听。仅绑定经确认的私有 IPv4、固定测试端口，测试时只允许用户批准的电脑与手机；不自动修改防火墙、开放公网、安装系统根证书或关闭安全功能。
2. 手机点击“首次添加 · 获取设备申请”后主动创建 AndroidKeyStore P-256 密钥并保存 `OrbiReach-device.csr`，只交换公开申请；不得导出设备私钥、索取 IMEI 或序列号。已有密钥应复用。
3. PC 本机身份创建需用户明确操作；管理员签发仅对本次核对的公开申请，服务端根和客户端根分离；复用签发/准入/撤销逻辑，签发私钥不进入运行时服务、安装包或 Git。当前本地 enrollment-lab 的临时 CA 仅用于实验，不能误作持续部署。
4. 使用既有 `profile` 导出公开连接配置，目标设备明确确认来源，随后“连接我的电脑”。认证失败不回退到明文、TLS 1.2 或任意根信任。九位设备码仅用于定位，不是授权。
5. 双端须对同一配对请求核对 12 位码并各自确认，信任关系与每次观看同意相互独立。断开、超时、撤销或背景退出停止连接。任何媒体测试须主动选择无敏感信息的测试画面，测试结束立即停止。
6. 用户不需要为了测试关闭系统安全防护或长期保持 USB 调试。

## 5. 编码与质量门禁

- 设计和实施前确认现有实现，优先接口隔离、单一职责、合理复用；函数原则上 30～50 行、嵌套超过 3 层优先拆分/早返回。注释与技术文档优先中文，代码名称语义清晰。
- 不静默吞错：区分无可用 TLS、身份/配置无效、服务不达、握手失败、协议无效、拒绝与用户取消；结构化日志记录错误类别、阶段、随机 Trace ID，不输出私钥、完整证书、身份个人信息或配置敏感内容。用户侧反馈“无法连接，请检查电脑是否在线”等简明描述。
- 核心逻辑脱离真实网络/硬件可测；在工具可用时以核心协议与状态机 80%+ 单测覆盖率为目标。实际 AndroidKeyStore/Conscrypt 签名不得以 JVM 软件密钥测试替代。
- 区分真实测试与合成验证。网络阶段统计连接耗时和目录往返 RTT；进入媒体阶段后记录采集、编码耗时、网络 RTT、丢包率，不伪造未测指标。统一 Go/C#/Java 各自格式化、静态检查与编译警告；新增警告必须消除或以具体依赖原因记录并在正式质量门禁前解决，不能将 Java 8 目标版本弃用告警宣称为零告警。
- 每个任务先失败测试、再实现、再回归。按现有版本规则下一次新构建使用不重复的当日序号，如仍为 12 月 30 日则 16 起；输出保留在 `artifacts/windows/x64`、`releases/windows/x64`、`releases/android/universal`。原有 APK 和 EXE 不覆盖；升级 APK 保持同签名并增加内部 versionCode。未经用户明确要求不提交、合并、推送或变更既有历史。

## 6. 实施任务与验收

### T1：真机身份、网络基线（只走现有入口）

- [ ] 用户在 15 版手机 App 保存公开申请，提供公开 CSR；校验 PKCS#10 签名、P-256、公钥指纹。记录检测结果，不读取手机个人数据。
- [ ] 用户确认两端连接自己的个人热点/私有网络、两端 IP 和测试范围；若无法确保隔离，不启动服务。PC 端根据现有 CNG 身份入口由用户主动生成或选择已有身份。
- [ ] 检查 `-identity-action check/init/admit/profile`、离线签发的现有能力；若缺实际持续部署签发入口，则止步于公开申请校验，转 T2 明确实现，不用临时实验 CA 伪装生产服务。
- [ ] 真机验收：仅在用户批准的范围内运行前台测试服务，手机导入公开配置并明确确认，验证真实协商 TLS 1.3、实际 AndroidKeyStore 签名、9 位设备码与两次目录心跳；PC 在线、双端完成配对。错误服务名、错误根、不匹配身份或未准入证书拒绝；撤销/断开后不恢复旧会话。
- [ ] 输出真实验收结果、用户操作最少化、停止服务；不得只有两个 JVM/同机连接就宣称手机已互联。

### T2：明确准入与最小私网路由（依 T1 发现决定是否实施）

**涉及：** `cmd/remote-hub/identity_deployment.go`、`internal/application/local_enrollment.go`、`internal/adapters/identitytls/lan_scope.go`、对应 `identity_deployment_test.go`、`identity_lan_test.go`、`lan_scope_test.go`，复用已有 `certificateissuer` 与持久准入。

- [ ] 先写测试：拒绝重复/非私有/未批准来源、错误监听地址、公开根摘要不一致、过期或拒绝的申请、重复批准、撤销后重启访问。旧 v1/v2 合法配置继续通过。
- [ ] 若现有配置不能准确限定测试对端，新增明确版本化的批准源集合（明确电脑 IP 与手机 IP，数字私有 IPv4，去重，缺失拒绝），在 TCP/TLS 层建立前判断，保留现有证书校验及服务名约束。不预先写入防火墙。
- [ ] 如需要持久离线批准入口，通过现有 `LocalEnrollmentCoordinator.Begin(csr) / Decide(proposal, approved)` 和受保护的本地签发器完成，写入现有准入账本。避免新增通用网络签发端点；服务进程不持签发根私钥。
- [ ] `go test ./...`、`go vet ./...`；执行 `desktop/test-mobile-java.ps1` 及带已固定校验的 Conscrypt JAR 回归；Go 测试覆盖受限监听、拒绝分支与恢复。

### T3：移动端可维护性、状态机与诊断

**涉及：** `MainActivity.java`、`MobileProfile.java`、`AndroidIdentity.java`、`AndroidTlsProvider.java`、`core/PrivateDirectoryClient.java`、`core/DirectoryCommand.java`、`mobile/android/tests/MobileTransportProbe.java`。

- [ ] 建立纯 Java 前台状态机测试，覆盖未配置/连接中/在线/错误/主动断开、旧连接回包、前后台切换、连接中取消、命令队列满、过期配对提议和错误目录字段。先验证当前职责耦合的测试缺口。
- [ ] 移出连接循环与目录快照校验至职责独立的协调器/解析器；复用现有 Android 框架 JSON 与协议类；通过小接口注入连接工厂和状态回调，UI 只呈现状态。解析器的通用输入验证应可脱离 UI 单测，不新增无必要公共库。
- [ ] 明确错误类别、随机连接 Trace ID 和安全的结构化诊断；把忽略的关闭异常归入可解释清理策略，确保原异常不被掩盖。按真实基线消除超长语句、统一缩进，新增关键注释使用中文。
- [ ] 新增连接测试：系统 TLS 和应用内 Provider 均仅使用 TLS 1.3；JNI 不可用必须失败关闭，错误名称和根证书不能通过；连接/取消只释放当前连接资源，不误关闭后来会话。
- [ ] 重跑 Go 全量、Java 两种 Provider、Android APK 打包签名、升级安装与手机设备检测；清点警告，报告未达质量门禁处，不宣称未运行的 Android 真机回归已通过。

### T4：产品化首次添加与手机查看电脑

- [ ] 基于 T1/T2 真实联机结果确认一次性添加设计（PC 出示短期邀请，手机扫描或输入公开设备码、双端明确核对与同意），技术文件不暴露为正常首页操作。邀请只定位、具备短时限和单次用途，不承载长期凭证；配对确认不等于观看权限。
- [ ] 本任务范围先提交交互/接口设计评审，后续独立的媒体实施计划方可编码。沿用 `SecureViewController`、`SessionSafetyLease`、已认证的 WebRTC 信令；手机端需实际解码能力验证、前台停止，并且观看只读。未经用户选择测试窗口不采集桌面。
- [ ] 验收：真机 PC 画面经明确会话同意在手机显示，终止在任何一端生效；拒绝、撤销、掉网、超时、换网和后台切换立即停止。记录真实采集/编码耗时、RTT、丢包；之后再制定手机分享与授权输入的独立方案。

## 7. 当前进度与执行顺序

| 阶段 | 状态 |
|---|---|
| P0：身份、准入、Windows 安全目录、配对、合成画面 | 已本地验证 |
| Android 原生 APK 14、15 | 已生成；手机成功安装、加载 TLS 1.3 兼容层 |
| T1 实际手机身份、双端 Wi-Fi 登录与配对 | 待真机数据和用户批准的网络 |
| T2 最小安全部署适配 | 按 T1 缺口实施 |
| T3 移动端编码治理 | 待用户确认方案，按任务逐步执行 |
| T4 一键添加、手机观看电脑 | 后续，需确认媒体设计 |
| 手机分享/授权输入、跨网、其他平台、发布 | 尚未完成 |

评审结论请求：确认先完成真实设备身份及 Wi-Fi 连接，再以可测试、可插拔方式治理移动端代码并做简洁首次添加；本方案不修改业务源码、不提交 Git。
