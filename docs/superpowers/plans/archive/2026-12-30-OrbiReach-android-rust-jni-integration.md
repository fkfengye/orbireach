# Android Rust JNI 设备码生产接入

目标：继承 Windows 29 的数值设备码规则和 v1 四语言合同。只改现有目录校验内部实现，不扩展功能、权限、连接范围。

## 实施
- 固定 Android NDK r30（官方 Windows ZIP SHA1 9bf167a1985fa7d4a036186b78f702eab9179408，版本 30.0.16248370），用户专用 ASCII 构建缓存。Rust 工具链安装 aarch64-linux-android、armv7-linux-androideabi、i686-linux-android、x86_64-linux-android。API 26，与既有 minSdk 一致。不修改全局 PATH 或 SDK。
- Rust core/ffi 添加两个 JNI primitive 导出（ABI 版本、设备码数值），调用既有 Rust 数值规则；JNI 环境/类参数不读取、不持有、不返回指针。Java SharedCore 只做 ASCII 字符解析，启动检查依赖/版本/边界；无 Java 回退。错误显示通用提示与诊断编号，不暴露栈。
- Android DirectorySnapshot 通过 SharedCore 校验设备码，其他配对/目录权限原样。宿主 Windows JVM 加载同 Rust DLL 验证实际 JNI、缺失/错版拒绝、54 向量中 Android 可表达 29 项；维持 Go 与两套 TLS 回归。
- 构建脚本显式验证 NDK 版本，4 ABI 交叉编译并逐个核对 ELF 类型、架构、JNI 导出和依赖。APK 内同时保留 4 ABI Conscrypt 和 Rust .so；验签、权限、ABI 和 APK 内 DLL 哈希核对。Gradle 入口复用相同生成产物（构建时生成而非入 Git）。
- 保留 Android 28 旧包；下一号新 APK；不安装真机、不更改权限、不提交推送。


## 阶段进度：22:59 本地时间

- Android SharedCore 与 JNI primitive 导出已接入实际 DirectorySnapshot 设备码校验；启动缺库/错版失败关闭，应用未新增权限。
- 红灯：Windows 29 旧 DLL 调用新 Java JNI 测试时确实报 UnsatisfiedLinkError（缺 nativeAbiVersion）。绿灯：新版 Rust DLL 在真实宿主 JVM 中执行 JNI，数字边界及缺库、错误 ABI 拒绝均通过。
- Rust 14 单元测试及 1 份共享集成测试、fmt、Clippy 零警告；四语言共享 54 条向量 / 229 判定，以及 Java 默认和 Conscrypt 两套 Go 实际互操作通过。Go 全量测试、vet、Android API35 生产 Java 源码零警告编译通过。
- 已安装四种 Android Rust targets，全部 cargo check 通过。类型检查不等同于链接或 Android 实机验证。
- 新增项目隔离的 `scripts/build/rust-android.ps1`，正式 APK 构建与 Gradle 接入规则，已通过 PowerShell 语法检查；NDK 尚未完整下载，实际 ELF 链接、签名 APK 构建尚未执行。
- NDK 依据 [官方校验值](https://developer.android.com/ndk/downloads) 进行断点续传，已保存约 238 MB 数据，后台进程继续下载剩余部分。完整校验后自动解压。随后继续四 ABI 构建与 APK 验证。保留 28 版可用，不声称 JNI 新 APK 已生成。
- 当前所有增量仍在本地，未提交推送，不安装手机。

## 最终构建验收：2026-12-30 23:18 后

- NDK 官方 ZIP 全部长 727980788 字节，SHA1 `9bf167a1985fa7d4a036186b78f702eab9179408` 复核一致；解压版本 30.0.16248370。使用 API 26 完成四种 Rust release 交叉链接。
- 架构、ELF 类型、两个 JNI 符号、依赖白名单、复制哈希及 APK 内文件哈希验收均通过。四个 Rust ELF SHA-256：

| ABI | SHA-256 |
|---|---|
| arm64-v8a | fcb3d16301ecde35fd14f51736ec6eed830e5b8abc6973858c685c9663b0706 |
| armeabi-v7a | 9ac8ba15ce9d144e9c11db0e052970664a0d1fb4dff9a479ae0443c8d38717d9 |
| x86 | 693b6be3aaad4dd58709b2ae52ba5f9a54d44774fc77a102efc2e6e019420ce2 |
| x86_64 | 38c497a4bf0d3505160b4a279817c75da247ef807abe184ba4322ab57551293a |

- 产物 `releases/android/universal/dist-v6.12.30.30-dev-rust-jni.apk`（5629076 字节），SHA-256 `5a607f13a797630a71be804f48a68e7a9a9dfd79c0790a11914f14f8745cfe5e`。包含 4 Rust JNI 与 4 Conscrypt 动态库；APK v2/v3 验签成功，调试签名证书与 Android 28 完全相同，package org.orbireach.mobile、versionCode 5、minSdk 26、targetSdk 35，仅 INTERNET 权限。
- 直接 SDK 构建脚本完整成功；Gradle 独立构建及 Android 设备安装、运行、物理互联尚未验收。未改功能、权限或连接范围；未安装、提交、推送；旧 APK 均保留。
- 下一阶段：继续对既有会话状态与授权时限做跨语言一致性测试，再逐步迁移纯业务规则；不提前扩展功能。

## 2026-12-31 补充静态检查（APK 30 保持原签名）
按 [Android 官方 16 KB 指南](https://developer.android.com/guide/practices/page-sizes)，只读解析 64 位 APK 内 ELF program headers 并运行 `zipalign -c -P 16 -v 4`。
- arm64-v8a 与 x86_64 的 Rust、Conscrypt 四个 ELF 全部 LOAD p_align=0x4000 且 vaddr/offset 同余；Conscrypt RELRO 末端 0x2b8000、0x2f0000 对齐。
- Rust RELRO 末端 0x4f000、0x55000 虽非 16 KB 边界，但与各自包含它的 RW LOAD 末端相同；后续独立 RW LOAD 起始 0x528a0、0x58888，位于下一页，无同段可写尾部。符合指南独立 RELRO 段检查条件。
- APK native entry 全为压缩方式，ZIP 校验通过。静态通过不证明 16 KB Android loader 或真实 Honor V9 运行；实际运行与升级后身份保留待设备验收。未更改 APK。
