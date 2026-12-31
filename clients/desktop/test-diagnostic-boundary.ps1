$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$out=Join-Path (Get-Location) ('.cache\diagnostic-boundary-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out -Force | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'DiagnosticBoundaryProbe.exe'
$fault=Join-Path $out 'DiagnosticHelperFaultFixture.exe'
& $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$fault) (Resolve-Path -LiteralPath 'clients/desktop/tests/DiagnosticHelperFaultFixture.cs').Path
if($LASTEXITCODE -ne 0){throw 'Diagnostic fault fixture compile failed'}
$files=@('clients/desktop/tests/DiagnosticBoundaryProbe.cs','clients/desktop/src/LocalServiceTrust.cs','clients/desktop/src/ServiceTrustContract.cs','clients/desktop/src/ServiceTrustDialog.cs','clients/desktop/src/ServiceTrustView.cs','clients/desktop/src/LocalStatusDiagnostic.cs','clients/desktop/src/StatusDiagnosticDialog.cs','clients/desktop/src/StatusDiagnosticView.cs','clients/desktop/src/LocalIdentity.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/LocalLabProcess.cs','clients/desktop/src/DiagnosticHelperProcess.cs','clients/desktop/src/DiagnosticOperation.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Diagnostic boundary probe compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$p=Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList ('"'+$out+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(30000)){throw 'Diagnostic boundary probe timeout'}
Get-Content -LiteralPath (Join-Path $out 'diagnostic-results.txt')
Write-Output ('Diagnostic boundary artifacts: '+$out)
if($p.ExitCode -ne 0){exit $p.ExitCode}
