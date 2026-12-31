param(
    [string]$JavaHome,
    [string]$AndroidJsonJar,
    [string]$ConscryptJar
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repo
$full=$JavaHome -or $AndroidJsonJar -or $ConscryptJar
if($full -and !($JavaHome -and $AndroidJsonJar -and $ConscryptJar)){
    throw 'Full host gate requires JavaHome, AndroidJsonJar and ConscryptJar'
}
$env:GOTELEMETRY='off'
$cache=Join-Path $repo '.cache'
$env:GOCACHE=Join-Path $cache 'go-build'
$env:GOTMPDIR=Join-Path $cache 'tmp'
New-Item -ItemType Directory -Force -Path $env:GOCACHE,$env:GOTMPDIR | Out-Null
python -m unittest discover -s tests -p test_quality_gate.py
if($LASTEXITCODE -ne 0){throw 'Quality gate tests failed'}
python tests/quality_gate.py
if($LASTEXITCODE -ne 0){throw 'Production source debt changed; review and reduce baseline explicitly'}
$files=git ls-files --cached --others --exclude-standard '*.go' | Sort-Object -Unique
if($LASTEXITCODE -ne 0 -or !$files){throw 'Go source enumeration failed'}
$bad=& gofmt -l $files
if($LASTEXITCODE -ne 0 -or $bad){throw "Go formatting failed: $bad"}
$coverage=Join-Path $cache ('go-quality-'+[Guid]::NewGuid().ToString('N')+'.cover')
go -C server/signaling-server test -count=1 "-coverprofile=$coverage" ./...
if($LASTEXITCODE -ne 0){throw 'Go tests failed'}
python tests/quality_gate.py --go-coverage $coverage
if($LASTEXITCODE -ne 0){throw 'Go core coverage failed'}
go -C server/signaling-server vet ./...
if($LASTEXITCODE -ne 0){throw 'Go vet failed'}
if($full){
    powershell -NoProfile -File scripts/test-shared-contract.ps1 -JavaHome $JavaHome -AndroidJsonJar $AndroidJsonJar -ConscryptJar $ConscryptJar
    if($LASTEXITCODE -ne 0){throw 'Cross-platform host contract failed'}
    Write-Output 'PASS full host quality gate (not real-device acceptance)'
}else{
    powershell -NoProfile -File scripts/test-core.ps1
    if($LASTEXITCODE -ne 0){throw 'Rust core gate failed'}
    powershell -NoProfile -File clients/desktop/test-directory-contract.ps1
    if($LASTEXITCODE -ne 0){throw 'Desktop directory contract failed'}
    powershell -NoProfile -File scripts/test-session-contract.ps1
    if($LASTEXITCODE -ne 0){throw 'Desktop session contract failed'}
    Write-Output 'PASS Windows core gate; Java and APK acceptance not run'
}
