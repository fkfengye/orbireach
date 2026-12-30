param([ValidatePattern('^dist-v0\.4\.0-dev(?:-[a-z0-9]+)?$')][string]$OutputName='dist-v0.4.0-dev')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
$dist=Join-Path (Join-Path (Get-Location) 'desktop') $OutputName
New-Item -ItemType Directory -Force -Path $dist | Out-Null
go build -o (Join-Path $dist 'remote-hub.exe') ./cmd/remote-hub
if($LASTEXITCODE -ne 0){throw 'Go build failed'}
go build -o (Join-Path $dist 'certificate-inspect.exe') ./cmd/certificate-inspect
if($LASTEXITCODE -ne 0){throw 'Certificate inspector build failed'}
go build -o (Join-Path $dist 'enrollment-lab.exe') ./cmd/enrollment-lab
if($LASTEXITCODE -ne 0){throw 'Enrollment lab build failed'}
$env:ORBIREACH_DEV_OUTPUT_NAME=$OutputName
@'
import os,pathlib,zipfile,shutil
p=pathlib.Path("desktop");out=p/os.environ["ORBIREACH_DEV_OUTPUT_NAME"];out.mkdir(exist_ok=True)
with zipfile.ZipFile(p/"vendor/Microsoft.Web.WebView2.1.0.4402.50.nupkg") as z:
 for n in ["lib/net462/Microsoft.Web.WebView2.Core.dll","lib/net462/Microsoft.Web.WebView2.WinForms.dll","runtimes/win-x64/native/WebView2Loader.dll"]:
  (out/pathlib.Path(n).name).write_bytes(z.read(n))
 for n in ["LICENSE.txt","NOTICE.txt"]:
  (out/("WebView2-"+n)).write_bytes(z.read(n))
(out/"media").mkdir(exist_ok=True)
for n in ["index.html","media.css","media.js"]:shutil.copy2(p/"media"/n,out/"media"/n)
'@ | python -
if($LASTEXITCODE -ne 0){throw 'SDK extraction failed'}
Copy-Item -LiteralPath 'desktop\assets\RemoteLink.exe.config' -Destination (Join-Path $dist 'RemoteLink.exe.config')
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=Get-ChildItem -LiteralPath 'desktop\src' -Filter '*.cs' | ForEach-Object FullName
& $csc /nologo /target:winexe /platform:x64 /optimize+ ('/out:'+(Join-Path $dist 'RemoteLink.exe')) /win32icon:desktop/assets/RemoteLink.ico /win32manifest:desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $dist 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $dist 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
Write-Output ("Built desktop/"+$OutputName+"/RemoteLink.exe")
