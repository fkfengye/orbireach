# R4 会话状态转换纯规则迁移验收

技术方案：[Rust 观察决策](../../specs/2026-12-31-OrbiReach-session-observation-design.md)。

## 实施与证据

- 先扩展旧实现共享向量：9 场景、23 步，合计 33 场景、101 步。旧 C# 与旧 Rust 已通过全部预期，再迁移纯观察决策。规则包括旧响应忽略、未来/过时拒绝、快照失效、状态回退、期限到期、首次批准重设、同阶段收紧/保持及多条件冲突顺序。
- `core/session/src/observation.rs` 为唯一纯观察判定；`core/ffi/src/session_observation.rs`、`RustSessionObservation.cs` 提供独立 ABI 1，公共 C 头文件同步。Windows 启动检查新 ABI，旧设备码 DLL、预算-only DLL 和缺库拒绝；原设备码、预算 ABI 不变。
- C# 保留已校验身份、scope、日期/时区、亚毫秒墙钟、单调时间原点、阶段与期限实际状态存储、首个失败原因和资源释放。Go 权威授权、显式确认、WebView2 独立看门狗不变。未知标量和失效关闭均拒绝，不增加功能。
- Rust 19 个单测 + 2 共享集成，fmt/Clippy 零警告；新 debug DLL、实际 release DLL 33 场景/101 步一致。独立错误期望被捕获；旧库、缺库、迟到响应、亚毫秒边界、scope/时区/旧无效快照通过。
- 原有 C# 24 项、实际原生合成媒体及断线停止 13 项、授权观看 8 项、登录配对 21 项均通过。Go 全量/vet、四 Android target cargo check 和宿主 JVM Conscrypt/Go 互操作通过。不采集真实用户屏幕或声称真机联调。
- 7 个新增或整改的纯规则生产文件通过严格文本质量门禁；全仓 115 个生产文件仍有 170 超长行、20 个疑似空/忽略 catch（启发式静态指标，而非完整质量证明）。R5 优先 IdentityLoginDialog（23 超长行/2 标记），CertificateCenterDialog（11 超长行）；逐类按真实职责拆分。

## 产物

- EXE：`artifacts/windows/x64/dist-v6.12.31.02-dev-session-observation/RemoteLink.exe`
- ZIP：`releases/windows/x64/dist-v6.12.31.02-dev-session-observation.zip`
- SHA256 ZIP：`8ae95c3357809561774575dcca093ef8b00b01ec167a268d9cafdd21e16af47f`
- SHA256 DLL：`85c4ef46e1c52ed07ae77bcba2a030561830f04b7e706e3208f54c15e238b3ad`
- 15 个文件与清单验证通过；原构建、默认启动指针和 Android 30 保留。未提交推送、未安装设备；未验证实际睡眠恢复、Android 真机、跨网。
