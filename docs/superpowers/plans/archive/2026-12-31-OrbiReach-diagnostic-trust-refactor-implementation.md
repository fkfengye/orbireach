# G1-03 / R5-E2 Windows 诊断、服务信任与异常边界验收

2026-12-31，北京时间；基线 9a328b4（已推送 v1）。本轮增量未提交、未推送。技术方案：[诊断、服务信任与异常边界](../../specs/2026-12-31-OrbiReach-diagnostic-trust-refactor-design.md)。

## 已完成

- `StatusDiagnosticView`、`ServiceTrustView` 保持现有原生布局，业务窗口负责独立用户确认、取消、验证与明确应用。共享 `DiagnosticOperation` 区分取消和意外辅助程序失败，复用现有 ClientDiagnostics 的固定原因、traceId、异常类型；日志失败不阻止 UI 离开 Busy。未新增日志依赖或权限。
- `ServiceTrustContract` 分离公开配置快照与严格回执校验，前台预检仍只核验服务身份，不自动登录或授予权限。经验证的回执状态记录为固定标签。
- `LocalStatusDiagnostic` 与 `LocalServiceTrust` 复用 `DiagnosticHelperProcess` / `LocalLabProcess`：固定辅助程序、有界完整输出/单行、后台 I/O、取消、退出和回收确认；旧签发默认时限及长度保持原值。临时 CNG 密钥只按本次随机名称回收；不得因有效响应但回收未确认而宣告成功。失败不泄露原始 stderr、路径、指纹或证书。

## 验收证据

- 原静默捕获 + 测试缝隙基线 12 检查，6 失败：取消/异常缺少固定原因与 sink 失败验证。分离后 12 通过；增加 7 合同、5 异常进程检查，最终 `test-diagnostic-boundary.ps1` 共 24 通过。合成异常 marker 不出现在 UI/诊断；无网络 fixture 超长且不换行输出在 5 秒内拒绝、精确 PID 退出，取消阻塞子进程也退出；本次临时身份清理确认。未模拟 OS 拒绝终止。
- 168 DPI 初始 3 布局快照字节一致：自检 13 行 SHA-256 `b395173cbb0af7bb12edd2c008b7533cc5114d935fe12f5ae78c2a7ed4d6ba1c`；默认配置 20 行 `504f7a5f5df487d3c88397f46ece1e48cccbf195c4b00cbb875256bc59cdaec2`；已有配置 20 行 `83558637c9f4faff997fef8592af62e4052b44e04ee2748941c3f03b7acec44d`，仅验证该 DPI 与输入状态。
- Windows09 真实打包辅助程序：自检 6、服务信任 8、CNG 15、身份/配对 UI 21、证书及实验流程 52、登录 34、认证观看 8 全部通过；测试以真实 Go 辅助程序/Rust DLL、临时测试身份、回环 TLS、合成媒体为证据，不涉及用户屏幕、真实手机或公网。
- 本次 10 生产源文件严格质量检查通过。生产源 127→132，超长行 106→84，疑似忽略异常 16→8；剩余债务仍需分模块整改。

## 产物

- `artifacts/windows/x64/dist-v6.12.31.09-dev-diagnostic-trust/RemoteLink.exe`
- `releases/windows/x64/dist-v6.12.31.09-dev-diagnostic-trust.zip`，SHA-256 `11ad4d04a72b76afbb869523133698262c0fbdbb03de81cebee614ad219373aa`，15 运行时及清单验证；不包含测试 fixture 或运行时私密数据。
- 默认启动指针和 Android APK 保持不变。下一项 G1-04 / R6-A Go 服务端领域、应用与适配器职责整改，仍为功能冻结。
