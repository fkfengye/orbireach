# G1-05 / R6-B Android UI、连接与资源生命周期验收

2026-12-31，北京时间。基线 5d4fc52（已推送）及本地 G1-04；G1-04/G1-05 增量未提交。技术方案：[Android 生命周期职责拆分](../../specs/2026-12-31-OrbiReach-android-lifecycle-refactor-design.md)。

## 完成内容

- MainActivity 保留前台协调与 Activity 生命周期，MainScreen 负责原生布局、设备列表、按钮与配对确认，AndroidDirectoryConnector 负责读取已建立身份与原 TLS 连接。现有颜色、文案、控件顺序保留，未做 Android 真机视觉验收。
- DirectorySession 单次使用、关闭即停止在线/命令队列；DirectoryFailure、MobileDiagnostics 分离固定异常分类／traceId／异常类型，故障 sink 无法阻塞连接和终止；不输出原异常、公开配置内容或真实设备信息。
- EnrollmentAttempt 独立 generation 与系统选择器精确请求类型，错误/失效回执不消费现有尝试；保留选择器导致暂停的例外。PublicProfileFile 严格 UTF-8 与 32 KB 上限。配置仍需独立核对、显式保存；存储失败固定通知，不清除历史配置。AndroidKeyStore 别名、公有配置存储项与身份规则保持原样。
- PrivateProfileValidator、DirectoryDeviceKeyManager、DirectoryWire 分离既有私网配置/证书、签名与目录帧。系统 TLS 1.3 不可用时仅应用内 Conscrypt，固定诊断；不安装系统 Provider、不支持 TLS 降级。

## 验收

- 基线宿主 JVM：诊断 sink 抛出异常及旧连接实例复用 2 项红；修复后 2 项通过。新增精确选择器/代际状态、公开配置大小/UTF-8 检查；6 个纯内存目录帧用例（既有规范字节、拒绝状态、大小边界、截断及非法 UTF-8）通过。
- Java/JNI：缺库/错 ABI 拒绝，原目录/配对共享契约 16 设备码 + 13 手机工厂判定、25 N/A 保持；Conscrypt 应用内及系统默认宿主两次 `TestJavaMobileDirectoryInterop` 通过，覆盖真实回环 TLS、错误服务身份、取消握手与私有范围。宿主软件生成的测试身份不是 AndroidKeyStore 真机证据。
- 22 Android Java 生产源文件严格质量门禁通过，SDK 35 / Java 8 `-Xlint:all -Werror` 编译及 D8 打包成功；全仓超长行 38→36，疑似忽略异常 8→7。Android 原生权限清单未改，剩余全仓质量收口属于 G1-06。
- 四 ABI 原生库真实编译、APK 8 个 ELF 架构正确、四个 64 位库 LOAD 16 KB 兼容及 ZIP 16 KB 静态核验通过；尚未验证 16 KB 设备实际运行。

## 产物

- `releases/android/universal/dist-v6.12.31.11-dev-android-quality.apk`，SHA-256 `e5b9e4117ca485e7347b74f0d8a38b7bc78c9c0da00a85138ddb2e36c5b0e2ae`。
- 包名 `org.orbireach.mobile`，versionCode 6（30 为 5）；minSdk 26 / targetSdk 35；仅 INTERNET 权限。v2/v3 签名通过，和 30 完全同一调试签名 SHA-256 `b1b2ac6f77918109379e351e268ebe4f8c3cd31f96b00a26bd390e20240199af`。不覆盖历史文件、不安装到手机。
- Windows 最新仍为 `dist-v6.12.31.10-dev-go-service-quality.zip`。Honor V9 真机新版安装运行与互联仍未验收。下一项 G1-06 / R6-C 全仓质量门禁、覆盖率与跨端契约验收，保持功能冻结。
