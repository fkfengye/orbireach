# R5-B 证书中心职责拆分：实施与验收

技术方案：[证书中心职责与本地实验审批拆分](../../specs/2026-12-31-OrbiReach-certificate-center-refactor-design.md)。

## 实施
- `CertificateCenterView` 独立控制布局、摘要展示及按钮；`CertificateCenterDocument` 只读持有公开 DER 克隆及经验证的元数据；`CertificateCenterState` 负责检查、当前文件与实验结果状态、本机身份匹配及有效期限，注入现有检查器、身份读取、时钟和诊断。
- `CertificateLabWorkflow` 复用原一次性 `LocalEnrollmentLabSession`，明确的原生审批仍由窗口发起并核对提案与两个公开摘要。关闭时终止实验，失配/过期拒绝；只在已验证的当前 CSR 对应结果上启用独立保存。持久信任、正式签发、网络监听和授权范围没有变化。
- `CertificateCenterDialog` 负责用户事件、异步编排、模态退出后的按钮恢复及文件选择/保存；诊断仅记录固定阶段、原因、异常类型、traceId，不泄露内容、路径或身份指纹。
- 4 个新增或重构生产文件严格门禁通过；旧 CertificateCenterDialog 超长行 11→0。全仓 117→120 个生产文件、>160 字符行 147→136，疑似空/忽略 catch 保持 18（启发式指标，并非全部质量合格）。

## 验收
- 旧实现先跑原证书中心及审批 34 项和新增文件读取、保存取消、保存失败三项，共 37 项全部通过。
- 新实现新增真实公开快照克隆、错误签发身份不修改状态、清空后迟到结果拒绝、普通证书不能实验保存/精确到期、关闭流程拒绝，以及诊断脱敏等 7 项，合计 44 项通过。实际测试使用临时 CNG CSR、临时实验 CA 和实际原生显式审批；审批拒绝、关闭、到期及时间回退均拒绝。
- 旧、重构版及新包助手验证的三份原生布局快照完全一致，DPI 168，23 行（3 窗口属性、20 控件），SHA256 `702303ee44616602403564d55e09a867f919fa0431074d10372be04c19a53065`。实际包内两个助手经清单与文件哈希复核后测试。临时测试 CNG key 清理成功。
- 原 CNG 15 项、身份/配对 UI 21 项及 Go 互操作通过；登录 34 项、既有会话安全 24 项、合成媒体 13 项复验通过。没有访问真实设备或采集真实用户屏幕。

## 构建
- EXE：`artifacts/windows/x64/dist-v6.12.31.04-dev-certificate-center-refactor/RemoteLink.exe`
- ZIP：`releases/windows/x64/dist-v6.12.31.04-dev-certificate-center-refactor.zip`，SHA256：`347b1e47e517d311049f27e855c5d1a680b523b3241bbc299fe701758ea4567c`，15 个运行时文件和清单校验通过。
- 原版本、默认指针及 Android 30 保持不变。当前 v1 增量未提交推送，真机、睡眠恢复及公网连接未验收。

## 下一步
R5-C 优先治理 `LocalEnrollmentLabSession` 本地子进程生命周期、关闭/超时和异常诊断（现有 5 个超长行及 2 个疑似忽略 catch），再处理审批窗口等剩余模块；保持一次性明确审批、临时 CA 及不授权边界。
