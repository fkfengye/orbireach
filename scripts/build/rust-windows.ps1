# 统一 Windows Rust 工具链定位与输出目录；不修改全局 PATH。
function Initialize-WindowsRustBuild {
    param([Parameter(Mandatory=$true)][string]$Repo)
    $toolchain=Join-Path $Repo '.cache\rust-toolchain'
    $asciiToolchain=Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\rust-toolchain'
    if($toolchain -match '[^\x00-\x7f]' -and
        (Test-Path -LiteralPath (Join-Path $asciiToolchain 'cargo\bin\cargo.exe'))){
        $toolchain=$asciiToolchain
    }
    if(Test-Path -LiteralPath (Join-Path $toolchain 'cargo\bin\cargo.exe')){
        $env:RUSTUP_HOME=Join-Path $toolchain 'rustup'
        $env:CARGO_HOME=Join-Path $toolchain 'cargo'
        $env:PATH=(Join-Path $env:CARGO_HOME 'bin')+';'+$env:PATH
    }
    $target=Join-Path $Repo '.cache\rust-core-target'
    # GNU Windows linker 对非 ASCII 输出路径不稳定，源码仍保留原路径。
    if($target -match '[^\x00-\x7f]'){
        $target=Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\rust-core'
    }
    $env:CARGO_TARGET_DIR=$target
    New-Item -ItemType Directory -Force -Path $target | Out-Null
}

function Build-WindowsRustCore {
    param(
        [Parameter(Mandatory=$true)][string]$Repo,
        [Parameter(Mandatory=$true)][string]$Destination,
        [ValidateSet('debug','release')][string]$Profile='release'
    )
    Initialize-WindowsRustBuild -Repo $Repo
    $cargoArgs=@('build','--manifest-path',(Join-Path $Repo 'core\Cargo.toml'),
        '--locked','--offline','-p','orbireach-ffi')
    if($Profile -eq 'release'){$cargoArgs+='--release'}
    & cargo @cargoArgs
    if($LASTEXITCODE -ne 0){throw 'Rust Windows native build failed'}
    $dll=Join-Path $env:CARGO_TARGET_DIR "$Profile\orbireach_ffi.dll"
    if(!(Test-Path -LiteralPath $dll -PathType Leaf)){throw 'Windows core DLL missing'}
    $dest=Join-Path $Destination 'orbireach_ffi.dll'
    if(Test-Path -LiteralPath $dest){throw 'Rust DLL destination already exists'}
    Copy-Item -LiteralPath $dll -Destination $dest
    if((Get-FileHash -LiteralPath $dll).Hash -ne (Get-FileHash -LiteralPath $dest).Hash){
        throw 'Rust DLL copy hash mismatch'
    }
}
