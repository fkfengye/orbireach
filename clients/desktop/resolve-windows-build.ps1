param([string]$OutputName,[switch]$AllowLegacy)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$platform=Join-Path $repo 'artifacts\windows\x64'
$datePattern='^dist-v[0-9]\.(0[1-9]|1[0-2])\.(0[1-9]|[12][0-9]|3[01])\.(0[1-9]|[1-9][0-9])-dev(?:-[a-z0-9]+)*$'
if([string]::IsNullOrWhiteSpace($OutputName)){
 $pointer=Join-Path $platform 'latest-dev.txt'
 if(!(Test-Path -LiteralPath $pointer)){throw 'No new development build; run clients/desktop/build-v0.4.0-dev.ps1 first'}
 $label=(Get-Content -LiteralPath $pointer -Raw).Trim()
 if($label -notmatch $datePattern){throw 'Invalid latest development build pointer'}
}else{$label=$OutputName}
if($label -match $datePattern){
 $dir=Join-Path $platform $label
 if(!(Test-Path -LiteralPath (Join-Path $dir 'RemoteLink.exe')) -or !(Test-Path -LiteralPath (Join-Path $dir 'build-manifest.json'))){throw "New build not found or incomplete: $label"}
 return (Resolve-Path -LiteralPath $dir).Path
}
if($AllowLegacy -and $label -match '^(?:dist-)?v[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9]+)*$'){
 $legacyLabel='dist-'+($label -replace '^dist-','')
 $archive=Join-Path (Join-Path $platform 'archive') $legacyLabel
 if(Test-Path -LiteralPath (Join-Path $archive 'RemoteLink.exe')){Write-Warning 'Using explicitly allowed archived historical build';return (Resolve-Path -LiteralPath $archive).Path}
 $legacy=Join-Path (Join-Path $repo 'clients\desktop') $legacyLabel
 if(Test-Path -LiteralPath (Join-Path $legacy 'RemoteLink.exe')){
  Write-Warning 'Using explicitly allowed historical desktop build'
  return (Resolve-Path -LiteralPath $legacy).Path
 }
}
throw "Invalid or unavailable build label: $label"
