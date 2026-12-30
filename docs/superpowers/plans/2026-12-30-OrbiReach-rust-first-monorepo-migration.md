# OrbiReach Rust-first Monorepo 迁移实施方案

按用户明确提供的大框架实施，现有功能冻结；基线为 v2 41932a6 + 已验证的 22/23/24 本地代码质量改造。

## 第一阶段：物理工程边界迁移
- 原 desktop → clients/desktop（Windows 原生 UI、媒体适配、构建与测试）；原 mobile/android → clients/android（Android 原生壳、当前 TLS 与目录实现）。
- 原 cmd、internal、web、go.mod → server/signaling-server/；保留现有 Go 模块内部导入、控制面和兼容 HTTP 适配器，避免为了搬目录重写已验证业务。根 go.work 管理服务模块。
- clients/ios、server/api-server、server/relay-server 说明各自实际边界与待拆分状态；不伪造新服务、不引入新业务。
- 共享构建编号迁入 scripts/build/，artifacts/ 与 releases/ 保留不变，历史二进制不改名不覆盖、启动器继续可用。同步更新有效构建脚本、测试、入口和忽略规则。
- 迁移前保存仅源码的独立备份，保留 Git 历史，不自动提交、推送或覆盖其他分支。

## 第二阶段：Rust 核心与契约
在 core/ 建立 Cargo Workspace。协议与会话纯逻辑先建立可测试基准；transport/codec/capture/crypto 分别管理清晰可插拔契约，不开启新采集、控制或公网服务。ffi/ 提供最小可验证的原生 ABI（无私钥导出、无可执行任意指令）。现有生产 C#/Java/WebRTC 仍是兼容适配层，待双语言契约一致、可回退且工具链验证后逐步接入，不能把接口定义冒充完整 Rust 引擎。

## 验收
1. 追踪源码迁移，不丢失本地变更；根 go.work 和当前脚本执行正确。
2. Go 全量、vet、Windows 构建/签名与既有回归、Android JVM 和 APK 构建验证；旧 20–24 版不改。
3. Rust cargo fmt/check/test/clippy 有实际工具链时执行；明确本地链接及 FFI 运行情况，未接入时标记候选而非已上线。
4. 验证目录、Git 忽略范围、构建产物路径、公共协议不变及授权停止；仅以合成媒体和授权测试 fixture 测试。

## 本轮实际验收
- 253 个迁移前源码/文档/测试路径逐一对照新目录，缺失 0；97 个 Go 源文件内容完全一致，Go 模块及根 go.work 有效。
- Windows 25 版本重新构建并打包，Android 26 版本重新构建与签名校验；原有产物、默认启动指针、Android 包名与 versionCode 4 保留。
- Go 全量测试及 vet、Windows 真实原生身份与授权观看、24 项会话安全、13 项合成媒体、18 项 HTTP、9 项构建编号均通过。54 项目录契约/诊断、46 项窗口布局记录和 22 项精确像素哈希对照通过。Android 两套 JVM TLS 1.3 回归通过。
- core 下 7 个 Rust crate 实际编译，使用官方 Rust 1.101.0；cargo fmt、13 项 Rust 单测、cargo clippy -D warnings 与 Windows cdylib 构建均通过。C# P/Invoke 直接加载真实 Rust DLL，ABI 版本及 10 个设备码正反例一致。GNU 中文路径问题使用本地应用缓存隔离工具链/临时目标，不修改系统 PATH。
- 生产客户端尚没有通过 Rust FFI 执行现有全部规则，Protobuf 为草案，transport/codec/capture/crypto 为平台端口；iOS/API/Relay 尚未实现。功能保持冻结。下一阶段建立跨语言共享规则向量并迁移生产客户端，单独确认实施计划。
- 当前静态审计：超过 160 字符的生产代码行 309 → 170，启发式空/忽略 catch 26 → 20；本轮已重构 11 个 C# 生产文件 + 7 个 Rust crate 源通过严格文本门禁。未提交，未推送。
