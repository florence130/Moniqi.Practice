param(
    [Parameter(Mandatory)][string]$BuildRoot,
    [Parameter(Mandatory)][string]$WorkRoot,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$BlueProfile,
    [Parameter(Mandatory)][string]$SoilFrameworkArchive,
    [string]$PreviousSoilFrameworkArchive,
    [Parameter(Mandatory)][string]$SoilLauncherFull,
    [Parameter(Mandatory)][string]$SoilLauncherPortable
)
# Windows PowerShell 5.1. Replay the baseline publisher metadata from the verified
# archives so a later official rollout cannot change the repair fixture mid-run.
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a new fixture directory.' }
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Run this check with Windows PowerShell 5.1.' }
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$root = (New-Item -ItemType Directory -Path $WorkRoot).FullName
$bundle = Join-Path $root 'PracticeConsole'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Net.Http
Add-Type -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll' -Path (Join-Path $PSScriptRoot 'LoaderChecks/PracticeMetadataFixture.cs')
$transport = [PracticeMetadataFixture]::new()
$distribution = (Resolve-Path -LiteralPath (Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip')).Path
[IO.Compression.ZipFile]::ExtractToDirectory($distribution, $bundle)
$feedDirectory = Join-Path $root 'practice-updates'
Copy-Item -LiteralPath (Join-Path $BuildRoot 'practice-updates') -Destination $feedDirectory -Recurse
$gameFile = (Resolve-Path -LiteralPath $Game).Path
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $bundle 'MoniqiConsole.exe'))
$installer = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$channelType = $assembly.GetType('Moniqi.Desktop.PracticeChannel', $true)
$static = [Reflection.BindingFlags]'Static, NonPublic'
$instance = [Reflection.BindingFlags]'Instance, NonPublic'
$releaseType = $assembly.GetType('Moniqi.Desktop.ReleaseInfo', $true)
$release = $releaseType.GetMethod('Read', $static).Invoke($null, $null)
$release.updateBaseUrl = ''
$soilRelease = $releaseType.GetMethod('ForChannel', $instance).Invoke($release, @([Enum]::Parse($channelType, 'Soil')))
$feedPath = Join-Path $feedDirectory ('desktop/' + $release.gameVersion + '.json')
if (!(Test-Path $feedPath)) { $feedPath = Join-Path $feedDirectory ($release.gameVersion + '.json') }
$feedText = [IO.File]::ReadAllText($feedPath)
$parseOffer = $releaseType.GetMethod('ParseOffer', $static)
$ctor = $installer.GetConstructors($instance) | Where-Object { $_.GetParameters().Length -eq 5 }
$checks = New-Object 'Collections.Generic.List[string]'
function Assert-LoginCheck([bool]$condition, [string]$label) {
    if (!$condition) { throw $label }
    $checks.Add($label)
    Write-Output "PASS $label"
}
function Invoke-LoginMember([string]$name, [object[]]$parameters, $target=$null) {
    $flags = if ($target) { $instance } else { $static }
    $method = $installer.GetMethod($name, $flags)
    if (!$method) { throw "Missing installer method $name" }
    for ($index = 0; $index -lt $parameters.Length; $index++) {
        if ($null -ne $parameters[$index]) { $parameters[$index] = $parameters[$index].psobject.BaseObject }
    }
    $result = $method.Invoke($target, $parameters)
    if ($result -is [Threading.Tasks.Task]) { return $result.GetAwaiter().GetResult() }
    return $result
}
function New-LoginFixture([string]$folder, [string]$channel) {
    $kind = [Enum]::Parse($channelType, $channel)
    $fixture = $ctor.Invoke(@($folder.psobject.BaseObject, $cache.psobject.BaseObject, $bundle.psobject.BaseObject, $release.psobject.BaseObject, $kind))
    if ($channel -eq 'Soil') { $installer.GetProperty('MetadataHandler',$instance).SetValue($fixture,$transport.Factory) }
    return $fixture
}
function Get-LoginDescription($fixture) {
    Invoke-LoginMember 'PreparePracticeLogin' @($gameFile,'','',[Progress[string]]::new()) $fixture
}
function Copy-VerifiedFixture([string]$source, [string]$expected) {
    if ((Get-FileHash -LiteralPath $source).Hash -ne $expected) { throw "Unexpected archive $source" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $cache ($expected + '.package'))
}
function Get-FixtureHash([string]$file) { (Get-FileHash -LiteralPath $file).Hash }
function Write-FixtureText([string]$file, [string]$contents) { [IO.File]::WriteAllText($file, $contents, [Text.UTF8Encoding]::new($false)) }

$cache = (New-Item -ItemType Directory -Path (Join-Path $root 'cache')).FullName
$blue = (New-Item -ItemType Directory -Path (Join-Path $root '蓝月 fixture')).FullName
$soil = (New-Item -ItemType Directory -Path (Join-Path $root '橙月 fixture')).FullName
$primary = New-LoginFixture $blue 'Blue'
$orange = New-LoginFixture $soil 'Soil'
$contract = $installer.GetProperty('Soil', $static).GetValue($null, $null)
$client = $assembly.GetType('AnoMech.Cn.CnClientRelease', $true).GetField('Current', $static).GetValue($null)
$fullHash = $installer.GetField('SoilFullHash', $static).GetRawConstantValue()
$portableHash = $installer.GetField('SoilPortableHash', $static).GetRawConstantValue()
$launcherVersion = $installer.GetField('SoilLauncherVersion', $static).GetRawConstantValue()
Assert-LoginCheck ((Get-FixtureHash $gameFile) -eq $release.gameHash) 'Read-only client matches the candidate'
Assert-LoginCheck ($release.soilRelease -and $release.soilRelease -eq $contract.Release) 'Desktop bundle declares the embedded Soil release'
$desktopFeed = $parseOffer.Invoke($null, @($feedText))
Assert-LoginCheck ((Get-FixtureHash $distribution) -eq $desktopFeed.consoleZipHash -and (Get-FixtureHash $assembly.Location) -eq $desktopFeed.consoleHash) 'The tested desktop and Windows ZIP match the feed'
Assert-LoginCheck ((Invoke-LoginMember 'SupportsSoil' @($soilRelease)) -and !(Invoke-LoginMember 'SupportsSoil' @($release)) -and
    $soilRelease.pluginHash -ne $release.pluginHash -and $soilRelease.pluginBuildId -ne $release.pluginBuildId -and
    $soilRelease.files.'tataruhelper.dll' -ne $release.files.'tataruhelper.dll') 'Each loader has its own plugin build and package'
