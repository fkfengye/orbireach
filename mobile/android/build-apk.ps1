param(
 [Parameter(Mandatory=$true)][string]$SdkRoot,
 [Parameter(Mandatory=$true)][string]$JavaHome,
 [Parameter(Mandatory=$true)][ValidatePattern('^dist-v[0-9]\.[0-9]{2}\.[0-9]{2}\.[0-9]{2}-dev(?:-[a-z0-9]+)*$')][string]$OutputName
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
$javac=Join-Path $JavaHome 'bin\javac.exe'
$lambdaStubs=Join-Path $tools 'core-lambda-stubs.jar'
$aapt=Join-Path $tools 'aapt2.exe'
$d8=Join-Path $tools 'd8.bat'
$align=Join-Path $tools 'zipalign.exe'
$signer=Join-Path $tools 'apksigner.bat'
$keytool=Join-Path $JavaHome 'bin\keytool.exe'
foreach($exe in @($androidJar,$lambdaStubs,$javac,$aapt,$d8,$align,$signer,$keytool)){if(!(Test-Path -LiteralPath $exe)){throw "Missing build component: $exe"}}
$releases=Join-Path $repo 'releases\android\universal'
New-Item -ItemType Directory -Force -Path $releases | Out-Null
$final=Join-Path $releases ($OutputName+'.apk')
if((Test-Path -LiteralPath $final) -or (Test-Path -LiteralPath ($final+'.sha256'))){throw 'APK output exists; will not overwrite'}
$stage=Join-Path $repo ('.cache\android-apk-builds\'+[Guid]::NewGuid().ToString('N'))
$classes=Join-Path $stage 'classes';$dex=Join-Path $stage 'dex'
New-Item -ItemType Directory -Force -Path $classes,$dex | Out-Null
$android=Join-Path $repo 'mobile\android'
$javafiles=Get-ChildItem -LiteralPath (Join-Path $android 'app\src\main\java') -Recurse -Filter '*.java' | ForEach-Object FullName
& $javac -encoding UTF-8 -source 8 -target 8 -bootclasspath ($lambdaStubs+';'+$androidJar) -d $classes $javafiles
if($LASTEXITCODE -ne 0){throw 'Native Java app compilation failed'}
$compiled=Get-ChildItem -LiteralPath $classes -Recurse -Filter '*.class' | ForEach-Object FullName
& $d8 --release --min-api 26 --lib $androidJar --output $dex $compiled
if($LASTEXITCODE -ne 0){throw 'DEX compilation failed'}
$manifest=Join-Path $stage 'AndroidManifest.xml'
$source=(Get-Content -LiteralPath (Join-Path $android 'app\src\main\AndroidManifest.xml') -Raw)
$version=$OutputName.Substring(6)
$source=$source.Replace('<manifest xmlns:android="http://schemas.android.com/apk/res/android">', ('<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="org.orbireach.mobile" android:versionCode="1" android:versionName="'+$version+'">'))
[System.IO.File]::WriteAllText($manifest,$source,(New-Object System.Text.UTF8Encoding($false)))
$base=Join-Path $stage 'base.apk'
& $aapt link -I $androidJar --manifest $manifest --min-sdk-version 26 --target-sdk-version 35 -o $base
if($LASTEXITCODE -ne 0){throw 'APK resource link failed'}
$env:ORBIREACH_APK_BASE=$base
$env:ORBIREACH_APK_DEX=$dex
@'
import pathlib,zipfile,os
base=pathlib.Path(os.environ['ORBIREACH_APK_BASE'])
dex=pathlib.Path(os.environ['ORBIREACH_APK_DEX'])
files=sorted(dex.glob('classes*.dex'))
if not files:raise RuntimeError('DEX output missing')
with zipfile.ZipFile(base,'a',compression=zipfile.ZIP_DEFLATED) as z:
 for p in files:z.write(p,p.name)
'@ | python -
if($LASTEXITCODE -ne 0){throw 'DEX packaging failed'}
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
& $aapt dump badging $signed
if($LASTEXITCODE -ne 0){throw 'APK manifest verification failed'}
# Publish only after signed APK verification. No automatic installation.
if(Test-Path -LiteralPath $final){throw 'APK output appeared during build'}
Copy-Item -LiteralPath $signed -Destination $final
$sha=(Get-FileHash -Algorithm SHA256 -LiteralPath $final).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText(($final+'.sha256'),($sha+'  '+(Split-Path -Leaf $final)+"`n"),(New-Object System.Text.UTF8Encoding($false)))
Write-Output ('Verified debug APK: '+$final)
Write-Output ('SHA256: '+$sha)
