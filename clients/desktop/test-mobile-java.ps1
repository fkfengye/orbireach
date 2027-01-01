param([string]$ConscryptJar,[string]$AndroidJsonJar)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\mobile-java-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
. (Join-Path (Get-Location) 'scripts/build/rust-windows.ps1')
Build-WindowsRustCore -Repo (Get-Location).Path -Destination $out -Profile debug
$env:ORBIREACH_JAVA_NATIVE_PATH=$out
$files=Get-ChildItem -LiteralPath 'clients/android/app/src/main/java/org/orbireach/mobile/core' -Filter '*.java' | ForEach-Object FullName
# 探针与当前 JVM 同版本，Android 的 Java 8 API 兼容性由构建脚本使用 android.jar 单独检查。
$compilerOptions=@('-Xlint:all','-Werror','-encoding','UTF-8')
javac @compilerOptions -d $out clients/android/app/src/main/java/org/orbireach/mobile/WifiAddressCheck.java clients/android/tests/WifiAddressProbe.java
if($LASTEXITCODE -ne 0){throw 'Wi-Fi address diagnostic compile failed'}
java -cp $out org.orbireach.mobile.WifiAddressProbe
if($LASTEXITCODE -ne 0){throw 'Wi-Fi address diagnostic test failed'}
javac @compilerOptions -d $out clients/android/app/src/main/java/org/orbireach/mobile/MobileVisualPalette.java clients/android/tests/MobileVisualPaletteProbe.java
if($LASTEXITCODE -ne 0){throw 'Mobile visual palette compile failed'}
java -cp $out org.orbireach.mobile.MobileVisualPaletteProbe
if($LASTEXITCODE -ne 0){throw 'Mobile visual palette test failed'}
javac @compilerOptions -d $out $files clients/android/tests/MobileTransportProbe.java clients/android/tests/SharedCoreJniProbe.java clients/android/tests/DirectoryWireProbe.java
if($LASTEXITCODE -ne 0){throw 'Portable mobile Java compile failed'}
java -cp $out org.orbireach.mobile.core.DirectoryWireProbe
if($LASTEXITCODE -ne 0){throw 'Mobile directory wire probe failed'}
java "-Djava.library.path=$out" -cp $out org.orbireach.mobile.SharedCoreJniProbe
if($LASTEXITCODE -ne 0){throw 'Java Rust JNI probe failed'}
$missing=Join-Path $out 'missing-native'
New-Item -ItemType Directory -Path $missing | Out-Null
java "-Djava.library.path=$missing" -cp $out org.orbireach.mobile.SharedCoreJniProbe --missing
if($LASTEXITCODE -ne 0){throw 'Missing JNI library did not fail closed'}
$wrongBuild=Join-Path $env:CARGO_TARGET_DIR ('jni-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $wrongBuild | Out-Null
$wrongDll=Join-Path $wrongBuild 'orbireach_ffi.dll'
rustc --crate-type cdylib --edition=2021 (Resolve-Path -LiteralPath 'clients/desktop/tests/incompatible_core_fixture.rs').Path -o $wrongDll
if($LASTEXITCODE -ne 0){throw 'JNI fixture build failed'}
java "-Djava.library.path=$wrongBuild" -cp $out org.orbireach.mobile.SharedCoreJniProbe --incompatible
if($LASTEXITCODE -ne 0){throw 'Wrong JNI ABI did not fail closed'}
$env:ORBIREACH_JAVA_MOBILE_CP=$out
$env:ORBIREACH_TEST_CONSCRYPT='0'
if($ConscryptJar){
 $ConscryptJar=(Resolve-Path -LiteralPath $ConscryptJar).Path
 if((Get-FileHash -LiteralPath $ConscryptJar -Algorithm SHA256).Hash.ToLowerInvariant() -ne '69bf993353dd86d493b3bf07152aa124a5de0adad92bec11ee77c10f9d78e59b'){throw 'Conscrypt JVM checksum mismatch'}
 $env:ORBIREACH_JAVA_MOBILE_CP="$out;$ConscryptJar"
 $env:ORBIREACH_TEST_CONSCRYPT='1'
}
$env:ORBIREACH_TEST_PROFILE='0'
if($AndroidJsonJar){
 $AndroidJsonJar=(Resolve-Path -LiteralPath $AndroidJsonJar).Path
 if((Get-FileHash -LiteralPath $AndroidJsonJar -Algorithm SHA256).Hash.ToLowerInvariant() -ne 'dfb7bae2f404cfe0b72b4d23944698cb716b7665171812a0a4d0f5926c0fac79'){throw 'Android JSON test fixture checksum mismatch'}
 $mobile='clients/android/app/src/main/java/org/orbireach/mobile'
 $env:ORBIREACH_JAVA_MOBILE_CP+=";$AndroidJsonJar"
 javac @compilerOptions -classpath $env:ORBIREACH_JAVA_MOBILE_CP -d $out "$mobile/MobileProfile.java" "$mobile/DirectorySession.java" "$mobile/DirectoryFailure.java" "$mobile/MobileDiagnostics.java" "$mobile/EnrollmentAttempt.java" "$mobile/PublicProfileFile.java" "$mobile/DirectorySnapshot.java" clients/android/tests/MobileDirectoryProbe.java clients/android/tests/SharedDirectoryContractProbe.java
 if($LASTEXITCODE -ne 0){throw 'Mobile directory tests failed to compile'}
 java "-Djava.library.path=$out" -cp $env:ORBIREACH_JAVA_MOBILE_CP org.orbireach.mobile.MobileDirectoryProbe
 if($LASTEXITCODE -ne 0){throw 'Mobile directory tests failed'}
 java "-Djava.library.path=$out" -cp $env:ORBIREACH_JAVA_MOBILE_CP org.orbireach.mobile.SharedDirectoryContractProbe (Resolve-Path -LiteralPath "tests/contracts/directory-v1.tsv").Path
 if($LASTEXITCODE -ne 0){throw 'Mobile shared contract failed'}
 $env:ORBIREACH_TEST_PROFILE='1'
}
go -C server/signaling-server test -count=1 -v ./internal/application -run '^TestJavaMobileDirectoryInterop$'
if($LASTEXITCODE -ne 0){throw 'Java to Go interoperability failed'}
Write-Output ('Mobile JVM test artifacts: '+$out)
