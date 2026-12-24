[CmdletBinding()]
param(
    [string]$Source=(Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory)][string]$Output,
    [string]$SoilDescriptor,
    [Parameter(Mandatory)][string]$SoilFramework,
    [string]$SoilBinaries,
    [string]$BlueFramework
)
$ErrorActionPreference = 'Stop'
# Keep the former playtest entry point. Build both channels from the same tree
# instead of deriving a distribution from one machine's installed Soil receipt.
if ($SoilDescriptor -or $SoilBinaries) {
    Write-Warning 'SoilDescriptor and SoilBinaries are deprecated. Both plugins will be rebuilt from source.'
}
$out = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $out) { throw 'Choose a new directory for the dual-channel development build.' }
if (!$BlueFramework) {
    $contract = Get-Content -Raw -LiteralPath (Join-Path $Source 'Native/Runtime/AnoMech/Cn/cn-client-build.json') | ConvertFrom-Json
    $version = $contract.DalamudVersion
    foreach ($folder in @(
        (Join-Path $Source 'Tools/NativeHostCN/Dalamud'),
        "$env:APPDATA/XIVLauncherCN/addon/Hooks/$version"
    )) {
        if ((Test-Path -LiteralPath "$folder/version.json" -PathType Leaf) -and
            (Test-Path -LiteralPath "$folder/Dalamud.dll" -PathType Leaf) -and
            (Get-FileHash -LiteralPath "$folder/Dalamud.dll").Hash -eq $contract.DalamudSha256) {
            $BlueFramework = $folder
            break
        }
    }
    if (!$BlueFramework) { throw "Provide -BlueFramework for the verified Blue $version build." }
}
& (Join-Path $Source 'Tools/build-practice-console.ps1') -DevelopmentBuild -BuildRoot $out `
    -FrameworkDirectory $BlueFramework -SoilFrameworkDirectory $SoilFramework
