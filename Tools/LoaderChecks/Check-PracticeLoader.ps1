$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$profileRoot = Join-Path $projectRoot 'Tools\NativeHostCN\Profile'
$loader = Join-Path $projectRoot 'Native\start-online-cn.ps1'
$tokens = $null; $errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($loader, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw 'Loader parser failed' }
# Import ONLY top-level function definitions; never run the loader body, elevation or injector.
$definitions = @($ast.EndBlock.Statements | Where-Object { $_ -is [Management.Automation.Language.FunctionDefinitionAst] })
. ([ScriptBlock]::Create(($definitions | ForEach-Object { $_.Extent.Text }) -join [Environment]::NewLine))
$IncludePractice = $true; $IncludeTraining = $false
$allowedPaths = @(
    (Join-Path $projectRoot 'Tools\NativeHostCN\Packages\Brio-CN-0.8.0.12\Brio.dll'),
    (Join-Path $projectRoot 'Tools\NativeHostCN\Packages\VFXEditor-CN-Stable-1.9.4.3\VFXEditor.dll'),
    (Join-Path $projectRoot 'Builds\WorkbenchPlugin\Moniqi.Workbench.dll'),
    (Join-Path $projectRoot 'Builds\ClientProbe\Moniqi.ClientProbe.dll'),
    (Join-Path $projectRoot 'Builds\NativePractice\Moniqi.Practice.dll'),
    (Join-Path $projectRoot 'Builds\TracePlugin\Moniqi.Trace.dll'))
