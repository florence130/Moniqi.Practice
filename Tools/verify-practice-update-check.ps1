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
if ($embedded.version -eq '1.0.5.0') {
    $startupTheme = $assembly.GetType('Moniqi.Desktop.ConsoleWindow', $true).GetMethod('StartupTheme', $static)
    $preferences = [Activator]::CreateInstance($assembly.GetType('Moniqi.Desktop.Preferences', $true))
    foreach ($index in 0..3) {
        $preferences.theme = $index
        Assert ($startupTheme.Invoke($null, @($preferences)) -eq 4) "Pre-upgrade theme $index receives the Christmas default"
    }
    $preferences.christmasThemeApplied = $true
    foreach ($index in -1..5) {
        $preferences.theme = $index
        $expected = [Math]::Max(0, [Math]::Min(4, $index))
        Assert ($startupTheme.Invoke($null, @($preferences)) -eq $expected) "The next launch honors saved theme $index within bounds"
    }
}
$work = (New-Item -ItemType Directory -Path $WorkRoot).FullName
$bundle = (New-Item -ItemType Directory -Path (Join-Path $work 'PracticeConsole')).FullName
$feed = (New-Item -ItemType Directory -Path (Join-Path $work 'practice-updates')).FullName
$profileDir = Join-Path $work 'profile'
$downloadDir = Join-Path $work 'cache'
$probe = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $bundle.psobject.BaseObject, $embedded.psobject.BaseObject))
$game = Join-Path $work 'ffxiv_dx11.exe'; [IO.File]::WriteAllText($game, 'Version check fixture. This file is never executed.')
$ver = Join-Path $work 'ffxivgame.ver'; [IO.File]::WriteAllText($ver, $embedded.gameVersion)
$fileName = $embedded.gameVersion + '.json'
$rootEntry = Join-Path (Join-Path $BuildRoot 'practice-updates') $fileName
$officialEntry = Join-Path (Join-Path $BuildRoot 'practice-updates/desktop') $fileName
$sourceEntry = if (Test-Path $officialEntry) { $officialEntry } else { $rootEntry }
$feedText = [IO.File]::ReadAllText($sourceEntry)
$published = $feedText | ConvertFrom-Json
$parsed = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
Assert ($parsed.pluginHash -eq $embedded.pluginHash -and $parsed.pluginGameVersion -eq 'any' -and $parsed.revision -eq $embedded.revision) 'The desktop selects the frozen cross-date package'
$displayVersion = $assembly.GetType('Moniqi.Desktop.UpdateInspection').GetMethod('Display', $static).Invoke($null, @($embedded.version))
Assert ((Get-Content -LiteralPath (Join-Path $releaseDir '首次使用.txt') -Encoding UTF8 -TotalCount 1).Contains(" $displayVersion ")) 'The bundled player guide identifies the same desktop patch'
$fullBundleTransition = $embedded.version -eq '1.0.3.2' -and $embedded.previousConsoleVersion -eq '1.0.3.1'
if ($fullBundleTransition) {
    Assert ($null -eq $parsed.previousConsoleVersion -and $null -eq $published.previousConsoleVersion) 'The old updater must redirect to the complete 1.0.3.2 bundle'
} else {
    Assert ($parsed.previousConsoleVersion -and $parsed.previousConsoleVersion -eq $embedded.previousConsoleVersion -and
        $parsed.latestSourceConsoleVersion -eq $embedded.latestSourceConsoleVersion) 'The feed and embedded descriptor declare the same supported desktop sources'
}
Assert (!$published.currentConsoleRelease -and !$published.tataruHelperRelease) 'The feed contains no legacy updater'
if (Test-Path $officialEntry) {
    if ($embedded.version -eq '1.0.3.0') {
        Assert ($embedded.previousConsoleVersion -ceq '1.0.2.0' -and (Get-FileHash $officialEntry).Hash -eq (Get-FileHash $rootEntry).Hash) 'The last pre-policy reader gets the exact 1.0.3 manifest'
    } else {
        $expectedTag = 'v' + $embedded.version
        if ($embedded.version -eq '1.0.3.1') {
            Assert ($embedded.previousConsoleVersion -ceq '1.0.3.0' -and (Get-FileHash $officialEntry).Hash -eq (Get-FileHash $rootEntry).Hash) 'Both readers see the replacement asset hashes'
            $expectedTag = 'v1.0.3.0'
        } else {
            Assert (!(Test-Path $rootEntry)) 'Subsequent releases are outside the pre-policy reader path'
            if ($embedded.version -eq '1.0.3.2') {
                Assert $fullBundleTransition 'The first independent patch records 1.0.3.1 as its historical predecessor'
            }
        }
        $prefix = 'https://github.com/florence130/Moniqi.Practice/releases/download/' + $expectedTag + '/'
        Assert ($published.consoleZipUrl -ceq ($prefix + 'Moniqi-Practice-Windows.zip') -and $published.pluginUrl -ceq ($prefix + 'tataruhelper.zip') -and $published.soilPlugin.pluginUrl -ceq ($prefix + 'tataruhelper-soil.zip')) 'All three published URLs use the expected release tag'
        $tag = $assembly.GetType('Moniqi.Desktop.GitHubReleaseNews').GetMethod('PackageTag', $static).Invoke($null, @($parsed))
        Assert ($tag -ceq $expectedTag) 'News opens the release page matching the downloads'
        $shown = $assembly.GetType('Moniqi.Desktop.UpdateInspection').GetMethod('Display', $static).Invoke($null, @($assembly.GetName().Version.ToString()))
        $product = [Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path $desktop).Path)
        # The desktop omits a zero revision. File metadata and the feed always keep all four components.
        $version = [version]$embedded.version
        $expectedDisplay = if ($version.Revision -eq 0) { $version.ToString(3) } else { $version.ToString(4) }
        Assert ($shown -ceq $expectedDisplay -and $assembly.GetName().Version.ToString() -ceq $embedded.version -and
            $product.ProductVersion -ceq $embedded.version -and $product.FileVersion -ceq $embedded.version) 'The title, assembly, product and file versions identify the same release'
    }
}
# This local receipt exercises settings preservation after extracting a full bundle.
# No old desktop, network offer or historical distribution is required.
$old = $feedText | ConvertFrom-Json
foreach ($key in 'soilRelease','soilPlugin','roomBuilds','previousConsoleVersion','latestSourceConsoleVersion','consoleHash','consoleZipHash','consoleZipUrl','consoleFiles') { $old.PSObject.Properties.Remove($key) }
$old.version='0.8.7.0'
$legacyJson = [string](($old | ConvertTo-Json -Depth 8).Replace('"tataruhelper.', '"Moniqi.Practice.'))
Assert ($null -eq $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($legacyJson.psobject.BaseObject))) 'An archived profile receipt cannot be selected for a new install'
$entry = Join-Path $feed $fileName
function Offer { $published | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $entry -Encoding UTF8 }
function Inspect([bool]$looks) { $method.Invoke($probe, @($game.psobject.BaseObject, '', $looks)).GetAwaiter().GetResult() }
$published.revision++; $published.gameHash = (Get-FileHash -LiteralPath $game).Hash; Offer
$full = Inspect $true
Assert ($full.Contains('塔塔露帮手插件 '+$displayVersion) -and $full.Contains('卫月 '+$embedded.frameworkVersion)) 'Reports the practice and framework versions'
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
$published = $feedText | ConvertFrom-Json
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
$label = '塔塔露帮手插件 ' + $displayVersion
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

