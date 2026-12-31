$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$out=Join-Path (Get-Location) ('.cache\approval-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out -Force | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'ApprovalDialogProbe.exe'
$files=@('clients/desktop/tests/ApprovalDialogProbe.cs','clients/desktop/src/PairingConsentDialog.cs','clients/desktop/src/PairingConsentView.cs','clients/desktop/src/PairingVerificationCode.cs','clients/desktop/src/ApprovalDeadline.cs','clients/desktop/src/EnrollmentApprovalDialog.cs','clients/desktop/src/EnrollmentApprovalView.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs') | ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'approval probe compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$p=Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList ('"'+$out+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(20000)){throw 'approval probe timeout'}
Get-Content -LiteralPath (Join-Path $out 'approval-results.txt')
Write-Output ('Approval test artifacts: '+$out)
if($p.ExitCode -ne 0){exit $p.ExitCode}
