$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
. (Join-Path $PSScriptRoot 'windows-build-number.ps1')
$fixture=Join-Path (Get-Location) ('.cache\build-layout-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $fixture | Out-Null
$date=Get-Date -Year 2026 -Month 12 -Day 30 -Hour 12 -Minute 0 -Second 0
function Assert-Equal($actual,$expected,$name){if($actual -cne $expected){throw "$name expected $expected got $actual"};Write-Output "PASS $name"}
Assert-Equal (Get-NextWindowsBuildName -Platform $fixture -Date $date -Feature dev-watchdog) 'dist-v6.12.30.01-dev-watchdog' 'first daily label'
New-Item -ItemType Directory -Path (Join-Path $fixture 'dist-v6.12.30.01-dev-watchdog') | Out-Null
Assert-Equal (Get-NextWindowsBuildName -Platform $fixture -Date $date -Feature dev-enrolllab) 'dist-v6.12.30.02-dev-enrolllab' 'sequence shared across feature suffixes'
Assert-Equal (Get-NextWindowsBuildName -Platform $fixture -Date $date -ExplicitName 'dist-v6.12.30.02-dev-test') 'dist-v6.12.30.02-dev-test' 'valid explicit next label'
$rejected=$false
try{Get-NextWindowsBuildName -Platform $fixture -Date $date -ExplicitName 'dist-v6.12.30.01-dev-other' | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'duplicate daily sequence accepted'};Write-Output 'PASS duplicate daily number denied'
$rejected=$false
try{Get-NextWindowsBuildName -Platform $fixture -Date $date -ExplicitName '../dist-v6.12.30.02-dev' | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'path traversal accepted'};Write-Output 'PASS invalid output path denied'
Assert-Equal (Get-NextWindowsBuildName -Platform $fixture -Date $date.AddDays(1) -Feature dev) 'dist-v6.12.31.01-dev' 'next day resets sequence'
New-Item -ItemType Directory -Path (Join-Path $fixture 'dist-v6.12.30.99-dev-maximum') | Out-Null
$rejected=$false
try{Get-NextWindowsBuildName -Platform $fixture -Date $date -Feature dev | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'sequence exhaustion allowed'};Write-Output 'PASS sequence cap prevents rollover'
Write-Output "Build layout test artifacts: $fixture"
