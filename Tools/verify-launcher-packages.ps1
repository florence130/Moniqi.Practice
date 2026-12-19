param(
    [Parameter(Mandatory)][string]$BuildRoot,
    [Parameter(Mandatory)][string]$WorkRoot,
    [Parameter(Mandatory)][string]$FullPackage,
    [Parameter(Mandatory)][string]$PortableArchive
)
# Windows PowerShell 5.1. Use an isolated cache and profile for each archive.
$ErrorActionPreference = 'Stop'
$desktop = Join-Path $BuildRoot 'PracticeConsole/MoniqiConsole.exe'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $desktop).Path)
$type = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$static = [Reflection.BindingFlags]'Static, NonPublic'
$instance = [Reflection.BindingFlags]'Instance, NonPublic'
$release = $assembly.GetType('Moniqi.Desktop.ReleaseInfo').GetMethod('Read', $static).Invoke($null, $null)
$work = (New-Item -ItemType Directory -Path $WorkRoot).FullName

function Get-LauncherTree([string]$name, [string]$source, [string]$hashField) {
    $hash = $type.GetField($hashField, $static).GetRawConstantValue()
    if ((Get-FileHash -LiteralPath $source).Hash -ne $hash) { throw "Wrong archive for $name" }
    $root = Join-Path $work $name
    $cache = (New-Item -ItemType Directory -Path (Join-Path $root 'cache')).FullName
    $profileDir = Join-Path $root 'profile'
    $bundle = Join-Path $root 'bundle'
    Copy-Item -LiteralPath $source -Destination (Join-Path $cache "$hash.package")
    $installer = $type.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $cache.psobject.BaseObject,
        $bundle.psobject.BaseObject, $release.psobject.BaseObject))
    $type.GetMethod('EnsureLauncher', $instance).Invoke($installer, @([Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
    if (@(Get-ChildItem -LiteralPath $cache -File).Count -ne 1) { throw "Unexpected download in $name" }
    $exe = $type.GetProperty('LauncherPath', $instance).GetValue($installer)
    $tree = Split-Path -Parent (Split-Path -Parent $exe)
    if (!(Test-Path -LiteralPath (Join-Path $tree '.portable'))) { throw "Missing portable marker in $name" }
    Get-ChildItem -LiteralPath $tree -Recurse -Force -File | ForEach-Object {
        $_.FullName.Substring($tree.Length + 1) + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    }
}

$reference = @(Get-LauncherTree 'portable' $PortableArchive 'LauncherPackageHash')
$actual = @(Get-LauncherTree 'full' $FullPackage 'LauncherFullHash')
$diff = Compare-Object -ReferenceObject $reference -DifferenceObject $actual -CaseSensitive
if ($diff) { throw "Launcher layouts differ. $($diff | Out-String)" }
Write-Output "Both verified launcher archives produced the same $($actual.Count) files."
