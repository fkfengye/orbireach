# 会话时限规则 FFI 渐进迁移

## 本轮范围
迁移 Rust/C# 已验证相同的纯数值预算与阶段时限：5 秒信令、90 秒请求、30 分钟授权，以及绝对授权优先过期。采用标量 ABI，不引入跨语言对象、指针、全局状态或新的授权入口。设备码 ABI 保持兼容，单独校验会话预算 ABI。

 C# 仍负责时区解析、身份/scope/状态验证、亚毫秒墙钟比较、DateTimeOffset deadline 与 Stopwatch 同一来源、首个停止原因、UI 显示和媒体停止。无额外权限或网络功能。Go 权威授权和嵌入媒体看门狗保持独立。

## 验收顺序
1. Rust 单测与 24 场景/78 步共享契约；验证缺失旧预算 ABI 不可启动。
2. C# 通过实际新 DLL 复跑共享契约、现有会话探针、延迟响应先于 UI timer、非零时钟原点、亚毫秒边界、首因和不可恢复。
3. 新版本 Windows 独立构建，使用实际包内 DLL 再跑契约与原生合成媒体回归；不覆盖或切换旧默认包。无真实设备、休眠或公网验收。

## 最终构建与验收
- Rust 新增 `core/session/src/budget.rs` 与 `core/ffi/src/session_budget.rs`；Windows `RustSessionBudget.cs` 是独立标量边界。设备码 ABI 仍为 1，预算 ABI 独立为 1。真实调用时旧 DLL、缺失 DLL 均拒绝。阶段、身份、scope、状态快照与首因语义未改，不含远程操作新增功能。
- Rust 16 单元、2 共享集成、fmt/Clippy 零警告；24 场景、78 步经开发 DLL 和实际 release DLL 一致，独立错误期望被拒绝。增加非零 Stopwatch 起点、延迟响应先于 timer 处理、请求发起时刻预算、亚毫秒回退和到期测试通过。旧 C# 24 项通过。
- 实际 Windows 包：13 项原生合成视频及失效停止、8 项授权观看和 21 项原生登录/配对测试全通过；未采集真实用户屏幕或测试真实设备。实际睡眠/恢复不在本轮证明范围。
- 新 Windows EXE：`artifacts/windows/x64/dist-v6.12.31.01-dev-session-budget/RemoteLink.exe`；便携 ZIP：`releases/windows/x64/dist-v6.12.31.01-dev-session-budget.zip`，SHA-256 `64912d69243f88c98a2f755de74e79aa0192ce9c121172e9176cc2bb514e0b92`，15 个运行时文件及清单验证通过。DLL SHA-256 `3b69e58c871c570fb414c6ed787b0ee3a45f2ba3726892ad32ead2baa5cd40e3`。保留默认指针和已有版本。
- 新 FFI 四 Android target cargo check、宿主 JVM Conscrypt JNI 与 Go 互操作通过；现有 Android 30 APK 未变、未安装。另对现有 APK 完成 16 KB 静态检查（见 Android JNI 验收记录），不等于真实 Android 16 KB 运行。
- 下一步：明确会话状态转换的单一业务接口、凭据和平台输入边界；逐步收敛剩余状态重复规则，并继续超长类/函数重构。不扩展功能，不提交推送。
