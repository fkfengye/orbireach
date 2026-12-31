# OrbiReach Monorepo 架构

研发文档：[技术方案](../superpowers/specs/README.md) · [实时实施计划](../superpowers/plans/current-plan.md)。

## 工程目录

| 目录 | 职责 | 当前状态 |
|---|---|---|
| core/protocol | Rust 协议类型、设备码与目录命令校验，未来 Protobuf 合同 | 设备码已接入 Windows 和 Android，其他契约为候选 |
| core/session | 观看授权与双时钟预算状态机 | 33 场景、101 步契约通过；Windows 02 已接入纯时限预算及观察决策 |
| core/transport | 有界帧、传输端口 | 端口已定义，未接入 ICE/TURN |
| core/codec | 编解码平台端口 | 未实现硬件编码 |
| core/capture | 屏幕采集和独立控制授权接口 | 未实现采集/注入 |
| core/crypto | 平台密钥身份接口 | 现有生产实现保持不变 |
| core/ffi | C ABI 及跨语言测试 | Windows C ABI 与 Android JNI 设备码集成 |
| clients/desktop | Windows WinForms 与 WebView2 兼容适配 | 可构建，与旧流程兼容 |
| clients/android | Android 原生客户端与应用内 TLS 兼容层 | 四 ABI 签名 APK 可构建；仍是目录与配对候选 |
| clients/ios | iOS/iPadOS 原生壳边界 | 待实现 |
| server/signaling-server | 现有 Go 控制面、领域和端口层，兼容 API | 已迁移完整源码 |
| server/api-server | 独立账号和设备管理 API 服务边界 | 待拆分 |
| server/relay-server | 中继服务边界 | 待实现、未部署 |
| scripts/build | Windows/Android 共享构建编号 | 已迁移实际脚本 |
| artifacts / releases | 本地可运行产物与发布包 | 原路径和旧包保留 |

## 依赖规则

Rust 核心不能反向依赖客户端或服务端运行时。客户端通过 FFI 与平台适配边界使用共享规则；Go 服务端继续独立维护权威身份和逐次授权，不将控制面信任转交给 UI 或媒体通道。Protobuf 草案尚未替换实际 TLS/JSON 线协议。

以前的设计文档是当时路径和能力的快照。当前执行入口以根 README 与本架构文档为准。原 desktop/ 对应 clients/desktop/，mobile/android/ 对应 clients/android/，cmd/、internal/、web/ 对应 server/signaling-server/ 下同名目录。

## 验收

- 根 go.work：go -C server/signaling-server test ./...；go -C server/signaling-server vet ./...
- Windows：clients/desktop/build-windows.ps1；原 version 命名、产物目录不变。
- Android：clients/android/build-apk.ps1；包名、签名与设备身份保留。
- Rust：scripts/test-core.ps1 在 Windows 执行 fmt、test、clippy、DLL 构建和 C# 真实 ABI 对照。

## 当前生产接入范围
Windows 29 将设备码数字规则接入 Rust（`core/protocol` + `core/ffi`），构建统一编译并打包 DLL；C# 保留字符串解析和展示。Android 30 通过 JNI 接入相同数值规则并打包四 ABI 原生库；宿主 JVM 实际 JNI 和四语言共同向量均通过，尚未验证 Android 真机。Windows 2026-12-31 构建 02 已复用 Rust 纯会话预算、阶段上限和观察决策；实际状态存储、身份与平台资源层仍保持原实现。其余会话、传输、编解码迁移尚未完成，无新增远程能力。
