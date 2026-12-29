$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:GOTELEMETRY = 'off'
go build -o remote-hub.exe ./cmd/remote-hub
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& '.\remote-hub.exe'
