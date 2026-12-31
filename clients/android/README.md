# OrbiReach Android candidate client

This is a native Android Activity project for Android-compatible devices, including older HarmonyOS devices where their actual Android API compatibility permits APK installation. The 2026-12-30 version 14 debug APK was manually installed and launched on the Honor V9 (HarmonyOS 2.0, Android API 28, ARM64/ARM32). Version 15 adds application-local TLS 1.3 compatibility; the actual phone TLS handshake and AndroidKeyStore signing still require device acceptance.

- minSdk 26. Stock Android 10+ TLS 1.3 is preferred; on API 28 the app uses the pinned official [Conscrypt 2.10.0](https://github.com/google/conscrypt/releases/tag/2.10.0) provider instance only if system TLS 1.3 is unavailable. The TLS socket and PKIX trust manager use that explicit provider, not global Security registration. No plaintext, downgrade, ambient trust, or hostname bypass.
- Gradle 8.9, Android Gradle Plugin 8.7.3, compile/target SDK 35, JDK 17+ (JBR 21 suitable). See [official AGP/JDK compatibility](https://developer.android.com/build/releases/about-agp).
- For Gradle, generate all four Rust JNI libraries with `scripts/build/rust-android.ps1 -Destination <new-directory>` from the repository root, then run `gradle :app:assembleDebug -PorbireachRustJniDir=<generated-directory>` from this directory. The Gradle configuration is prepared but not yet exercised; the direct SDK build below is verified. Do not use a debug APK as a release without signing/review.
- Initial administrator enrollment: export the phone-generated public request, approve through the local service's certificate policy, then import the public JSON profile exported by the private LAN hub. Only select a profile from your own approved PC.
- The UI displays a 9-digit device code and known online devices; pairing requires both parties to compare the same 12-digit code. No capture/remote input or background service in this milestone.
- Run `clients/desktop/test-mobile-java.ps1` from the repository to reproduce the desktop portable-core interoperability test. For the same Go interoperability run with the pinned Conscrypt OpenJDK uber JAR, use `clients/desktop/test-mobile-java.ps1 -ConscryptJar <path>`. Neither run is Android instrumentation or actual device testing.

For a repeatable offline direct SDK debug build, use the supplied build-apk.ps1 with the already installed SDK/JDK paths, the official checksum-pinned Conscrypt Android AAR (provide `-ConscryptAar <path>` or place it in the local toolchain cache), and an explicit immutable daily output label. It compiles native code, creates DEX and signs a debug APK with a dedicated local key, rather than requiring AGP network downloads. The optional device-check screen reports only API/ABI and system or application-local TLS capability, not device identifiers.

Pinned Maven Central artifacts:

- `org.conscrypt:conscrypt-android:2.10.0` AAR SHA-256 `ac0f6c1b6ae6625603b8f68bb1dd5b9120115d97f2428e98679bf97c3e520551`.
- `org.conscrypt:conscrypt-openjdk-uber:2.10.0` JAR SHA-256 `69bf993353dd86d493b3bf07152aa124a5de0adad92bec11ee77c10f9d78e59b`.
- The direct build packages four native ABIs from the AAR and includes upstream LICENSE and NOTICE. The direct build reads versionCode from app/build.gradle. Build 15 used 2. Build 17 uses 3 and keeps the same debug signing certificate. Preserve the existing installation and its data when testing upgrades.

## P1-A 身份核对与连接诊断

手机仅在前台连接。导出申请后，请在可信电脑上核对同一个文件的完整 SHA-256 和设备公钥 SHA-256。导入公开配置时先检查本机身份与证书，再核对服务名称、地址和完整根证书指纹。只有主动勾选确认并保存才会更新配置。再次导出申请后须重新核对该文件的摘要。

- 直接构建时可通过 `-JavacHome` 指定 JDK 8，`-JavaHome` 继续供 D8 和签名工具使用。
- JVM 回归可加 `-AndroidJsonJar`，指定 `com.vaadin.external.google:android-json:0.0.20131108.vaadin1` 的本地 JAR。脚本先核对哈希，再检查配置、目录解析、会话取消和诊断。该 JAR 仅用于测试，不打进 APK。
- 详见[本轮验证记录与真机验收步骤](../../docs/superpowers/plans/archive/2026-12-30-OrbiReach-P1-A-身份核对与连接诊断.md)。

## Rust JNI 设备码共享（Android 30）

- 项目专用 NDK r30（30.0.16248370）与四种 Android Rust target 为直接 SDK 构建前置条件；可通过 `-NdkRoot` 指定，生成物不提交 Git。
- Windows 宿主 JVM 实际 JNI、缺库与错版拒绝、共享契约、四 ABI ELF 检查及签名 APK 通过。Android 30（versionCode 5）APK：`releases/android/universal/dist-v6.12.30.30-dev-rust-jni.apk`，SHA-256 `5a607f13a797630a71be804f48a68e7a9a9dfd79c0790a11914f14f8745cfe5e`。与 28 使用相同调试签名，仍仅 INTERNET 权限。
- 未安装或运行 Android 30 真机，不增加连接、采集、控制等功能。详见[本轮方案及验收](../../docs/superpowers/plans/archive/2026-12-30-OrbiReach-android-rust-jni-integration.md)。

## G1-05 Android 客户端职责整改

前台 UI、连接/诊断、登记生命周期与私网协议已拆分。宿主 JVM 默认 TLS 及应用内 Conscrypt、Go 回环、JNI 与共享契约均通过；新包 `releases/android/universal/dist-v6.12.31.11-dev-android-quality.apk`（versionCode 6），与 30 同一签名、包名和 INTERNET 权限。未安装或运行真机；[验收记录](../../docs/superpowers/plans/archive/2026-12-31-OrbiReach-android-lifecycle-refactor-implementation.md)。
