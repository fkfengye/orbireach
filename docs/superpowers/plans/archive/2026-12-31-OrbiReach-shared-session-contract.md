# 共享会话租约契约与渐进迁移

## 本轮目标
功能冻结期先建立行为基线，不替换现有 Windows 会话租约或媒体看门狗。Rust 的 `core/session` 和 Windows 的 `SessionSafetyLease` 已分别实现双时钟与有限授权；若直接迁移，可能遗漏时限、时钟回退或失效关闭等边界。

## 实施与验收
- 单一 TSV 向量分场景逐步驱动本地纯逻辑，注入墙钟、单调钟、请求开始时刻。使用虚构身份，不启动网络或媒体。
- 同时比较媒体授权状态、剩余毫秒、停止原因与观察结果；验证旧响应不续期、固定到期、下调、请求转授权、缺失/错身份/回退、未来响应、主动停止、不可复活、5 秒信令与 90 秒/30 分钟上限。
- 无时区文本、scope 和序列化是 C# 边界验证，不混入 Rust 已解析快照契约；JS 媒体层保留独立看门狗。Go 服务端权威授权实现保持独立。Android 当前没有观看租约。
- 运行 `scripts/test-session-contract.ps1` 与既有全量 Rust、Windows watchdog 单测；修正测试发现的差异时以现有失效关闭语义为准，不扩展权限。实际迁移作为下一阶段，需保持边界与等价性。

## 2026-12-31 验收结果

- 新增 `tests/contracts/session-lease-v1.tsv`、Rust integration test 与 C# probe；24 场景、78 个时间序列步骤在两个独立实现中均通过。每步比较接受状态、剩余时间、失败分类、观察返回值；不把两端实现互相当作预期生成器。
- 独立篡改副本的预期从 5000 改为 4999，C# 探针确定拒绝错误期望；生产向量未改。
- `scripts/test-core.ps1` 完整通过：14 单元、2 共享集成、fmt/Clippy 零告警、C# ABI 正常/缺库/错版回归通过。
- `clients/desktop/test-session-safety.ps1 -SkipMedia` 既有 24 项通过；统一入口 `scripts/test-shared-contract.ps1` 含 Go/C#/Rust/Java 原共享目录契约、两套 JVM TLS 互操作与本轮会话契约全部通过。本轮未启动媒体或真实设备。
- 下一步：设计最小、类型明确且可测试的会话核心 FFI 适配，明确 C# 亚毫秒精度、日期/时区解析、scope 验证、AuthorizationSeconds 显示语义、停止首因及生命周期不变量，再逐渐替换本机重复规则。保留独立媒体看门狗与 Go 服务端权威授权。
- 未修改客户端运行时或发布新版；Windows 29、Android 30 原包保持不变。当前 v2 本地增量未提交/推送。
