$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$env:GOTELEMETRY='off'
$env:GOCACHE=Join-Path (Get-Location) '.cache\go-build'
$env:GOTMPDIR=Join-Path (Get-Location) '.cache\tmp'
$out=Join-Path (Get-Location) ('.cache\mobile-java-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $out,$env:GOCACHE,$env:GOTMPDIR | Out-Null
$files=Get-ChildItem -LiteralPath 'mobile/android/app/src/main/java/org/orbireach/mobile/core' -Filter '*.java' | ForEach-Object FullName
javac -encoding UTF-8 -source 8 -target 8 -d $out $files mobile/android/tests/MobileTransportProbe.java
if($LASTEXITCODE -ne 0){throw 'Portable mobile Java compile failed'}
$env:ORBIREACH_JAVA_MOBILE_CP=$out
go test -count=1 -v ./internal/application -run '^TestJavaMobileDirectoryInterop$'
if($LASTEXITCODE -ne 0){throw 'Java to Go interoperability failed'}
Write-Output ('Mobile JVM test artifacts: '+$out)