Assert-LoginCheck ($desktopFeed.roomBuilds.blue -ceq $release.files.'tataruhelper.dll' -and
    $desktopFeed.roomBuilds.soil -ceq $soilRelease.files.'tataruhelper.dll' -and $desktopFeed.roomBuilds.version -ceq $release.version) 'Room pair identifies both exact plugin DLLs'
foreach ($case in 'missing-payload','missing-release','wrong-file','same-dll','same-repository','same-url','same-build','same-hash','room-blue','room-soil','room-version') {
    $offer = $feedText | ConvertFrom-Json
    switch ($case) {
        'missing-payload' { $offer.PSObject.Properties.Remove('soilPlugin') }
        'missing-release' { $offer.PSObject.Properties.Remove('soilRelease') }
        'wrong-file' { $offer.soilPlugin.files.'NOTICE.txt' = 'bad' }
        'same-dll' { $offer.soilPlugin.files.'tataruhelper.dll' = $offer.files.'tataruhelper.dll' }
        'same-repository' { $offer.soilPlugin.pluginRepository = $offer.pluginRepository }
        'same-url' { $offer.soilPlugin.pluginUrl = $offer.pluginUrl }
        'same-build' { $offer.soilPlugin.pluginBuildId = $offer.pluginBuildId }
        'same-hash' { $offer.soilPlugin.pluginHash = $offer.pluginHash }
        'room-blue' { $offer.roomBuilds.blue = 'F' * 64 }
        'room-soil' { $offer.roomBuilds.soil = 'F' * 64 }
        'room-version' { $offer.roomBuilds.version = '0.0.0.0' }
    }
    $blocked = $false
    $text = $offer | ConvertTo-Json -Depth 8
    try { $null = $parseOffer.Invoke($null, @($text.psobject.BaseObject)) }
    catch { $blocked = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert-LoginCheck $blocked "Reject an inconsistent dual feed ($case)"
}
$old = $feedText | ConvertFrom-Json
$old.PSObject.Properties.Remove('soilPlugin')
$old.PSObject.Properties.Remove('soilRelease')
$old.PSObject.Properties.Remove('roomBuilds')
$old.revision++
$oldText = $old | ConvertTo-Json -Depth 8
$oldRelease = $parseOffer.Invoke($null, @($oldText.psobject.BaseObject))
Assert-LoginCheck ($oldRelease.pluginHash -eq $release.pluginHash -and !(Invoke-LoginMember 'SupportsSoil' @($oldRelease))) 'A previous blue-only feed remains valid for blue only'
Write-FixtureText $feedPath $oldText
$resolved = Invoke-LoginMember 'ResolveRelease' @($release.gameVersion,$release.gameHash,'',$true,[Threading.CancellationToken]::None,$true) $orange
Assert-LoginCheck ($resolved.Item1.pluginHash -eq $soilRelease.pluginHash -and $resolved.Item2 -eq $bundle) 'A newer blue-only feed cannot replace the bundled Soil plugin'
Write-FixtureText $feedPath $feedText
foreach ($fixture in $primary,$orange) {
    $isOrange = $fixture -eq $orange
    $expected = if ($isOrange) { $soilRelease } else { $release }
    $file = if ($isOrange) { 'tataruhelper-soil.zip' } else { 'tataruhelper.zip' }
    $index = if ($isOrange) { 'dalamud-repo-soil.json' } else { 'dalamud-repo.json' }
    $repo = [IO.File]::ReadAllText((Join-Path $feedDirectory $index)) | ConvertFrom-Json
    $resolved = Invoke-LoginMember 'ResolveRelease' @($release.gameVersion,$release.gameHash,'',$false,[Threading.CancellationToken]::None,$true) $fixture
    $relative = 'packages/' + $expected.pluginHash.ToLowerInvariant() + '/' + $file
    $remote = $releaseType.GetProperty('FeedPackageUrl', $instance).GetValue($resolved.Item1, $null)
    Assert-LoginCheck ($resolved.Item1.pluginBuildId -eq $expected.pluginBuildId -and $remote.EndsWith($relative) -and
        (Get-FixtureHash (Join-Path $resolved.Item2 $file)) -eq $expected.pluginHash -and
        (Get-FixtureHash (Join-Path $bundle $file)) -eq $expected.pluginHash) "Local and remote package paths select $file"
    Assert-LoginCheck ($expected.pluginRepository.EndsWith('/' + $index) -and $repo.DownloadLinkInstall -eq $expected.pluginUrl -and
        $repo.DownloadLinkUpdate -eq $expected.pluginUrl -and $expected.pluginUrl.EndsWith('/' + $file)) "Dedicated repository selects $file for install and update"
    $minVersion = $client.MinimumDalamudVersion
    $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $bundle $file))
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('tataruhelper.json').Open())
        try { $inner = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    } finally { $archive.Dispose() }
    Assert-LoginCheck ($repo.MinimumDalamudVersion -ceq $minVersion -and $inner.MinimumDalamudVersion -ceq $minVersion) "Index and $file declare the actual host minimum $minVersion"
}
Assert-LoginCheck ((Invoke-LoginMember 'ProfileFor' @([Enum]::Parse($channelType, 'Soil'))) -ne (Invoke-LoginMember 'ProfileFor' @([Enum]::Parse($channelType, 'Blue')))) 'Production profile roots differ'
$diagnostic = $assembly.GetType('Moniqi.Desktop.PracticeLoadDiagnostic', $true).GetMethod('Describe', $static)
$explain = $assembly.GetType('Moniqi.Desktop.PracticeLoadDiagnostic', $true).GetMethod('Explain', $static)
$oldFailure = '当前卫月的 Dalamud.dll 与塔塔露帮手验证的文件不匹配。'
Assert-LoginCheck ($explain.Invoke($null, @($oldFailure)) -like '*旧版*重新安装*' -and
    $explain.Invoke($null, @('another failure')) -ceq 'another failure') 'Recognize the retired compatibility message without masking unrelated errors'
