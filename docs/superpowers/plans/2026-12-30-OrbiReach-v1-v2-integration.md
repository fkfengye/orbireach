# OrbiReach v1 → v2 整合验收

## 现状
本地 v1 与 v2 的提交基线均为 50a7680，v2 工作区已保留 v1 的 16 版精确私网、离线准入与构建编号修改。v2 已完成 DirectorySession、DirectorySnapshot、EnrollmentFlow 与协议传输边界重构，并具有分级诊断。不能直接套用基于 092f4b9 的云端补丁，否则重复抽象或覆盖原有 TLS 提供程序适配。

## 实施
1. 保留目前 v2 工作区和已有文件，不切换分支、不重置、不提交、不推送。
2. 对照云端候选，先补充真实 TLS 握手取消、取消后迟到成功/失败、资源收尾、异常链分类的回归测试。
3. 仅针对失败测试修补现有 DirectorySession；复用 DirectoryTransport、AndroidTlsProvider、DirectorySnapshot，不新建平行架构，不修改鉴权边界。
4. 执行 Go 全量测试和 vet、双 JVM TLS 互操作及目录测试、Windows/Android 构建验证。真机互联单独验收。

## 验收结果
- v1/v2 已提交树比较相同，现有 16 版工作区改动保留，未进行重复合并或覆盖。
- 新测试首轮复现登记 Socket 未释放；修复后主机默认 TLS 1.3 与 Conscrypt 两套 JVM 测试通过，真实握手主动取消、旧回调拦截及包装证书异常分类均通过。
- Go 全量测试、go vet、实际包 CLI、18 项 HTTP 检查、9 项构建编号检查、Windows 原生身份与同意、合成 WebRTC 观看、会话安全 24 项及 13 项媒体检查全部通过。合成画面不代表真实手机视频传输。
- Android 19 版：releases/android/universal/dist-v6.12.30.19-dev-v2-integration.apk（versionCode 4，签名与 15 版一致）。
- Windows 20 版：artifacts/windows/x64/dist-v6.12.30.20-dev-v2-integration/RemoteLink.exe；releases/windows/x64/dist-v6.12.30.20-dev-v2-integration.zip。包内 14 个运行文件及构建清单，无私密运行数据。
- 本轮未提交、未推送、未覆盖历史构建，保留既有默认启动指针。
- 下一步：以 v2 为主线进行实机配对与经许可的手机观看电脑测试。
