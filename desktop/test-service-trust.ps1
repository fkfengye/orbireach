$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\service-trust-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
go build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
if($LASTEXITCODE -ne 0){throw 'Service trust helper build failed'}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'ServiceTrustProbe.exe'
$files=@('desktop/tests/ServiceTrustProbe.cs','desktop/src/LocalServiceTrust.cs','desktop/src/ServiceTrustDialog.cs','desktop/src/CertificateInspector.cs','desktop/src/VisualKit.cs','desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Service trust probe build failed'}
Copy-Item -LiteralPath 'desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_WINDOWS_SERVICE_TRUST_PROBE=$exe
go test -count=1 -v ./internal/adapters/identitytls -run '^TestWindowsServiceTrustConfiguration$' -timeout 60s
if($LASTEXITCODE -ne 0){throw 'Windows service trust test failed'}
Write-Output ('Service trust test artifacts: '+$out)
