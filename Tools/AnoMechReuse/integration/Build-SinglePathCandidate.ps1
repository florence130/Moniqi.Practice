param([string]$ValidationRoot, [string]$Dotnet, [string]$DalamudPath)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../Use-ProjectCache.ps1')
$integrationRoot = $PSScriptRoot
$workspaceRoot = (Resolve-Path (Join-Path $integrationRoot '../../..')).Path
$sourceRoot = Join-Path $workspaceRoot 'Native/Runtime'
$sdk = if ($Dotnet) { [IO.Path]::GetFullPath($Dotnet) } else { Join-Path $workspaceRoot 'Tools/vendor/dotnet-sdk10/dotnet.exe' }
if (!$Dotnet -and !(Test-Path -LiteralPath $sdk)) { $sdk = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
$referenceRoot = if ($DalamudPath) { [IO.Path]::GetFullPath($DalamudPath) } else { Join-Path $workspaceRoot 'Tools/NativeHostCN/Dalamud' }
$references = $referenceRoot + '/'
$candidateRoot = if ($ValidationRoot) { [IO.Path]::GetFullPath($ValidationRoot) } else { Join-Path $workspaceRoot 'Builds/NativeRuntimeCandidate' }
$liveRoot = [IO.Path]::GetFullPath((Join-Path $workspaceRoot 'Builds/NativePractice')).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
if ($candidateRoot.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar).Equals($liveRoot, [StringComparison]::OrdinalIgnoreCase) -or $candidateRoot.StartsWith($liveRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Candidate output cannot target the live NativePractice directory.' }
if (!(Test-Path -LiteralPath (Join-Path $sourceRoot 'AnoMech/AnoMech.csproj'))) { throw 'The main runtime source is missing from Native/Runtime.' }
$output = (Join-Path $candidateRoot 'single-path-build') + '/'
$artifacts = Join-Path $candidateRoot 'artifacts'
$targets = Join-Path $integrationRoot 'SinglePath.targets'
& $sdk build (Join-Path $sourceRoot 'AnoMech/AnoMech.csproj') -c Release --artifacts-path $artifacts "-p:DalamudLibPath=$references" "-p:OutputPath=$output" "-p:CustomBeforeMicrosoftCommonTargets=$targets" -p:Use_DalamudPackager=false
if ($LASTEXITCODE -ne 0) { throw "Single-path build failed: $LASTEXITCODE" }
$package = Join-Path $candidateRoot 'single-path-candidate'
New-Item -ItemType Directory -Force $package | Out-Null
$layout = Get-Content -Raw -Encoding utf8 (Join-Path $workspaceRoot 'Native/Shared/Distribution/PluginPackage.json') | ConvertFrom-Json
foreach ($name in @($layout.entry) + $layout.build) { Copy-Item -LiteralPath (Join-Path $output $name) -Destination $package }
$pluginManifest = Get-Content -Raw -Encoding utf8 (Join-Path $integrationRoot 'tataruhelper.json') | ConvertFrom-Json
$pluginManifest.MinimumDalamudVersion = (Get-Content -Raw -LiteralPath (Join-Path $sourceRoot 'AnoMech/Cn/cn-client-build.json') | ConvertFrom-Json).MinimumDalamudVersion
$pluginManifest | Add-Member -NotePropertyMembers @{
    AssemblyVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $package 'tataruhelper.dll')).Version.ToString()
    ApplicableVersion = 'any'
    DalamudApiLevel = 15
    LoadRequiredState = 0
    LoadSync = $false
    CanUnloadAsync = $false
    LoadPriority = 0
    AcceptsFeedback = $false
}
$pluginManifest | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 (Join-Path $package $layout.manifest)
Copy-Item -LiteralPath (Join-Path $sourceRoot 'LICENSE.md') -Destination (Join-Path $package $layout.license)
@'
AnoMech by Anomek; https://github.com/anomek/AnoMech
Upstream commit: 5d5dce2309efafae0338099e17f0fd5007eddf04
License: AGPL-3.0-or-later (see LICENSE.AnoMech.md).
This local CN fork adds exact build binding, local Framework control, CN transport and lifecycle adaptations, and assembly/manifest identity. Modified source is maintained in Native/Runtime; the original pinned archive and attribution are retained under Tools/AnoMechReuse/integration.
See the Tataru Helper release notes for the client build and verified in-game status.
Dancing Mad (Ultimate) encounter and CN party strategy by 阪鈴 (ulab), adapted from https://github.com/Lieng-ui/UmadLab
Source revision a49561a1ff2f227448b627da1c3898cf6038049d, AGPL-3.0-or-later (LICENSE.AnoMech.md).
Tataru Helper adaptations, 2026-12-26: encounter-only import, shared combat, phase transitions, numeric checks, party AI and room integration.
Dependencies: NAudio.Core 2.2.1 and NAudio.WinMM 2.2.1 (MIT); NVorbis 0.10.5 (MIT).
'@ | Set-Content -Encoding utf8 (Join-Path $package $layout.notice)
Write-Output "Built isolated candidate: $package"
