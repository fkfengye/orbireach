param([Parameter(Mandatory=$true)][string]$Baseline,[Parameter(Mandatory=$true)][string]$Candidate)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$folder=Join-Path (Get-Location) ('.cache\main-layout-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source=(Resolve-Path -LiteralPath 'clients/desktop/tests/MainWindowLayoutProbe.cs').Path
function Measure-Layout([string]$label,[string]$name) {
 $runtime=Join-Path $folder $name
 $dist=Join-Path (Get-Location) ('artifacts\windows\x64\'+$label)
 python clients/desktop/windows-runtime-manifest.py copy $dist $runtime
 if($LASTEXITCODE -ne 0){throw 'Isolated runtime copy failed'}
 $probe=Join-Path $runtime 'MainWindowLayoutProbe.exe'
 & $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$probe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ('/reference:'+(Join-Path $runtime 'RemoteLink.exe')) $source
 if($LASTEXITCODE -ne 0){throw 'Layout probe compilation failed'}
 Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($probe+'.config')
 Push-Location -LiteralPath $runtime
 try {
  $lines=@(& $probe)
  if($LASTEXITCODE -ne 0){throw 'Layout probe failed'}
  $lines | Set-Content -LiteralPath (Join-Path $runtime 'layout-report.txt') -Encoding UTF8
 } finally { Pop-Location }
 return $lines
}
$old=Measure-Layout $Baseline 'baseline'
$new=Measure-Layout $Candidate 'candidate'
# manifest 工具的固定输出不属于布局记录。
$old=@($old | Where-Object {$_ -match '^(DPI|online|myName|myId|count|sessionState|sessionNote|status|target|searchBox|devices|deviceEmpty|steps|secureHint|connect|end|copyId|second|invitation|incomingTitle|navAssistance|navMyDevices|navUserSettings) '})
$new=@($new | Where-Object {$_ -match '^(DPI|online|myName|myId|count|sessionState|sessionNote|status|target|searchBox|devices|deviceEmpty|steps|secureHint|connect|end|copyId|second|invitation|incomingTitle|navAssistance|navMyDevices|navUserSettings) '})
if($old.Count -ne 46 -or $new.Count -ne $old.Count){throw "Unexpected layout sample count: $($old.Count), $($new.Count)"}
for($index=0;$index -lt $old.Count;$index++){if($old[$index] -cne $new[$index]){throw "Geometry changed: $($old[$index]) -> $($new[$index])"}}
Write-Output ("PASS "+$old.Count+" native layout records match baseline exactly")
