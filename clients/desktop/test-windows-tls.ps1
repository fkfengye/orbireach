$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\identity-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$identity=(Resolve-Path -LiteralPath 'clients/desktop/src/LocalIdentity.cs').Path
$probe=(Resolve-Path -LiteralPath 'clients/desktop/tests/WindowsTlsProbe.cs').Path
$exe=Join-Path $out 'WindowsTlsProbe.exe'
& $csc /nologo /target:exe /platform:x64 ('/out:'+$exe) $probe $identity
if($LASTEXITCODE -ne 0){throw 'Windows TLS probe compile failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_WINDOWS_TLS_PROBE=$exe
go -C server/signaling-server test -count=1 -v ./internal/application -run '^TestWindowsCNGMutualTLSLoopback$' -timeout 120s
if($LASTEXITCODE -ne 0){throw 'Windows TLS lab failed'}
