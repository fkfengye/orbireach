$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
go build -o (Join-Path $out 'enrollment-lab.exe') ./cmd/enrollment-lab
if($LASTEXITCODE -ne 0){throw 'Status diagnostic helper build failed'}
go build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
if($LASTEXITCODE -ne 0){throw 'Authenticated status helper build failed'}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'StatusDiagnosticProbe.exe'
$files=@('desktop/tests/StatusDiagnosticProbe.cs','desktop/src/LocalStatusDiagnostic.cs','desktop/src/StatusDiagnosticDialog.cs','desktop/src/LocalIdentity.cs','desktop/src/CertificateInspector.cs','desktop/src/VisualKit.cs','desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Status diagnostic probe build failed'}
Copy-Item -LiteralPath 'desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$report=Join-Path $out 'status-diagnostic-probe.txt'
$p=Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList ('"'+$report+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(50000)){throw 'Status diagnostic probe timeout'}
Get-Content -LiteralPath $report
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $report -Pattern '^FAIL')){throw 'Status diagnostic probe failed'}
Write-Output ('Status diagnostic test artifacts: '+$out)
