param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\authenticated-view-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
$label=if($OutputName){$OutputName}else{(Get-Content artifacts/windows/x64/latest-dev.txt).Trim()}
python desktop/windows-runtime-manifest.py copy (Join-Path (Get-Location) ('artifacts\windows\x64\'+$label)) $out
if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
if(!$OutputName){
 go build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
 if($LASTEXITCODE -ne 0){throw 'Login helper build failed'}
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'AuthenticatedViewProbe.exe'
$files=@('desktop/tests/AuthenticatedViewProbe.cs','desktop/src/SecureViewController.cs','desktop/src/LocalIdentityLogin.cs','desktop/src/AuthenticatedDirectory.cs','desktop/src/FriendlyDeviceCode.cs','desktop/src/LocalServiceTrust.cs','desktop/src/LocalIdentity.cs','desktop/src/CertificateInspector.cs','desktop/src/VisualKit.cs','desktop/src/FrameworkInfo.cs','desktop/src/SessionSafetyLease.cs','desktop/src/MediaWindow.cs','desktop/src/Model.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Authenticated view probe compile failed'}
Copy-Item -LiteralPath 'desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_AUTHENTICATED_VIEW_PROBE=$exe
go test -count=1 -v ./internal/application -run '^TestNativeAuthenticatedViewing$' -timeout 115s
if($LASTEXITCODE -ne 0){throw 'Authenticated viewing test failed'}
Write-Output ('Authenticated viewing test artifacts: '+$out)
