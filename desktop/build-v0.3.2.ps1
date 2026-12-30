# Compatibility wrapper: builds the current checkout under today's date rule,
# not a recreation of the historic v0.3.2 release.
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'build-windows.ps1') -Feature 'dev-legacy-rebuild' -MarkLatestDev
