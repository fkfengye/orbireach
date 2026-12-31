param([Parameter(Mandatory=$true)][string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$out=Join-Path (Get-Location) ('.cache\media-startup-tests\'+[Guid]::NewGuid().ToString('N'))
python clients/desktop/windows-runtime-manifest.py copy (Join-Path (Get-Location) ('artifacts\windows\x64\'+$OutputName)) $out
if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'MediaStartupProbe.exe'
$files=@('clients/desktop/tests/MediaStartupProbe.cs','clients/desktop/src/MediaWindow.cs','clients/desktop/src/MediaBrowserAdapter.cs','clients/desktop/src/MediaPageProtocol.cs','clients/desktop/src/SessionSafetyLease.cs','clients/desktop/src/RustSessionBudget.cs','clients/desktop/src/RustSessionObservation.cs','clients/desktop/src/Model.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.Core.dll')) ('/reference:'+(Join-Path $out 'Microsoft.Web.WebView2.WinForms.dll')) $files
if($LASTEXITCODE -ne 0){throw 'Media startup probe compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$report=Join-Path $out 'media-startup-results.txt'
$p=Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList ('"'+$report+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(20000)){throw 'Media startup probe timeout'}
Get-Content -LiteralPath $report
Write-Output ('Media startup artifacts: '+$out)
if($p.ExitCode -ne 0){exit $p.ExitCode}
