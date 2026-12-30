param([ValidatePattern('^dist-v0\.4\.0-dev(?:-[a-z0-9]+)?$')][string]$OutputName='dist-v0.4.0-dev-watchdog2',[switch]$SkipMedia)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$out=Join-Path (Get-Location) ('.cache\watchdog-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files=@('desktop/tests/SessionSafetyProbe.cs','desktop/src/SessionSafetyLease.cs','desktop/src/Model.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
$probe=Join-Path $out 'SessionSafetyProbe.exe'
& $csc /nologo /target:exe /platform:x64 ('/out:'+$probe) $files
if($LASTEXITCODE -ne 0){throw 'watchdog probe compile failed'}
$report=Join-Path $out 'watchdog-results.txt'
$p=Start-Process -FilePath $probe -WorkingDirectory $out -ArgumentList ('"'+$report+'"') -PassThru -WindowStyle Hidden
if(!$p.WaitForExit(10000)){throw 'watchdog probe timeout'}
Get-Content -LiteralPath $report
if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $report -Pattern '^FAIL')){throw 'watchdog probe failed'}
if(!$SkipMedia){
 $dist=(Resolve-Path -LiteralPath (Join-Path 'desktop' $OutputName)).Path
 $nativeReport=Join-Path $out 'native-watchdog-results.txt'
 $p=Start-Process -FilePath (Join-Path $dist 'RemoteLink.exe') -WorkingDirectory $dist -ArgumentList ('--self-test "'+$nativeReport+'"') -PassThru -WindowStyle Hidden
 if(!$p.WaitForExit(100000)){throw 'native self test timeout'}
 Get-Content -LiteralPath $nativeReport
 if($p.ExitCode -ne 0 -or (Select-String -LiteralPath $nativeReport -Pattern '^FAIL')){throw 'native self test failed'}
}
Write-Output ('Session safety test artifacts: '+$out)