# Folder selection is pure. This test never accesses the simulated drive letters.
function Invoke-StorageCheck([string]$methodName, [object[]]$values) {
    for ($i=0; $i -lt $values.Length; $i++) {
        if ($null -ne $values[$i]) { $values[$i]=$values[$i].psobject.BaseObject }
    }
    $installerType.GetMethod($methodName,$static).Invoke($null,$values)
}
$privateSuffix = 'MoniqiData\' + [Environment]::UserName + '\Console'
$singleRoot = Invoke-StorageCheck 'ResolveManagedRoot' @('C:\游戏\塔塔露 1.0.5\')
Assert ($singleRoot -eq "C:\游戏\塔塔露 1.0.5\$privateSuffix" -and (Invoke-StorageCheck 'ResolveCachePath' @('', $singleRoot)) -eq "$singleRoot\Cache") 'A chosen folder on the system drive holds the environment and cache'
foreach ($drive in 'D:', 'G:', 'Z:') {
    $first = Invoke-StorageCheck 'ResolveManagedRoot' @("$drive\Apps\1.0.4\")
    $second = Invoke-StorageCheck 'ResolveManagedRoot' @("$drive\新版本 1.0.5\控制台")
    Assert ($first -eq "$drive\Apps\1.0.4\$privateSuffix" -and $second -eq "$drive\新版本 1.0.5\控制台\$privateSuffix" -and (Invoke-StorageCheck 'ResolveCachePath' @('', $second)) -eq "$second\Cache") "The selected folder determines the full private tree on $drive"
}
Assert ((Invoke-StorageCheck 'ResolveManagedRoot' @('C:\App\.\nested\..\')) -eq "C:\App\$privateSuffix") 'A selected parent path is canonicalized'
$choiceData = Join-Path $work 'picker-preferences'
$choiceParent = [IO.Directory]::CreateDirectory((Join-Path $work '个人下载目录')).FullName
$newDesktop = Join-Path $work 'another-desktop'
Assert ($null -eq (Invoke-StorageCheck 'ReadStorageChoice' @($choiceData)) -and
    (Invoke-StorageCheck 'SuggestStorageFolder' @($choiceData,$newDesktop)) -eq $newDesktop -and
    !(Test-Path $newDesktop) -and !(Test-Path $choiceData)) 'Read-only inspection and picker suggestions do not create storage'
$choiceRoot = Invoke-StorageCheck 'ChooseStorage' @($choiceParent,$choiceData)
Assert ($choiceRoot -eq "$choiceParent\$privateSuffix" -and (Test-Path "$choiceRoot\Cache\downloads") -and
    (Test-Path "$choiceRoot\Cache\temp") -and !(Test-Path "$choiceRoot\PracticeClient")) 'Choosing a parent creates only private cache directories, with no profile import'
Assert ((Invoke-StorageCheck 'ChooseStorage' @("$choiceParent\MoniqiData",$choiceData)) -eq $choiceRoot -and
    !(Test-Path "$choiceParent\MoniqiData\MoniqiData")) 'Selecting MoniqiData directly never nests another copy'
foreach ($badChoice in "$choiceRoot\Cache", "$work\missing-parent", 'Q:relative') {
    $refused = $false
    try { Invoke-StorageCheck 'ChooseStorage' @($badChoice,$choiceData) | Out-Null } catch { $refused=$true }
    Assert ($refused -and (Invoke-StorageCheck 'ReadStorageChoice' @($choiceData)) -eq $choiceRoot) 'A rejected folder leaves the previous choice intact'
}
[IO.File]::WriteAllText("$choiceData\PracticeClient.location",$choiceRoot)
Assert ((Invoke-StorageCheck 'SuggestStorageFolder' @($choiceData,$newDesktop)) -eq $choiceParent -and
    (Invoke-StorageCheck 'ReadStorageChoice' @($choiceData)) -eq $choiceRoot -and !(Test-Path $newDesktop)) 'A moved console can suggest the previous profile and reopens the saved location without writes'
$secondParent = [IO.Directory]::CreateDirectory((Join-Path $work '另选下载目录')).FullName
$changedChoice = Invoke-StorageCheck 'ChooseStorage' @($secondParent,$choiceData)
Assert ((Invoke-StorageCheck 'ReadStorageChoice' @($choiceData)) -eq $changedChoice -and (Test-Path $choiceRoot) -and
    (Invoke-StorageCheck 'RecordedRoot' @($choiceData,'PracticeClient')) -eq $choiceRoot) 'Changing the download location preserves the old profile for later migration'
Assert ((Invoke-StorageCheck 'ResolveCachePath' @('Y:\用户缓存', $singleRoot)) -eq 'Y:\用户缓存') 'An explicit absolute cache location wins'
foreach ($invalidCache in 'tmp','D:relative','\relative') {
    $rejected=$false
    try { Invoke-StorageCheck 'ResolveCachePath' @($invalidCache,$singleRoot) | Out-Null } catch { $rejected=$_.Exception.GetBaseException() -is [IO.IOException] }
    Assert $rejected 'Drive-relative and process-relative cache overrides are refused'
}
$localDataFixture = [IO.Directory]::CreateDirectory((Join-Path $work 'LocalAppData\Moniqi\Console')).FullName
$primaryCache = [IO.Directory]::CreateDirectory((Join-Path $work 'primary-cache')).FullName
$backupCache = Join-Path $localDataFixture 'Cache'
[IO.File]::WriteAllText((Join-Path $primaryCache 'downloads'), 'Preserve this file')
$denied = $false
try { Invoke-StorageCheck 'SelectWritableCache' @($primaryCache) | Out-Null } catch { $denied = $_.Exception.GetBaseException() -is [IO.IOException] }
Assert ($denied -and !(Test-Path $backupCache) -and [IO.File]::ReadAllText((Join-Path $primaryCache 'downloads')) -eq 'Preserve this file') 'An unusable downloads path cannot silently redirect to another disk or overwrite a file'
Assert ((Invoke-StorageCheck 'SelectWritableCache' @($backupCache)) -eq $backupCache -and (Test-Path (Join-Path $backupCache 'downloads') -PathType Container) -and (Test-Path (Join-Path $backupCache 'temp') -PathType Container) -and @(Get-ChildItem -LiteralPath $backupCache -Recurse -File -Force).Count -eq 0) 'Write probes verify temp and downloads and leave no files'
$oldVolume = Join-Path $work 'previous download volume'
$oldDownloads = Join-Path $oldVolume ('MoniqiCache\' + [Environment]::UserName + '\downloads')
$oldZip = Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip'
$digest = (Get-FileHash -LiteralPath $oldZip).Hash
function Test-PreviousDownload([string]$hash) {
    Invoke-StorageCheck 'PreviousConsoleDownload' @($hash, $localDataFixture, [string[]]@($oldVolume))
}
Assert (!(Test-PreviousDownload $digest) -and !(Test-Path $oldVolume)) 'Fresh extraction cannot resume Orange or create a legacy cache'
[void][IO.Directory]::CreateDirectory($oldDownloads)
$oldPackage = Join-Path $oldDownloads ($digest + '.package')
[IO.File]::WriteAllText($oldPackage, 'interrupted')
Assert (!(Test-PreviousDownload $digest)) 'A legacy cache filename alone cannot authorize Orange resume'
Copy-Item -LiteralPath $oldZip -Destination $oldPackage -Force
Assert ((Test-PreviousDownload $digest) -and (Get-FileHash -LiteralPath $oldPackage).Hash -eq $digest) 'An intact 1.0.4 download survives the change to console-volume storage'
Assert (!(Test-PreviousDownload ('..\' + $digest))) 'Only an exact SHA-256 package name is accepted for resume'
Move-Item -LiteralPath $oldPackage -Destination (Join-Path $backupCache 'downloads')
Assert (Test-PreviousDownload $digest) 'The 1.0.4 per-user cache fallback also authorizes a verified resume'
$firstVolume = Invoke-StorageCheck 'OpenPrivateRoot' @((Join-Path $work "盘 A\$privateSuffix"))
$newApp = [IO.Directory]::CreateDirectory((Join-Path $work '盘 A\新 控制台')).FullName
Assert ((Get-Acl -LiteralPath (Split-Path -Parent $firstVolume)).AreAccessRulesProtected) 'New practice data is private to the current Windows user, administrators and system'
$sharedRoot = [IO.Directory]::CreateDirectory((Join-Path $work "shared\$privateSuffix")).FullName
$denied=$false
try { Invoke-StorageCheck 'OpenPrivateRoot' @($sharedRoot) | Out-Null } catch { $denied=$true }
Assert $denied 'A pre-existing shared tree is never adopted as a private account directory'
$appFixture = [IO.Directory]::CreateDirectory((Join-Path $work 'restricted-volume\塔塔露')).FullName
[void][IO.Directory]::CreateDirectory((Join-Path $appFixture $privateSuffix))
$fallbackRoot = Invoke-StorageCheck 'OpenManagedRoot' @($appFixture,$localDataFixture)
Assert ($fallbackRoot -eq (Join-Path $appFixture ('MoniqiData\' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value + '\Console')) -and (Get-Acl -LiteralPath (Split-Path -Parent $fallbackRoot)).AreAccessRulesProtected) 'A collision at the preferred root selects a private SID directory beside the executable'
$emptyLocal = [IO.Directory]::CreateDirectory((Join-Path $work '首次使用')).FullName
$freshApp = [IO.Directory]::CreateDirectory((Join-Path $work '首次解压')).FullName
$freshRoot = Invoke-StorageCheck 'OpenManagedRoot' @($freshApp,$emptyLocal)
Invoke-StorageCheck 'PrepareManagedProfile' @($emptyLocal,$freshRoot,'PracticeClient',$null)
Assert ((Test-Path "$freshRoot\PracticeClient") -and !(Test-Path "$freshRoot\PracticeClient-Soil") -and !(Test-Path "$emptyLocal\PracticeClient")) 'A first login creates only the selected channel inside the console directory'
$profileName='PracticeClient'
$oldTree=Join-Path $localDataFixture $profileName
$firstTree=Join-Path $firstVolume $profileName
$proofName='framework-' + ('A' * 64) + '.dat'
foreach ($dir in 'pluginConfigs','moniqi-install','patches','moniqi-launcher') { [void][IO.Directory]::CreateDirectory((Join-Path $oldTree $dir)) }
foreach ($item in 'pluginConfigs\progress.json','launcherConfigV3.json',"moniqi-install\$proofName",'moniqi-install\temporary.bak','patches\discard.bin','old.log','crash.dmp','moniqi-launcher\fixture.dll') { [IO.File]::WriteAllText((Join-Path $oldTree $item),'original') }
$outside=[IO.Directory]::CreateDirectory((Join-Path $work 'external-directory')).FullName
[IO.File]::WriteAllText((Join-Path $outside 'do-not-copy.txt'),'preserve')
$linked=Join-Path $oldTree 'linked-cache'
$junction=New-Item -ItemType Junction -Path $linked -Target $outside
try {
    Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$firstVolume,$profileName,$null)
    Assert ((Test-Path "$firstTree\pluginConfigs\progress.json") -and (Test-Path "$firstTree\moniqi-install\$proofName") -and (Test-Path "$firstTree\moniqi-launcher\fixture.dll") -and (Test-Path "$oldTree\launcherConfigV3.json")) 'First upgrade preserves settings, installed components and authenticated patch receipts without deleting the source'
    Assert (!(Test-Path "$firstTree\linked-cache") -and !(Test-Path "$firstTree\patches") -and !(Test-Path "$firstTree\old.log") -and !(Test-Path "$firstTree\crash.dmp") -and !(Test-Path "$firstTree\moniqi-install\temporary.bak") -and !(Test-Path "$firstVolume\PracticeClient-Soil")) 'Migration skips directory links, dumps, patches and transient backups and does not initialize the other channel'
} finally {
    $linkInfo=Get-Item -LiteralPath $linked -Force
    if ($linkInfo.LinkType -eq 'Junction' -and $linkInfo.FullName -eq $linked -and $linkInfo.Target -contains $outside) { [IO.Directory]::Delete($linked,$false) }
}
[IO.File]::WriteAllText("$firstTree\pluginConfigs\progress.json",'latest')
Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$firstVolume,$profileName,$null)
$secondVolume = Invoke-StorageCheck 'OpenManagedRoot' @($newApp,$localDataFixture)
$secondTree=Join-Path $secondVolume $profileName
Assert ($secondVolume -eq (Join-Path $newApp $privateSuffix) -and !(Test-Path $secondTree) -and [IO.File]::ReadAllText("$localDataFixture\PracticeClient.location") -eq $firstVolume) 'A recorded drive-root profile remains a read-only source on startup, even on the same drive'
$priorDownloads = [IO.Directory]::CreateDirectory("$firstVolume\Cache\downloads").FullName
Assert ((Invoke-StorageCheck 'PreviousDownloads' @($localDataFixture,$secondVolume,$profileName)) -eq $priorDownloads) 'Inspection can locate the previous launcher cache before migration'
Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$secondVolume,$profileName,$null)
Assert ([IO.File]::ReadAllText("$secondTree\pluginConfigs\progress.json") -eq 'latest' -and [IO.File]::ReadAllText("$oldTree\pluginConfigs\progress.json") -eq 'original' -and [IO.File]::ReadAllText("$localDataFixture\PracticeClient.location") -eq $secondVolume) 'A same-drive folder change imports the last active profile and commits the new location'
Assert ((Invoke-StorageCheck 'PreviousDownloads' @($localDataFixture,$secondVolume,$profileName)) -eq $priorDownloads -and !(Test-Path "$secondVolume\Cache\downloads")) 'After migration the old cache remains available for verification without being copied'
$newDownloads = [IO.Directory]::CreateDirectory("$secondVolume\Cache\downloads").FullName
$oldLauncherPackage = Join-Path $priorDownloads ($digest + '.package')
$newLauncherPackage = Join-Path $newDownloads ($digest + '.package')
[IO.File]::WriteAllText($oldLauncherPackage,'damaged')
Invoke-StorageCheck 'KeepLauncherPackage' @($oldLauncherPackage,$newDownloads,$digest)
Assert (!(Test-Path $newLauncherPackage) -and !(Get-ChildItem -LiteralPath $newDownloads -File)) 'A damaged launcher package leaves no committed file or partial copy in the new cache'
Copy-Item -LiteralPath $oldZip -Destination $oldLauncherPackage -Force
Invoke-StorageCheck 'KeepLauncherPackage' @($oldLauncherPackage,$newDownloads,$digest)
Assert ((Get-FileHash -LiteralPath $newLauncherPackage).Hash -eq $digest -and (Get-FileHash -LiteralPath $oldLauncherPackage).Hash -eq $digest) 'The verified launcher archive survives independently in the new cache and the original is preserved'
[IO.File]::WriteAllText($newLauncherPackage,'existing')
Invoke-StorageCheck 'KeepLauncherPackage' @($oldLauncherPackage,$newDownloads,$digest)
Assert ([IO.File]::ReadAllText($newLauncherPackage) -eq 'existing') 'Migration never overwrites an existing download'
[IO.File]::WriteAllText("$secondTree\pluginConfigs\progress.json",'new edit')
Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$secondVolume,$profileName,$null)
Assert ([IO.File]::ReadAllText("$secondTree\pluginConfigs\progress.json") -eq 'new edit' -and [IO.File]::ReadAllText("$firstTree\pluginConfigs\progress.json") -eq 'latest') 'Repeat login never overwrites local changes or edits the migration source'
$blueChannel = [Enum]::Parse($assembly.GetType('Moniqi.Desktop.PracticeChannel'),'Blue')
foreach ($tree in $firstTree,$secondTree) {
    Invoke-StorageCheck 'SaveInstalledRelease' @($tree,$embedded)
    [void][IO.Directory]::CreateDirectory("$tree\runtime")
    [IO.File]::WriteAllText("$tree\runtime\core.dll",'aaa')
}
[IO.File]::WriteAllText("$secondTree\runtime\core.dll",'bbb')
$lockedCopy=[IO.File]::Open("$firstTree\moniqi-launcher\fixture.dll",'Open','Read','None')
try {
    Assert ((Invoke-StorageCheck 'CleanMigratedComponents' @($localDataFixture,$secondVolume,$blueChannel)) -eq 0) 'A locked component and same-length modified data are both retained'
} finally { $lockedCopy.Dispose() }
$oldLink=Join-Path $firstTree 'dalamudAssets'
$junction=New-Item -ItemType Junction -Path $oldLink -Target $outside
try {
    [void][IO.Directory]::CreateDirectory("$secondTree\dalamudAssets")
    Copy-Item -LiteralPath "$outside\do-not-copy.txt" -Destination "$secondTree\dalamudAssets"
    $released=Invoke-StorageCheck 'CleanMigratedComponents' @($localDataFixture,$secondVolume,$blueChannel)
    Assert ($released -eq 8 -and !(Test-Path "$firstTree\moniqi-launcher") -and (Test-Path "$secondTree\moniqi-launcher\fixture.dll") -and (Test-Path "$firstTree\runtime\core.dll") -and (Test-Path "$outside\do-not-copy.txt") -and (Test-Path "$firstTree\pluginConfigs\progress.json") -and (Test-Path "$oldTree\moniqi-launcher\fixture.dll")) 'Cleanup removes only byte-identical components from the most recent import, preserving links, settings, older sources and current files'
    Assert ((Invoke-StorageCheck 'CleanMigratedComponents' @($localDataFixture,$secondVolume,$blueChannel)) -eq 0) 'Repeated cleanup is idempotent'
} finally {
    $linkInfo=Get-Item -LiteralPath $oldLink -Force
    if ($linkInfo.LinkType -eq 'Junction' -and $linkInfo.FullName -eq $oldLink -and $linkInfo.Target -contains $outside) { [IO.Directory]::Delete($oldLink,$false) }
}
$soilSource=[IO.Directory]::CreateDirectory((Join-Path $localDataFixture 'PracticeClient-Soil')).FullName
$lockedSource=Join-Path $soilSource 'locked.json'
[IO.File]::WriteAllText($lockedSource,'keep')
$lockedStream=[IO.File]::Open($lockedSource,'Open','ReadWrite','None')
$denied=$false
try { Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$secondVolume,'PracticeClient-Soil',$null) } catch { $denied=$true } finally { $lockedStream.Dispose() }
Assert ($denied -and !(Test-Path "$secondVolume\PracticeClient-Soil") -and !(Test-Path "$localDataFixture\PracticeClient-Soil.location") -and !(Get-ChildItem -LiteralPath $secondVolume -Filter '.ps-*') -and [IO.File]::ReadAllText($lockedSource) -eq 'keep') 'An interrupted copy leaves neither a partial profile nor a committed location'
$deepFolder = [IO.Directory]::CreateDirectory("$soilSource\pluginConfigs\settings").FullName
$deepFile = ('x' * (251 - "$secondVolume\PracticeClient-Soil\pluginConfigs\settings\".Length - 5)) + '.json'
[IO.File]::WriteAllText((Join-Path $deepFolder $deepFile),'deep')
Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$secondVolume,'PracticeClient-Soil',$null)
Assert ((Test-Path "$secondVolume\PracticeClient-Soil\locked.json") -and !(Test-Path "$secondTree\locked.json")) 'Orange retries independently after a locked file is released'
Assert ([IO.File]::ReadAllText("$secondVolume\PracticeClient-Soil\pluginConfigs\settings\$deepFile") -eq 'deep') 'Long plugin configuration paths survive migration staging'
[void][IO.Directory]::CreateDirectory("$firstVolume\LocalWorld")
[IO.File]::WriteAllText("$firstVolume\LocalWorld\fixture.txt",'world')
[IO.File]::WriteAllText("$localDataFixture\LocalWorld.location",$firstVolume)
Invoke-StorageCheck 'PrepareManagedProfile' @($localDataFixture,$secondVolume,'LocalWorld',$null)
Assert ([IO.File]::ReadAllText("$secondVolume\LocalWorld\fixture.txt") -eq 'world' -and (Test-Path "$firstVolume\LocalWorld\fixture.txt")) 'Login-free practice migrates independently into the same console folder'
$nestedDenied=$false
try { Invoke-StorageCheck 'ImportManagedProfile' @($firstTree,"$firstTree\console\$privateSuffix\PracticeClient") } catch { $nestedDenied=$_.Exception.GetBaseException() -is [IO.IOException] }
Assert ($nestedDenied -and !(Test-Path "$firstTree\console")) 'An extraction inside its old profile cannot copy that profile into itself'
$rollbacks=[IO.Directory]::CreateDirectory((Join-Path $work 'retention')).FullName
foreach ($prefix in 'blue-plugin','soil-plugin','blue-runtime') {
    foreach ($i in 1..4) {
        $item=Join-Path $rollbacks ($prefix+'-'+$i.ToString('x32')+'.zip')
        [IO.File]::WriteAllText($item,'fixture'); [IO.File]::SetLastWriteTimeUtc($item,[datetime]::UtcNow.AddDays($i-6))
    }
}
[IO.File]::WriteAllText("$rollbacks\backup-user.zip",'keep')
Invoke-StorageCheck 'PruneRollback' @($rollbacks,'blue-plugin')
Assert (@(Get-ChildItem $rollbacks -Filter 'blue-plugin-*').Count -eq 2 -and (Test-Path (Join-Path $rollbacks ('blue-plugin-'+(4).ToString('x32')+'.zip'))) -and @(Get-ChildItem $rollbacks -File).Count -eq 11) 'Keep the newest two rollbacks per component and channel without touching other backups'
$downloadCache=[IO.Directory]::CreateDirectory((Join-Path $work 'download-retention')).FullName
foreach ($i in 1..15) {
    $item=Join-Path $downloadCache ($i.ToString('x64')+'.package')
    [IO.File]::WriteAllText($item,'fixture'); [IO.File]::SetLastWriteTimeUtc($item,[datetime]::UtcNow.AddDays($i-60))
}
$stale=Join-Path $downloadCache (('A'*64)+'.package.'+('b'*32)+'.part')
$recent=Join-Path $downloadCache (('C'*64)+'.package.'+('d'*32)+'.part')
foreach ($item in $stale,$recent,"$downloadCache\custom.part") { [IO.File]::WriteAllText($item,'test') }
[IO.File]::SetLastWriteTimeUtc($stale,[datetime]::UtcNow.AddDays(-3))
Invoke-StorageCheck 'PruneDownloads' @($downloadCache)
Assert (!(Test-Path $stale) -and (Test-Path $recent) -and (Test-Path "$downloadCache\custom.part") -and @(Get-ChildItem $downloadCache -Filter '*.package').Count -eq 12) 'Only old owned downloads and abandoned partial files are pruned'
$staleStage=[IO.Directory]::CreateDirectory((Join-Path $work ('stage-'+('a'*32)))).FullName
$recentStage=[IO.Directory]::CreateDirectory((Join-Path $work ('stage-'+('b'*32)))).FullName
$otherStage=[IO.Directory]::CreateDirectory((Join-Path $work ('backup-'+('c'*32)))).FullName
foreach ($dir in $staleStage, $otherStage) { [IO.Directory]::SetLastWriteTimeUtc($dir,[datetime]::UtcNow.AddDays(-3)) }
Invoke-StorageCheck 'PruneStaging' @($work,'stage-')
Assert (!(Test-Path $staleStage) -and (Test-Path $recentStage) -and (Test-Path $otherStage)) 'Only expired staging directories are removed and recovery copies are retained'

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
foreach ($name in 'PracticeClient','PracticeClient-Soil') {
    $here=Join-Path $secondVolume $name
    $oldPatch=Join-Path $firstVolume "$name\patches"
    Assert ((Invoke-StorageCheck 'NeedsManagedPatchPath' @($here,$oldPatch,$name)) -and !(Invoke-StorageCheck 'NeedsManagedPatchPath' @($here,'R:\自定义补丁',$name))) "$name moves a managed patch path and preserves an explicit override"
}
$nativeSoil=[IO.Directory]::CreateDirectory((Join-Path $work 'official-XIVLauncherCN')).FullName
[IO.File]::WriteAllText("$nativeSoil\launcherConfigV3.json",'{}')
Assert ((Invoke-StorageCheck 'SelectSoilProfile' @($nativeSoil,$soilSource)) -eq $soilSource) 'A Blue V3 profile does not become the Orange login profile'
[IO.File]::WriteAllText("$nativeSoil\launcherConfig.json",'{"SchemaVersion":4,"Game":{"PatchPath":"R:\\OtherPatches"},"Dalamud":{"Enabled":true},"Existing":123}')
Assert ((Invoke-StorageCheck 'SelectSoilProfile' @($nativeSoil,$soilSource)) -eq $nativeSoil) 'Schema 4 Orange installations retain their existing profile'
Invoke-StorageCheck 'EnsureSoilConfig' @($nativeSoil,$fakeGameExe)
$soilSettings=Get-Content "$nativeSoil\launcherConfig.json" -Raw -Encoding UTF8 | ConvertFrom-Json
Assert ($soilSettings.Game.PatchPath -eq 'R:\OtherPatches' -and $soilSettings.Existing -eq 123) 'Official Orange login keeps a custom patch directory and unrelated preferences'

$candidateUrlsMethod = $installerType.GetMethod('CandidateDownloadUrls', $static)
$ghCandidates = @($candidateUrlsMethod.Invoke($null, @(,[string[]]@(
    'https://github.com/florence130/Moniqi.Practice/releases/download/v0.8.7.0/Moniqi.Practice.zip',
    'https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/packages/abc/tataruhelper.zip'
))))
Assert ($ghCandidates.Count -ge 5 -and $ghCandidates[0].StartsWith('https://github.com/') -and $ghCandidates[1].StartsWith('https://raw.githubusercontent.com/') -and ($ghCandidates | Where-Object { $_ -like 'https://fastly.jsdelivr.net/*' }).Count -eq 1 -and ($ghCandidates | Where-Object { $_ -like 'https://ghfast.top/*' }).Count -ge 2) 'GitHub URLs expand with HTTPS feed and mirror fallbacks in priority order'
$cnDirectCandidates = @($candidateUrlsMethod.Invoke($null, @(,[string[]]@('https://aonyx.ffxiv.wang/File/Get/latest.7z'))))
Assert ($cnDirectCandidates.Count -eq 1 -and $cnDirectCandidates[0] -eq 'https://aonyx.ffxiv.wang/File/Get/latest.7z') 'Non-GitHub CN CDN URLs are not rewritten through GitHub mirrors'

$liveOffer = $feedText | ConvertFrom-Json
$liveOfferJson = [string]($liveOffer | ConvertTo-Json -Depth 8)
$parsedLiveOffer = $releaseType.GetMethod('Parse', $static).Invoke($null, @($liveOfferJson.psobject.BaseObject))
$consoleUpdateAvailable = $installerType.GetMethod('ConsoleUpdateAvailable', $static)
$applyConsoleUpdate = $installerType.GetMethod('ApplyConsoleUpdateToDirectory', $instance)
Assert (-not $consoleUpdateAvailable.Invoke($null, @($desktop.psobject.BaseObject, $parsedLiveOffer.psobject.BaseObject))) 'Current console executable matches published consoleHash'
$targetRoot = (New-Item -ItemType Directory -Path (Join-Path $work 'self-update 控制台')).FullName
$preservedProfile = [IO.Directory]::CreateDirectory("$targetRoot\$privateSuffix\PracticeClient\pluginConfigs").FullName
[IO.File]::WriteAllText("$preservedProfile\settings.json",'keep')
$child = $installerType.GetMethod('Child', $static)
$localFeedPath = [string](Join-Path $BuildRoot 'practice-updates')
# Exercise the path shape from EnvironmentInstaller.ForChannel, including .NET Framework's trailing separator.
foreach ($suffix in '', '\', '\\', '/') {
    $selfUpdateTarget = $targetRoot + $suffix
    $oldConsoleExe = [IO.Path]::Combine($targetRoot, 'MoniqiConsole.exe')
    $nested = $child.Invoke($null, @($selfUpdateTarget, 'sub\file.txt'))
    Assert ($nested -ceq [IO.Path]::Combine($targetRoot, 'sub\file.txt')) "Nested package path with root suffix '$suffix'"
    [IO.File]::WriteAllText($oldConsoleExe, 'older console binary fixture')
    Assert ([bool]$consoleUpdateAvailable.Invoke($null, @($oldConsoleExe, $parsedLiveOffer.psobject.BaseObject))) "Outdated executable detected with root suffix '$suffix'"
    $selfUpdater = $installerType.GetConstructors($instance)[0].Invoke(@($profileDir.psobject.BaseObject, $downloadDir.psobject.BaseObject, $selfUpdateTarget, $parsedLiveOffer.psobject.BaseObject))
    $applyConsoleUpdate.Invoke($selfUpdater, @($selfUpdateTarget, $parsedLiveOffer.psobject.BaseObject, $localFeedPath.psobject.BaseObject, [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
    $differences = @(Get-ChildItem -LiteralPath (Split-Path $desktop) -File | Where-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $targetRoot $_.Name)).Hash
    })
    Assert ($differences.Count -eq 0 -and (-not $consoleUpdateAvailable.Invoke($null, @($oldConsoleExe, $parsedLiveOffer.psobject.BaseObject))) -and @(Get-ChildItem -LiteralPath $targetRoot -Filter '*.old.bak').Count -eq 0) "Self-update copies the verified bundle and cleans backups with root suffix '$suffix'"
    Assert ([IO.File]::ReadAllText("$preservedProfile\settings.json") -eq 'keep') "In-place update preserves adjacent MoniqiData with root suffix '$suffix'"
}
foreach ($invalidName in '..\outside.exe', '..\self-update 控制台-other\file.txt', 'sub\..\..\outside.exe', 'C:\Windows\win.ini', 'a:stream', '/etc/passwd', '\\server\share\file', '') {
    $rejected = $false
    try { $null = $child.Invoke($null, @(($targetRoot + '\'), $invalidName)) }
    catch { $rejected = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert $rejected "Package path rejected for '$invalidName'"
}
foreach ($badRoot in '', '  ') {
    $rejected = $false
    try { $null = $child.Invoke($null, @($badRoot, 'MoniqiConsole.exe')) }
    catch { $rejected = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert $rejected 'A self-update needs a nonempty root'
}

# Lock the last file in the transaction. Both a replaced file and a newly added file
# must return to their original state, and a second attempt must work after unlocking.
$rollbackRoot = (New-Item -ItemType Directory -Path (Join-Path $work 'rollback')).FullName
$lockedExe = Join-Path $rollbackRoot 'MoniqiConsole.exe'
$changedFile = Join-Path $rollbackRoot 'MoniqiConsole.exe.config'
$userBackup = Join-Path $rollbackRoot 'player.old.bak'
$userFile = Join-Path $rollbackRoot 'player.txt'
foreach ($path in $lockedExe,$changedFile,$userBackup,$userFile) { [IO.File]::WriteAllText($path, 'keep') }
function Invoke-TestReplacement($offer) {
    $applyConsoleUpdate.Invoke($selfUpdater, @($rollbackRoot, $offer.psobject.BaseObject, $localFeedPath.psobject.BaseObject,
        [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null
}
function Assert-OriginalBundle {
    $files = @(Get-ChildItem -LiteralPath $rollbackRoot -Force)
    Assert ($files.Count -eq 4 -and @($files | Where-Object { $_.PSIsContainer -or [IO.File]::ReadAllText($_.FullName) -cne 'keep' }).Count -eq 0) 'Rollback preserves existing files and removes new files, staging and locks'
}
$handle = [IO.File]::OpenRead($lockedExe)
try {
    $failed = $false
    try { Invoke-TestReplacement $parsedLiveOffer } catch { $failed = $_.Exception.GetBaseException() -is [IO.IOException] }
    Assert $failed 'A locked executable stops the last replacement'
} finally { $handle.Dispose() }
Assert-OriginalBundle
$lockFile = Join-Path $rollbackRoot '.moniqi-update.lock'
$handle = [IO.File]::Open($lockFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $failed = $false
    try { Invoke-TestReplacement $parsedLiveOffer } catch { $failed = $_.Exception.GetBaseException() -is [IO.IOException] }
    Assert $failed 'A second updater cannot enter the same console directory'
} finally { $handle.Dispose(); [IO.File]::Delete($lockFile) }
Assert-OriginalBundle
foreach ($key in 'pluginHash','consoleHash') {
    $bad = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
    $bad.$key = 'A' * 64
    $failed = $false
    try { Invoke-TestReplacement $bad } catch { $failed = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert $failed "Reject a mismatched $key before replacement"
    Assert-OriginalBundle
}
$bad = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
$bad.version = '1.0.3.1'
Assert (!$consoleUpdateAvailable.Invoke($null, @($lockedExe.psobject.BaseObject, $bad.psobject.BaseObject))) 'An older desktop is never an upgrade'
$failed = $false
try { Invoke-TestReplacement $bad } catch { $failed = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Assert $failed 'Replacement refuses a downgrade'
Assert-OriginalBundle
$isFile = $assembly.GetType('Moniqi.Desktop.DesktopPayload', $true).GetMethod('Contains', $static)
foreach ($name in '.committed','.moniqi-update.lock','MoniqiConsole.exe.previous','player.txt','System.Unrelated.dll','sub\MoniqiConsole.exe','../MoniqiConsole.exe') {
    Assert (!$isFile.Invoke($null, @($name))) "Reject non-distribution entry $name"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($extra in 'nested/MoniqiConsole.exe','.committed','System.Unrelated.dll','moniqiconsole.exe') {
    $badZip = Join-Path $work ([guid]::NewGuid().ToString('N') + '.zip')
    $archive = [IO.Compression.ZipFile]::Open($badZip, [IO.Compression.ZipArchiveMode]::Create)
    try { $null = $archive.CreateEntry('MoniqiConsole.exe'); $null = $archive.CreateEntry($extra) }
    finally { $archive.Dispose() }
    $bad = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @($feedText))
    $bad.consoleFiles = $null # Exercise legacy full-ZIP extraction, independent of the file index.
    $bad.consoleZipHash = (Get-FileHash -LiteralPath $badZip).Hash
    $localFeedPath = [string](Join-Path $work 'malformed-bundles')
    $directory = [IO.Directory]::CreateDirectory((Join-Path $localFeedPath ('packages/' + $bad.consoleZipHash.ToLowerInvariant())))
    Copy-Item -LiteralPath $badZip -Destination (Join-Path $directory.FullName 'Moniqi-Practice-Windows.zip')
    $failed = $false
    try { Invoke-TestReplacement $bad } catch {
        $errorBase = $_.Exception.GetBaseException()
        $failed = if ($extra -ceq 'moniqiconsole.exe') { $errorBase -is [IO.IOException] }
            else { $errorBase -is [IO.InvalidDataException] -and $errorBase.Message.Contains('非预期文件') }
    }
    Assert $failed "Reject duplicate or unexpected Windows ZIP entry $extra during extraction"
    Assert-OriginalBundle
}
$localFeedPath = [string](Join-Path $BuildRoot 'practice-updates')
Invoke-TestReplacement $parsedLiveOffer
$cleanup = $installerType.GetMethod('CleanupReplacedConsoleFiles', $static)
$cleanup.Invoke($null, @($rollbackRoot.psobject.BaseObject))
Assert ((Get-FileHash -LiteralPath $lockedExe).Hash -eq $parsedLiveOffer.consoleHash -and
    [IO.File]::ReadAllText($userFile) -ceq 'keep' -and [IO.File]::ReadAllText($userBackup) -ceq 'keep' -and
    @(Get-ChildItem -LiteralPath $rollbackRoot -Force -Filter '.moniqi-update*').Count -eq 0) 'An unlocked retry replaces the desktop and retains user files and unrelated backups'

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

# Notification fixtures run against the packaged desktop. Never contact GitHub or the player's profile.
$inspectionType = $assembly.GetType('Moniqi.Desktop.UpdateInspection', $true)
$githubType = $assembly.GetType('Moniqi.Desktop.GitHubReleaseNews', $true)
$messageType = $assembly.GetType('Moniqi.Desktop.UpdateMessage', $true)
$inboxType = $assembly.GetType('Moniqi.Desktop.UpdateInbox', $true)
$compare = $inspectionType.GetMethod('Compare', $static)
$sameOffer = $inspectionType.GetMethod('SameOffer', $static)
$from = $messageType.GetMethod('From', $static)
$parseNews = $githubType.GetMethod('Parse', $static)
$newsFolder = [string](Join-Path $work 'messages')
function Get-InspectionField($result, [string]$field) { $inspectionType.GetProperty($field, $instance).GetValue($result, $null) }
function New-FixtureInbox([string]$channel) {
    $inboxType.GetConstructors($instance)[0].Invoke(@($newsFolder.psobject.BaseObject, $channel.psobject.BaseObject))
}
function Save-FixtureMessage($box, $item) { $inboxType.GetMethod('Record', $instance).Invoke($box, @($item.psobject.BaseObject)) }
function Confirm-FixtureMessage($box, $item, [bool]$auto, [long]$now, [long]$later=0) {
    $inboxType.GetMethod('Acknowledge', $instance).Invoke($box, @($item.psobject.BaseObject, $auto, $now, $later))
}
function Get-FixtureHistory($box) { $inboxType.GetProperty('History', $instance).GetValue($box, $null) }
$local = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
$fullDownload = $inspectionType.GetMethod('RequiresFullDownload', $static)
function New-PatchOffer([string]$first, [string]$last, [string]$target='1.0.3.5') {
    $fixture = $feedText | ConvertFrom-Json
    $fixture.version = $target
    $fixture.roomBuilds.version = $target
    $fixture.previousConsoleVersion = $first
    $fixture | Add-Member -Force -NotePropertyName latestSourceConsoleVersion -NotePropertyValue $last
    $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @([string]($fixture | ConvertTo-Json -Depth 8)))
}
$patch = New-PatchOffer '1.0.3.2' '1.0.3.4'
foreach ($source in '1.0.3.2','1.0.3.3','1.0.3.4') {
    Assert (!$fullDownload.Invoke($null, @($source, $patch.psobject.BaseObject))) "Compatible patch $source can jump straight to the offered desktop"
}
foreach ($source in '1.0.2.9','1.0.3.0','1.0.3.1') {
    Assert ($fullDownload.Invoke($null, @($source, $patch.psobject.BaseObject))) "Unsafe or unrelated source $source remains manual"
}
$narrower = New-PatchOffer '1.0.3.2' '1.0.3.3'
Assert ($fullDownload.Invoke($null, @('1.0.3.4', $narrower.psobject.BaseObject)) -and !$sameOffer.Invoke($null, @($patch.psobject.BaseObject, $narrower.psobject.BaseObject))) 'A new upper bound invalidates a previously confirmed update'
foreach ($bounds in @(@('1.0.3.1','1.0.3.3'),@('1.0.3.3','1.0.3.2'),@('1.0.3.2','1.0.3.5'),@('1.0.3.2','1.0.3.04'),@('1.0.3.2','1.0.3'),@('1.0.3.2','1.0.3.4','1.0.4.0'))) {
    $failed = $false
    try { $null = New-PatchOffer @bounds } catch { $failed = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert $failed "Reject incompatible desktop range $bounds"
}
$notesFile = Join-Path $PSScriptRoot "PracticeConsole/ReleaseNotes/$($local.version).txt"
if (Test-Path -LiteralPath $notesFile) {
    $notes = [IO.File]::ReadAllText($notesFile).Replace("`r", "").Trim()
    Assert ($notes.Length -gt 0 -and $local.updateNotes -ceq $notes -and $liveOffer.updateNotes -ceq $notes) 'Current release notes are present offline and identical in the feed'
    Assert ($githubType.GetMethod('Preview', $static).Invoke($null, @($notes.psobject.BaseObject)) -ceq $notes) 'All release notes fit in the message preview'
}
$future = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
$future.version = '9.0.2.0'
$future.previousConsoleVersion = $local.version
# Windows PowerShell casts a direct $null assignment on a string property to "".
$releaseType.GetProperty('latestSourceConsoleVersion').SetValue($future, $null, $null)
if ($future.roomBuilds) { $future.roomBuilds.version = $future.version }
$future.updateNotes = $null
$future.revision++
$future.pluginHash = 'D' * 64
$future.pluginUrl = 'https://github.com/florence130/Moniqi.Practice/releases/download/v9.0.2.0/tataruhelper.zip'
$latest = $parseNews.Invoke($null, @('{"tag_name":"v9.0.2","draft":false,"prerelease":false,"body":"- **测试** [说明](https://example.org/)"}'))
Assert ($latest.body -ceq '测试 说明') 'Release notes are rendered as short plain text'
foreach ($invalid in @('{"tag_name":"v9.0.2","draft":true,"prerelease":false}', '{"tag_name":"v9.0.2","draft":false,"prerelease":true}', '{"tag_name":"v9.0.2/other","draft":false,"prerelease":false}')) {
    Assert ($null -eq $parseNews.Invoke($null, @($invalid.psobject.BaseObject))) 'Ignore drafts, prereleases and invalid tags'
}
$redirect = $githubType.GetMethod('LatestTag', $static)
Assert ($redirect.Invoke($null, @([uri]'https://github.com/florence130/Moniqi.Practice/releases/tag/v9.0.2.0')) -eq 'v9.0.2.0' -and
    $null -eq $redirect.Invoke($null, @([uri]'https://example.org/releases/tag/v9.0.2.0'))) 'Only the official release redirect can supply a fallback tag'
Assert (!$githubType.GetMethod('IsOfficial', $static).Invoke($null, @('https://example.org/updates', $local))) 'Custom feeds do not use official GitHub news'
foreach ($plugin in $true,$false) {
    foreach ($console in $true,$false) {
        $comparison = $compare.Invoke($null, @('', $local, $local, $future, $plugin, $console, $true))
        Assert ((Get-InspectionField $comparison 'Plugin') -eq $plugin -and (Get-InspectionField $comparison 'Console') -eq $console -and
            [bool](Get-InspectionField $comparison 'Offer') -eq ($plugin -or $console)) "Offer identifies only required components (plugin=$plugin, console=$console)"
    }
}
$ready = $compare.Invoke($null, @('', $local, $local, $future, $true, $true, $true))
$repair = $compare.Invoke($null, @('', $local, $local, $local, $true, $true, $true))
$fresh = $compare.Invoke($null, @('', $local, $null, $local, $true, $false, $true))
$older = $compare.Invoke($null, @('', $future, $future, $local, $true, $true, $true))
Assert (!(Get-InspectionField $repair 'Offer') -and !(Get-InspectionField $fresh 'Offer') -and !(Get-InspectionField $older 'Offer')) 'Repairs, first install and older builds do not announce a new version'
$repacked = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
$repacked.revision++
Assert (!(Get-InspectionField ($compare.Invoke($null, @('', $local, $local, $repacked, $true, $false, $true))) 'Offer')) 'Revision alone does not alert for a damaged copy of the same plugin'
$repacked.pluginHash = 'E' * 64
Assert ((Get-InspectionField ($compare.Invoke($null, @('', $local, $local, $repacked, $true, $false, $true))) 'Plugin')) 'A changed same-version hotfix can be offered'
$repacked.keepaliveReferenceHash = 'F' * 64
Assert (!(Get-InspectionField ($compare.Invoke($null, @('', $local, $local, $repacked, $true, $true, $true))) 'Offer')) 'An unqualified game image never receives an install action'
Assert ($sameOffer.Invoke($null, @($future, $future)) -and !$sameOffer.Invoke($null, @($future, $local)) -and !$sameOffer.Invoke($null, @($future, $null))) 'Changed or withdrawn offers require confirmation again'
$noticeOnly = $from.Invoke($null, @($null, $latest, $local.version, $local.version))
$packageOnly = $from.Invoke($null, @($ready, $null, $local.version, $local.version))
Assert ($noticeOnly.Version -eq '9.0.2.0' -and $noticeOnly.Revision -eq 0 -and $null -eq $from.Invoke($null, @($null, $latest, $future.version, $local.version))) 'Announce a newer GitHub version without treating a matching three-part tag as newer'
Assert ($packageOnly.Tag -eq 'v9.0.2.0' -and $packageOnly.Revision -gt 0) 'A verified manifest can announce an update while the notes API is unavailable'
$future.updateNotes = "- **修复** 冷却显示`n- 调整标点"
$withNotes = $from.Invoke($null, @($ready, $null, $local.version, $local.version))
Assert ($withNotes.Notes -ceq "修复 冷却显示`n调整标点" -and $withNotes.Version -eq $future.version) 'The selected package supplies notes without GitHub'
Assert ($from.Invoke($null, @($ready, $latest, $local.version, $local.version)).Notes -ceq $withNotes.Notes) 'Package notes take priority over the general GitHub preview'
$future.updateNotes = ('长' * 238) + [char]::ConvertFromUtf32(0x1f4e6) + '末'
$bounded = $from.Invoke($null, @($ready, $null, $local.version, $local.version)).Notes
Assert ($bounded.Length -eq 239 -and $bounded.EndsWith('…') -and ![char]::IsHighSurrogate($bounded[237])) 'Long feed notes fit the inbox without cutting a surrogate pair'
$future.updateNotes = $null
$unrelated = $parseNews.Invoke($null, @('{"tag_name":"v9.0.3","draft":false,"prerelease":false,"body":"other release"}'))
Assert (!$from.Invoke($null, @($ready, $unrelated, $local.version, $local.version)).Notes) 'A different release cannot supply the offered version notes'
Assert ($null -eq $from.Invoke($null, @($repair, $null, $local.version, $local.version))) 'Bundled notes alone never trigger an update action or alert'
$one = New-FixtureInbox 'test'
$two = New-FixtureInbox 'test/'
$early = Save-FixtureMessage $one $noticeOnly
$other = Save-FixtureMessage $two $from.Invoke($null, @($null, $latest, $local.version, $local.version))
$now = [datetime]::UtcNow.Ticks
$later = [datetime]::UtcNow.AddDays(1).Ticks
Assert ((Confirm-FixtureMessage $one $early $true $now) -and !(Confirm-FixtureMessage $two $other $true $now)) 'Only one console can claim the same automatic popup'
Assert (Confirm-FixtureMessage $one $early $false $now $later) 'Save the reminder time'
$arrived = Save-FixtureMessage $two $packageOnly
Assert ($arrived.Read -and $arrived.RemindAt -eq $later -and $arrived.Notes -eq $latest.body -and @(Get-FixtureHistory $two).Count -eq 1) 'A matching package merges with a snoozed GitHub announcement'
$reopened = New-FixtureInbox 'test'
Assert (!(Confirm-FixtureMessage $reopened $arrived $true ($later - 1)) -and (Confirm-FixtureMessage $reopened $arrived $true $later) -and
    !(Confirm-FixtureMessage $one $early $true ($later + 1))) 'The 24-hour reminder survives restart and fires only once'
Assert (@(Get-FixtureHistory (New-FixtureInbox 'another-source')).Count -eq 0) 'History is isolated by update source'
foreach ($index in 3..12) {
    $next = $from.Invoke($null, @($null, $latest, $local.version, $local.version))
    $next.Version = "9.0.$index.0"
    $newest = Save-FixtureMessage $two $next
}
$history = @(Get-FixtureHistory (New-FixtureInbox 'test'))
Assert ($history.Count -eq 8 -and $history[0].Version -eq '9.0.12.0' -and !$newest.Read) 'Newer versions stay unread and history retains the eight most recent messages'

# Use the real feed resolver on a local dummy game image. A changed package must stop before any installer writes.
[IO.File]::WriteAllText($ver, $local.gameVersion)
$published = $liveOffer
$published.PSObject.Properties.Remove('consoleFiles') # A legacy offer with an independently varied plugin hash.
$published.PSObject.Properties.Remove('latestSourceConsoleVersion')
$published.gameHash = (Get-FileHash -LiteralPath $game).Hash
$published.keepaliveReferenceHash = $published.gameHash
$published.version = $future.version
$published.previousConsoleVersion = $local.version
if ($published.roomBuilds) { $published.roomBuilds.version = $published.version }
$published.revision = (Get-Content -Raw -Encoding UTF8 -LiteralPath $record | ConvertFrom-Json).revision
$published.pluginHash = $future.pluginHash
Offer
$inspectUpdates = $installerType.GetMethod('InspectUpdates', $instance)
$conflict = $false
try { $inspectUpdates.Invoke($probe, @($game.psobject.BaseObject, '', $false, [Threading.CancellationToken]::None, '')).GetAwaiter().GetResult() | Out-Null }
catch { $conflict = $_.Exception.GetBaseException().Message.Contains('同一发布编号') }
Assert $conflict 'The background check refuses a different plugin ZIP under an installed revision'
$published.revision++
Offer
$scan = $inspectUpdates.Invoke($probe, @($game.psobject.BaseObject, '', $false, [Threading.CancellationToken]::None, '')).GetAwaiter().GetResult()
$expected = Get-InspectionField $scan 'Offer'
Assert ($expected.version -eq $future.version -and (Get-InspectionField $scan 'Plugin')) 'Background inspection resolves a newer compatible feed without installing it'
$beforeReceipt = FileState $record
$published.consoleZipHash = 'A' * 64
Offer
$blocked = $false
try {
    $installerType.GetMethod('CheckAndUpdate', $instance).Invoke($probe, @($game.psobject.BaseObject, '', '', $false, [Progress[string]]::new(), $expected.psobject.BaseObject)).GetAwaiter().GetResult() | Out-Null
} catch { $blocked = $_.Exception.GetBaseException().Message.Contains('可用版本已变化') }
Assert ($blocked -and (FileState $record) -eq $beforeReceipt -and !(Test-Path (Join-Path $profileDir ('installedPlugins/tataruhelper/' + $future.version)))) 'A changed Windows package stops the confirmed action before installation'
$published.consoleZipHash = $expected.consoleZipHash
$checkAndUpdate = $installerType.GetMethod('CheckAndUpdate', $instance)
$newVersion = $published.version
$published.version = '1.0.3.1'
$published.previousConsoleVersion = '1.0.3.0'
if ($published.roomBuilds) { $published.roomBuilds.version = $published.version }
Offer
$blocked = $false
try { $checkAndUpdate.Invoke($probe, @($game.psobject.BaseObject,'','',$false,[Progress[string]]::new(),$null)).GetAwaiter().GetResult() | Out-Null }
catch { $blocked = $_.Exception.GetBaseException().Message.Contains('不能安装较旧') }
Assert ($blocked -and (FileState $record) -eq $beforeReceipt) 'A higher revision cannot install an older patch through one-click repair'
$published.version = $newVersion
if ($published.roomBuilds) { $published.roomBuilds.version = $published.version }
$latestLink = $githubType.GetField('LatestWindows', $static).GetRawConstantValue()
Assert ($latestLink -ceq 'https://github.com/florence130/Moniqi.Practice/releases/latest/download/Moniqi-Practice-Windows.zip') 'The manual action always uses the official latest Windows link'
foreach ($predecessor in '9.0.1.0',$null) {
    $published.previousConsoleVersion = $predecessor
    Offer
    $scan = $inspectUpdates.Invoke($probe, @($game.psobject.BaseObject, '', $false, [Threading.CancellationToken]::None, '')).GetAwaiter().GetResult()
    $manual = Get-InspectionField $scan 'ManualDownload'
    Assert ($manual.version -eq $future.version -and !(Get-InspectionField $scan 'Offer') -and
        !(Get-InspectionField $scan 'NeedsSetup') -and (Get-InspectionField $scan 'Status').Contains('下载最新版')) 'A skipped or unspecified predecessor offers a full download only'
    Assert ($from.Invoke($null, @($scan, $null, $local.version, $local.version)).Version -eq $future.version -and
        !$sameOffer.Invoke($null, @($expected, $manual))) 'The manual notice survives a news outage and invalidates earlier confirmation'
    foreach ($confirmation in $null,$expected) {
        $blocked = $false
        try { $checkAndUpdate.Invoke($probe, @($game.psobject.BaseObject, '', '', $false, [Progress[string]]::new(), $confirmation)).GetAwaiter().GetResult() | Out-Null }
        catch { $blocked = $_.Exception.GetBaseException().GetType().Name -eq 'FullDownloadRequiredException' }
        Assert ($blocked -and (FileState $record) -eq $beforeReceipt -and !(Test-Path (Join-Path $profileDir ('installedPlugins/tataruhelper/' + $future.version)))) 'Both setup and a previously confirmed action stop before writing a cross-version update'
    }
    $beforeDesktop = FileState $oldConsoleExe
    $blocked = $false
    try { $applyConsoleUpdate.Invoke($selfUpdater, @($selfUpdateTarget.psobject.BaseObject, $manual, $localFeedPath.psobject.BaseObject, [Progress[string]]::new())).GetAwaiter().GetResult() | Out-Null }
    catch { $blocked = $_.Exception.GetBaseException().GetType().Name -eq 'FullDownloadRequiredException' }
    Assert ($blocked -and (FileState $oldConsoleExe) -eq $beforeDesktop -and !$consoleUpdateAvailable.Invoke($null, @($oldConsoleExe.psobject.BaseObject, $manual))) 'The self-updater rejects a cross-version archive before extraction'
}
foreach ($invalidVersion in 'invalid','9.0.2.0','9.0.3.0','9.0.1') {
    $published.previousConsoleVersion = $invalidVersion
    Offer
    $blocked = $false
    try { $null = $releaseType.GetMethod('ParseOffer', $static).Invoke($null, @([IO.File]::ReadAllText($entry))) }
    catch { $blocked = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert $blocked 'Reject an invalid, equal, newer or noncanonical predecessor'
}
$published.previousConsoleVersion = $local.version
Offer
$cancel = [Threading.CancellationTokenSource]::new()
$cancel.Cancel()
$cancelled = $false
try { $inspectUpdates.Invoke($probe, @($game.psobject.BaseObject, '', $false, $cancel.Token, '')).GetAwaiter().GetResult() | Out-Null }
catch { $cancelled = $_.Exception.GetBaseException() -is [OperationCanceledException] }
finally { $cancel.Dispose() }
Assert $cancelled 'Changing source or closing the console cancels a pending version check'

[ordered]@{desktop=(Get-FileHash $desktop).Hash; checks=$checks; count=$checks.Count} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $work 'results.json') -Encoding UTF8
Write-Output "$($checks.Count) automatic-version checks passed."
