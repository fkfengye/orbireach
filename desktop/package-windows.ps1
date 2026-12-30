param([string]$OutputName)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
Set-Location -LiteralPath $repo
if([string]::IsNullOrWhiteSpace($OutputName)){$source=& (Join-Path $PSScriptRoot 'resolve-windows-build.ps1')}
else{$source=& (Join-Path $PSScriptRoot 'resolve-windows-build.ps1') -OutputName $OutputName}
$label=Split-Path -Leaf $source
$release=Join-Path $repo 'releases\windows\x64'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$release=(Resolve-Path -LiteralPath $release).Path
if($release -ne (Join-Path $repo 'releases\windows\x64')){throw 'Unexpected package root'}
$zip=Join-Path $release ($label+'.zip')
python (Join-Path $PSScriptRoot 'windows-runtime-manifest.py') package $source $zip
if($LASTEXITCODE -ne 0){throw 'Portable package failed'}
Write-Output ("Local portable package: "+$zip)