foreach ($messages in @(
    @{load='Loading tataruhelper.dll'; fail='Error while loading tataruhelper'; done='Finished loading tataruhelper'; unload='Unloading tataruhelper'},
    @{load='正在加载 tataruhelper.dll'; fail='加载 tataruhelper 时出错'; done='加载插件 tataruhelper 完成'; unload='正在卸载 tataruhelper'}
)) {
    $prefix = '2026-12-20 01:30:01.123 +09:00 [ERR] [LocalPlugin] '
    $failure = $prefix + $messages.fail + "`r`nSystem.IO.FileNotFoundException: missing fixture"
    $detail = $diagnostic.Invoke($null, @([IO.StringReader]::new($failure)))
    Assert-LoginCheck ($detail -like '*missing fixture*') "Read the loader error for $($messages.fail)"
    foreach ($next in 'load','done','unload') {
        $log = $failure + "`r`n" + $prefix + $messages.$next
        Assert-LoginCheck ($null -eq $diagnostic.Invoke($null, @([IO.StringReader]::new($log)))) "Clear a past failure on $($messages.$next)"
    }
}
Copy-VerifiedFixture $SoilFrameworkArchive $contract.ArchiveSha256
Copy-VerifiedFixture $SoilLauncherFull $fullHash
$soilConfig = Join-Path $soil 'launcherConfig.json'
$blueConfig = Join-Path $blue 'launcherConfigV3.json'
$fallback = Join-Path $root 'managed fallback'
Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($soil,$fallback)) -eq $fallback -and
    !(Test-Path -LiteralPath $fallback)) 'Discovering an empty profile does not create or adopt it'
$blueOnly = Join-Path $root 'old V3'
[IO.Directory]::CreateDirectory((Join-Path $blueOnly 'installedPlugins')) | Out-Null
Write-FixtureText (Join-Path $blueOnly 'launcherConfigV3.json') '{}'
Write-FixtureText (Join-Path $blueOnly 'dalamudConfig.json') '{}'
Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($blueOnly,$fallback)) -eq $fallback) 'V3 and installed plugins alone do not identify Soil'
$nativeRoot = $installer.GetProperty('NativeSoilProfile', $static).GetValue($null, $null)
$supportRoot = $installer.GetProperty('ManagedSoilProfile', $static).GetValue($null, $null)
Assert-LoginCheck ($nativeRoot -eq (Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'XIVLauncherCN') -and
    (Invoke-LoginMember 'SoilSupportRoot' @($nativeRoot)) -eq $supportRoot -and $supportRoot -ne $nativeRoot) 'Native login keeps helper downloads and runtime outside the roaming profile'
