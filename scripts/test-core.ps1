$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repo
. (Join-Path $repo 'scripts/build/rust-windows.ps1')
Initialize-WindowsRustBuild -Repo $repo
Push-Location -LiteralPath (Join-Path $repo 'core')
try {
 cargo fmt --all -- --check
 if($LASTEXITCODE -ne 0){throw 'Rust formatting failed'}
 cargo test --workspace
 if($LASTEXITCODE -ne 0){throw 'Rust tests failed'}
 cargo clippy --workspace --all-targets -- -D warnings
 if($LASTEXITCODE -ne 0){throw 'Rust lint failed'}
} finally { Pop-Location }
$fixture=Join-Path $repo ('.cache\rust-ffi-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $fixture | Out-Null
Build-WindowsRustCore -Repo $repo -Destination $fixture -Profile debug
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$probe=Join-Path $fixture 'RustCoreAbiProbe.exe'
$files=@('clients/desktop/tests/RustCoreAbiProbe.cs','clients/desktop/src/FriendlyDeviceCode.cs')|ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$probe) $files
if($LASTEXITCODE -ne 0){throw 'C# ABI probe failed to compile'}
Push-Location -LiteralPath $fixture
try {
 & $probe
 if($LASTEXITCODE -ne 0){throw 'C# native ABI parity failed'}
} finally { Pop-Location }

$missing=Join-Path $repo ('.cache\rust-ffi-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $missing | Out-Null
Copy-Item -LiteralPath $probe -Destination $missing
& (Join-Path $missing 'RustCoreAbiProbe.exe') --missing
if($LASTEXITCODE -ne 0){throw 'Missing Rust DLL must fail closed'}

# Compile a deliberately incompatible test library in the ASCII target cache.
$wrongBuild=Join-Path $env:CARGO_TARGET_DIR ('abi-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $wrongBuild | Out-Null
$wrongDll=Join-Path $wrongBuild 'orbireach_ffi.dll'
rustc --crate-type cdylib --edition=2021 (Join-Path $repo 'clients/desktop/tests/incompatible_core_fixture.rs') -o $wrongDll
if($LASTEXITCODE -ne 0){throw 'Incompatible ABI fixture build failed'}
$wrong=Join-Path $repo ('.cache\rust-ffi-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $wrong | Out-Null
Copy-Item -LiteralPath $probe,$wrongDll -Destination $wrong
& (Join-Path $wrong 'RustCoreAbiProbe.exe') --incompatible
if($LASTEXITCODE -ne 0){throw 'Incompatible ABI must fail closed'}
