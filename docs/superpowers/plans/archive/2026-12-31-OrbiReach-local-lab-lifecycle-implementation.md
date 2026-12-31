# R5-C 本地实验子进程生命周期整改：实施与验收

技术方案：[本地实验子进程回收与协议边界](../../specs/2026-12-31-OrbiReach-local-lab-lifecycle-design.md)。

## 实施
- `LocalLabProcess` 独立持有指定的实际子进程及 stdin/stdout/stderr；有界读取、异步等待、确定的关闭/退出确认、保留 stderr 和各 I/O 任务、退出与 I/O 未确认诊断。stderr 固定缓冲丢弃，不收集原始内容。一次共享异步清理任务避免重复终止，实际用户界面不等待阻塞 I/O。
- `LocalEnrollmentLabSession` 保持固定包内助手、一次性提案/决定协议及原始摘要、身份、有效期校验。返回实验结果之前需合法回复、退出码 0、清理确认；调用取消及弃置仍拒绝结果。C# 5 兼容：捕获 ExceptionDispatchInfo，在 catch/finally 外等待清理后保留首个失败。
- `CertificateLabWorkflow` 从 Begin 开始保留取消作用域；关闭窗口即可取消待提案，活动实验由同一实际进程回收。保留明确审批、临时 CA、独立保存与无正式授权边界；无网络、信任库或权限扩大。
- 严格门禁 4 个生产文件通过；LocalEnrollmentLabSession 超长行 5→0、疑似忽略 catch 2→0。全仓 120→121 生产文件、>160 字符 136→131、疑似空/忽略 catch 18→16。启发式指标不等于全部质量标准合格。

## 验收
- 保留原 44 项证书/审批检查，新增 8 项故障测试，合计 52 项，在源码构建及实际 Windows 05 包内两助手上全部通过。
- 独立故障夹具仅使用 disposable 的公开测试证书：匹配回复却不正常退出（等待超时、真实 UI timer 仍运行、保存禁用、明确观察实际进程退出、stderr 预置大量文本但日志无原文）；随后同一窗口可重新发起真实且明确批准的本地实验。
- 关闭待提案窗口时，关闭操作在 2 秒内返回，实际子进程退出，无审批/保存。超长回复被拒绝，实际子进程退出。测试后无 LabFaultFixture 进程残留；夹具未纳入生产包。释放未确认的分支具备明确失败诊断和拒绝结果，未人为制造操作系统拒绝终止的真实情形。
- 旧版、新源码和新版包助手的 23 行证书中心布局快照完全一致，DPI 168，SHA256 `702303ee44616602403564d55e09a867f919fa0431074d10372be04c19a53065`。
- 原 CNG 15 项、身份/配对 UI 21 项及 Go 互操作、Go enrollment-lab 与 application 代码测试、会话安全 24 项及实际合成媒体 13 项通过。未采集真实用户屏幕、未连接真实设备。

## 产物
- EXE：`artifacts/windows/x64/dist-v6.12.31.05-dev-lab-lifecycle/RemoteLink.exe`
- ZIP：`releases/windows/x64/dist-v6.12.31.05-dev-lab-lifecycle.zip`，SHA256 `eabe25bc7d6dd7e75e92fda7d191a6db9b9e2dc03a91ffd1a09c054cafff90a4`；15 个运行时文件及清单通过。
- 保留旧版本、默认启动指针和 Android 30。未提交推送，真机、实际睡眠恢复与公网连接尚未验收。

## 下一步
R5-D 审批窗口代码质量治理，优先 PairingConsentDialog/EnrollmentApprovalDialog 的布局与独立确认、期限校验等职责，维持原有拒绝、过期和时钟回退语义；逐模块验证，功能继续冻结。
