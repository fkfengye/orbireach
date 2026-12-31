$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
$folder=Join-Path (Get-Location) ('.cache\directory-contract-tests\'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $folder | Out-Null
. (Join-Path (Get-Location) 'scripts/build/rust-windows.ps1')
Build-WindowsRustCore -Repo (Get-Location).Path -Destination $folder -Profile debug
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$probe=Join-Path $folder 'DirectoryContractProbe.exe'
$files=@('clients/desktop/tests/DirectoryContractProbe.cs','clients/desktop/tests/SharedDirectoryContractProbe.cs','clients/desktop/src/AuthenticatedDirectory.cs','clients/desktop/src/ClientDiagnostics.cs',
 'clients/desktop/src/CertificateInspector.cs','clients/desktop/src/FriendlyDeviceCode.cs','clients/desktop/src/Model.cs') |
 ForEach-Object {(Resolve-Path -LiteralPath $_).Path}
& $csc /nologo /warnaserror+ /target:exe /platform:x64 ('/out:'+$probe) /reference:System.Web.Extensions.dll $files
if($LASTEXITCODE -ne 0){throw 'Directory contract compilation failed'}
& $probe (Resolve-Path -LiteralPath "tests/contracts/directory-v1.tsv").Path
if($LASTEXITCODE -ne 0){throw 'Directory contract regression failed'}
