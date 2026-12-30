# OrbiReach Android candidate client

This is a native Android Activity project for Android-compatible devices, including older HarmonyOS devices where their actual Android API compatibility permits APK installation. It is **not an APK or a verified phone build yet**. The portable Java core is verified against the Go service on the local Windows private IPv4 interface; AndroidKeyStore, app lifecycle and installed-device compatibility are not yet verified.

- minSdk 26 diagnostic candidate; Android TLS 1.3 provider availability must be tested on the actual device (stock Android documents TLS 1.3 from Android 10). No plaintext or TLS 1.2 fallback.
- Gradle 8.9, Android Gradle Plugin 8.7.3, compile/target SDK 35, JDK 17+ (JBR 21 suitable). See [official AGP/JDK compatibility](https://developer.android.com/build/releases/about-agp).
- When tools are available, from this directory run `gradle :app:assembleDebug`. Do not use a debug APK as a release without signing/review.
- Initial administrator enrollment: export the phone-generated public request, approve through the local service's certificate policy, then import the public JSON profile exported by the private LAN hub. Only select a profile from your own approved PC.
- The UI displays a 9-digit device code and known online devices; pairing requires both parties to compare the same 12-digit code. No capture/remote input or background service in this milestone.
- Run `desktop/test-mobile-java.ps1` from the repository to reproduce the desktop portable-core interoperability test. It is not Android instrumentation or actual device testing.

For a repeatable offline direct SDK debug build, use the supplied build-apk.ps1 with the already installed SDK/JDK paths and an explicit immutable daily output label. It compiles native code, creates DEX and signs a debug APK with a dedicated local key, rather than requiring AGP network downloads. The optional device-check screen reports only API/ABI and stock TLS capability, not device identifiers.
