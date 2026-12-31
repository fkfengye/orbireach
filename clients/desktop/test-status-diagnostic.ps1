param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
if($OutputName){
 $runtime=Join-Path $out 'verified-runtime'
 python clients/desktop/windows-runtime-manifest.py copy (Join-Path (Get-Location) ('artifacts/windows/x64/'+$OutputName)) $runtime
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 foreach($name in @('enrollment-lab.exe','service-trust.exe')){
  $source=Join-Path $runtime $name
  $destination=Join-Path $out $name
  Copy-Item -LiteralPath $source -Destination $destination
  if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash){throw 'Helper digest mismatch'}
 }
}else{
go -C server/signaling-server build -o (Join-Path $out 'enrollment-lab.exe') ./cmd/enrollment-lab
if($LASTEXITCODE -ne 0){throw 'Status diagnostic helper build failed'}
go -C server/signaling-server build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
if($LASTEXITCODE -ne 0){throw 'Authenticated status helper build failed'}
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'StatusDiagnosticProbe.exe'
$files=@('clients/desktop/tests/StatusDiagnosticProbe.cs','clients/desktop/src/LocalStatusDiagnostic.cs','clients/desktop/src/StatusDiagnosticDialog.cs','clients/desktop/src/StatusDiagnosticView.cs','clients/desktop/src/LocalIdentity.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/LocalLabProcess.cs','clients/desktop/src/DiagnosticHelperProcess.cs','clients/desktop/src/DiagnosticOperation.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Status diagnostic probe build failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$report=Join-Path $out 'status-diagnostic-probe.txt'
$p=Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList ('"'+$report+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(50000)){throw 'Status diagnostic probe timeout'}
Get-Content -LiteralPath $report
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $report -Pattern '^FAIL')){throw 'Status diagnostic probe failed'}
Write-Output ('Status diagnostic test artifacts: '+$out)
