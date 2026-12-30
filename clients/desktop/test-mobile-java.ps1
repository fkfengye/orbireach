param([string]$ConscryptJar,[string]$AndroidJsonJar)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\mobile-java-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
$files=Get-ChildItem -LiteralPath 'clients/android/app/src/main/java/org/orbireach/mobile/core' -Filter '*.java' | ForEach-Object FullName
# 探针与当前 JVM 同版本，Android 的 Java 8 API 兼容性由构建脚本使用 android.jar 单独检查。
$compilerOptions=@('-Xlint:all','-Werror','-encoding','UTF-8')
javac @compilerOptions -d $out $files clients/android/tests/MobileTransportProbe.java
if($LASTEXITCODE -ne 0){throw 'Portable mobile Java compile failed'}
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
 javac @compilerOptions -classpath $env:ORBIREACH_JAVA_MOBILE_CP -d $out "$mobile/MobileProfile.java" "$mobile/DirectorySession.java" "$mobile/DirectorySnapshot.java" clients/android/tests/MobileDirectoryProbe.java
 if($LASTEXITCODE -ne 0){throw 'Mobile directory tests failed to compile'}
 java -cp $env:ORBIREACH_JAVA_MOBILE_CP org.orbireach.mobile.MobileDirectoryProbe
 if($LASTEXITCODE -ne 0){throw 'Mobile directory tests failed'}
 $env:ORBIREACH_TEST_PROFILE='1'
}
go -C server/signaling-server test -count=1 -v ./internal/application -run '^TestJavaMobileDirectoryInterop$'
if($LASTEXITCODE -ne 0){throw 'Java to Go interoperability failed'}
Write-Output ('Mobile JVM test artifacts: '+$out)
