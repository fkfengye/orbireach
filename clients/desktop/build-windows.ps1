param(
 [ValidatePattern('^dist-v[0-9]\.(0[1-9]|1[0-2])\.(0[1-9]|[12][0-9]|3[01])\.(0[1-9]|[1-9][0-9])-dev(?:-[a-z0-9]+)*$')][string]$OutputName,
 [ValidatePattern('^dev(?:-[a-z0-9]+)*$')][string]$Feature='dev',
 [switch]$MarkLatestDev
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
Set-Location -LiteralPath $repo
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path $repo '.cache\go-build'
$env:GOTMPDIR=Join-Path $repo '.cache\tmp'
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
$platform=Join-Path $repo 'artifacts\windows\x64'
New-Item -ItemType Directory -Force -Path $platform | Out-Null
$platform=(Resolve-Path -LiteralPath $platform).Path
$expectedPlatform=Join-Path $repo 'artifacts\windows\x64'
if($platform -ne $expectedPlatform){throw 'Unexpected resolved build root'}
# Serialize daily number allocation through final publication. An exclusive
# file handle is automatically released if a build process exits.
. (Join-Path (Get-Location) 'scripts\build\build-number.ps1')
$numberLock=Open-BuildNumberLock -Repo $repo
try{
 $today=Get-Date
 $androidRelease=Join-Path $repo 'releases\android\universal'
 $windowsRelease=Join-Path $repo 'releases\windows\x64'
 $OutputName=Get-NextBuildName -Platform $platform -AndroidRelease $androidRelease -WindowsRelease $windowsRelease -Date $today -Feature $Feature -ExplicitName $OutputName
 $env:ORBIREACH_BUILD_FULL_DATE=$today.ToString('yyyy-MM-dd')
 $Version=$OutputName
 $target=Join-Path $platform $OutputName
 if(Test-Path -LiteralPath $target){throw "Build $OutputName already exists; existing outputs are not overwritten."}
# Stage only expected runtime files in a fresh directory. Never copy a live
# distribution or its runtime profiles, credentials, logs, or old receipts.
$stage=Join-Path $platform ('.stage-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$stage=(Resolve-Path -LiteralPath $stage).Path
if((Split-Path -Parent $stage) -ne $platform){throw 'Unexpected staging path'}
 . (Join-Path $repo 'scripts/build/rust-windows.ps1')
Build-WindowsRustCore -Repo $repo -Destination $stage
go -C server/signaling-server build -o (Join-Path $stage 'remote-hub.exe') ./cmd/remote-hub
if($LASTEXITCODE -ne 0){throw 'Go hub build failed'}
go -C server/signaling-server build -o (Join-Path $stage 'certificate-inspect.exe') ./cmd/certificate-inspect
if($LASTEXITCODE -ne 0){throw 'Certificate inspector build failed'}
go -C server/signaling-server build -o (Join-Path $stage 'enrollment-lab.exe') ./cmd/enrollment-lab
if($LASTEXITCODE -ne 0){throw 'Enrollment lab build failed'}
go -C server/signaling-server build -o (Join-Path $stage 'service-trust.exe') ./cmd/service-trust
if($LASTEXITCODE -ne 0){throw 'Service trust helper build failed'}
$env:ORBIREACH_BUILD_STAGE=$stage
$env:ORBIREACH_BUILD_VERSION=$Version
@'
import os,pathlib,zipfile,shutil
p=pathlib.Path("clients/desktop");out=pathlib.Path(os.environ["ORBIREACH_BUILD_STAGE"])
with zipfile.ZipFile(p/"vendor/Microsoft.Web.WebView2.1.0.4402.50.nupkg") as z:
 for n in ["lib/net462/Microsoft.Web.WebView2.Core.dll","lib/net462/Microsoft.Web.WebView2.WinForms.dll","runtimes/win-x64/native/WebView2Loader.dll"]:
  (out/pathlib.Path(n).name).write_bytes(z.read(n))
 for n in ["LICENSE.txt","NOTICE.txt"]:
  (out/("WebView2-"+n)).write_bytes(z.read(n))
(out/"media").mkdir()
for n in ["index.html","media.css","media.js"]:shutil.copy2(p/"media"/n,out/"media"/n)
'@ | python -
if($LASTEXITCODE -ne 0){throw 'SDK extraction failed'}
Copy-Item -LiteralPath 'clients\desktop\assets\RemoteLink.exe.config' -Destination (Join-Path $stage 'RemoteLink.exe.config')
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=Get-ChildItem -LiteralPath 'clients\desktop\src' -Filter '*.cs' | ForEach-Object FullName
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 /optimize+ ('/out:'+(Join-Path $stage 'RemoteLink.exe')) /win32icon:clients/desktop/assets/RemoteLink.ico /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $stage 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $stage 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
python (Join-Path $PSScriptRoot 'windows-runtime-manifest.py') create $stage $OutputName $env:ORBIREACH_BUILD_FULL_DATE
if($LASTEXITCODE -ne 0){throw 'Build manifest verification failed'}
# Both paths are direct children of the resolved intended platform folder;
# never replace an existing directory (including running client versions).
if((Split-Path -Parent $stage) -ne $platform -or (Split-Path -Parent $target) -ne $platform -or (Test-Path -LiteralPath $target)){throw 'Invalid final build destination'}
Move-Item -LiteralPath $stage -Destination $target
if(!(Test-Path -LiteralPath (Join-Path $target 'RemoteLink.exe')) -or !(Test-Path -LiteralPath (Join-Path $target 'build-manifest.json'))){throw 'Final output incomplete'}
if($MarkLatestDev){
 if($OutputName -notmatch '^dist-v[0-9]\.[0-9]{2}\.[0-9]{2}\.[0-9]{2}-dev(?:-[a-z0-9]+)*$'){throw 'Only a date-versioned development build may become latest dev'}
 $pointer=Join-Path $platform 'latest-dev.txt'
 $pointerTmp=Join-Path $platform ('.latest-'+[Guid]::NewGuid().ToString('N'))
 Set-Content -LiteralPath $pointerTmp -Value $Version -Encoding ascii
 Move-Item -LiteralPath $pointerTmp -Destination $pointer -Force
}
Write-Output ("Built "+$target+"\RemoteLink.exe")
}finally{$numberLock.Dispose()}
