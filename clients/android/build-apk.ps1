param(
 [Parameter(Mandatory=$true)][string]$SdkRoot,
 [Parameter(Mandatory=$true)][string]$JavaHome,
 [Parameter(Mandatory=$true)][ValidatePattern('^dist-v[0-9]\.[0-9]{2}\.[0-9]{2}\.[0-9]{2}-dev(?:-[a-z0-9]+)*$')][string]$OutputName,
 [string]$ConscryptAar,
 [string]$NdkRoot=(Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\android-ndk\android-ndk-r30'),
 [string]$JavacHome
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
Set-Location -LiteralPath $repo
$SdkRoot=(Resolve-Path -LiteralPath $SdkRoot).Path
$JavaHome=(Resolve-Path -LiteralPath $JavaHome).Path
$env:JAVA_HOME=$JavaHome
$env:PATH=(Join-Path $JavaHome 'bin')+';'+$env:PATH
$tools=Join-Path $SdkRoot 'build-tools\35.0.0'
$androidJar=Join-Path $SdkRoot 'platforms\android-35\android.jar'
# 允许用 JDK 8 严格检查源码，同时让 D8 和签名工具使用较新版本。
if(!$JavacHome){$JavacHome=$JavaHome}
$javac=Join-Path (Resolve-Path -LiteralPath $JavacHome).Path 'bin\javac.exe'
$lambdaStubs=Join-Path $tools 'core-lambda-stubs.jar'
$aapt=Join-Path $tools 'aapt2.exe'
$d8=Join-Path $tools 'd8.bat'
$align=Join-Path $tools 'zipalign.exe'
$signer=Join-Path $tools 'apksigner.bat'
$keytool=Join-Path $JavaHome 'bin\keytool.exe'
foreach($exe in @($androidJar,$lambdaStubs,$javac,$aapt,$d8,$align,$signer,$keytool)){if(!(Test-Path -LiteralPath $exe)){throw "Missing build component: $exe"}}
$releases=Join-Path $repo 'releases\android\universal'
New-Item -ItemType Directory -Force -Path $releases | Out-Null
. (Join-Path $repo 'scripts\build\build-number.ps1')
$numberLock=Open-BuildNumberLock -Repo $repo
try{
 $OutputName=Get-NextBuildName -Platform (Join-Path $repo 'artifacts\windows\x64') -AndroidRelease $releases -WindowsRelease (Join-Path $repo 'releases\windows\x64') -Date (Get-Date) -ExplicitName $OutputName
$final=Join-Path $releases ($OutputName+'.apk')
if((Test-Path -LiteralPath $final) -or (Test-Path -LiteralPath ($final+'.sha256'))){throw 'APK output exists; will not overwrite'}
$stage=Join-Path $repo ('.cache\android-apk-builds\'+[Guid]::NewGuid().ToString('N'))
$classes=Join-Path $stage 'classes';$dex=Join-Path $stage 'dex'
New-Item -ItemType Directory -Force -Path $classes,$dex | Out-Null
$android=Join-Path $repo 'clients\android'
$rustJni=Join-Path $stage 'rust-jni'
powershell -NoProfile -File (Join-Path $repo 'scripts/build/rust-android.ps1') -Destination $rustJni -NdkRoot $NdkRoot
if($LASTEXITCODE -ne 0){throw 'Android Rust JNI build failed'}
$env:ORBIREACH_RUST_JNI_DIR=$rustJni
# Pinned official Conscrypt dependency, application-local. Not a system provider.
if(!$ConscryptAar){$ConscryptAar=Join-Path $repo '.cache\android-toolchain\conscrypt-2.10.0\conscrypt-android-2.10.0.aar'}
$ConscryptAar=(Resolve-Path -LiteralPath $ConscryptAar).Path
$expectedConscrypt='ac0f6c1b6ae6625603b8f68bb1dd5b9120115d97f2428e98679bf97c3e520551'
if((Get-FileHash -LiteralPath $ConscryptAar -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedConscrypt){throw 'Conscrypt AAR checksum mismatch'}
$conscryptJar=Join-Path $stage 'conscrypt.jar'
$env:ORBIREACH_CONSCRYPT_AAR=$ConscryptAar
$env:ORBIREACH_CONSCRYPT_JAR=$conscryptJar
@'
import os,pathlib,zipfile
with zipfile.ZipFile(os.environ['ORBIREACH_CONSCRYPT_AAR']) as z:
 pathlib.Path(os.environ['ORBIREACH_CONSCRYPT_JAR']).write_bytes(z.read('classes.jar'))
'@ | python -
if($LASTEXITCODE -ne 0){throw 'Conscrypt class extraction failed'}
$javafiles=Get-ChildItem -LiteralPath (Join-Path $android 'app\src\main\java') -Recurse -Filter '*.java' | ForEach-Object FullName
& $javac -Xlint:all -Werror -encoding UTF-8 -source 8 -target 8 -bootclasspath ($lambdaStubs+';'+$androidJar) -classpath $conscryptJar -d $classes $javafiles
if($LASTEXITCODE -ne 0){throw 'Native Java app compilation failed'}
$compiled=Get-ChildItem -LiteralPath $classes -Recurse -Filter '*.class' | ForEach-Object FullName
& $d8 --release --min-api 26 --lib $androidJar --output $dex $compiled $conscryptJar
if($LASTEXITCODE -ne 0){throw 'DEX compilation failed'}
$manifest=Join-Path $stage 'AndroidManifest.xml'
$source=(Get-Content -LiteralPath (Join-Path $android 'app\src\main\AndroidManifest.xml') -Raw)
$version=$OutputName.Substring(6)
# 两条打包路径共用升级版本号，避免直接构建时与 Gradle 不一致。
$gradle=Get-Content -LiteralPath (Join-Path $android 'app\build.gradle') -Raw -Encoding UTF8
$codes=[regex]::Matches($gradle,'(?m)^\s*versionCode\s+([1-9][0-9]*)\s*$')
if($codes.Count -ne 1){throw 'Expected one numeric versionCode in app/build.gradle'}
$versionCode=[int]$codes[0].Groups[1].Value
$source=$source.Replace('<manifest xmlns:android="http://schemas.android.com/apk/res/android">', ('<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="org.orbireach.mobile" android:versionCode="'+$versionCode+'" android:versionName="'+$version+'">'))
[System.IO.File]::WriteAllText($manifest,$source,(New-Object System.Text.UTF8Encoding($false)))
$base=Join-Path $stage 'base.apk'
# 某些 Windows 版 aapt2 对含中文的绝对路径会误报文件不存在。
$resourceJar=Resolve-Path -LiteralPath $androidJar -Relative
$resourceDir=Resolve-Path -LiteralPath (Join-Path $android 'app/src/main/res') -Relative
$compiledResources=Join-Path $stage 'compiled-resources.zip'
& $aapt compile --dir $resourceDir -o $compiledResources
if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $compiledResources)){throw 'APK resource compilation failed'}
& $aapt link -I $resourceJar --manifest $manifest --min-sdk-version 26 --target-sdk-version 35 -o $base $compiledResources
if($LASTEXITCODE -ne 0){throw 'APK resource link failed'}
$env:ORBIREACH_APK_BASE=$base
$env:ORBIREACH_APK_DEX=$dex
$env:ORBIREACH_ANDROID_SOURCE=$android
@'
import pathlib,zipfile,os
base=pathlib.Path(os.environ['ORBIREACH_APK_BASE'])
dex=pathlib.Path(os.environ['ORBIREACH_APK_DEX'])
files=sorted(dex.glob('classes*.dex'))
if not files:raise RuntimeError('DEX output missing')
with zipfile.ZipFile(base,'a',compression=zipfile.ZIP_DEFLATED) as z:
 for p in files:z.write(p,p.name)
 with zipfile.ZipFile(os.environ['ORBIREACH_CONSCRYPT_AAR']) as aar:
  abis=('arm64-v8a','armeabi-v7a','x86','x86_64')
  for abi in abis:
   name='libconscrypt_jni.so'
   z.writestr('lib/'+abi+'/'+name,aar.read('jni/'+abi+'/'+name))
   native=pathlib.Path(os.environ['ORBIREACH_RUST_JNI_DIR'])/abi/'liborbireach_ffi.so'
   z.write(native,'lib/'+abi+'/liborbireach_ffi.so')
 resources=pathlib.Path(os.environ['ORBIREACH_ANDROID_SOURCE'])/'app/src/main/resources/META-INF'
 for name in ('CONSCRYPT-LICENSE.txt','CONSCRYPT-NOTICE.txt'):
  z.write(resources/name,'META-INF/'+name)
'@ | python -
if($LASTEXITCODE -ne 0){throw 'DEX/native dependency packaging failed'}
$aligned=Join-Path $stage 'aligned.apk'
& $align -f 4 $base $aligned
if($LASTEXITCODE -ne 0){throw 'APK alignment failed'}
# Dedicated development key only. Never use or export a user's production key.
$keyDir=Join-Path $repo '.cache\android-toolchain'
New-Item -ItemType Directory -Force -Path $keyDir | Out-Null
$debugKey=Join-Path $keyDir 'orbireach-debug.keystore'
if(!(Test-Path -LiteralPath $debugKey)){
 & $keytool -genkeypair -keystore $debugKey -storepass android -keypass android -alias androiddebugkey -dname 'CN=Android Debug,O=OrbiReach,C=CN' -keyalg RSA -keysize 2048 -validity 10000 -storetype JKS
 if($LASTEXITCODE -ne 0){throw 'Debug signing key creation failed'}
}
$signed=Join-Path $stage 'signed.apk'
& $signer sign --ks $debugKey --ks-key-alias androiddebugkey --ks-pass pass:android --key-pass pass:android --out $signed $aligned
if($LASTEXITCODE -ne 0){throw 'APK signing failed'}
& $signer verify --verbose $signed
if($LASTEXITCODE -ne 0){throw 'APK signature verification failed'}
$badging=& $aapt dump badging $signed
if($LASTEXITCODE -ne 0){throw 'APK manifest verification failed'}
$badging | Write-Output
if(!($badging | Select-String '^application-icon-[0-9]+:')){throw 'Missing launcher icon in packaged APK'}
$env:ORBIREACH_SIGNED_APK=$signed
@'
import hashlib,os,pathlib,zipfile
abis=('arm64-v8a','armeabi-v7a','x86','x86_64')
root=pathlib.Path(os.environ['ORBIREACH_RUST_JNI_DIR'])
with zipfile.ZipFile(os.environ['ORBIREACH_SIGNED_APK']) as apk:
 names=apk.namelist()
 if not any(n.startswith('res/mipmap-anydpi') and n.endswith('/ic_launcher.xml') for n in names):
  raise RuntimeError('Missing adaptive launcher icon')
 for resource in ('orbireach_icon_background.png','orbireach_icon_foreground.png'):
  if not any(n.startswith('res/drawable-nodpi') and n.endswith('/'+resource) for n in names):
   raise RuntimeError('Missing adaptive icon layer: '+resource)
 expected={'lib/'+abi+'/'+lib for abi in abis for lib in ('liborbireach_ffi.so','libconscrypt_jni.so')}
 actual=[n for n in names if n.startswith('lib/') and n.endswith('.so')]
 if set(actual)!=expected or len(actual)!=len(expected) or apk.testzip() is not None: raise RuntimeError('APK native ABI set mismatch')
 for abi in abis:
  native=root/abi/'liborbireach_ffi.so'
  if hashlib.sha256(native.read_bytes()).digest()!=hashlib.sha256(apk.read('lib/'+abi+'/liborbireach_ffi.so')).digest():raise RuntimeError('JNI APK hash mismatch: '+abi)
print('Verified four Rust JNI + four Conscrypt native archives')
'@ | python -
if($LASTEXITCODE -ne 0){throw 'APK JNI archive verification failed'}
# Publish only after signed APK verification. No automatic installation.
if(Test-Path -LiteralPath $final){throw 'APK output appeared during build'}
Copy-Item -LiteralPath $signed -Destination $final
$sha=(Get-FileHash -Algorithm SHA256 -LiteralPath $final).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText(($final+'.sha256'),($sha+'  '+(Split-Path -Leaf $final)+"`n"),(New-Object System.Text.UTF8Encoding($false)))
Write-Output ('Verified debug APK: '+$final)
Write-Output ('SHA256: '+$sha)

}finally{$numberLock.Dispose()}
