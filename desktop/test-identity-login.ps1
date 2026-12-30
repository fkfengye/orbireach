param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-login-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
if($OutputName){
 $dist=Join-Path (Get-Location) ('artifacts\windows\x64\'+$OutputName)
 python desktop/windows-runtime-manifest.py copy $dist $out
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
}else{
 $previous=(Get-Content artifacts/windows/x64/latest-dev.txt).Trim()
 $previousDir=Join-Path (Get-Location) ('artifacts\windows\x64\'+$previous)
 python desktop/windows-runtime-manifest.py copy $previousDir $out
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 go build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
 if($LASTEXITCODE -ne 0){throw 'Login helper build failed'}
 go build -o (Join-Path $out 'certificate-inspect.exe') ./cmd/certificate-inspect
 if($LASTEXITCODE -ne 0){throw 'Certificate parser build failed'}
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'IdentityLoginProbe.exe'
$files=@('desktop/tests/IdentityLoginProbe.cs','desktop/src/IdentityLoginDialog.cs','desktop/src/AuthenticatedDirectory.cs','desktop/src/FriendlyDeviceCode.cs','desktop/src/ManagedDeviceProfile.cs','desktop/src/ManagedDevicesWindow.cs','desktop/src/SecureViewController.cs','desktop/src/SessionSafetyLease.cs','desktop/src/MediaWindow.cs','desktop/src/Model.cs','desktop/src/DeviceDirectoryDialog.cs','desktop/src/PairingConsentDialog.cs','desktop/src/LocalIdentityLogin.cs','desktop/src/LocalServiceTrust.cs','desktop/src/LocalIdentity.cs','desktop/src/CertificateInspector.cs','desktop/src/VisualKit.cs','desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Identity login probe build failed'}
Copy-Item -LiteralPath 'desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_WINDOWS_IDENTITY_LOGIN_PROBE=$exe
go test -count=1 -v ./internal/application -run '^TestNativeIdentityLogin$' -timeout 75s
if($LASTEXITCODE -ne 0){throw 'Windows identity login test failed'}
Write-Output ('Identity login test artifacts: '+$out)
