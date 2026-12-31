# 构建 Android 四种 ABI 的 Rust JNI 动态库，复用项目专用 Rust 工具链。
param(
    [Parameter(Mandatory=$true)][string]$Destination,
    [string]$NdkRoot=(Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\android-ndk\android-ndk-r30')
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$NdkRoot=(Resolve-Path -LiteralPath $NdkRoot).Path
$properties=Get-Content -LiteralPath (Join-Path $NdkRoot 'source.properties') -Raw
if($properties -notmatch '(?m)^Pkg\.Revision\s*=\s*30\.0\.16248370\s*$'){
    throw 'Expected NDK r30 (30.0.16248370)'
}
$bin=Join-Path $NdkRoot 'toolchains\llvm\prebuilt\windows-x86_64\bin'
$clang=Join-Path $bin 'clang.exe'
$readelf=Join-Path $bin 'llvm-readelf.exe'
foreach($tool in @($clang,$readelf)){
    if(!(Test-Path -LiteralPath $tool -PathType Leaf)){throw 'Android compiler tools missing'}
}
if($clang -match '[^\x00-\x7f]'){throw 'Use an ASCII NDK installation path'}
if(Test-Path -LiteralPath $Destination){throw 'JNI staging destination must be new'}
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$Destination=(Resolve-Path -LiteralPath $Destination).Path
. (Join-Path $repo 'scripts/build/rust-windows.ps1')
Initialize-WindowsRustBuild -Repo $repo
$env:CARGO_TARGET_DIR=Join-Path $env:LOCALAPPDATA 'OrbiReach\build-cache\rust-android'
New-Item -ItemType Directory -Force -Path $env:CARGO_TARGET_DIR | Out-Null

$targets=@(
    @{Abi='arm64-v8a';Triple='aarch64-linux-android';ClangTarget='aarch64-linux-android26';Class='ELF64';Machine='AArch64'},
    @{Abi='armeabi-v7a';Triple='armv7-linux-androideabi';ClangTarget='armv7a-linux-androideabi26';Class='ELF32';Machine='ARM'},
    @{Abi='x86';Triple='i686-linux-android';ClangTarget='i686-linux-android26';Class='ELF32';Machine='Intel 80386'},
    @{Abi='x86_64';Triple='x86_64-linux-android';ClangTarget='x86_64-linux-android26';Class='ELF64';Machine='Advanced Micro Devices X86-64'}
)
function Confirm-AndroidLibrary {
    param([string]$Path,$Target)
    $info=& $readelf --wide --file-header --dynamic --dyn-syms $Path
    if($LASTEXITCODE -ne 0){throw 'ELF inspection failed'}
    $text=$info -join "`n"
    if($text -notmatch ('(?m)^\s*Class:\s*'+$Target.Class+'\s*$') -or
        $text -notmatch ('(?mi)^\s*Machine:\s*'+[regex]::Escape($Target.Machine)+'\s*$') -or
        $text -notmatch '(?m)^\s*Type:\s*DYN\b'){
        throw ('Incorrect ELF architecture for '+$Target.Abi)
    }
    foreach($symbol in @('Java_org_orbireach_mobile_core_SharedCore_nativeAbiVersion',
                          'Java_org_orbireach_mobile_core_SharedCore_nativeDeviceCodeValid')){
        if($text -notmatch ('(?m)\bGLOBAL\s+DEFAULT\s+\d+\s+'+[regex]::Escape($symbol)+'\s*$')){
            throw ('Missing JNI export '+$symbol)
        }
    }
    $allowed=@('libc.so','libdl.so','libm.so','liblog.so','libandroid.so')
    foreach($dependency in [regex]::Matches($text,'Shared library: \[([^\]]+)\]')){
        if($allowed -notcontains $dependency.Groups[1].Value){throw 'Unexpected JNI runtime dependency'}
    }
}

foreach($target in $targets){
    $suffix=$target.Triple.ToUpperInvariant().Replace('-','_')
    [Environment]::SetEnvironmentVariable("CARGO_TARGET_${suffix}_LINKER",$clang,'Process')
    # NDK clang 直接接收目标三元组和最小 SDK，避免 Windows .cmd 链接器兼容问题。
    [Environment]::SetEnvironmentVariable("CARGO_TARGET_${suffix}_RUSTFLAGS",
        "-C link-arg=--target=$($target.ClangTarget) -C link-arg=-Wl,-z,max-page-size=16384",'Process')
    cargo build --manifest-path (Join-Path $repo 'core\Cargo.toml') --locked --offline --release -p orbireach-ffi --target $target.Triple
    if($LASTEXITCODE -ne 0){throw ('Android Rust build failed: '+$target.Abi)}
    $source=Join-Path $env:CARGO_TARGET_DIR ($target.Triple+'\release\liborbireach_ffi.so')
    if(!(Test-Path -LiteralPath $source -PathType Leaf)){throw 'JNI library missing'}
    Confirm-AndroidLibrary -Path $source -Target $target
    $abiDir=Join-Path $Destination $target.Abi
    New-Item -ItemType Directory -Path $abiDir | Out-Null
    $library=Join-Path $abiDir 'liborbireach_ffi.so'
    Copy-Item -LiteralPath $source -Destination $library
    if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $library).Hash){throw 'JNI copy hash mismatch'}
    Write-Output ('Verified '+$target.Abi+' SHA256 '+(Get-FileHash -LiteralPath $library).Hash)
}
