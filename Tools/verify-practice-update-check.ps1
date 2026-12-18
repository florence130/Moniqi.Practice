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
if ($published.tataruHelperRelease) {
    $feedText = [IO.File]::ReadAllText((Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName))
    $parsed = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
    Assert ($parsed.pluginHash -eq $embedded.pluginHash -and $parsed.pluginGameVersion -eq 'any' -and $parsed.revision -gt $published.revision) 'The 1.0 console selects the bundled cross-date package'
    $old = $published.currentConsoleRelease
    Assert ($published.pluginGameVersion -eq $embedded.gameVersion -and $old.files.'Moniqi.Practice.dll' -eq $published.files.'Moniqi.Practice.dll' -and $old.pluginGameVersion -eq 'any' -and $old.consoleHash -eq $parsed.consoleHash -and $old.consoleZipHash -eq $parsed.consoleZipHash -and $old.consoleZipUrl -eq $parsed.consoleZipUrl) 'Both 0.x readers retain their original plugin identities and the newer updater offers the 1.0 console'
    $legacyJson = [string]($old | ConvertTo-Json -Depth 8)
    Assert ($null -eq $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($legacyJson.psobject.BaseObject))) 'A 0.x release cannot be selected for a new install'
    $published = $published.tataruHelperRelease
}
$entry = Join-Path $feed $fileName
function Offer { $published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $entry -Encoding UTF8 }
function Inspect([bool]$looks) { $method.Invoke($probe, @($game.psobject.BaseObject, '', $looks)).GetAwaiter().GetResult() }
$published.revision++; $published.gameHash = (Get-FileHash -LiteralPath $game).Hash; Offer
$full = Inspect $true
Assert ($full.Contains('塔塔露帮手插件 '+$embedded.version) -and $full.Contains('卫月 '+$embedded.frameworkVersion)) 'Reports the practice and framework versions'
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
Assert ($basic -eq $full -and !$basic.Contains('Penumbra') -and !$basic.Contains('Glamourer')) 'Legacy appearance selection is ignored'
Assert (!(Test-Path $profileDir) -and !(Test-Path $downloadDir)) 'Inspecting does not create the profile or cache'
$published | Add-Member -Force -NotePropertyName appearance -NotePropertyValue @{Penumbra=@{version='9.1.0.0';sha256='bad'}}; Offer
Assert ((Inspect $true) -eq $basic) 'Obsolete appearance metadata is ignored'
$published.PSObject.Properties.Remove('appearance'); Offer
$published.gameHash = 'F' * 64; Offer
Assert ((Inspect $false).Contains('文件与版本')) 'Wrong game image is identified'
[IO.File]::WriteAllText($ver, '2099.01.01.0000.0000')
Assert ((Inspect $false).Contains('没有适配游戏')) 'Unknown game build is reported'
# Seed the isolated profile from the actual plugin archive. All later checks use the same
# updater and the customized manifest that the launcher will see after installation.
$published = Get-Content (Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName) -Raw -Encoding UTF8 | ConvertFrom-Json
if ($published.tataruHelperRelease) { $published = $published.tataruHelperRelease }
[IO.File]::WriteAllText($ver, $embedded.gameVersion)
$published.gameHash = (Get-FileHash -LiteralPath $game).Hash
$published.revision++
Offer
$package = Join-Path $bundle 'tataruhelper.zip'
Copy-Item -LiteralPath (Join-Path $releaseDir 'tataruhelper.zip') -Destination $package
$fromBundle = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
$installPlugin = $installerType.GetMethod('InstallPlugin', $instance)
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
$installerType.GetMethod('SaveInstalledRelease', $static).Invoke($null, @($profileDir.psobject.BaseObject, $embedded.psobject.BaseObject))
$pluginFolder = Join-Path $profileDir ('installedPlugins/tataruhelper/' + $embedded.version)
$manifest = Join-Path $pluginFolder 'tataruhelper.json'
$binary = Join-Path $pluginFolder 'tataruhelper.dll'
function FileState([string]$path) { (Get-FileHash -LiteralPath $path).Hash + '/' + (Get-Item -LiteralPath $path).LastWriteTimeUtc.Ticks }
$binaryBefore = FileState $binary
$manifestBefore = FileState $manifest
$workingId = (Get-Content $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).WorkingPluginId
$repo = $embedded.pluginRepository
if (!$repo) { $repo = 'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json' }
$config = Join-Path $profileDir 'dalamudConfig.json'
$metadata = Get-Content -Raw -LiteralPath $manifest -Encoding UTF8 | ConvertFrom-Json
Assert ($metadata.InstalledFromUrl -eq $repo) 'Install records the Dalamud repository independently from the ZIP URL'
$metadata.InstalledFromUrl = 'https://example.org/previous/tataruhelper.zip'
$metadata | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifest -Encoding UTF8
[IO.File]::WriteAllText($config, '{"ThirdRepoList":{"$type":"saved-type","$values":[{"Url":"https://example.org/keep","IsEnabled":false}]},"PreviousSetting":null,"Counter":9223372036854775806}')
Assert ((Inspect $false).Contains('卫月的塔塔露帮手插件仓库')) 'Check detects a missing repository in an existing profile'
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
$migrated = Get-Content $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
$rawConfig = [IO.File]::ReadAllText($config)
$settings = $rawConfig | ConvertFrom-Json
Assert (($migrated.InstalledFromUrl -eq $repo) -and ($migrated.WorkingPluginId -eq $workingId) -and ((FileState $binary) -eq $binaryBefore)) 'Repair migrates the local manifest while preserving plugin identity and bytes'
Assert (($settings.ThirdRepoList.'$type' -eq 'saved-type') -and ($settings.ThirdRepoList.'$values'.Count -eq 2) -and ($settings.ThirdRepoList.'$values'[0].IsEnabled -eq $false) -and ($settings.ThirdRepoList.'$values'[1].Url -eq $repo) -and $settings.ThirdRepoList.'$values'[1].IsEnabled -and ($null -eq $settings.PreviousSetting) -and $rawConfig.Contains('9223372036854775806')) 'Repair preserves typed lists, other repositories, JSON null and large integers'
$configState = FileState $config
$manifestBefore = FileState $manifest
$installPlugin.Invoke($fromBundle, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert (((FileState $config) -eq $configState) -and ((FileState $manifest) -eq $manifestBefore) -and !(Inspect $false).Contains('卫月的塔塔露帮手插件仓库')) 'Repeat repair leaves configuration unchanged and clears the pending update'
$label = '塔塔露帮手插件 ' + $embedded.version
Assert (!(Inspect $false).Contains($label)) 'Feed revision alone keeps the installed plugin current'
$originalMetadata = $published.files.'tataruhelper.json'
$published.files.'tataruhelper.json' = 'F' * 64; Offer
Assert ((Inspect $false).Contains($label)) 'Changed publisher plugin manifest requires an update at the same assembly version'
$published.files.'tataruhelper.json' = $originalMetadata; Offer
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
$published.files.'tataruhelper.json' = 'F' * 64
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $feed ($published.gameVersion + '.json')) -Encoding UTF8
Assert (!(Inspect $true).Contains($label)) 'An older matching feed for a new date cannot roll back a newer usable installed release'
$published.gameHash = 'E' * 64
$published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $feed ($published.gameVersion + '.json')) -Encoding UTF8
Assert ((Inspect $false) -eq $alias) 'A mismatched feed preserves a usable cross-date installation'
[IO.File]::AppendAllText($game, 'No local match')
Assert ((Inspect $false).Contains('文件与版本')) 'A conflicting exact-date feed is reported when no installed image matches'

