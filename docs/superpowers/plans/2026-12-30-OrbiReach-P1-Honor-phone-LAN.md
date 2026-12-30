# OrbiReach P1：优先 Windows 与荣耀 V9 手机互联（13）

用户测试设备：一台 Windows 电脑、一台荣耀 V9（DUK-AL20，HarmonyOS 2.0.0）。优先 Android 兼容 APK，后续再做 iOS/macOS/原生 HarmonyOS NEXT。此版本仍为开发版；尚未在实际手机上安装或验证运行。HarmonyOS 版本不等于 Android API 级别，必须读取实际 SDK、ABI 和 TLS 1.3 能力，不自动降级为 TLS 1.2 或明文。华为官方兼容性资料：[旧版 HarmonyOS 与 APK](https://developer.huawei.com/consumer/cn/doc/service/faq-0000002105172802/)；Android 官方：[Android 10 TLS 1.3](https://developer.android.com/about/versions/10/behavior-changes-all)。

## 本轮变更

- Go 服务明确支持私有 IPv4 局域网。旧 v1 配置继续只监听回环；v2 必须明确填写本机私有网卡地址和授权来源 CIDR（/16 至 /32，不能通配、公网或跨网段）。服务不自动创建防火墙规则、不进行网络扫描或公网监听；同一 TLS 1.3 认证、精确证书准入、逐次观看同意及停止机制不变。
- Windows 原生登录支持由管理员提供的私有 IPv4 服务，普通用户继续使用已配置的「我的设备」；诊断和测试临时身份仍严格留在 loopback。
- 新增管理员 `profile` 操作：将已明确登记、未撤销、与目标身份匹配的设备公共证书和服务公共根导出为一次导入的 JSON；不导出私钥、CA 签发密钥或临时组密钥。要求 v2 真实端口，不生成通用访问凭据。
- Android 候选工程 `mobile/android`：独立标准 Java TLS 1.3 核心、PKCS#10 公共设备申请、严格类型配对操作、两端相同的 12 位核对码；Android 层 AndroidKeyStore P-256、原生 Activity、公开配置文件导入、9 位设备码及申请添加/确认配对。只前台联网，切后台立即断开。本轮**仅连接和设备目录/配对源码**，尚未实现手机屏幕渲染、MediaProjection 或键鼠控制。
- 手机接入时先用实际 USB 枚举检查型号/SDK/ABI。电脑可识别 DUK-AL20，但曾显示 USB Composite Device 错误 39（驱动不能加载），尚未有可用 ADB。应先解锁并选择传输文件或用户明确授权 USB 调试；不要为连接关闭 Windows 安全功能。即使 USB 修复，也仍需测试同一授权 Wi-Fi 的真实网络互联。

## 管理员操作（开发验收阶段）

配置示例 `docs/superpowers/examples/identity-deployment-lan.example.json` 地址均为示例。明确选择用户自己的授权局域网与网卡，公网及默认监听均不允许。需独立 P-256 服务和客户端签发 CA，服务证书为正确 SAN + serverAuth；客户端证书通过原有明确审批签发，最长 24h。仅在操作者准备并确认配置后启动 `remote-hub.exe -identity-config <文件> -identity-action serve`。一次性公有配置由同一个工具的 `profile` 动作输出，参数与 `admit` 相同；由管理员保存 UTF-8 无 BOM JSON 并安全传给目标手机。该流程未来整合为客户端添加设备向导，不让普通用户学习 TLS 或 CA。

## 验收范围

1. 实际 Go 私网自连接：在该 Windows 机器 WLAN 私有 IPv4、临时端口、/32 仅本机授权源的隔离 fixture 上，真实 TLS 1.3 获取两次设备目录。测试结束关闭监听，未修改防火墙。
2. Java 源码使用已有 JDK 8 真实编译；Java 进程生成 P-256 CSR，Go 离线 fixture 签发并登记，Java 通过实际私有 IPv4 /32 TLS 1.3 获取九位设备码并拒绝错误服务名、越权配对和公网地址。该结果不代表 AndroidKeyStore 或实际手机已通过。
3. Android Gradle 工程需要 SDK 平台 35、适配的 Build Tools、AGP 8.7.3 / Gradle 8.9 与 JDK 17+。电脑已有 IDEA JBR 21，但未安装 Android SDK、Gradle、ADB。等待工具许可和手机接口确认。官方 [Android 构建工具版本](https://developer.android.com/build/releases/about-agp)、[SDK 许可](https://developer.android.com/studio#terms-and-conditions)。

下一步：确认 USB 接口与 Android API；生成 APK 并安装到荣耀 V9；使用用户明确授权的私人 Wi-Fi 验证手机 ↔ PC 设备目录；优先实现手机观看经 PC 同意的测试画面，再实现经手机系统许可的手机屏幕共享，最后才考虑经授权的控制。若 API 不足或 TLS1.3 提供程序不支持，适配合规现代 TLS 提供程序，不降低安全协议。
