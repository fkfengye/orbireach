# 技术方案（Specs）

此目录回答“为什么这样设计、目标架构和技术边界是什么”。既有技术文档按原日期保留，含当时的验收证据；早期架构和路径是历史快照。实际架构见 [Monorepo 架构](../../architecture/README.md)、[Rust 共享核心](../../../core/README.md)，实时执行见 [当前实施计划](../plans/current-plan.md)。

新增方案建议命名为 `YYYY-MM-DD-OrbiReach-<topic>-design.md`；单文件 HTML 同主题同日期。记录目标与非目标、设计边界、依赖规则、接口/协议、权限和失败处理、验收策略；执行任务放 plans。

## 方案索引
- [OrbiReach P0-C 第四轮：身份目录 V2 与兼容迁移](2026-12-29-OrbiReach-P0-C-catalog-v2.md)
- [OrbiReach P0-C 第五轮：本机证书申请与明确配对确认](2026-12-29-OrbiReach-P0-C-enrollment-consent.md)
- [OrbiReach P0-C 第二轮：身份认证与配对授权边界](2026-12-29-OrbiReach-P0-C-trust-gate.md)
- [OrbiReach P0-C 第三轮：Windows 本地身份安全存储](2026-12-29-OrbiReach-P0-C-Windows-identity.md)
- [OrbiReach 整体架构与技术选型](2026-12-29-OrbiReach-整体架构与技术选型.html)
- [OrbiReach 架构改造实施方案](2026-12-29-OrbiReach-架构改造实施方案.html)
- [OrbiReach 架构改造实施方案](2026-12-29-OrbiReach-架构改造实施方案.md)
- [OrbiReach 整体改造方案与技术路线图](<2026-12-30-OrbiReach 整体改造方案与技术路线图.html>)
- [OrbiReach 构建产物目录与日期版本规则](2026-12-30-OrbiReach-build-layout-and-versioning.md)
- [OrbiReach P0-C：证书审批、限定签发与持久撤销](2026-12-30-OrbiReach-P0-C-certificate-policy.md)
- [OrbiReach P0-C：证书连接级授权与原子命令边界](2026-12-30-OrbiReach-P0-C-connection-gate.md)
- [OrbiReach P0-C：证书与认证登录生命周期](2026-12-30-OrbiReach-P0-C-login-lifecycle.md)
- [P0-C: configured TLS service identity and route (2026-12-30)](2026-12-30-OrbiReach-P0-C-service-trust-profile.md)
- [P0-C: connection lifecycle status transport (2026-12-30)](2026-12-30-OrbiReach-P0-C-status-transport.md)
- [OrbiReach 体验改造：像普通远程协助软件一样使用（11）](2026-12-30-OrbiReach-user-experience-simplification.md)

- [会话状态转换共享规则（R4）](2026-12-31-OrbiReach-session-observation-design.md)

- [R5-A Windows 登录对话框职责拆分](2026-12-31-OrbiReach-identity-login-refactor-design.md)

- [R5-B 证书中心职责与本地实验审批拆分](2026-12-31-OrbiReach-certificate-center-refactor-design.md)

- [R5-C 本地实验子进程回收与协议边界](2026-12-31-OrbiReach-local-lab-lifecycle-design.md)

- [OrbiReach 跨平台设备交互模式图解（HTML）](2026-12-31-OrbiReach-跨平台设备交互模式图解.html)

- [G1-01 / R5-D Windows 审批窗口职责拆分](2026-12-31-OrbiReach-approval-dialog-refactor-design.md)

- [G1-02 / R5-E1 Windows 媒体适配职责拆分](2026-12-31-OrbiReach-media-adapter-refactor-design.md)

- [G1-03 / R5-E2 Windows 诊断与服务信任职责拆分](2026-12-31-OrbiReach-diagnostic-trust-refactor-design.md)

- [G1-04 / R6-A Go 服务端职责治理](2026-12-31-OrbiReach-go-service-refactor-design.md)

- [G1-05 / R6-B Android 生命周期职责拆分](2026-12-31-OrbiReach-android-lifecycle-refactor-design.md)

- [G1-06 / R6-C 统一质量门禁设计](2026-12-31-OrbiReach-quality-gate-design.md)

- [G2-01 荣耀 V9 真机安装兼容验收方案](2026-12-31-OrbiReach-honor-v9-installation-acceptance-design.md)

- [G2-02 局域网联调前置检查方案](2026-12-31-OrbiReach-lan-acceptance-preflight-design.md)

- [OrbiReach 客户端交互与视觉设计参考（UU 远程）](2026-12-31-OrbiReach-client-ux-reference-design.md)

- [OrbiReach 双端客户端交互原型（HTML）](2026-12-31-OrbiReach-双端客户端交互原型.html)

- [无文件首登与设备添加设计（必做）](2026-12-31-OrbiReach-fileless-onboarding-design.md)
