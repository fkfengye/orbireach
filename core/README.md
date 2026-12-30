# OrbiReach Shared Core

此 Cargo Workspace 是 Rust-first 迁移的真实工程边界，而非已接入的生产引擎。

- protocol：设备码、目录命令及数据约束的纯校验；schema 为待评审 Protobuf 合同，现有 JSON 不变。
- session：显式墙钟、单调钟、请求开始时间与快照的观看租约规则，失败后不可恢复。
- transport：认证目录连接与有界帧端口。尚无新的 P2P、ICE 或 TURN 实现。
- codec：视频编解码平台端口；尚无硬编解码实现。
- capture：采集与控制平台端口，独立控制授权没有构造入口；无实际画面采集或注入。
- crypto：设备身份公开信息及认证签名端口，未另造加密算法。
- ffi：无指针、无凭据的最小 C ABI 验证，尚未接入 C#/Java 客户端。

从仓库根使用已经安装的 Rust 工具链运行：

```text
cargo fmt --manifest-path core/Cargo.toml --all -- --check
cargo test --manifest-path core/Cargo.toml --workspace
cargo clippy --manifest-path core/Cargo.toml --workspace --all-targets -- -D warnings
```

后续迁移必须通过共享契约向量、双客户端 ABI、实际原生构建与安全回归。功能冻结期间不以接口定义宣称完整远程引擎。

## 本机验证基线
2026-12-30 Rust 1.101.0（x86_64-pc-windows-gnu）已完成 13 项单测、clippy 零警告、Windows DLL 与 10 项 C# P/Invoke 一致性验证。运行 `scripts/test-core.ps1` 复现。当前 DLL 仅用于验证，不纳入正式 25 版 Windows 客户端。
