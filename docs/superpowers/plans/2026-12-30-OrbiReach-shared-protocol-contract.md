# OrbiReach 四语言共享协议契约（2026-12-30）

基线 e24d1f4，叠加未提交的 Windows 29 Rust 设备码接入。仅质量治理，不修改现有业务流程和权限。

## 方案
- 单一 UTF-8 TSV 合同测试数据 `tests/contracts/directory-v1.tsv`：设备码、目录命令和 SDP 字节边界，严禁真实身份、会话及凭据。预期分别记录服务器线契约、桌面队列、Android 有限工厂能力，不强行把 Android 当作桌面。
- Rust 独立 integration test 直接验证 DeviceCode、DirectoryCommand wire/queue。Go ports 测试调用 domain.ValidDeviceCode 和 DirectoryCommand.Valid。C# 原生测试调用实际 FriendlyDeviceCode（Rust DLL）和 DirectoryCommand.Valid。Java JVM 测试通过 DirectorySnapshot.parse 实际接收规则、DirectoryCommand 工厂及 canonical 编码。Android 不可表示的命令明确标记 N/A，保留既有拒绝观看/信令能力回归。
- 生成式边界值只允许固定长度的合成单测，不作为真实 SDP 使用。分别测试 ASCII、三字节字符、前缀与字节限制。
- 新入口 `scripts/test-shared-contract.ps1` 汇总既有测试入口；不添加运行时依赖或切换协议。执行四端、Go vet、Rust fmt/Clippy 和 Windows 已有目录测试及 Android 已有生命周期互操作。
- 本轮不改变生产包功能，无需重复打包；保留 29/28 历史产物，不提交推送。


## 本轮实测结果

执行入口：`scripts/test-shared-contract.ps1`（Java home、已固定校验值的 Android JSON fixture 及可选 Conscrypt）。

| 实现 | 验证范围 | 结果 |
|---|---|---|
| Rust | 16 设备码 + 38 线契约 + 38 队列契约 | 92 个判定通过 |
| Go | 16 设备码 + 38 线契约 | 54 子测试通过 |
| C# | 16 设备码（真实 Rust DLL）+ 38 队列契约 | 54 个判定通过，另有原 54 项目录测试 |
| Java | 16 实际目录快照设备码 + 13 配对工厂 | 29 个判定通过，25 个场景 N/A；工厂成功时校验序列化字段 |

54 条共享向量，合计 229 个跨实现结果判定（不重复计 Conscrypt 的第二次执行及成功工厂的字段断言）。两轮四语言入口均通过；默认 JVM TLS 与 Conscrypt 实际 Go 互操作通过。最终 Rust 13 单元测试、1 共享集成测试、fmt 与 Clippy 零警告通过；Go 12 个有测试的包通过，另 1 个无测试文件，vet 通过。C# 负对照：复制共享 TSV 到隔离缓存，故意反转首条设备码预期，探针如预期非零退出，原文件未更改。

**本轮只新增测试与测试运行入口，不修改客户端或服务端生产业务代码。** 仍使用 Windows 29/Android 28，不重打包。没有新增真实设备访问，不提交推送。

## 下阶段
用相同向量验证正式 Android JNI 设备码接入，再扩展会话生命周期共享测试。当前 Android SDK 仅有 platform-tools、platforms、build-tools，未发现 NDK；Rust 本机仅安装 Windows GNU target。下一步应先建立项目隔离的 Android NDK 与 Rust target 构建链，并验证原有四 ABI APK 的完整性、缺失/错误库拒绝路径及权限边界。不声称 JNI 或真机能力已经完成。
