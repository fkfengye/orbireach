# Windows 与 Android 共用一套日期编号及互斥分配锁。
function Open-BuildNumberLock {
 param([Parameter(Mandatory=$true)][string]$Repo)
 $cache=Join-Path $Repo '.cache'
 New-Item -ItemType Directory -Force -Path $cache | Out-Null
 return [System.IO.File]::Open((Join-Path $cache 'build-number.lock'),[System.IO.FileMode]::OpenOrCreate,[System.IO.FileAccess]::ReadWrite,[System.IO.FileShare]::None)
}

function Get-PublishedBuildLabels {
 param([string]$Platform,[string]$AndroidRelease,[string]$WindowsRelease)
 if($Platform -and (Test-Path -LiteralPath $Platform -PathType Container)){
  Get-ChildItem -LiteralPath $Platform -Directory | ForEach-Object Name
  $archive=Join-Path $Platform 'archive'
  if(Test-Path -LiteralPath $archive -PathType Container){
   Get-ChildItem -LiteralPath $archive -Directory | ForEach-Object Name
  }
 }
 if($AndroidRelease -and (Test-Path -LiteralPath $AndroidRelease -PathType Container)){
  Get-ChildItem -LiteralPath $AndroidRelease -File -Filter '*.apk' | ForEach-Object BaseName
 }
 if($WindowsRelease -and (Test-Path -LiteralPath $WindowsRelease -PathType Container)){
  Get-ChildItem -LiteralPath $WindowsRelease -File -Filter '*.zip' | ForEach-Object BaseName
 }
}

function Get-NextBuildName {
 param(
  [Parameter(Mandatory=$true)][string]$Platform,
  [Parameter(Mandatory=$true)][datetime]$Date,
  [string]$AndroidRelease,
  [string]$WindowsRelease,
  [ValidatePattern('^dev(?:-[a-z0-9]+)*$')][string]$Feature='dev',
  [string]$ExplicitName
 )
 $dayCode='{0}.{1:D2}.{2:D2}' -f ($Date.Year % 10),$Date.Month,$Date.Day
 $pattern='^dist-v'+[regex]::Escape($dayCode)+'\.([0-9]{2})-dev(?:-[a-z0-9]+)*$'
 $max=0
 foreach($label in (Get-PublishedBuildLabels -Platform $Platform -AndroidRelease $AndroidRelease -WindowsRelease $WindowsRelease)){
  if($label -match $pattern){$sequence=[int]$Matches[1];if($sequence -gt $max){$max=$sequence}}
 }
 if($max -ge 99){throw 'Daily build number exhausted (01-99); no rollover'}
 $next=$max+1
 if([string]::IsNullOrWhiteSpace($ExplicitName)){return ('dist-v{0}.{1:D2}-{2}' -f $dayCode,$next,$Feature)}
 if(!($ExplicitName -cmatch $pattern)){throw 'Explicit output must match today and the date-build pattern'}
 if([int]$Matches[1] -ne $next){throw "Explicit output must use today's next sequence $('{0:D2}' -f $next)"}
 return $ExplicitName
}
