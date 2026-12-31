# OrbiReach Shared Core

此 Cargo Workspace 是 Rust-first 迁移的真实工程边界，首个设备码规则已接入 Windows 与 Android 客户端，其余引擎仍在迁移。

- protocol：设备码、目录命令及数据约束的纯校验；schema 为待评审 Protobuf 合同，现有 JSON 不变。
- session：显式墙钟、单调钟、请求开始时间与快照的观看租约规则，失败后不可恢复。
- transport：认证目录连接与有界帧端口。尚无新的 P2P、ICE 或 TURN 实现。
- codec：视频编解码平台端口；尚无硬编解码实现。
- capture：采集与控制平台端口，独立控制授权没有构造入口；无实际画面采集或注入。
- crypto：设备身份公开信息及认证签名端口，未另造加密算法。
- ffi：无指针、无凭据的最小 C ABI 验证，Windows C ABI 与 Android JNI 已接入相同设备码规则。

从仓库根使用已经安装的 Rust 工具链运行：

```text
cargo fmt --manifest-path core/Cargo.toml --all -- --check
cargo test --manifest-path core/Cargo.toml --workspace
cargo clippy --manifest-path core/Cargo.toml --workspace --all-targets -- -D warnings
```

后续迁移必须通过共享契约向量、双客户端 ABI、实际原生构建与安全回归。功能冻结期间不以接口定义宣称完整远程引擎。

## 本机验证基线
2026-12-30 Rust 1.101.0（x86_64-pc-windows-gnu）已完成 13 项单测、clippy 零警告、Windows DLL 与 10 项 C# P/Invoke 一致性验证。运行 `scripts/test-core.ps1` 复现。该阶段 DLL 仅用于验证，不纳入 25 版 Windows 客户端；29 版已纳入生产路径。

## 客户端集成（Windows 29、Android 30）
Windows 正式开发包通过 C ABI 使用 Rust 设备码数值规则，启动检查 ABI 和依赖；不兼容时拒绝继续。schema 3 运行包固定包含 orbireach_ffi.dll。Android 30 通过 JNI 调用同一数值规则；Java 保留字符串边界解析，启动时缺库、错版或边界校验失败即停止。四种 Android ABI 均已交叉链接并打入签名 APK，真实 Android 运行仍待验收。四语言共享契约 54 条向量、229 项判定通过；会话规则已建立 Rust/C# 共同测试向量（33 场景、101 步），通过迁移前后行为对照；Windows 2026-12-31 构建 01 已将纯请求新鲜度、阶段上限及剩余预算迁移到同一 Rust 规则，通过独立 session-budget ABI；Windows 构建 02 接入 Rust 观察优先级和阶段转换纯规则（独立 session-observation ABI）；C# 仍负责身份、时钟采样、精度、实际状态/期限存储和资源管理。运行 `scripts/test-session-contract.ps1`。
