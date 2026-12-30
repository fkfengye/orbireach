param(
 [string]$OutputName,
 [ValidatePattern('^dev(?:-[a-z0-9]+)*$')][string]$Feature='dev'
)
$ErrorActionPreference='Stop'
# Old milestone labels are accepted as feature hints, never as new version names.
if([string]::IsNullOrWhiteSpace($OutputName)){
 & (Join-Path $PSScriptRoot 'build-windows.ps1') -Feature $Feature -MarkLatestDev
}elseif($OutputName -match '^(?:dist-)?v0\.4\.0-(dev(?:-[a-z0-9]+)*)$'){
 & (Join-Path $PSScriptRoot 'build-windows.ps1') -Feature $Matches[1] -MarkLatestDev
}else{
 & (Join-Path $PSScriptRoot 'build-windows.ps1') -OutputName $OutputName -MarkLatestDev
}