# Zero-setup clean-machine checks: single-drive C: cache fallback, launcher config seeding, mirror fallback URLs, and console self-update.
$resolveCache = $installerType.GetMethod('ResolveCachePath', $static)
$localDataFixture = [string](Join-Path $work 'LocalAppData\Moniqi\Console')
$singleDriveCache = $resolveCache.Invoke($null, @([object[]]@('', 'C:\', 'C:\', [string[]]@('C:\'), $localDataFixture.psobject.BaseObject)))
Assert ($singleDriveCache -eq (Join-Path $localDataFixture 'Cache')) 'Single-drive C: PC falls back cleanly to LocalApplicationData cache without crashing'
$multiDriveCache = $resolveCache.Invoke($null, @([object[]]@('', 'C:\', 'C:\', [string[]]@('C:\', 'D:\'), $localDataFixture.psobject.BaseObject)))
Assert ($multiDriveCache.StartsWith('D:\MoniqiCache\', [StringComparison]::OrdinalIgnoreCase)) 'Multi-drive PC automatically places cache on a non-OS data drive'
$fDriveCache = $resolveCache.Invoke($null, @([object[]]@('', 'C:\', 'D:\', [string[]]@('C:\', 'D:\', 'F:\'), $localDataFixture.psobject.BaseObject)))
Assert ($fDriveCache.StartsWith('F:\MoniqiCache\', [StringComparison]::OrdinalIgnoreCase)) 'F: drive remains preferred when available'

$ensureLauncherCfg = $installerType.GetMethod('EnsureLauncherConfig', $static)
$cfgProfile = [string](Join-Path $work 'launcher-cfg-profile')
$fakeGameRoot = [string](Join-Path $work 'FakeCNClient')
$fakeGameExe = [string](Join-Path $fakeGameRoot 'game\ffxiv_dx11.exe')
New-Item -ItemType Directory -Path (Split-Path $fakeGameExe) -Force | Out-Null
[IO.File]::WriteAllText($fakeGameExe, 'stub')
New-Item -ItemType Directory -Path $cfgProfile -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $cfgProfile 'launcherConfigV3.json'), '{"SelectedServer":2,"InGameAddonEnabled":false}')
$ensureLauncherCfg.Invoke($null, @($cfgProfile.psobject.BaseObject, $fakeGameExe.psobject.BaseObject)) | Out-Null
$seededCfg = Get-Content -Raw -LiteralPath (Join-Path $cfgProfile 'launcherConfigV3.json') -Encoding UTF8 | ConvertFrom-Json
Assert ($seededCfg.GamePath -eq $fakeGameRoot -and $seededCfg.InGameAddonEnabled -eq $true -and $seededCfg.InGameAddonLoadMethod -eq 'EntryPoint' -and $seededCfg.LauncherLanguage -eq 'SimplifiedChinese' -and $seededCfg.SelectedServer -eq 2) 'Launcher config auto-seeds GamePath and Dalamud EntryPoint while preserving user preferences'

$candidateUrlsMethod = $installerType.GetMethod('CandidateDownloadUrls', $static)
$ghCandidates = @($candidateUrlsMethod.Invoke($null, @(,[string[]]@(
    'https://github.com/florence130/Moniqi.Practice/releases/download/v0.8.7.0/Moniqi.Practice.zip',
    'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/packages/abc/tataruhelper.zip'
))))
Assert ($ghCandidates.Count -ge 5 -and $ghCandidates[0].StartsWith('https://github.com/') -and $ghCandidates[1].StartsWith('https://raw.githubusercontent.com/') -and ($ghCandidates | Where-Object { $_ -like 'https://fastly.jsdelivr.net/*' }).Count -eq 1 -and ($ghCandidates | Where-Object { $_ -like 'https://ghfast.top/*' }).Count -ge 2) 'GitHub URLs expand with HTTPS feed and mirror fallbacks in priority order'
$cnDirectCandidates = @($candidateUrlsMethod.Invoke($null, @(,[string[]]@('https://aonyx.ffxiv.wang/File/Get/latest.7z'))))
Assert ($cnDirectCandidates.Count -eq 1 -and $cnDirectCandidates[0] -eq 'https://aonyx.ffxiv.wang/File/Get/latest.7z') 'Non-GitHub CN CDN URLs are not rewritten through GitHub mirrors'

$liveOffer = Get-Content (Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName) -Raw -Encoding UTF8 | ConvertFrom-Json
if ($liveOffer.tataruHelperRelease) { $liveOffer = $liveOffer.tataruHelperRelease }
$liveOfferJson = [string]($liveOffer | ConvertTo-Json -Depth 8)
$parsedLiveOffer = $releaseType.GetMethod('Parse', $static).Invoke($null, @($liveOfferJson.psobject.BaseObject))
$consoleUpdateAvailable = $installerType.GetMethod('ConsoleUpdateAvailable', $static)
$applyConsoleUpdate = $installerType.GetMethod('ApplyConsoleUpdateToDirectory', $instance)
Assert (-not $consoleUpdateAvailable.Invoke($null, @($desktop.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject))) 'Current console executable matches published consoleHash'
$selfUpdateTarget = (New-Item -ItemType Directory -Path (Join-Path $work 'self-update-console')).FullName
$oldConsoleExe = [string](Join-Path $selfUpdateTarget 'MoniqiConsole.exe')
[IO.File]::WriteAllText($oldConsoleExe, 'older console binary fixture')
Assert ([bool]$consoleUpdateAvailable.Invoke($null, @($oldConsoleExe.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject))) 'Outdated console executable is detected for self-update'
$selfUpdater = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $selfUpdateTarget.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject))
$localFeedPath = [string](Join-Path $BuildRoot 'practice-updates')
$applyConsoleUpdate.Invoke($selfUpdater, @($selfUpdateTarget.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject, $localFeedPath.psobject.BaseObject, [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert (((Get-FileHash -LiteralPath $oldConsoleExe).Hash -eq (Get-FileHash -LiteralPath $desktop).Hash) -and (-not $consoleUpdateAvailable.Invoke($null, @($oldConsoleExe.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject))) -and @(Get-ChildItem -LiteralPath $selfUpdateTarget -Filter '*.old.bak').Count -eq 0) 'Console self-update extracts verified bundle in place and cleans backup files'

$olderBootFolder = (New-Item -ItemType Directory -Path (Join-Path $profileDir 'installedPlugins/tataruhelper/0.8.0.0')).FullName
$olderManifestPath = Join-Path $olderBootFolder 'tataruhelper.json'
$olderDllPath = Join-Path $olderBootFolder 'tataruhelper.dll'
[IO.File]::WriteAllText($olderManifestPath, '{"InternalName":"tataruhelper","AssemblyVersion":"0.8.0.0"}')
[IO.File]::WriteAllText($olderDllPath, 'stale shadow-copied boot dll')
$olderManifestState = FileState $olderManifestPath
$installPlugin.Invoke($reuse, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
Assert (((Get-FileHash -LiteralPath $olderDllPath).Hash -eq (Get-FileHash -LiteralPath $binary).Hash) -and ((FileState $olderManifestPath) -eq $olderManifestState)) 'Plugin update syncs unlocked binaries into older Dalamud boot folders for in-game hot reload while preserving old manifest'

if ($legacyJson) {
    $oldProfile = [string](Join-Path $work 'upgrade-profile')
    $oldLoader = Join-Path $oldProfile 'installedPlugins/Moniqi.Practice'
    $oldVersion = (New-Item -ItemType Directory -Path (Join-Path $oldLoader $old.version) -Force).FullName
    [IO.File]::WriteAllText((Join-Path $oldProfile 'moniqi-release.json'), $legacyJson)
    $oldId = [guid]::NewGuid().ToString('D')
    [IO.File]::WriteAllText((Join-Path $oldVersion 'Moniqi.Practice.json'), ('{"InternalName":"Moniqi.Practice","WorkingPluginId":"' + $oldId + '","Disabled":true}'))
    $oldConfig = (New-Item -ItemType Directory -Path (Join-Path $oldProfile 'pluginConfigs/Moniqi.Practice') -Force).FullName
    [IO.File]::WriteAllText(($oldConfig + '.json'), '{"$type":"AnoMech.Configuration, Moniqi.Practice","Counter":9223372036854775806,"Note":"Moniqi.Practice"}')
    [IO.File]::WriteAllText((Join-Path $oldConfig 'dragonsong-practice-v1.json'), '{"progress":7}')
    [IO.File]::WriteAllText((Join-Path $oldConfig 'pending.json'), 'do not migrate')
    $upgrade = $installerType.GetConstructors($instance)[0].Invoke(@($oldProfile.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
    $installPlugin.Invoke($upgrade, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
    $newLoader = Join-Path $oldProfile ('installedPlugins/tataruhelper/' + $embedded.version)
    $upgraded = Get-Content (Join-Path $newLoader 'tataruhelper.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $newConfig = Join-Path $oldProfile 'pluginConfigs/tataruhelper'
    Assert ($upgraded.WorkingPluginId -eq $oldId -and $upgraded.Disabled -and $upgraded.Name -ceq '塔塔露帮手' -and $upgraded.InternalName -ceq 'tataruhelper' -and !(Test-Path $oldLoader)) 'Only the new plugin is discoverable and retains the prior identity and disabled flag'
    Assert ([IO.File]::ReadAllText(($newConfig + '.json')) -ceq '{"$type":"AnoMech.Configuration, tataruhelper","Counter":9223372036854775806,"Note":"Moniqi.Practice"}' -and [IO.File]::ReadAllText((Join-Path $newConfig 'dragonsong-practice-v1.json')) -ceq '{"progress":7}' -and !(Test-Path (Join-Path $newConfig 'pending.json'))) 'Upgrade migrates only the configuration type and known progress file'
    Assert ((Test-Path ($oldConfig + '.json')) -and @(Get-ChildItem (Join-Path $oldProfile 'moniqi-install') -Directory -Filter 'legacy-*').Count -eq 1) 'Original configuration and retired plugin remain recoverable'
    $installerType.GetMethod('SaveInstalledRelease', $static).Invoke($null, @($oldProfile.psobject.BaseObject, $embedded.psobject.BaseObject))
    [IO.File]::WriteAllText(($newConfig + '.json'), '{"changed":true}')
    $installPlugin.Invoke($upgrade, @('', [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
    Assert ([IO.File]::ReadAllText(($newConfig + '.json')) -ceq '{"changed":true}') 'Repeat installation preserves edited 1.0 settings'
}

[ordered]@{desktop=(Get-FileHash $desktop).Hash; checks=$checks; count=$checks.Count} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $work 'results.json') -Encoding UTF8
Write-Output "$($checks.Count) automatic-version checks passed."
