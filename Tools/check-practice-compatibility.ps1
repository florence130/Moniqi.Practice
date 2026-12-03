[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameExecutable,
    [Parameter(Mandatory)][string]$FrameworkDirectory
)
$ErrorActionPreference = 'Stop'
$contract = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../Native/Runtime/AnoMech/Cn/cn-client-build.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$game = Get-Item -LiteralPath $GameExecutable
if ($game.Name -ne 'ffxiv_dx11.exe') { throw 'Select the game executable ffxiv_dx11.exe.' }
$version = (Get-Content -LiteralPath (Join-Path $game.DirectoryName 'ffxivgame.ver') -Raw).Trim()
$imageHash = (Get-FileHash -LiteralPath $game.FullName).Hash
$framework = Get-Content -LiteralPath (Join-Path $FrameworkDirectory 'version.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$frameworkTarget = if ($contract.FrameworkGameVersion) { $contract.FrameworkGameVersion } else { $contract.GameVersion }
function Compare-Component([string]$Name, [string]$Expected, [string]$Actual) {
    [pscustomobject]@{ Component = $Name; Matches = $Actual -eq $Expected; Expected = $Expected; Actual = $Actual }
}
Compare-Component 'Game version' $contract.GameVersion $version
Compare-Component 'Game executable' $contract.ExecutableSha256 $imageHash
Compare-Component 'Framework game target' $frameworkTarget $framework.SupportedGameVer
Compare-Component 'Dalamud.dll' $contract.DalamudSha256 (Get-FileHash -LiteralPath (Join-Path $FrameworkDirectory 'Dalamud.dll')).Hash
$structs = Join-Path $FrameworkDirectory 'FFXIVClientStructs.dll'
Compare-Component 'FFXIVClientStructs.dll' $contract.FfcsSha256 (Get-FileHash -LiteralPath $structs).Hash
Compare-Component 'FFXIVClientStructs assembly version' $contract.FfcsVersion ([Reflection.AssemblyName]::GetAssemblyName((Get-Item -LiteralPath $structs).FullName)).Version.ToString()
Compare-Component 'Executable covered by verified heartbeat profile' $contract.KeepaliveReference.ExecutableSha256 $imageHash