Write-FixtureText $soilConfig '{"SchemaVersion":4,"Game":{"PatchPath":"E:\\fixture-patches"},"Dalamud":{"Enabled":false,"InjectionDelayMS":15.25},"Account":{"Sample":"keep"},"Future":{"Large":9223372036854775807,"Null":null}}'
$thirdParty = Join-Path $soil 'installedPlugins\Example\1.0.0.0\Example.dll'
$thirdSettings = Join-Path $soil 'pluginConfigs\Example.json'
$previous = Join-Path $soil 'installedPlugins\tataruhelper\1.0.2.0'
foreach ($directory in (Split-Path $thirdParty),(Split-Path $thirdSettings),$previous) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
Write-FixtureText $thirdParty 'unrelated fixture'
Write-FixtureText $thirdSettings '{"Enabled":false,"Large":9223372036854775807}'
$thirdHashes = (Get-FixtureHash $thirdParty) + (Get-FixtureHash $thirdSettings)
$oldId = [Guid]::NewGuid().ToString('D')
Write-FixtureText (Join-Path $previous 'tataruhelper.json') ('{"InternalName":"tataruhelper","AssemblyVersion":"1.0.2.0","WorkingPluginId":"' + $oldId + '","Disabled":true}')
Write-FixtureText (Join-Path $previous 'tataruhelper.dll') 'old manual fixture'
$configBeforeDiscovery = Get-FixtureHash $soilConfig
$chosen = Invoke-LoginMember 'SelectSoilProfile' @($soil,$fallback)
Assert-LoginCheck ($chosen -ceq $soil -and (Get-FixtureHash $soilConfig) -eq $configBeforeDiscovery) 'Select the existing v4 profile without rewriting it'
$orange = New-LoginFixture $chosen 'Soil'
$realFeed = '{"Assets":[{"Type":"Full","Version":"' + $launcherVersion + '","SHA256":"' + $fullHash + '"}]}'
$transport.Orange = $contract.Release
$transport.OrangeLauncher = $realFeed
$reference = [IO.Directory]::CreateDirectory((Join-Path $root 'verified-soil-reference')).FullName
Invoke-LoginMember 'ExtractVerifiedArchive' @($SoilFrameworkArchive,$reference)
$referenceList = Join-Path $reference 'hashes.json'
Assert-LoginCheck ((Get-FixtureHash $referenceList) -eq $contract.HashListSha256) 'Use the verified baseline publisher file list for deterministic login and repair checks'
$transport.Files = [IO.File]::ReadAllBytes($referenceList)
if ($PreviousSoilFrameworkArchive) {
    $priorDigest = Get-FixtureHash $PreviousSoilFrameworkArchive
    $prior = $client.CompatibleSoil | Where-Object ArchiveSha256 -eq $priorDigest | Select-Object -First 1
    if (!$prior) { throw 'Use a reviewed earlier Soil distribution.' }
    Copy-VerifiedFixture $PreviousSoilFrameworkArchive $prior.ArchiveSha256
    $priorHooks = Join-Path $soil ('addon\Hooks\' + $prior.Release)
    [IO.Directory]::CreateDirectory($priorHooks) | Out-Null
    Invoke-LoginMember 'ExtractVerifiedArchive' @($PreviousSoilFrameworkArchive,$priorHooks)
    $priorList = [IO.File]::ReadAllBytes((Join-Path $priorHooks 'hashes.json'))
    $priorTarget = Invoke-LoginMember 'ValidateSoilDistribution' @($prior.Release,$priorList,$realFeed)
    $verifyHooks = $priorTarget.GetType().GetMethod('Ready', $instance)
    Assert-LoginCheck ($verifyHooks.Invoke($priorTarget, @($priorHooks.psobject.BaseObject)) -and
        $priorTarget.GetType().GetProperty('Compatible',$instance).GetValue($priorTarget,$null)) 'The reviewed earlier Soil distribution is compatible'
    $priorHash = Get-FixtureHash (Join-Path $priorHooks 'Dalamud.dll')
    Write-FixtureText (Join-Path $soil 'dalamudConfig.json') '{}'
    $oldOnly = Join-Path $root 'previous hooks only'
    $oldDir = [IO.Directory]::CreateDirectory((Join-Path $oldOnly ('addon\Hooks\' + $prior.Release))).FullName
    Write-FixtureText (Join-Path $oldOnly 'dalamudConfig.json') '{}'
    Copy-Item -LiteralPath (Join-Path $priorHooks 'Dalamud.dll') -Destination $oldDir
    Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($oldOnly,$fallback)) -eq $oldOnly) 'Discover a previous verified Soil profile without launcher settings'
}
Write-FixtureText $feedPath '{not a usable feed'
$start = Get-LoginDescription $orange
Write-FixtureText $feedPath $feedText
$launcher = Join-Path $soil "moniqi-launcher\soil\$launcherVersion\current\XIVLauncherCN.exe"
$hooks = Join-Path $soil ('addon\Hooks\' + $contract.Release)
Assert-LoginCheck ($start.FileName -eq $launcher -and $start.WorkingDirectory -eq (Split-Path $launcher) -and !$start.UseShellExecute) 'Soil launches its own verified portable executable'
Assert-LoginCheck ($start.Arguments -ceq ('--roamingPath "' + $soil + '"') -and !(Test-Path -LiteralPath $fallback)) 'Soil receives only the selected existing profile'
Assert-LoginCheck (!$start.EnvironmentVariables['DALAMUD_RUNTIME'] -and !$start.EnvironmentVariables['XL_NOAUTOUPDATE'] -and $start.EnvironmentVariables['DOTNET_ROOT_X64']) 'Soil receives no blue runner or runtime override'
$list = [IO.File]::ReadAllBytes((Join-Path $hooks 'hashes.json'))
$target = Invoke-LoginMember 'ValidateSoilDistribution' @($contract.Release,$list,$realFeed)
$verifyHooks = $target.GetType().GetMethod('Ready', $instance)
Assert-LoginCheck ($verifyHooks.Invoke($target,@($hooks.psobject.BaseObject)) -and (Test-Path -LiteralPath (Join-Path $hooks 'Dalamud.Injector.exe'))) 'Full Soil hooks tree passes the upstream file list'
if ($PreviousSoilFrameworkArchive) {
    $dll = Join-Path $soil ('installedPlugins\tataruhelper\' + $release.version + '\tataruhelper.dll')
    $stamp = [IO.File]::GetLastWriteTimeUtc($dll)
    $transport.Orange = $prior.Release
    $transport.Files = $priorList
    $earlier = Get-LoginDescription $orange
    Assert-LoginCheck ($earlier.FileName -eq $start.FileName -and [IO.File]::GetLastWriteTimeUtc($dll) -eq $stamp -and
        (Get-FixtureHash $dll) -eq $soilRelease.files.'tataruhelper.dll') 'Official rollback uses the same installed Orange plugin'
    $transport.Orange = $contract.Release
    $transport.Files = $list
    $later = Get-LoginDescription $orange
    Assert-LoginCheck ($later.FileName -eq $start.FileName -and [IO.File]::GetLastWriteTimeUtc($dll) -eq $stamp) 'Returning to the current Orange host does not rewrite the plugin'
    Assert-LoginCheck ((Get-FixtureHash (Join-Path $priorHooks 'Dalamud.dll')) -eq $priorHash -and
        !$verifyHooks.Invoke($target,@($priorHooks.psobject.BaseObject)) -and !$verifyHooks.Invoke($priorTarget,@($hooks.psobject.BaseObject))) 'Login stages the current release beside the previous one and rejects swapped identities'
    $displaced = Join-Path $root 'first verified framework'
    if (!(Resolve-Path -LiteralPath $hooks).Path.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase) -or
        ![IO.Path]::GetFullPath($displaced).StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid fixture path.' }
    Move-Item -LiteralPath $hooks -Destination $displaced
    $offline = Invoke-LoginMember 'CachedSoilTarget' @() $orange
    Assert-LoginCheck ($offline.GetType().GetField('Release',$instance).GetValue($offline) -eq $prior.Release) 'Offline login can recover the previous complete Orange release'
    $scan = Invoke-LoginMember 'InspectUpdates' @($gameFile,'',$true,[Threading.CancellationToken]::None,'') $orange
    Assert-LoginCheck ($scan.GetType().GetProperty('Status', $instance).GetValue($scan, $null).Contains($contract.Release) -and
        !(Test-Path -LiteralPath $hooks)) 'A read-only scan identifies the required official Soil version when only its predecessor is present'
    $updated = Invoke-LoginMember 'CheckAndUpdate' @($gameFile,'','',$false,[Progress[string]]::new(),$null) $orange
    Assert-LoginCheck ($updated -and $verifyHooks.Invoke($target,@($hooks.psobject.BaseObject)) -and
        (Get-FixtureHash (Join-Path $priorHooks 'Dalamud.dll')) -eq $priorHash) 'One click adds the current framework without deleting the previous release'
}
$hooksOnly = Join-Path $root 'hooks only'
$hooksOnlyDir = [IO.Directory]::CreateDirectory((Join-Path $hooksOnly ('addon\Hooks\' + $contract.Release))).FullName
Write-FixtureText (Join-Path $hooksOnly 'dalamudConfig.json') '{}'
Write-FixtureText (Join-Path $hooksOnlyDir 'Dalamud.dll') 'wrong host'
Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($hooksOnly,$fallback)) -eq $fallback) 'A matching folder name alone is insufficient to adopt an unconfigured profile'
Copy-Item -LiteralPath (Join-Path $hooks 'Dalamud.dll') -Destination $hooksOnlyDir -Force
Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($hooksOnly,$fallback)) -eq $hooksOnly) 'Recognize the exact Soil binary and settings without a launcher configuration'
Assert-LoginCheck (!(Test-Path -LiteralPath $blueConfig) -and !(Test-Path -LiteralPath (Join-Path $soil 'launcherConfigV3.json')) -and !(Test-Path -LiteralPath (Join-Path $soil 'moniqi-framework'))) 'Orange preparation never deploys a blue tree'
$rawConfig = [IO.File]::ReadAllText($soilConfig)
$config = $rawConfig | ConvertFrom-Json
$gameRoot = Split-Path (Split-Path $gameFile)
$pathKey = if (Test-Path -LiteralPath (Join-Path $gameRoot 'rail_files\rail_game_identify.json')) { 'WeGamePath' } else { 'GamePath' }
Assert-LoginCheck ($config.SchemaVersion -eq 4 -and $config.Game.$pathKey -eq $gameRoot -and $config.Dalamud.Enabled) 'Soil v4 records the selected client and enables Dalamud'
Assert-LoginCheck ((Invoke-LoginMember 'GameFromLauncherConfig' @($soilConfig)) -eq $gameFile) 'Read-only game discovery understands the Soil settings'
Assert-LoginCheck ((Invoke-LoginMember 'ConfigureSoil' @($soil,$gameFile,$false)) -and $rawConfig -ceq [IO.File]::ReadAllText($soilConfig)) 'Inspecting an existing Soil configuration leaves it unchanged'
Assert-LoginCheck ($config.Game.PatchPath -eq 'E:\fixture-patches' -and $config.Account.Sample -eq 'keep' -and $config.Dalamud.InjectionDelayMS -eq 15.25 -and $rawConfig.Contains('9223372036854775807') -and $null -eq $config.Future.Null) 'Soil preserves unrelated settings and numeric precision'
$plugin = 'installedPlugins\tataruhelper\' + $release.version + '\tataruhelper.dll'
$soilPlugin = Join-Path $soil $plugin
Assert-LoginCheck ((Get-FixtureHash $soilPlugin) -eq $soilRelease.files.'tataruhelper.dll') 'Soil uses its own packaged plugin'
$manual = [IO.File]::ReadAllText([IO.Path]::ChangeExtension($soilPlugin,'json')) | ConvertFrom-Json
$oldCopies = @(Get-ChildItem -LiteralPath (Join-Path $soil 'moniqi-install') -Directory -Filter 'tataruhelper-1.0.2.0-*')
Assert-LoginCheck ($manual.WorkingPluginId -eq $oldId -and $manual.Disabled -and !(Test-Path -LiteralPath $previous) -and
    $oldCopies.Count -eq 1 -and [IO.File]::ReadAllText((Join-Path $oldCopies[0].FullName 'tataruhelper.dll')) -ceq 'old manual fixture') 'Preserve manual identity and disable state and archive the verified prior version outside discovery'
$soilRepos = Join-Path $soil 'dalamudConfig.json'
$mixed = [ordered]@{ RepoList=@(
    @{Url=(' ' + $soilRelease.pluginRepository + ' ');IsEnabled=$false;Custom='preserve'},
    @{Url=$soilRelease.pluginRepository;IsEnabled=$true},@{Url=$release.pluginRepository;IsEnabled=$true},
    @{Url='https://example.org/third';IsEnabled=$false})
    ThirdRepoList=@(@{Url=$soilRelease.pluginRepository;IsEnabled=$false},@{Url=$release.pluginRepository;IsEnabled=$true},
        @{Url='https://example.org/legacy';IsEnabled=$false}) }
Write-FixtureText $soilRepos ($mixed | ConvertTo-Json -Depth 8)
$null = Get-LoginDescription $orange
$clean = [IO.File]::ReadAllText($soilRepos) | ConvertFrom-Json
Assert-LoginCheck ($clean.RepoList.Count -eq 2 -and $clean.RepoList[0].Url -ceq $soilRelease.pluginRepository -and
    $clean.RepoList[0].IsEnabled -and $clean.RepoList[0].Custom -ceq 'preserve' -and !$clean.RepoList[1].IsEnabled -and
    $clean.ThirdRepoList.Count -eq 1 -and $clean.ThirdRepoList[0].Url -ceq 'https://example.org/legacy') 'Ready login fixes duplicate, disabled and opposing helper sources and preserves unrelated repo settings'
Copy-Item -LiteralPath $oldCopies[0].FullName -Destination $previous -Recurse
$null = Get-LoginDescription $orange
Assert-LoginCheck (!(Test-Path -LiteralPath $previous) -and
    ((Get-FixtureHash $thirdParty) + (Get-FixtureHash $thirdSettings)) -eq $thirdHashes) 'Reintroduced stale helper is retired even on an otherwise ready login and unrelated files are unchanged'
$state = @($soilConfig,$launcher,$soilPlugin,(Join-Path $hooks 'Dalamud.dll')) | ForEach-Object { (Get-Item -LiteralPath $_).LastWriteTimeUtc.Ticks }
$startAgain = Get-LoginDescription $orange
$after = @($soilConfig,$launcher,$soilPlugin,(Join-Path $hooks 'Dalamud.dll')) | ForEach-Object { (Get-Item -LiteralPath $_).LastWriteTimeUtc.Ticks }
Assert-LoginCheck ($startAgain.Arguments -ceq $start.Arguments -and (($state -join ',') -ceq ($after -join ','))) 'Repeated orange login reuses the prepared files'

$scan = Invoke-LoginMember 'InspectUpdates' @($gameFile,'',$true,[Threading.CancellationToken]::None,'') $orange
Assert-LoginCheck (!$scan.GetType().GetProperty('NeedsSetup', $instance).GetValue($scan, $null)) 'Orange-only installation is reported ready without blue components'
$relabelled = Invoke-LoginMember 'ValidateSoilDistribution' @('99-01-02-03',$list,$realFeed)
Assert-LoginCheck ($verifyHooks.Invoke($relabelled,@($hooks.psobject.BaseObject)) -and
    $relabelled.GetType().GetMethod('DirectoryFor',$instance).Invoke($relabelled,@($soil.psobject.BaseObject)).EndsWith('99-01-02-03')) 'An identical verified distribution under a new label uses the official directory'
$reissued = Invoke-LoginMember 'ValidateSoilDistribution' @($contract.Release,$list,$realFeed.Replace($fullHash, ('1' * 64)))
$candidate = $reissued.GetType().GetField('Launcher',$instance).GetValue($reissued)
Assert-LoginCheck (!$candidate.GetType().GetField('Pinned',$instance).GetValue($candidate)) 'A same-version launcher reissue enters independent package verification'
foreach ($case in 'new-launcher','new-framework','replaced-framework','empty-feed','invalid-release','release-path') {
    $version = switch ($case) {
        'new-framework' { '99-01-02-03' }
        'invalid-release' { '' }
        'release-path' { '../26-12-21-01' }
        default { $contract.Release }
    }
    $feed = switch ($case) {
        'new-launcher' { $realFeed.Replace(']}', ',{"Type":"Full","Version":"99.0.0"}]}') }
        'empty-feed' { '{}' }
        default { $realFeed }
    }
    [byte[]]$bytes = if ($case -in 'replaced-framework','new-framework') { @(0,1,2) } else { $list }
    $blocked = $false
    try { Invoke-LoginMember 'ValidateSoilDistribution' @($version,$bytes,$feed) }
    catch {
        # The validation error may wrap the JSON parser's original exception.
        for ($reason = $_.Exception; $reason; $reason = $reason.InnerException) {
            if ($reason -is [IO.InvalidDataException]) { $blocked = $true; break }
        }
    }
    Assert-LoginCheck $blocked "Reject upstream drift ($case)"
}
$soilRelease.soilRelease = '99-01-01-01'
Assert-LoginCheck (!(Invoke-LoginMember 'SupportsSoil' @($soilRelease))) 'A different Soil release cannot reuse this launcher'
$soilRelease.soilRelease = $contract.Release
$badProfile = (New-Item -ItemType Directory -Path (Join-Path $root 'future-v5')).FullName
$badConfig = Join-Path $badProfile 'launcherConfig.json'
foreach ($schema in 5,10) {
    Write-FixtureText $badConfig ('{"SchemaVersion":' + $schema + ',"Game":{},"Dalamud":{},"Unrelated":{"Keep":true}}')
    Invoke-LoginMember 'EnsureSoilConfig' @($badProfile,$gameFile)
    $compatible = [IO.File]::ReadAllText($badConfig) | ConvertFrom-Json
    Assert-LoginCheck ($compatible.SchemaVersion -eq $schema -and $compatible.Unrelated.Keep -and
        (Invoke-LoginMember 'GameFromLauncherConfig' @($badConfig)) -eq $gameFile) "Preserve compatible launcher schema $schema and unrelated settings"
}
foreach ($value in '{"SchemaVersion":5,"Unrelated":true}', '{invalid') {
    Write-FixtureText $badConfig $value
    Assert-LoginCheck ((Invoke-LoginMember 'SelectSoilProfile' @($badProfile,$fallback)) -eq $fallback -and
        [IO.File]::ReadAllText($badConfig) -ceq $value) 'Discovery leaves unrecognized and malformed profiles alone'
    $blocked = $false
    try { Invoke-LoginMember 'EnsureSoilConfig' @($badProfile,$gameFile) } catch { $blocked = $true }
    Assert-LoginCheck ($blocked -and [IO.File]::ReadAllText($badConfig) -ceq $value) 'Unknown or broken Soil configuration remains intact'
}
$badFixture = New-LoginFixture $badProfile 'Soil'
$blocked = $false
try { $null = Invoke-LoginMember 'Install' @($gameFile,'',$false,[Progress[string]]::new()) $badFixture } catch { $blocked = $true }
Assert-LoginCheck ($blocked -and @(Get-ChildItem -LiteralPath $badProfile -Force).Count -eq 1 -and [IO.File]::ReadAllText($badConfig) -ceq $value) 'A damaged configuration stops setup before any component is deployed'
$empty = Join-Path $root 'missing-soil-config'
Assert-LoginCheck (!(Invoke-LoginMember 'ConfigureSoil' @($empty,$gameFile,$false)) -and !(Test-Path -LiteralPath $empty)) 'Checking an absent Soil profile creates no files'
$sdoRoot = Join-Path $root '盛趣 fixture'
$sdoClient = Join-Path $sdoRoot 'game\ffxiv_dx11.exe'
[IO.Directory]::CreateDirectory((Split-Path $sdoClient)) | Out-Null
Write-FixtureText $sdoClient 'Path fixture only. This file is never executed.'
Invoke-LoginMember 'EnsureSoilConfig' @($empty,$sdoClient)
$sdoConfig = Join-Path $empty 'launcherConfig.json'
$sdo = [IO.File]::ReadAllText($sdoConfig) | ConvertFrom-Json
Assert-LoginCheck ($sdo.Game.GamePath -eq $sdoRoot -and !$sdo.Game.WeGamePath -and (Invoke-LoginMember 'GameFromLauncherConfig' @($sdoConfig)) -eq $sdoClient) 'A fresh SDO configuration uses GamePath and is detected without WeGame'
$marker = Join-Path $sdoRoot 'rail_files\rail_game_identify.json'
[IO.Directory]::CreateDirectory((Split-Path $marker)) | Out-Null
Write-FixtureText $marker '{"game_id":2000340}'
$blocked = $false
try { Invoke-LoginMember 'EnsureSoilConfig' @($empty,$sdoClient) } catch { $blocked = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Assert-LoginCheck $blocked 'WeGame marker without sdologin.exe is rejected'

# Only copy release files from the existing profile. No account, login, log or plugin settings are imported.
foreach ($rel in @("moniqi-framework\$($release.frameworkVersion)",'moniqi-launcher\pinned\6.8.0-2')) {
    $to = Join-Path $blue $rel
    [IO.Directory]::CreateDirectory((Split-Path $to)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $BlueProfile $rel) -Destination $to -Recurse
}
Write-FixtureText $feedPath '{not a usable feed'
$blueStart = Get-LoginDescription $primary
Write-FixtureText $feedPath $feedText
$runner = Join-Path $blue ('moniqi-framework\' + $release.frameworkVersion + '\Dalamud.Injector.exe')
Assert-LoginCheck ($blueStart.Arguments -ceq ('--roamingPath "' + $blue + '" --dalamud-runner-override "' + $runner + '"') -and !$blueStart.EnvironmentVariables['XL_NOAUTOUPDATE']) 'Blue retains its runner and isolated profile without suppressing publisher updates'
Assert-LoginCheck ($blueStart.FileName -eq (Join-Path $blue 'moniqi-launcher\pinned\6.8.0-2\current\XIVLauncherCN.exe') -and (Test-Path -LiteralPath $blueConfig) -and !(Test-Path -LiteralPath (Join-Path $blue 'launcherConfig.json'))) 'Blue retains its launcher and V3 settings'
$bluePlugin = Join-Path $blue $plugin
Assert-LoginCheck ((Get-FixtureHash $bluePlugin) -eq $release.files.'tataruhelper.dll' -and (Get-FixtureHash $bluePlugin) -ne (Get-FixtureHash $soilPlugin) -and $rawConfig -ceq [IO.File]::ReadAllText($soilConfig)) 'Both profiles contain their own DLL and keep separate configuration'
$blueReceipt = Join-Path $blue 'moniqi-release.json'
$soilReceipt = Join-Path $soil 'moniqi-release.json'
$blocked = $false
try { $null = $parseOffer.Invoke($null, @([IO.File]::ReadAllText($soilReceipt))) }
catch { $blocked = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Assert-LoginCheck $blocked 'A Soil installation receipt cannot be used as a published feed'
foreach ($fixture in $primary,$orange) {
    $isOrange = $fixture -eq $orange
    $expected = if ($isOrange) { $soilRelease } else { $release }
    $other = if ($isOrange) { $release } else { $soilRelease }
    $otherReceipt = if ($isOrange) { $blueReceipt } else { $soilReceipt }
    $dir = if ($isOrange) { $soil } else { $blue }
    $file = Join-Path $dir $plugin
    $receiptFile = Join-Path $dir 'moniqi-release.json'
    $receipt = Invoke-LoginMember 'ReadInstalledRelease' @($dir)
    $manifestFile = [IO.Path]::ChangeExtension($file, 'json')
    $configFile = Join-Path $dir 'dalamudConfig.json'
    $metadata = [IO.File]::ReadAllText($manifestFile) | ConvertFrom-Json
    $repo = [IO.File]::ReadAllText($configFile) | ConvertFrom-Json
    $repoKey = if ($isOrange) { 'RepoList' } else { 'ThirdRepoList' }
    Assert-LoginCheck ($receipt.pluginBuildId -eq $expected.pluginBuildId -and $receipt.pluginHash -eq $expected.pluginHash -and
        $metadata.InstalledFromUrl -eq $expected.pluginRepository -and $repo.$repoKey.Url -contains $expected.pluginRepository -and
        $repo.$repoKey.Url -notcontains $other.pluginRepository -and $repo.$repoKey[0].IsEnabled) "Receipt, manifest and enabled repository agree for $($expected.pluginBuildId)"
    # Simulate a lost index and a legacy ZIP source on an otherwise ready installation.
    $stamp = [IO.File]::GetLastWriteTimeUtc($file)
    $metadata.InstalledFromUrl = $expected.pluginUrl
    $missing = [IO.File]::ReadAllText($configFile) | ConvertFrom-Json
    $missing.$repoKey = @($missing.$repoKey | Where-Object { $_.Url -ne $expected.pluginRepository })
    $missing.$repoKey += @([pscustomobject]@{Url='https://example.org/disabled';IsEnabled=$false})
    Write-FixtureText $manifestFile ($metadata | ConvertTo-Json -Depth 12)
    Write-FixtureText $configFile ($missing | ConvertTo-Json -Depth 12)
    $null = Get-LoginDescription $fixture
    $restored = [IO.File]::ReadAllText($manifestFile) | ConvertFrom-Json
    $repo = [IO.File]::ReadAllText($configFile) | ConvertFrom-Json
    $sources = @($repo.$repoKey | Where-Object { $_.Url -ceq $expected.pluginRepository })
    Assert-LoginCheck ($restored.InstalledFromUrl -ceq $expected.pluginRepository -and $sources.Count -eq 1 -and $sources[0].IsEnabled -and
        @($repo.$repoKey | Where-Object { $_.Url -ceq 'https://example.org/disabled' -and !$_.IsEnabled }).Count -eq 1) "Ready login restores the missing $repoKey source and corrects the ZIP origin without enabling unrelated sources"
    Assert-LoginCheck ($restored.WorkingPluginId -eq $metadata.WorkingPluginId -and $restored.Disabled -eq $metadata.Disabled -and
        [IO.File]::GetLastWriteTimeUtc($file) -eq $stamp -and (Get-FixtureHash $file) -eq $expected.files.'tataruhelper.dll') "Repairing $repoKey preserves plugin identity, enablement and installed DLL"
    Assert-LoginCheck (!(Invoke-LoginMember 'PracticeLoginFilesReady' @($other,$target) $fixture)) 'Opposite-channel release cannot pass login preflight'
    Copy-Item -LiteralPath $otherReceipt -Destination $receiptFile -Force
    $scan = Invoke-LoginMember 'InspectUpdates' @($gameFile,'',$true,[Threading.CancellationToken]::None,'') $fixture
    Assert-LoginCheck ($scan.GetType().GetProperty('NeedsSetup', $instance).GetValue($scan, $null)) 'A misplaced receipt is detected during inspection'
    $wrongFile = if ($isOrange) { $bluePlugin } else { $soilPlugin }
    Copy-Item -LiteralPath $wrongFile -Destination $file -Force
    $repo.$repoKey += @([pscustomobject]@{Url=$other.pluginRepository;IsEnabled=$true},[pscustomobject]@{Url='https://example.org/keep';IsEnabled=$false})
    if ($isOrange) {
        $repo | Add-Member -Force -NotePropertyName ThirdRepoList -NotePropertyValue @([pscustomobject]@{Url=$other.pluginRepository;IsEnabled=$true})
    }
    Write-FixtureText $configFile ($repo | ConvertTo-Json -Depth 8)
    $updated = Invoke-LoginMember 'CheckAndUpdate' @($gameFile,'','',$false,[Progress[string]]::new(),$null) $fixture
    $receipt = Invoke-LoginMember 'ReadInstalledRelease' @($dir)
    Assert-LoginCheck ($updated -and $receipt.pluginHash -eq $expected.pluginHash -and (Get-FixtureHash $file) -eq $expected.files.'tataruhelper.dll' -and
        (Get-FixtureHash $wrongFile) -eq $other.files.'tataruhelper.dll') 'One-click update repairs the swapped receipt and DLL in the selected profile only'
    $fixedRepo = [IO.File]::ReadAllText($configFile) | ConvertFrom-Json
    Assert-LoginCheck ($fixedRepo.$repoKey.Url -notcontains $other.pluginRepository -and $fixedRepo.$repoKey.Url -contains $expected.pluginRepository -and
        $fixedRepo.$repoKey.Url -contains 'https://example.org/keep' -and $fixedRepo.ThirdRepoList.Url -notcontains $other.pluginRepository) 'Repair removes only the opposing practice index and preserves unrelated repositories'
}
$beforeBlue = Get-FixtureHash $blueConfig
Copy-VerifiedFixture $SoilLauncherPortable $portableHash
Write-FixtureText (Join-Path (Split-Path $launcher) 'XIVLauncher.Core.dll') 'corrupt launcher library fixture'
Assert-LoginCheck (!(Invoke-LoginMember 'SoilLauncherReady' @($launcher))) 'A damaged launcher dependency is detected even when its EXE is intact'
Write-FixtureText (Join-Path $hooks 'Dalamud.dll') 'corrupt framework fixture'
Write-FixtureText $soilPlugin 'corrupt plugin fixture'
Write-FixtureText $feedPath '{not a usable feed'
$repaired = Get-LoginDescription $orange
Write-FixtureText $feedPath $feedText
Assert-LoginCheck ((Invoke-LoginMember 'SoilLauncherReady' @($repaired.FileName)) -and $verifyHooks.Invoke($target,@($hooks.psobject.BaseObject)) -and (Get-FixtureHash $soilPlugin) -eq $soilRelease.files.'tataruhelper.dll') 'Verified portable ZIP, full framework archive and plugin repair damaged files'
Assert-LoginCheck ($beforeBlue -eq (Get-FixtureHash $blueConfig) -and $rawConfig -ceq [IO.File]::ReadAllText($soilConfig)) 'Repair preserves both profiles'
foreach ($key in 'Blue','Soil') {
    $kind = [Enum]::Parse($channelType,$key)
    $dir = if ($key -eq 'Blue') { $blue } else { $soil }
    $link = Join-Path $root ($key + '.lnk')
    $null = Invoke-LoginMember 'MakeShortcut' @($dir,$link,$false,$kind)
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($link)
    $required = if ($key -eq 'Blue') { '--practice-login' } else { '--soil-login' }
    Assert-LoginCheck ($shortcut.Arguments -ceq $required -and $shortcut.TargetPath -eq $assembly.Location) "$key shortcut runs the verified console entry"
    [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) | Out-Null
    [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) | Out-Null
}
[ordered]@{desktop=(Get-FixtureHash $assembly.Location); checks=$checks; count=$checks.Count} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $root 'results.json') -Encoding UTF8
Write-Output "$($checks.Count) practice login checks passed without starting the game or any launcher."
