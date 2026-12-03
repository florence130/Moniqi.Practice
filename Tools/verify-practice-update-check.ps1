param([Parameter(Mandatory)][string]$BuildRoot, [Parameter(Mandatory)][string]$WorkRoot)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a new fixture directory.' }
$releaseDir = Join-Path $BuildRoot 'PracticeConsole'
$desktop = Join-Path $releaseDir 'MoniqiConsole.exe'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $desktop).Path)
$static = [Reflection.BindingFlags]'Static, NonPublic'
$instance = [Reflection.BindingFlags]'Instance, NonPublic'
$releaseType = $assembly.GetType('Moniqi.Desktop.ReleaseInfo', $true)
$installerType = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$embedded = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
# Exercise the local fixture feed, including when the shipped console embeds a remote URL.
$embedded.updateBaseUrl = ''
$method = $installerType.GetMethod('CheckAvailable', $instance)
$checks = New-Object 'Collections.Generic.List[string]'
function Assert([bool]$condition, [string]$label) { if (!$condition) { throw $label }; $checks.Add($label) }
$work = (New-Item -ItemType Directory -Path $WorkRoot).FullName
$bundle = (New-Item -ItemType Directory -Path (Join-Path $work 'PracticeConsole')).FullName
$feed = (New-Item -ItemType Directory -Path (Join-Path $work 'practice-updates')).FullName
$profileDir = Join-Path $work 'profile'
$downloadDir = Join-Path $work 'cache'
$probe = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
$game = Join-Path $work 'ffxiv_dx11.exe'; [IO.File]::WriteAllText($game, 'Version check fixture. This file is never executed.')
$ver = Join-Path $work 'ffxivgame.ver'; [IO.File]::WriteAllText($ver, $embedded.gameVersion)
$fileName = $embedded.gameVersion + '.json'
$published = Get-Content (Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName) -Raw -Encoding UTF8 | ConvertFrom-Json
if ($published.currentConsoleRelease) {
    $feedText = [IO.File]::ReadAllText((Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName))
    $parsed = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
    $legacyZip = Join-Path $BuildRoot 'Moniqi.Practice-legacy-console.zip'
    Assert ($parsed.pluginHash -eq $embedded.pluginHash -and $parsed.pluginGameVersion -eq 'any' -and $parsed.revision -gt $published.revision) 'The new console selects the same cross-date package as the Windows distribution'
    Assert ($published.pluginHash -eq (Get-FileHash $legacyZip).Hash -and $published.pluginGameVersion -eq $embedded.gameVersion -and $published.files.'Moniqi.Practice.dll' -eq $parsed.files['Moniqi.Practice.dll']) 'The legacy download has its own digest, exact game date and the identical plugin DLL'
    $published = $published.currentConsoleRelease
}
$entry = Join-Path $feed $fileName
function Offer { $published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $entry -Encoding UTF8 }
function Inspect([bool]$looks) { $method.Invoke($probe, @($game.psobject.BaseObject, '', $looks)).GetAwaiter().GetResult() }
$published.revision++; $published.gameHash = (Get-FileHash -LiteralPath $game).Hash; Offer
$full = Inspect $true
Assert ($full.Contains('Moniqi.Practice '+$embedded.version) -and $full.Contains('卫月 '+$embedded.frameworkVersion) -and $full.Contains('Penumbra '+$published.appearance.Penumbra.version) -and $full.Contains('Glamourer '+$published.appearance.Glamourer.version)) 'Reports each selected component and the release versions'
Assert ($full.Contains('练习暂不可用')) 'A diagnostic package identifies the missing client qualification before installation'
$referenceHash = $published.keepaliveReferenceHash
$published.keepaliveReferenceHash = $published.gameHash; Offer
Assert (!(Inspect $false).Contains('练习暂不可用')) 'A matching executable identity accepts the same heartbeat reference'
$published.keepaliveReferenceHash = 'bad'; Offer
$rejected = $false
try { Inspect $false | Out-Null } catch { $rejected = $_.Exception.GetBaseException().Message.Contains('心跳配置') }
Assert $rejected 'Malformed compatibility metadata is rejected'
$published.PSObject.Properties.Remove('keepaliveReferenceHash'); Offer
Assert (!(Inspect $false).Contains('练习暂不可用')) 'Older release manifests remain readable without a qualification stamp'
$published | Add-Member -NotePropertyName keepaliveReferenceHash -NotePropertyValue $referenceHash; Offer
$basic = Inspect $false
Assert (!$basic.Contains('Penumbra') -and !$basic.Contains('Glamourer')) 'Optional appearance packages follow the checkbox'
Assert (!(Test-Path $profileDir) -and !(Test-Path $downloadDir)) 'Inspecting does not create the profile or cache'
$published.appearance.Penumbra.version = '9.1.0.0'; Offer
Assert ((Inspect $true).Contains('Penumbra 9.1.0.0')) 'A feed change updates the required appearance version without a new console'
$published.appearance.Penumbra.sha256 = 'bad'; Offer
$rejected = $false
try { Inspect $true | Out-Null } catch { $rejected = $_.Exception.GetBaseException().Message.Contains('校验值') }
Assert $rejected 'Invalid dependency hash is rejected'
$published.PSObject.Properties.Remove('appearance'); Offer
Assert ((Inspect $true).Contains('Penumbra 1.7.2.4')) 'Existing releases use their original appearance defaults'
$published.gameHash = 'F' * 64; Offer
Assert ((Inspect $false).Contains('文件与版本')) 'Wrong game image is identified'
[IO.File]::WriteAllText($ver, '2099.01.01.0000.0000')
Assert ((Inspect $false).Contains('没有适配游戏')) 'Unknown game build is reported'
# Seed the isolated profile from the actual plugin archive. All later checks use the same
# updater and the customized manifest that the launcher will see after installation.
$published = Get-Content (Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName) -Raw -Encoding UTF8 | ConvertFrom-Json
if ($published.currentConsoleRelease) { $published = $published.currentConsoleRelease }
[IO.File]::WriteAllText($ver, $embedded.gameVersion)
$published.gameHash = (Get-FileHash -LiteralPath $game).Hash
$published.revision++
Offer
$package = Join-Path $bundle 'Moniqi.Practice.zip'
Copy-Item -LiteralPath (Join-Path $releaseDir 'Moniqi.Practice.zip') -Destination $package
$fromBundle = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
$installPlugin = $installerType.GetMethod('InstallPlugin', $instance)
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
$installerType.GetMethod('SaveInstalledRelease', $static).Invoke($null, @($profileDir.psobject.BaseObject, $embedded.psobject.BaseObject))
$pluginFolder = Join-Path $profileDir ('installedPlugins/Moniqi.Practice/' + $embedded.version)
$manifest = Join-Path $pluginFolder 'Moniqi.Practice.json'
$binary = Join-Path $pluginFolder 'Moniqi.Practice.dll'
function FileState([string]$path) { (Get-FileHash -LiteralPath $path).Hash + '/' + (Get-Item -LiteralPath $path).LastWriteTimeUtc.Ticks }
$binaryBefore = FileState $binary
$manifestBefore = FileState $manifest
$workingId = (Get-Content $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).WorkingPluginId
$repo = $embedded.pluginRepository
if (!$repo) { $repo = 'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json' }
$config = Join-Path $profileDir 'dalamudConfig.json'
$metadata = Get-Content -Raw -LiteralPath $manifest -Encoding UTF8 | ConvertFrom-Json
Assert ($metadata.InstalledFromUrl -eq $repo) 'Install records the Dalamud repository independently from the ZIP URL'
$metadata.InstalledFromUrl = 'https://example.org/previous/Moniqi.Practice.zip'
$metadata | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifest -Encoding UTF8
[IO.File]::WriteAllText($config, '{"ThirdRepoList":{"$type":"saved-type","$values":[{"Url":"https://example.org/keep","IsEnabled":false}]},"PreviousSetting":null,"Counter":9223372036854775806}')
Assert ((Inspect $false).Contains('卫月的 Moniqi 插件仓库')) 'Check detects a missing repository in an existing profile'
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
$migrated = Get-Content $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
$rawConfig = [IO.File]::ReadAllText($config)
$settings = $rawConfig | ConvertFrom-Json
Assert (($migrated.InstalledFromUrl -eq $repo) -and ($migrated.WorkingPluginId -eq $workingId) -and ((FileState $binary) -eq $binaryBefore)) 'Repair migrates the local manifest while preserving plugin identity and bytes'
Assert (($settings.ThirdRepoList.'$type' -eq 'saved-type') -and ($settings.ThirdRepoList.'$values'.Count -eq 2) -and ($settings.ThirdRepoList.'$values'[0].IsEnabled -eq $false) -and ($settings.ThirdRepoList.'$values'[1].Url -eq $repo) -and $settings.ThirdRepoList.'$values'[1].IsEnabled -and ($null -eq $settings.PreviousSetting) -and $rawConfig.Contains('9223372036854775806')) 'Repair preserves typed lists, other repositories, JSON null and large integers'
$configState = FileState $config
$manifestBefore = FileState $manifest
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert (((FileState $config) -eq $configState) -and ((FileState $manifest) -eq $manifestBefore) -and !(Inspect $false).Contains('卫月的 Moniqi 插件仓库')) 'Repeat repair leaves configuration unchanged and clears the pending update'
$label = 'Moniqi.Practice ' + $embedded.version
Assert (!(Inspect $false).Contains($label)) 'Feed revision alone keeps the installed plugin current'
$published.appearance.Penumbra.version = '9.1.0.0'; Offer
$pending = Inspect $true
Assert ($pending.Contains('Penumbra 9.1.0.0') -and !$pending.Contains($label)) 'Appearance dependency update leaves the installed practice plugin current'
$originalMetadata = $published.files.'Moniqi.Practice.json'
$published.files.'Moniqi.Practice.json' = 'F' * 64; Offer
Assert ((Inspect $false).Contains($label)) 'Changed publisher plugin manifest requires an update at the same assembly version'
$published.files.'Moniqi.Practice.json' = $originalMetadata; Offer
$offer = $releaseType.GetMethod('Parse', $static).Invoke($null, @([IO.File]::ReadAllText($entry)))
$offer.pluginUrl = ''
$emptyBundle = Join-Path $work 'empty-package-directory'
$reuse = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $emptyBundle.psobject.BaseObject, $offer.psobject.BaseObject))
$installPlugin.Invoke($reuse, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert ((FileState $binary) -eq $binaryBefore -and (FileState $manifest) -eq $manifestBefore) 'An unchanged plugin installs without a package and preserves the original files'
$notice = Join-Path $pluginFolder 'NOTICE.txt'
[IO.File]::WriteAllText($notice, 'Corrupt fixture copy')
Assert ((Inspect $false).Contains($label)) 'A damaged installed file requires repair'
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert ((Get-FileHash -LiteralPath $notice).Hash -eq $published.files.'NOTICE.txt' -and !(Inspect $false).Contains($label)) 'Repair from the verified package restores the file and clears the update'
Assert ((Get-Content $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).WorkingPluginId -eq $workingId) 'Repair preserves the launcher plugin identity'
# The release feed has no entry for the second label. Only the identical image may reuse this package.
[IO.File]::WriteAllText($ver, '2099.01.01.0000.0000')
$record = Join-Path $profileDir 'moniqi-release.json'
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $record -Encoding UTF8
$alias = Inspect $false
Assert (!$alias.Contains('没有适配游戏') -and !$alias.Contains($label) -and $alias.Contains('练习暂不可用')) 'Date-only change reuses an installed cross-date plugin and preserves practice availability'
[IO.File]::AppendAllText($game, 'Changed executable')
Assert ((Inspect $false).Contains('没有适配游戏')) 'A different executable cannot inherit the previous release through a new date'
[IO.File]::WriteAllText($game, 'Version check fixture. This file is never executed.')
$published.PSObject.Properties.Remove('pluginGameVersion')
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $record -Encoding UTF8
Assert ((Inspect $false).Contains('没有适配游戏')) 'A legacy package with an exact-date manifest cannot be reused for another date'
$published | Add-Member -NotePropertyName pluginGameVersion -NotePropertyValue 'any'
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $record -Encoding UTF8
$published.gameVersion = '2099.01.01.0000.0000'
$published.revision--
$published.appearance.Penumbra.version = '8.0.0.0'
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $feed ($published.gameVersion + '.json')) -Encoding UTF8
Assert ((Inspect $true).Contains('Penumbra 9.1.0.0')) 'An older matching feed for a new date cannot roll back a newer usable installed release'
$published.gameHash = 'E' * 64
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $feed ($published.gameVersion + '.json')) -Encoding UTF8
Assert ((Inspect $false).Contains('文件与版本')) 'A conflicting exact-date feed is reported instead of silently selecting an old release'
[ordered]@{desktop=(Get-FileHash $desktop).Hash; checks=$checks; count=$checks.Count} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $work 'results.json') -Encoding UTF8
Write-Output "$($checks.Count) automatic-version checks passed."
