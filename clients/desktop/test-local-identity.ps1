param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$identity=(Resolve-Path -LiteralPath 'clients/desktop/src/LocalIdentity.cs').Path
$probe=(Resolve-Path -LiteralPath 'clients/desktop/tests/IdentityProbe.cs').Path
$probeExe=Join-Path $out 'IdentityProbe.exe'
& $csc /nologo /target:exe /platform:x64 ('/out:'+$probeExe) /reference:System.Windows.Forms.dll $probe $identity
if($LASTEXITCODE -ne 0){throw 'identity probe compile failed'}
$report=Join-Path $out 'identity-probe-results.txt'
$der=Join-Path $out 'test-public-p256.der'
$p=Start-Process -FilePath $probeExe -WorkingDirectory $out -ArgumentList ('"'+$report+'" "'+$der+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(30000)){throw 'identity probe timeout'}
Get-Content -LiteralPath $report
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $report -Pattern '^FAIL')){throw 'identity probe failed'}

$env:ORBIREACH_TEST_PUBLIC_DER=$der
$env:ORBIREACH_TEST_CSR=Join-Path $out "test-enrollment.csr"
$env:ORBIREACH_TEST_FINGERPRINT=((Get-Content -LiteralPath $report | Where-Object {$_ -match '^FINGERPRINT '}) -replace '^FINGERPRINT ','')
go -C server/signaling-server test -count=1 -v ./internal/domain ./internal/adapters/persistence -run 'TestP256PublicFingerprint|TestWindowsCNGFingerprintInterop|TestWindowsCNGCatalogV2Interop|TestEnrollmentRequestStrictPublicValidation|TestWindowsCNGEnrollmentRequestInterop'
if($LASTEXITCODE -ne 0){throw 'fingerprint interop failed'}

$uiExe=Join-Path $out 'IdentityDialogProbe.exe'
$files=@('clients/desktop/tests/IdentityDialogProbe.cs','clients/desktop/src/LocalIdentity.cs','clients/desktop/src/IdentityDialog.cs','clients/desktop/src/PairingConsentDialog.cs','clients/desktop/src/PairingConsentView.cs','clients/desktop/src/PairingVerificationCode.cs','clients/desktop/src/ApprovalDeadline.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$uiExe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll $files
if($LASTEXITCODE -ne 0){throw 'identity dialog compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($uiExe+'.config')
$uiReport=Join-Path $out 'identity-dialog-probe.txt'
$png=Join-Path $out 'identity-dialog-probe.png'
$p=Start-Process -FilePath $uiExe -WorkingDirectory $out -ArgumentList ('"'+$uiReport+'" "'+$der+'" "'+$png+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(30000)){throw 'UI probe timeout'}
Get-Content -LiteralPath $uiReport
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $uiReport -Pattern '^FAIL')){throw 'UI probe failed'}

$env:ORBIREACH_TEST_CERT_DIR=$out
go -C server/signaling-server test -count=1 -v ./cmd/certificate-inspect -run '^TestWindowsInspectionPublicFixtures$'
if($LASTEXITCODE -ne 0){throw 'public DER fixtures failed'}
if($OutputName){
 $runtime=Join-Path $out 'verified-runtime'
 python clients/desktop/windows-runtime-manifest.py copy (Join-Path (Get-Location) ('artifacts/windows/x64/'+$OutputName)) $runtime
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 foreach($name in @('certificate-inspect.exe','enrollment-lab.exe')){
  $source=Join-Path $runtime $name
  $dest=Join-Path $out $name
  Copy-Item -LiteralPath $source -Destination $dest
  if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $dest).Hash){throw 'Helper digest mismatch'}
 }
}else{
 go -C server/signaling-server build -o (Join-Path $out 'certificate-inspect.exe') ./cmd/certificate-inspect
 if($LASTEXITCODE -ne 0){throw 'public DER parser build failed'}
 go -C server/signaling-server build -o (Join-Path $out 'enrollment-lab.exe') ./cmd/enrollment-lab
 if($LASTEXITCODE -ne 0){throw 'local enrollment lab build failed'}
}
$faultHelper=Join-Path $out 'LabFaultFixture.exe'
& $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$faultHelper) /reference:System.Web.Extensions.dll (Resolve-Path -LiteralPath "clients/desktop/tests/LabFaultFixture.cs").Path
if($LASTEXITCODE -ne 0){throw 'lab fault fixture failed'}
$certUi=Join-Path $out 'CertificateCenterProbe.exe'
$files=@('clients/desktop/tests/CertificateCenterProbe.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/LocalEnrollmentLabSession.cs','clients/desktop/src/LocalLabProcess.cs','clients/desktop/src/CertificateCenterDialog.cs','clients/desktop/src/CertificateCenterView.cs','clients/desktop/src/CertificateCenterState.cs','clients/desktop/src/CertificateLabWorkflow.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/EnrollmentApprovalDialog.cs','clients/desktop/src/EnrollmentApprovalView.cs','clients/desktop/src/ApprovalDeadline.cs','clients/desktop/src/LocalIdentity.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$certUi) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'certificate UI probe compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($certUi+'.config')
$certReport=Join-Path $out 'certificate-center-probe.txt'
$p=Start-Process -FilePath $certUi -WorkingDirectory $out -ArgumentList ('"'+$certReport+'" "'+$der+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(90000)){throw 'certificate center probe timeout'}
Get-Content -LiteralPath $certReport
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $certReport -Pattern '^FAIL')){throw 'certificate center probe failed'}
Write-Output ('Local identity test artifacts: '+$out)
