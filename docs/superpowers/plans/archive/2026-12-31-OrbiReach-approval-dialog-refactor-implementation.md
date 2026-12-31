# G1-01 / R5-D Windows 审批窗口职责重构验收

2026-12-31，北京时间。基线：`1d3ddc8`。本轮增量未提交、未推送。技术方案：[审批窗口职责拆分](../../specs/2026-12-31-OrbiReach-approval-dialog-refactor-design.md)。

## 已完成

- `ApprovalDeadline`：共享纯时限状态，无 UI、网络、签发或凭据依赖；单次时间采样，90 秒上限、精确截止、时钟回退、失效不可恢复。
- `PairingConsentView` 与 `EnrollmentApprovalView` 分别负责布局、交互控件与展示。窗口负责具体业务提案、独立确认与关闭。配对核对码提取至 `PairingVerificationCode`，保持其原算法。
- 原配对窗口在仍处于 90 秒范围内的小幅回退可能批准，新增测试在原代码真实失败，再修复为拒绝并锁定；证书窗口原有回退规则保持。无新增授权或远程能力。

## 验收证据

- `clients/desktop/test-approval-dialogs.ps1`：20 检查，10 个布局/原生行为及 10 个纯规则检查。红：旧实现 `pair rejects rollback while proposal is still within 90 seconds` 失败；绿：20 项全部通过。固定合成身份，没有实际设备权限。
- DPI 168 三份初始布局（配对、普通证书、实验签发）各 14 行（3 窗口属性 + 11 控件记录，含嵌套控件），重构前后逐字节一致。SHA-256 分别为 `a33005f9f4e529df939b1270d49d37930df2e43965dadb09fa249d2636aeb3fb`、`5f7397e7fd0157000a235155b97cf4c6d713564f0b36524e2aac90e4633e03f9`、`2a86664e888d92bc9cc80e7afd7c50c8d8e7d033886ec7a602dd5dcdef2db828`。布局为初始主对话框，不声称其他 DPI 或配对详情截图完全一致。
- 原 CNG 15、身份/配对 UI 21、证书及实验流程 52、登录/配对 34、租约 24、原生合成媒体 13、认证观看 8 全部通过。源代码测试探针使用新构建的实际 Rust DLL/Go 辅助程序及验证的运行时清单；合成媒体无实际屏幕采集，Android 真机未验证。
- 6 个修改/新增生产源文件严格检查通过，仓库生产源 121→125，超长行 131→116（本次两个窗口原 15 条消除），疑似忽略异常 16（未变）；尚不宣称整个仓库完全达标。
- Windows 构建 06，15 个运行时文件及清单/ZIP 核验；产物 `artifacts/windows/x64/dist-v6.12.31.06-dev-approval-refactor/RemoteLink.exe`，`releases/windows/x64/dist-v6.12.31.06-dev-approval-refactor.zip`，SHA-256 `01acdf1fd27792899e8b14f3926c9c3d4124ffaa922f8b4a37c133e2906d8f8a`。默认启动指针、历史包与 Android APK 不变。

下一项 G1-02 / R5-E1：Windows 媒体适配职责等价重构，保留独立授权、媒体停止与现有合成回归。
