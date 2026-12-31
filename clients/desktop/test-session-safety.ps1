param([string]$OutputName,[switch]$SkipMedia,[switch]$RequireNew)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$out=Join-Path (Get-Location) ('.cache\watchdog-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out | Out-Null
. (Join-Path (Get-Location) 'scripts/build/rust-windows.ps1')
Build-WindowsRustCore -Repo (Get-Location).Path -Destination $out -Profile debug
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=@('clients/desktop/tests/SessionSafetyProbe.cs','clients/desktop/src/SessionSafetyLease.cs','clients/desktop/src/RustSessionBudget.cs','clients/desktop/src/RustSessionObservation.cs','clients/desktop/src/Model.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
$probe=Join-Path $out 'SessionSafetyProbe.exe'
& $csc /nologo /target:exe /platform:x64 ('/out:'+$probe) $files
if($LASTEXITCODE -ne 0){throw 'watchdog probe compile failed'}
$report=Join-Path $out 'watchdog-results.txt'
$p=Start-Process -FilePath $probe -WorkingDirectory $out -ArgumentList ('"'+$report+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(10000)){throw 'watchdog probe timeout'}
Get-Content -LiteralPath $report
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $report -Pattern '^FAIL')){throw 'watchdog probe failed'}
if(!$SkipMedia){
 if([string]::IsNullOrWhiteSpace($OutputName)){$dist=& (Join-Path $PSScriptRoot 'resolve-windows-build.ps1')}else{$dist=& (Join-Path $PSScriptRoot 'resolve-windows-build.ps1') -OutputName $OutputName -AllowLegacy:(!$RequireNew)}
 Write-Output ('Testing runtime: '+$dist)
 $runtime=Join-Path $out 'runtime'
 if($RequireNew){python (Join-Path $PSScriptRoot 'windows-runtime-manifest.py') copy $dist $runtime}
 else{python (Join-Path $PSScriptRoot 'windows-runtime-manifest.py') copy $dist $runtime --allow-legacy}
 if($LASTEXITCODE -ne 0){throw 'Isolated runtime copy failed'}
 $dist=$runtime

 $nativeReport=Join-Path $out 'native-watchdog-results.txt'
 $p=Start-Process -FilePath (Join-Path $dist 'RemoteLink.exe') -WorkingDirectory $dist -ArgumentList ('--self-test "'+$nativeReport+'"') -PassThru -WindowStyle Hidden
 if(!$p.WaitForExit(100000)){throw 'native self test timeout'}
 Get-Content -LiteralPath $nativeReport
 if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $nativeReport -Pattern '^FAIL')){throw 'native self test failed'}
}
Write-Output ('Session safety test artifacts: '+$out)
