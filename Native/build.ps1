param([string]$DalamudPath, [string]$Dotnet, [string]$ValidationRoot)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$buildScript = Join-Path $projectRoot 'Tools/AnoMechReuse/integration/Build-SinglePathCandidate.ps1'
& $buildScript @PSBoundParameters
