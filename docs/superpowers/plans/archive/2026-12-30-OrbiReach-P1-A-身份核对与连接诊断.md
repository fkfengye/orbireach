# OrbiReach P1-A 身份核对与连接诊断

2026-12-30 · `feature/art_base_20261230_v2` · 本地开发版

[整体路线图](<../../specs/2026-12-30-OrbiReach 整体改造方案与技术路线图.html>) · [移动端实施计划](2026-12-30-OrbiReach-P1-mobile-device-integration-and-code-quality.md) · [部署约束](2026-12-30-OrbiReach-P1-exact-lan-offline-issue.md)

**本机回归已完成，荣耀 V9 与 Windows 双机验收待做。** 本轮先解决可独立验证的登记、连接和诊断问题。手机只开放设备目录和配对。后续观看功能仍依赖真机结果和媒体方案评审。

## 版本与复现范围

从 `feature/art_base_20261230_v1` 的 `50a7680` 切出，沿用原工作区已有的精确私网准入、离线签发和跨端版本号改动。产物包含未提交源码，仅检出该提交无法复现本轮开发包。未改变默认启动指针，仍指向第 13 版。原第 15 版 APK 与第 16 版 Windows 基线保留。

| 产物 | 相对仓库路径 | SHA-256 |
|---|---|---|
| Android 调试包 | `releases/android/universal/dist-v6.12.30.17-dev-device-review.apk` | `61eb3b521699507555cccda3b594529c75c0ec27f82ef5df7abc1b4c37e0cbf8` |
| Windows x64 便携包 | `releases/windows/x64/dist-v6.12.30.18-dev-device-review.zip` | `5a0dea489e92250bee9f87b6240bcfd6b766d9220985b9464054e161f1983e16` |

Android 包名保持 `org.orbireach.mobile`，与第 15 版签名证书一致，versionCode 从 2 升至 3。保留原 AndroidKeyStore 别名和偏好设置键。Windows 应单独运行第 18 版目录下的 `RemoteLink.exe`，配套使用同目录下的辅助程序。

## 代码边界

| 入口 | 行为与失败处理 |
|---|---|
| Android · `DeviceCsr`、`EnrollmentFlow` | 用同一次签名结果生成申请文件和两项完整摘要。成功写出后展示。读取公开配置时限制大小，核对待保存内容和服务来源，拒绝或取消不替换旧配置。 |
| Android · `MobileProfile`、`PrivateDirectoryClient` | 导入和连接复用证书、地址、用途、有效期与本机密钥匹配检查。导入不表示服务器已接受设备，实际准入仍由服务端验证。 |
| Android · `DirectorySession`、`DirectorySnapshot` | 每次连接独享队列和网络句柄。取消时关闭连接，忽略迟到回调。校验本机身份、设备唯一性与配对提议，拒绝观看和信令字段。通过 `DirectoryTransport` 注入测试替身。 |
| Windows · `ManagedDevicesWindow`、`DeviceDirectoryDialog` | “我的设备”连接失败后清空目录、停用操作并显示诊断号。原有身份登录与独立配对确认流程保留。 |
| Go · `cmd/remote-hub/identity_diagnostics.go` | 每次连接结束记录模式、耗时和限定的结果分类。结构化日志走标准错误，公开配置输出仍走标准输出。 |

诊断号取本端 traceId 的前 8 个字符。Android 使用 `OrbiReach.Directory`，Windows 通过 `System.Diagnostics.Trace` 输出，Hub 使用 JSON 日志。Windows 需监听器才能留存跟踪。三端独立生成标识，跨端排查时按时间和阶段对照。日志不记录证书、目录正文、地址或密钥。目录事件的 elapsedMs 包含一次请求及解析时间，不能用于推断媒体端到端延迟。

## 本机验证

| 检查 | 结果 |
|---|---|
| Go | `go test -count=1 ./...` 通过 78 个顶层测试，计入子测试为 110 项。默认跳过 11 项，使用专项脚本另跑其中 10 项。未运行依赖真实网卡的 `TestLANPrivateInterfaceFixture`。本次修改的 Go 文件通过 gofmt 检查，`go vet ./...` 通过。 |
| Android 与 Go | JDK 8 的系统 TLS 和应用内 Conscrypt 2.10.0、JDK 21 的系统 TLS 均通过。覆盖申请摘要、过期根、错误服务名、错误根、真实目录空列表与拒绝回执、取消、过期提议、旧回调和日志脱敏。另验证了未传测试 JAR 的默认入口。 |
| Android 构建 | Android 35、JDK 8 严格编译通过，签名 v2/v3、四种 ABI、包名和校验值通过。首次 aapt2 报中文绝对路径警告，脚本改用相对路径。复编后的清单和资源表与第 17 版逐字节一致。 |
| Windows 与 Hub | 打包版 Hub 的 CLI、离线批准、精确地址、配置导出和诊断回归均通过。临时 CNG 身份、证书中心、服务信任、登录及双向配对、合成 WebRTC 视频授权与停止、会话看门狗通过。清单验证含 14 个运行文件，版本布局与 Python 清单测试通过。 |
| 稳定性记录 | 第 18 版首次登录探针在证书选择后未启用确认框。原样复测通过，增加选择阶段记录后连续 3 轮通过。尚未确定首次原因，未放宽验证规则。复发时先核对探针记录的两项显示状态，再查证书检查工具和有效期。 |

在仓库根目录运行以下专项回归。仅使用临时身份和回环连接，执行前确认没有设置 `ORBIREACH_LAN_TEST_IP`。测试 JAR 由本机提供，脚本核对 SHA-256。

```powershell
$build = 'dist-v6.12.30.18-dev-device-review'
$json = "$HOME/.m2/repository/com/vaadin/external/google/android-json/0.0.20131108.vaadin1/android-json-0.0.20131108.vaadin1.jar"
$provider = '.cache/android-toolchain/conscrypt-2.10.0/conscrypt-openjdk-uber-2.10.0.jar'
& ./desktop/test-mobile-java.ps1 -AndroidJsonJar $json
& ./desktop/test-mobile-java.ps1 -AndroidJsonJar $json -ConscryptJar $provider
& ./desktop/test-identity-login.ps1 -OutputName $build
& ./desktop/test-authenticated-view.ps1 -OutputName $build
& ./desktop/test-session-safety.ps1 -SkipMedia
```

## 荣耀 V9 真机验收清单

1. 在获准的测试设备上保留旧应用数据，覆盖安装第 17 版。核对设备检测、原配置和本机公钥。安装失败时保留现状，不卸载或清空身份。
2. 导出一次公开申请，在电脑证书中心核对申请文件与设备公钥的两项完整 SHA-256。任意一项不符即终止。重新导出后只使用最新申请做核对。
3. 经设备持有人明确授权后，按既有部署约束处理离线批准。手机导入公开配置，先试取消，再核对服务名称、地址和完整根证书指纹，最后明确保存。
4. 仅在已选定的隔离私网中连接。观察双端九位设备码，先拒绝一次，再发起新请求。双方独立核对相同的十二位码并确认。记录连接阶段和本端诊断号，不收集原始配置或证书。
5. 验证前后台切换、取消、掉线、重登和过期请求。分别验证撤销配对后信任消失、撤销测试证书准入后不能重新登录。结束时停止测试服务。

本轮未安装手机应用、签发真实设备证书、修改防火墙或开启真实局域网监听。真机任一步骤失败时，保留设备身份和吊销记录，先修复失败阶段。暂不进入手机观看和远程输入。
