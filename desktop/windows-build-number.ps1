function Get-NextWindowsBuildName {
 param(
  [Parameter(Mandatory=$true)][string]$Platform,
  [Parameter(Mandatory=$true)][datetime]$Date,
  [ValidatePattern('^dev(?:-[a-z0-9]+)*$')][string]$Feature='dev',
  [string]$ExplicitName
 )
 $dayCode='{0}.{1:D2}.{2:D2}' -f ($Date.Year % 10),$Date.Month,$Date.Day
 $pattern='^dist-v'+[regex]::Escape($dayCode)+'\.([0-9]{2})-dev(?:-[a-z0-9]+)*$'
 $max=0
 foreach($entry in (Get-ChildItem -LiteralPath $Platform -Directory)){
  if($entry.Name -match $pattern){$sequence=[int]$Matches[1];if($sequence -gt $max){$max=$sequence}}
 }
 if($max -ge 99){throw 'Daily build number exhausted (01-99); no rollover'}
 $next=$max+1
 if([string]::IsNullOrWhiteSpace($ExplicitName)){return ('dist-v{0}.{1:D2}-{2}' -f $dayCode,$next,$Feature)}
 if(!($ExplicitName -cmatch $pattern)){throw 'Explicit output must match today and the date-build pattern'}
 if([int]$Matches[1] -ne $next){throw "Explicit output must use today's next sequence $('{0:D2}' -f $next)"}
 return $ExplicitName
}
