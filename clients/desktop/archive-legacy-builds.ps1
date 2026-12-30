param([switch]$Apply)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$desktop=(Resolve-Path -LiteralPath (Join-Path $repo 'clients\desktop')).Path
$archive=Join-Path $repo 'artifacts\windows\x64\archive'
New-Item -ItemType Directory -Force -Path $archive | Out-Null
$archive=(Resolve-Path -LiteralPath $archive).Path
if($archive -ne (Join-Path $repo 'artifacts\windows\x64\archive')){throw 'Unexpected archive root'}
$running=Get-Process -Name RemoteLink,remote-hub,certificate-inspect,enrollment-lab -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Path
$pattern='^dist-v[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9]+)*$'
$dirs=@(Get-ChildItem -LiteralPath $desktop -Directory | Where-Object {$_.Name -match $pattern})
$plans=@()
foreach($item in $dirs){
 $source=(Resolve-Path -LiteralPath $item.FullName).Path
 if((Split-Path -Parent $source) -ne $desktop -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unsafe historical build: $source"}
 $target=Join-Path $archive $item.Name
 if((Split-Path -Parent $target) -ne $archive -or (Test-Path -LiteralPath $target)){throw "Archive destination exists or is unsafe: $target"}
 $main=Join-Path $source 'RemoteLink.exe'
 if(!(Test-Path -LiteralPath $main -PathType Leaf)){throw "Not a complete historical client: $source"}
 if((Get-Item -LiteralPath $main).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Unsafe executable path: $main"}
 $prefix=$source+'\'
 $active=@($running | Where-Object {$_ -and $_.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)})
 if($active.Count -gt 0){throw "Close the running historical build before relocation: $source"}
 $plans+=[pscustomobject]@{Source=$source;Target=$target;File='RemoteLink.exe';Hash=(Get-FileHash -LiteralPath $main -Algorithm SHA256).Hash;IsDirectory=$true}
}
$rootHub=Join-Path $repo 'remote-hub.exe'
if(Test-Path -LiteralPath $rootHub -PathType Leaf){
 if((Get-Item -LiteralPath $rootHub).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unsafe historical Hub path'}
 if($running -contains $rootHub){throw 'Close the running historical standalone Hub before relocation'}
 $hubDir=Join-Path $archive 'legacy-hub'
 if(Test-Path -LiteralPath $hubDir){throw 'Historical Hub archive destination exists'}
 $plans+=[pscustomobject]@{Source=$rootHub;Target=$hubDir;File='remote-hub.exe';Hash=(Get-FileHash -LiteralPath $rootHub -Algorithm SHA256).Hash;IsDirectory=$false}
}
foreach($plan in $plans){Write-Output ("Plan: "+$plan.Source+" -> "+$plan.Target)}
if(!$Apply){Write-Output 'Preview only. Pass -Apply to move the exact historical builds.';return}
foreach($plan in $plans){
 # Recheck actual resolved paths immediately before the move. No recursive
 # deletion, replacement, or cross-shell filesystem command.
 if(Test-Path -LiteralPath $plan.Target){throw 'Archive destination appeared; stopping'}
 $actual=(Resolve-Path -LiteralPath $plan.Source).Path
 if($actual -ne $plan.Source -or (Split-Path -Parent $plan.Target) -ne $archive){throw 'Unsafe changed migration path'}
 $current=Get-Process -Name RemoteLink,remote-hub,certificate-inspect,enrollment-lab -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Path
 if($plan.IsDirectory){
  if((Split-Path -Parent $actual) -ne $desktop){throw 'Historical build escaped desktop'}
  $prefix=$actual+'\'
  if(@($current | Where-Object {$_ -and $_.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)}).Count -gt 0){throw 'Historical build started during migration'}
  Move-Item -LiteralPath $actual -Destination $plan.Target
 }else{
  if($actual -ne $rootHub -or $current -contains $actual){throw 'Historical Hub path changed or started'}
  New-Item -ItemType Directory -Path $plan.Target | Out-Null
  Move-Item -LiteralPath $actual -Destination (Join-Path $plan.Target $plan.File)
 }
 $moved=Join-Path $plan.Target $plan.File
 if((Test-Path -LiteralPath $plan.Source) -or (Get-FileHash -LiteralPath $moved -Algorithm SHA256).Hash -ne $plan.Hash){throw 'Migration verification failed'}
 Write-Output ("PASS archived "+(Split-Path -Leaf $plan.Source)+" (unchanged executable SHA-256)")
}
Write-Output ("Archived "+$plans.Count+" historical outputs. No old output deleted.")
