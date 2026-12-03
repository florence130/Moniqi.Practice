param([string]$ValidationRoot, [string]$Dotnet, [string]$DalamudPath)
$ErrorActionPreference = 'Stop'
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
$files = @('Moniqi.Practice.dll', 'Moniqi.Practice.deps.json', 'AnoMech.Relay.dll', 'NAudio.Core.dll', 'NAudio.WinMM.dll', 'NVorbis.dll')
foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $output $name) -Destination $package }
$clientBuild = Get-Content -Raw -LiteralPath (Join-Path $sourceRoot 'AnoMech/Cn/cn-client-build.json') | ConvertFrom-Json
$pluginManifest = Get-Content -Raw (Join-Path $sourceRoot 'AnoMech/AnoMech.json') | ConvertFrom-Json
$pluginManifest.Name = 'Moniqi Practice — AnoMech CN candidate'
$pluginManifest.Description = 'AnoMech CN adaptation candidate. Native runtime compatibility has not been verified. ' + $pluginManifest.Description
$pluginManifest.Punchline = 'CN adaptation candidate; not yet verified in game.'
$pluginManifest | Add-Member -NotePropertyMembers @{
    InternalName = 'Moniqi.Practice'
    AssemblyVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $package 'Moniqi.Practice.dll')).Version.ToString()
    ApplicableVersion = $clientBuild.GameVersion
    DalamudApiLevel = 15
    LoadRequiredState = 0
    LoadSync = $false
    CanUnloadAsync = $false
    LoadPriority = 0
    AcceptsFeedback = $false
}
$pluginManifest | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 (Join-Path $package 'Moniqi.Practice.json')
Copy-Item -LiteralPath (Join-Path $sourceRoot 'LICENSE.md') -Destination (Join-Path $package 'LICENSE.AnoMech.md')
@'
AnoMech by Anomek; https://github.com/anomek/AnoMech
Upstream commit: 5d5dce2309efafae0338099e17f0fd5007eddf04
License: AGPL-3.0-or-later (see LICENSE.AnoMech.md).
This local CN fork adds exact build binding, local Framework control, CN transport and lifecycle adaptations, and assembly/manifest identity. Modified source is maintained in Native/Runtime; the original pinned archive and attribution are retained under Tools/AnoMechReuse/integration.
See the Moniqi release notes for the client build and verified in-game status.
Dependencies: NAudio.Core 2.2.1 and NAudio.WinMM 2.2.1 (MIT); NVorbis 0.10.5 (MIT).
'@ | Set-Content -Encoding utf8 (Join-Path $package 'NOTICE.txt')
Write-Output "Built isolated candidate: $package"
