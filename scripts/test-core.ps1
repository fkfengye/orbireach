$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repo
$toolchain=Join-Path $repo '.cache\rust-toolchain'
$asciiToolchain=Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\rust-toolchain'
if($toolchain -match '[^\x00-\x7f]' -and (Test-Path -LiteralPath (Join-Path $asciiToolchain 'cargo\bin\cargo.exe'))){
 $toolchain=$asciiToolchain
}
$localCargo=Join-Path $toolchain 'cargo\bin\cargo.exe'
if(Test-Path -LiteralPath $localCargo){
 $env:RUSTUP_HOME=Join-Path $toolchain 'rustup'
 $env:CARGO_HOME=Join-Path $toolchain 'cargo'
 $env:PATH=(Join-Path $env:CARGO_HOME 'bin')+';'+$env:PATH
}
$target=Join-Path $repo '.cache\rust-core-target'
# GNU linker 的 Windows 路径编码不能稳定处理非 ASCII 的输出目录。
# 仅将临时目标缓存放到用户本地应用缓存，源码和发行产物仍位于仓库。
if($target -match '[^\x00-\x7f]'){
 $target=Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\rust-core'
}
$env:CARGO_TARGET_DIR=$target
New-Item -ItemType Directory -Force -Path $target | Out-Null
Push-Location -LiteralPath (Join-Path $repo 'core')
try {
 cargo fmt --all -- --check
 if($LASTEXITCODE -ne 0){throw 'Rust formatting failed'}
 cargo test --workspace
 if($LASTEXITCODE -ne 0){throw 'Rust tests failed'}
 cargo clippy --workspace --all-targets -- -D warnings
 if($LASTEXITCODE -ne 0){throw 'Rust lint failed'}
 cargo build -p orbireach-ffi
 if($LASTEXITCODE -ne 0){throw 'Rust native ABI build failed'}
} finally { Pop-Location }
$dll=Join-Path $env:CARGO_TARGET_DIR 'debug\orbireach_ffi.dll'
if(!(Test-Path -LiteralPath $dll -PathType Leaf)){throw 'Windows core DLL missing'}
$fixture=Join-Path $repo ('.cache\rust-ffi-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $fixture | Out-Null
Copy-Item -LiteralPath $dll -Destination $fixture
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
