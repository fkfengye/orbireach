param([string]$OutputName)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\service-trust-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
if($OutputName){
 $runtime=Join-Path $out 'verified-runtime'
 python clients/desktop/windows-runtime-manifest.py copy (Join-Path (Get-Location) ('artifacts/windows/x64/'+$OutputName)) $runtime
 if($LASTEXITCODE -ne 0){throw 'Runtime copy failed'}
 foreach($name in @('enrollment-lab.exe','service-trust.exe')){
  $source=Join-Path $runtime $name
  $destination=Join-Path $out $name
  Copy-Item -LiteralPath $source -Destination $destination
  if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash){throw 'Helper digest mismatch'}
 }
}else{
go -C server/signaling-server build -o (Join-Path $out 'service-trust.exe') ./cmd/service-trust
if($LASTEXITCODE -ne 0){throw 'Service trust helper build failed'}
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'ServiceTrustProbe.exe'
$files=@('clients/desktop/tests/ServiceTrustProbe.cs','clients/desktop/src/LocalServiceTrust.cs','clients/desktop/src/ServiceTrustContract.cs','clients/desktop/src/ServiceTrustDialog.cs','clients/desktop/src/ServiceTrustView.cs','clients/desktop/src/CertificateInspector.cs','clients/desktop/src/ClientDiagnostics.cs','clients/desktop/src/LocalLabProcess.cs','clients/desktop/src/DiagnosticHelperProcess.cs','clients/desktop/src/DiagnosticOperation.cs','clients/desktop/src/VisualKit.cs','clients/desktop/src/FrameworkInfo.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:winexe /platform:x64 ('/out:'+$exe) /win32manifest:clients/desktop/assets/app.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Service trust probe build failed'}
Copy-Item -LiteralPath 'clients/desktop/assets/RemoteLink.exe.config' -Destination ($exe+'.config')
$env:ORBIREACH_WINDOWS_SERVICE_TRUST_PROBE=$exe
go -C server/signaling-server test -count=1 -v ./internal/adapters/identitytls -run '^TestWindowsServiceTrustConfiguration$' -timeout 60s
if($LASTEXITCODE -ne 0){throw 'Windows service trust test failed'}
Write-Output ('Service trust test artifacts: '+$out)
