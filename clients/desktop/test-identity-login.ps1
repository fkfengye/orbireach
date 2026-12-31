param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-login-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
if($OutputName){
 $dist=Join-Path (Get-Location) ('artifacts\windows\x64\'+$OutputName)
 python clients/desktop/windows-runtime-manifest.py copy $dist $out
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
}else{
 $previous=(Get-Content artifacts/windows/x64/latest-dev.txt).Trim()
 $previousDir=Join-Path (Get-Location) ('artifacts\windows\x64\'+$previous)
 python clients/desktop/windows-runtime-manifest.py copy $previousDir $out
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 go -C server/signaling-server build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
 if($LASTEXITCODE -ne 0){throw 'Login helper build failed'}
 go -C server/signaling-server build -o (Join-Path $out 'certificate-inspect.exe') ./cmd/certificate-inspect
 if($LASTEXITCODE -ne 0){throw 'Certificate parser build failed'}
}
if(!$OutputName){
 . (Join-Path (Get-Location) 'scripts/build/rust-windows.ps1')
 $sourceCore=Join-Path $out 'source-core'
 New-Item -ItemType Directory -Path $sourceCore | Out-Null
 Build-WindowsRustCore -Repo (Get-Location).Path -Destination $sourceCore -Profile debug
 Copy-Item -LiteralPath (Join-Path $sourceCore 'orbireach_ffi.dll') -Destination (Join-Path $out 'orbireach_ffi.dll') -Force
}
if(!(Test-Path -LiteralPath (Join-Path $out 'orbireach_ffi.dll'))){throw 'Use a current Rust-integrated build for this probe'}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'IdentityLoginProbe.exe'
$files=@('clients/desktop/tests/IdentityLoginProbe.cs','clients/desktop/src/IdentityLoginDialog.cs','clients/desktop/src/IdentityLoginInputs.cs','clients/desktop/src/IdentityLoginView.cs','clients/desktop/src/AuthenticatedDirectory.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/LocalLabProcess.cs','clients/desktop/src/DiagnosticHelperProcess.cs','clients/desktop/src/FriendlyDeviceCode.cs','clients/desktop/src/ManagedDeviceProfile.cs','clients/desktop/src/ManagedDevicesWindow.cs','clients/desktop/src/SecureViewController.cs','clients/desktop/src/SessionSafetyLease.cs','clients/desktop/src/RustSessionBudget.cs','clients/desktop/src/RustSessionObservation.cs','clients/desktop/src/MediaWindow.cs','clients/desktop/src/MediaBrowserAdapter.cs','clients/desktop/src/MediaPageProtocol.cs','clients/desktop/src/Model.cs','clients/desktop/src/DeviceDirectoryDialog.cs','clients/desktop/src/PairingConsentDialog.cs','clients/desktop/src/PairingConsentView.cs','clients/desktop/src/PairingVerificationCode.cs','clients/desktop/src/ApprovalDeadline.cs','clients/desktop/src/LocalIdentityLogin.cs','clients/desktop/src/LocalServiceTrust.cs','clients/desktop/src/ServiceTrustContract.cs','clients/desktop/src/LocalIdentity.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Identity login probe build failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_WINDOWS_IDENTITY_LOGIN_PROBE=$exe
go -C server/signaling-server test -count=1 -v ./internal/application -run '^TestNativeIdentityLogin$' -timeout 75s
if($LASTEXITCODE -ne 0){throw 'Windows identity login test failed'}
Write-Output ('Identity login test artifacts: '+$out)
