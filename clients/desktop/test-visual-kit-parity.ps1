param([Parameter(Mandatory=$true)][string]$Baseline,[Parameter(Mandatory=$true)][string]$Candidate)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$folder=Join-Path (Get-Location) ('.cache\visual-kit-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source=(Resolve-Path -LiteralPath 'clients/desktop/tests/VisualKitParityProbe.cs').Path
function Measure-Pixels([string]$label,[string]$name) {
 $runtime=Join-Path $folder $name
 $dist=Join-Path (Get-Location) ('artifacts\windows\x64\'+$label)
 python clients/desktop/windows-runtime-manifest.py copy $dist $runtime
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 $probe=Join-Path $runtime 'VisualKitParityProbe.exe'
 & $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$probe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ('/reference:'+(Join-Path $runtime 'RemoteLink.exe')) $source
 if($LASTEXITCODE -ne 0){throw 'Pixel probe compilation failed'}
 Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($probe+'.config')
 Push-Location -LiteralPath $runtime
 try {
  $lines=@(& $probe)
  if($LASTEXITCODE -ne 0){throw 'Pixel probe failed'}
  $lines | Set-Content -LiteralPath (Join-Path $runtime 'pixels.txt') -Encoding UTF8
 } finally { Pop-Location }
 return $lines
}
$old=@(Measure-Pixels $Baseline 'baseline' | Where-Object {$_ -match '^PIXEL '})
$new=@(Measure-Pixels $Candidate 'candidate' | Where-Object {$_ -match '^PIXEL '})
if($old.Count -ne 22 -or $new.Count -ne $old.Count){throw "Unexpected pixel record count: $($old.Count), $($new.Count)"}
for($index=0;$index -lt $old.Count;$index++){if($old[$index] -cne $new[$index]){throw "Pixel difference: $($old[$index]) -> $($new[$index])"}}
Write-Output ("PASS "+$old.Count+" native control pixel hashes identical")
