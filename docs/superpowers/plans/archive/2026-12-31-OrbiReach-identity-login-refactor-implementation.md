# R5-A Windows 登录对话框职责拆分：实施与验收

技术方案：[登录对话框职责拆分](../../specs/2026-12-31-OrbiReach-identity-login-refactor-design.md)。

## 交付
- `IdentityLoginView` 单独负责固定原生布局、样式、摘要展示；`IdentityLoginInputs` 管理公开 CA/证书输入、当前身份匹配、时钟和有效期限，可注入依赖；`IdentityLoginRequest` 封装不可变公开输入快照。原窗口只编排显式登录、目录、取消与资源生命周期。
- `Run` 拆成 PrepareRequest、BeginLogin、PostReceipt、AcceptReceipt、Finish；选择/保存失败及异步失败通过 ClientDiagnostics 输出固定阶段、原因、异常类型及 traceId，不将异常原文或身份指纹输出到日志；取消和断开时不再授权。原服务、授权和协议不变。

## 验收
- 先在旧生产代码上运行新增 6 项选择/取消/无效输入检查及原 21 项原生登录测试，全部通过。实际 DPI 168，27 行布局记录（3 行窗口属性、24 控件）含控件顺序、名称、尺寸、文本、字体、色值及启用/可见/Tab 状态；旧代码、新代码、最新包探针字节一致，SHA256 `66ebd37bd8ee08eb4aa736c9f2a3c9e78e459829a18ecdf800a4276cc98f37b0`。
- 新代码新增 5 个可注入输入测试（公开字节快照、路由/端口、身份重新核验、精确到期），2 个诊断反例（失败后恢复未连接、traceId 与异常类型、无内部异常字串泄露）。合计 34 项原生登录/配对与输入诊断检查通过。
- 实际新版 Windows 原生授权观看 8 项、旧会话安全 24 项、合成视频和失效停止 13 项通过。未采集真实用户屏幕、未连接真实设备。
- 严格文本门禁：原 IdentityLoginDialog 的超长行 23→0、疑似吞异常 2→0；拆出的 3 个生产文件全部通过。全仓 115→117 个生产文件、>160 字符行 170→147、疑似空/忽略 catch 20→18。启发式指标不是全部五维代码质量合格证明。

## 构建
- EXE：`artifacts/windows/x64/dist-v6.12.31.03-dev-login-refactor/RemoteLink.exe`
- ZIP：`releases/windows/x64/dist-v6.12.31.03-dev-login-refactor.zip`
- SHA256 ZIP：`fa10bb702f1cef65a71e3dfe30d29b2c4162e3d3e40a31f1163225e7fb7b0de4`；15 个运行时文件与清单通过。
- 不覆盖旧包、默认指针或 Android 30；当前 v1 分支增量尚未提交推送。

## 下一步
R5-B CertificateCenterDialog：先锁定原生证书中心和人工审批/保存行为，再按界面、证书检查和本地签发用例拆分；其余模块继续按现有审计结果治理。功能冻结不变。
