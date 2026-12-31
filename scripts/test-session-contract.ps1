param([string]$OutputName)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repo
. (Join-Path $repo 'scripts/build/rust-windows.ps1')
Initialize-WindowsRustBuild -Repo $repo
cargo test --manifest-path core/Cargo.toml --locked --offline -p orbireach-session --test shared_lease -- --nocapture
if($LASTEXITCODE -ne 0){throw 'Rust shared session contract failed'}

$out=Join-Path $repo ('.cache/session-contract-tests/'+[Guid]::NewGuid().ToString('N'))
if($OutputName){
    python clients/desktop/windows-runtime-manifest.py copy (Join-Path $repo ('artifacts/windows/x64/'+$OutputName)) $out
    if($LASTEXITCODE -ne 0){throw 'Session DLL package copy failed'}
}else{
    New-Item -ItemType Directory -Path $out -Force | Out-Null
    Build-WindowsRustCore -Repo $repo -Destination $out -Profile debug
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$probe=Join-Path $out 'SharedSessionLeaseProbe.exe'
$files=@('clients/desktop/tests/SharedSessionLeaseProbe.cs',
    'clients/desktop/src/SessionSafetyLease.cs','clients/desktop/src/RustSessionBudget.cs','clients/desktop/src/RustSessionObservation.cs','clients/desktop/src/Model.cs') |
    ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$probe) $files
if($LASTEXITCODE -ne 0){throw 'Windows shared session contract compile failed'}
& $probe (Join-Path $repo 'tests/contracts/session-lease-v1.tsv')
if($LASTEXITCODE -ne 0){throw 'Windows shared session contract failed'}
# Change only a separate fixture copy to demonstrate failure detection.
$badFixture=Join-Path $out 'negative-control.tsv'
$lines=[IO.File]::ReadAllLines((Join-Path $repo 'tests/contracts/session-lease-v1.tsv'))
$first=$lines[1].Split([char]9)
$first[8]='4999'
$lines[1]=$first -join [char]9
$lines | Set-Content -LiteralPath $badFixture -Encoding ASCII
$previousErrorAction=$ErrorActionPreference
try {
    $ErrorActionPreference='Continue'
    $negative=& $probe $badFixture 2>&1
    $negativeExit=$LASTEXITCODE
} finally { $ErrorActionPreference=$previousErrorAction }
if($negativeExit -ne 1 -or ($negative -join ' ') -notmatch 'expected 4999, actual 5000'){
    throw 'Shared session contract negative control failed'
}
Write-Output 'PASS incorrect expected budget rejected'
$missing=Join-Path $repo ('.cache/session-contract-tests/'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $missing | Out-Null
Copy-Item -LiteralPath $probe -Destination $missing
$oldDll=Join-Path $repo 'artifacts/windows/x64/dist-v6.12.30.29-dev-rust-core/orbireach_ffi.dll'
$budgetOnlyDll=Join-Path $repo 'artifacts/windows/x64/dist-v6.12.31.01-dev-session-budget/orbireach_ffi.dll'
$previousErrorAction=$ErrorActionPreference
try {
    $ErrorActionPreference='Continue'
    $missingResult=& (Join-Path $missing 'SharedSessionLeaseProbe.exe') --check-runtime 2>&1
    if($LASTEXITCODE -ne 1){throw 'Missing DLL was not rejected'}
    if(Test-Path -LiteralPath $oldDll){
        Copy-Item -LiteralPath $oldDll -Destination $missing
        $oldResult=& (Join-Path $missing 'SharedSessionLeaseProbe.exe') --check-runtime 2>&1
        if($LASTEXITCODE -ne 1 -or ($oldResult -join ' ') -notmatch 'orbireach_session_budget_abi_version'){
            throw 'Old device-only DLL was not rejected'
        }
        Write-Output 'PASS old device-only DLL denies startup'
    }
    if(Test-Path -LiteralPath $budgetOnlyDll){
        Copy-Item -LiteralPath $budgetOnlyDll -Destination (Join-Path $missing 'orbireach_ffi.dll') -Force
        $budgetOnlyResult=& (Join-Path $missing 'SharedSessionLeaseProbe.exe') --check-runtime 2>&1
        if($LASTEXITCODE -ne 1 -or ($budgetOnlyResult -join ' ') -notmatch 'orbireach_session_observation_abi_version'){
            throw 'Old budget-only DLL was not rejected'
        }
        Write-Output 'PASS old budget-only DLL denies startup'
    }
} finally { $ErrorActionPreference=$previousErrorAction }
Write-Output 'PASS missing session DLL denies startup'
Write-Output 'PASS Rust / Windows shared session lease'
