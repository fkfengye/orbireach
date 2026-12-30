param([switch]$ResolveOnly)
$ErrorActionPreference='Stop'
$dir=& (Join-Path $PSScriptRoot 'resolve-windows-build.ps1')
$exe=Join-Path $dir 'RemoteLink.exe'
if($ResolveOnly){Write-Output $exe;return}
# Visible foreground application only when the user uses this launcher.
Start-Process -FilePath $exe -WorkingDirectory $dir