$configText = Get-Content -LiteralPath (Join-Path $profileRoot 'dalamudConfig.json') -Encoding UTF8 -Raw
function Fresh-Config {
    $c = $configText | ConvertFrom-Json
    foreach ($location in @(Read-DalamudList $c.DevPluginLoadLocations 'locations')) { if ($location.Path -eq $allowedPaths[4]) { $location.IsEnabled = $true } }
    foreach ($plugin in @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins')) { if ($plugin.InternalName -eq 'Moniqi.Practice') { $plugin.IsEnabled = $true } }
    foreach ($location in @(Read-DalamudList $c.DevPluginLoadLocations 'locations')) { if ($location.Path -in @($allowedPaths[2],$allowedPaths[3])) { $location.IsEnabled = $false } }
    foreach ($plugin in @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins')) { if ($plugin.InternalName -in @('Moniqi.Workbench','Moniqi.ClientProbe')) { $plugin.IsEnabled = $false } }
    $c.DevPluginSettings.($allowedPaths[2]).StartOnBoot = $false; $c.DevPluginSettings.($allowedPaths[3]).StartOnBoot = $false
    $c
}
$checks = 0
function Pass([string]$Name, [ScriptBlock]$Check) { & $Check; $script:checks++; Write-Output "PASS $Name" }
function Must-Throw([ScriptBlock]$Check) { try { & $Check | Out-Null } catch { return }; throw 'Expected refusal' }
Pass 'Retired legacy profile fixture is accepted without writes' { $null = Assert-Profile (Fresh-Config) $allowedPaths }
Pass 'Either legacy location still enabled is refused' {
    foreach ($path in @($allowedPaths[2],$allowedPaths[3])) {
        $c = Fresh-Config; @(Read-DalamudList $c.DevPluginLoadLocations 'locations' | Where-Object Path -EQ $path)[0].IsEnabled = $true
        Must-Throw { Assert-Profile $c $allowedPaths }
    }
}
Pass 'Either legacy plugin still enabled in default or saved profile is refused' {
    foreach ($name in @('Moniqi.Workbench','Moniqi.ClientProbe')) {
        $c = Fresh-Config; @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins' | Where-Object InternalName -EQ $name)[0].IsEnabled = $true
        Must-Throw { Assert-Profile $c $allowedPaths }
        $c = Fresh-Config; $c.SavedProfiles = @([pscustomobject]@{Plugins=@([pscustomobject]@{InternalName=$name;IsEnabled=$true})})
        Must-Throw { Assert-Profile $c $allowedPaths }
    }
}
Pass 'Either legacy StartOnBoot still true is refused' {
    foreach ($path in @($allowedPaths[2],$allowedPaths[3])) {
        $c = Fresh-Config; $c.DevPluginSettings.($path).StartOnBoot = $true
        Must-Throw { Assert-Profile $c $allowedPaths }
    }
}
Pass 'Optional Workbench/ClientProbe legacy disabled locations/settings/profiles accepted' {
    $c = Fresh-Config
    foreach ($location in @(Read-DalamudList $c.DevPluginLoadLocations 'locations')) { if ($location.Path -eq $allowedPaths[2] -or $location.Path -eq $allowedPaths[3]) { $location.IsEnabled = $false } }
    foreach ($plugin in @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins')) { if ($plugin.InternalName -in @('Moniqi.Workbench','Moniqi.ClientProbe')) { $plugin.IsEnabled = $false } }
    $c.DevPluginSettings.($allowedPaths[2]).StartOnBoot = $false; $c.DevPluginSettings.($allowedPaths[3]).StartOnBoot = $false
    $null = Assert-Profile $c $allowedPaths
}
Pass 'Historical disabled Native location and setting accepted without loading it' {
    $c = Fresh-Config; $old = Join-Path $projectRoot 'Builds\NativeOnline\Moniqi.Native.dll'
    $current = @(Read-DalamudList $c.DevPluginLoadLocations 'locations')
    $c.DevPluginLoadLocations = @($current | Where-Object Path -NE $old) + @([pscustomobject]@{Path=$old;IsEnabled=$false})
    $null = Assert-Profile $c $allowedPaths
}
Pass 'Historical enabled Native profile always refused' {
    $c = Fresh-Config; @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins' | Where-Object InternalName -EQ 'Moniqi.Native')[0].IsEnabled=$true
    Must-Throw { Assert-Profile $c $allowedPaths }
}
Pass 'Historical enabled Native developer location always refused' {
    $c = Fresh-Config; $c.DevPluginLoadLocations = @(Read-DalamudList $c.DevPluginLoadLocations 'locations') + @([pscustomobject]@{Path=(Join-Path $projectRoot 'Builds\NativeOnline\Moniqi.Native.dll');IsEnabled=$true})
    Must-Throw { Assert-Profile $c $allowedPaths }
}
Pass 'Unknown load path refused even when disabled' {
    $c = Fresh-Config; $c.DevPluginLoadLocations = @(Read-DalamudList $c.DevPluginLoadLocations 'locations') + @([pscustomobject]@{Path='E:\unknown\Other.dll';IsEnabled=$false})
    Must-Throw { Assert-Profile $c $allowedPaths }
}
Pass 'Unknown profile plugin refused even when disabled' {
    $c = Fresh-Config; $c.DefaultProfile.Plugins = @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins') + @([pscustomobject]@{InternalName='Other';IsEnabled=$false})
    Must-Throw { Assert-Profile $c $allowedPaths }
}
Pass 'Practice entry must remain enabled in location and default profile' {
    $c = Fresh-Config; @(Read-DalamudList $c.DevPluginLoadLocations 'locations' | Where-Object Path -EQ $allowedPaths[4])[0].IsEnabled=$false
    Must-Throw { Assert-Profile $c $allowedPaths }
    $c = Fresh-Config; @(Read-DalamudList $c.DefaultProfile.Plugins 'plugins' | Where-Object InternalName -EQ 'Moniqi.Practice')[0].IsEnabled=$false
    Must-Throw { Assert-Profile $c $allowedPaths }
}
Pass 'Partial one-module enumeration refused; complete-shaped result accepted' {
    Must-Throw { Get-VerifiedGameModules ([pscustomobject]@{Modules=@([pscustomobject]@{ModuleName='ffxiv_dx11.exe'})}) }
    $rows = @(Get-VerifiedGameModules ([pscustomobject]@{Modules=@('ffxiv_dx11.exe','ntdll.dll','kernel32.dll' | ForEach-Object {[pscustomobject]@{ModuleName=$_}})}))
    if ($rows.Count -ne 3) { throw 'Module fixture mismatch' }
}
$practiceFiles = @{
    'AnoMech.Relay.dll'='E5EC41803192A655CB07E0479D904F4F8E7F8FB28B6A8C4C9463E2E4F710C256'
    'LICENSE.AnoMech.md'='8486A10C4393CEE1C25392769DDD3B2D6C242D6EC7928E1414EFFF7DFB2F07EF'
    'Moniqi.Practice.deps.json'='7DAAEF904A94B3885856F637163BD5D655650785F2080254F72E465B4991B625'
    'Moniqi.Practice.dll'='6933286328B622088694016C7BA04E534378571A8727670A645E58B202E33390'
    'Moniqi.Practice.json'='FB2B1500423FF365B59C7EDB09C71B8F2641C5D14EF69DF5B2F1B6B735EA2F01'
    'NAudio.Core.dll'='FCF493FC47A2F478A65303886B975FBDBF714CBB1F2D79F7FCE97E4BB16B01A8'
    'NAudio.WinMM.dll'='749A01EBBB5EDD8B1A03C5263B04DE6ACADECF52E4CC84D7412BC6E93F180958'
    'NOTICE.txt'='A72DBE5E8ECA127BB31A4F5977712EDD9413AE5B6A31D2BCEC6688D5FF639745'
    'NVorbis.dll'='D4FD7A6A7B8672B30F77DE08C0256DBCBD0D3EEE07B78554EBCE97741AA7A819'
}
Pass 'Actual frozen Practice files/version/API pass read-only verification' { Assert-FrozenLocalDeployment (Join-Path $projectRoot 'Builds\NativePractice') $practiceFiles 'Moniqi.Practice' '0.8.6.0' }
Pass 'Wrong frozen hash refused without file changes' {
    $bad = $practiceFiles.Clone(); $bad['Moniqi.Practice.dll'] = '0' * 64
    Must-Throw { Assert-FrozenLocalDeployment (Join-Path $projectRoot 'Builds\NativePractice') $bad 'Moniqi.Practice' '0.8.6.0' }
}
Write-Output "Loader: $checks checks passed; validation functions and in-memory fixtures only. No injector, elevation, config write or game mutation."
