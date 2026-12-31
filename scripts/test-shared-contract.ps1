param(
    [Parameter(Mandatory=$true)][string]$JavaHome,
    [Parameter(Mandatory=$true)][string]$AndroidJsonJar,
    [string]$ConscryptJar
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repo
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path $repo '.cache\go-build'
$env:GOTMPDIR=Join-Path $repo '.cache\tmp'
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
$env:PATH=(Join-Path (Resolve-Path -LiteralPath $JavaHome).Path 'bin')+';'+$env:PATH
powershell -NoProfile -File scripts/test-core.ps1
if($LASTEXITCODE -ne 0){throw 'Rust shared contract failed'}
go -C server/signaling-server test -count=1 -v ./internal/ports -run '^TestSharedDirectoryV1$'
if($LASTEXITCODE -ne 0){throw 'Go shared contract failed'}
powershell -NoProfile -File clients/desktop/test-directory-contract.ps1
if($LASTEXITCODE -ne 0){throw 'C# shared contract failed'}
powershell -NoProfile -File clients/desktop/test-mobile-java.ps1 -AndroidJsonJar $AndroidJsonJar
if($LASTEXITCODE -ne 0){throw 'Android JVM shared contract failed'}
if($ConscryptJar){
    powershell -NoProfile -File clients/desktop/test-mobile-java.ps1 -AndroidJsonJar $AndroidJsonJar -ConscryptJar $ConscryptJar
    if($LASTEXITCODE -ne 0){throw 'Android Conscrypt shared contract failed'}
}
powershell -NoProfile -File scripts/test-session-contract.ps1
if($LASTEXITCODE -ne 0){throw 'Shared session lease contract failed'}
Write-Output 'PASS Rust / Go / C# / Java shared directory contract and Rust / Windows session contract'
