$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:GOTELEMETRY = 'off'
$dir=Join-Path $PSScriptRoot 'artifacts\windows\x64\hub'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$exe=Join-Path $dir 'remote-hub.exe'
go build -o $exe ./cmd/remote-hub
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& $exe
