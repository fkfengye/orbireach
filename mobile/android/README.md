# OrbiReach Android candidate client

This is a native Android Activity project for Android-compatible devices, including older HarmonyOS devices where their actual Android API compatibility permits APK installation. The 2026-12-30 version 14 debug APK was manually installed and launched on the Honor V9 (HarmonyOS 2.0, Android API 28, ARM64/ARM32). Version 15 adds application-local TLS 1.3 compatibility; the actual phone TLS handshake and AndroidKeyStore signing still require device acceptance.

- minSdk 26. Stock Android 10+ TLS 1.3 is preferred; on API 28 the app uses the pinned official [Conscrypt 2.10.0](https://github.com/google/conscrypt/releases/tag/2.10.0) provider instance only if system TLS 1.3 is unavailable. The TLS socket and PKIX trust manager use that explicit provider, not global Security registration. No plaintext, downgrade, ambient trust, or hostname bypass.
- Gradle 8.9, Android Gradle Plugin 8.7.3, compile/target SDK 35, JDK 17+ (JBR 21 suitable). See [official AGP/JDK compatibility](https://developer.android.com/build/releases/about-agp).
- When tools are available, from this directory run `gradle :app:assembleDebug`. Do not use a debug APK as a release without signing/review.
- Initial administrator enrollment: export the phone-generated public request, approve through the local service's certificate policy, then import the public JSON profile exported by the private LAN hub. Only select a profile from your own approved PC.
- The UI displays a 9-digit device code and known online devices; pairing requires both parties to compare the same 12-digit code. No capture/remote input or background service in this milestone.
- Run `desktop/test-mobile-java.ps1` from the repository to reproduce the desktop portable-core interoperability test. For the same Go interoperability run with the pinned Conscrypt OpenJDK uber JAR, use `desktop/test-mobile-java.ps1 -ConscryptJar <path>`. Neither run is Android instrumentation or actual device testing.

For a repeatable offline direct SDK debug build, use the supplied build-apk.ps1 with the already installed SDK/JDK paths, the official checksum-pinned Conscrypt Android AAR (provide `-ConscryptAar <path>` or place it in the local toolchain cache), and an explicit immutable daily output label. It compiles native code, creates DEX and signs a debug APK with a dedicated local key, rather than requiring AGP network downloads. The optional device-check screen reports only API/ABI and system or application-local TLS capability, not device identifiers.

Pinned Maven Central artifacts:

- `org.conscrypt:conscrypt-android:2.10.0` AAR SHA-256 `ac0f6c1b6ae6625603b8f68bb1dd5b9120115d97f2428e98679bf97c3e520551`.
- `org.conscrypt:conscrypt-openjdk-uber:2.10.0` JAR SHA-256 `69bf993353dd86d493b3bf07152aa124a5de0adad92bec11ee77c10f9d78e59b`.
- The direct build packages four native ABIs from the AAR and includes upstream LICENSE and NOTICE. The Android versionCode is 2, allowing installation over the versionCode 1 debug APK signed with the same local test key. Do not uninstall the old app; preserve its data and identity.
