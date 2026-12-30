$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
. (Join-Path (Get-Location) 'scripts\build\build-number.ps1')
$fixture=Join-Path (Get-Location) ('.cache\build-layout-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $fixture | Out-Null
$date=Get-Date -Year 2026 -Month 12 -Day 30 -Hour 12 -Minute 0 -Second 0
function Assert-Equal($actual,$expected,$name){if($actual -cne $expected){throw "$name expected $expected got $actual"};Write-Output "PASS $name"}
Assert-Equal (Get-NextBuildName -Platform $fixture -Date $date -Feature dev-watchdog) 'dist-v6.12.30.01-dev-watchdog' 'first daily label'
New-Item -ItemType Directory -Path (Join-Path $fixture 'dist-v6.12.30.01-dev-watchdog') | Out-Null
Assert-Equal (Get-NextBuildName -Platform $fixture -Date $date -Feature dev-enrolllab) 'dist-v6.12.30.02-dev-enrolllab' 'sequence shared across feature suffixes'
Assert-Equal (Get-NextBuildName -Platform $fixture -Date $date -ExplicitName 'dist-v6.12.30.02-dev-test') 'dist-v6.12.30.02-dev-test' 'valid explicit next label'
$rejected=$false
try{Get-NextBuildName -Platform $fixture -Date $date -ExplicitName 'dist-v6.12.30.01-dev-other' | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'duplicate daily sequence accepted'};Write-Output 'PASS duplicate daily number denied'
$rejected=$false
try{Get-NextBuildName -Platform $fixture -Date $date -ExplicitName '../dist-v6.12.30.02-dev' | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'path traversal accepted'};Write-Output 'PASS invalid output path denied'
Assert-Equal (Get-NextBuildName -Platform $fixture -Date $date.AddDays(1) -Feature dev) 'dist-v6.12.31.01-dev' 'next day resets sequence'
$android=Join-Path $fixture 'android-release'
$windows=Join-Path $fixture 'windows-release'
New-Item -ItemType Directory -Path $android,$windows | Out-Null
New-Item -ItemType File -Path (Join-Path $android 'dist-v6.12.30.14-dev-honor.apk') | Out-Null
New-Item -ItemType File -Path (Join-Path $android 'dist-v6.12.30.15-dev-honor-tls13.apk') | Out-Null
New-Item -ItemType File -Path (Join-Path $windows 'dist-v6.12.30.13-dev-phone-lan.zip') | Out-Null
Assert-Equal (Get-NextBuildName -Platform $fixture -AndroidRelease $android -WindowsRelease $windows -Date $date -Feature dev-phone-approval) 'dist-v6.12.30.16-dev-phone-approval' 'global sequence skips APK versions'
$rejected=$false
try{Get-NextBuildName -Platform $fixture -AndroidRelease $android -WindowsRelease $windows -Date $date -ExplicitName 'dist-v6.12.30.15-dev-duplicate' | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'cross-platform duplicate daily sequence accepted'};Write-Output 'PASS duplicate Android daily number denied'
New-Item -ItemType Directory -Path (Join-Path $fixture 'dist-v6.12.30.99-dev-maximum') | Out-Null
$rejected=$false
try{Get-NextBuildName -Platform $fixture -Date $date -Feature dev | Out-Null}catch{$rejected=$true}
if(!$rejected){throw 'sequence exhaustion allowed'};Write-Output 'PASS sequence cap prevents rollover'
Write-Output "Build layout test artifacts: $fixture"
