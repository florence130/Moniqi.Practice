param(
    [Parameter(Mandatory)][string]$Desktop,
    [Parameter(Mandatory)][string]$WorkRoot,
    [string]$GameExecutable,
    [Parameter(Mandatory)][string]$BlueFramework,
    [string]$PreviousBlueFramework,
    [Parameter(Mandatory)][string]$SoilFramework,
    [Parameter(Mandatory)][string]$BlueLauncher,
    [Parameter(Mandatory)][string]$SoilLauncher
)
# Windows PowerShell 5.1. Read only the two application trees. Construct start info, never launch it.
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a fresh fixture directory.' }
$work = [IO.Directory]::CreateDirectory($WorkRoot).FullName
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Desktop).Path)
Add-Type -AssemblyName System.Net.Http
Add-Type -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll' -Path (Join-Path $PSScriptRoot 'LoaderChecks/PracticeMetadataFixture.cs')
$installer = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$releaseType = $assembly.GetType('Moniqi.Desktop.ReleaseInfo', $true)
$kind = $assembly.GetType('Moniqi.Desktop.PracticeChannel', $true)
$static = [Reflection.BindingFlags]'Static,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$contract = $assembly.GetType('AnoMech.Cn.CnClientRelease').GetField('Current',$static).GetValue($null)
$checks = [Collections.Generic.List[string]]::new()
function Confirm-Result([bool]$ok, [string]$name) {
    if (!$ok) { throw $name }
    $checks.Add($name)
}
function Invoke-Component([string]$name, [object[]]$parameters, $owner = $null) {
    $flags = if ($null -eq $owner) { $static } else { $instance }
    for ($i = 0; $i -lt $parameters.Length; ++$i) {
        if ($null -ne $parameters[$i]) { $parameters[$i] = $parameters[$i].psobject.BaseObject }
    }
    $result = $installer.GetMethod($name,$flags).Invoke($owner,$parameters)
    if ($result -is [Threading.Tasks.Task]) { return $result.GetAwaiter().GetResult() }
    return $result
}
function Write-Fixture([string]$path, [string]$text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::WriteAllText($path,$text)
}
function Get-FixtureDigest([string]$path) { (Get-FileHash -LiteralPath $path).Hash }
$blue = (Resolve-Path -LiteralPath $BlueFramework).Path
$soil = (Resolve-Path -LiteralPath $SoilFramework).Path
$version = $assembly.GetName().Version.ToString()
$meta = [IO.File]::ReadAllText((Join-Path $blue 'version.json'))
$info = $meta | ConvertFrom-Json
$game = Join-Path $work 'client/game/ffxiv_dx11.exe'
Write-Fixture $game 'Not executable'
Write-Fixture (Join-Path $work 'client/game/ffxivgame.ver') $contract.GameVersion
$bundle = [IO.Directory]::CreateDirectory((Join-Path $work 'bundle')).FullName
$cache = Join-Path $work 'cache'
$profile = Join-Path $work 'profile'
$plugin = Join-Path $profile "installedPlugins/tataruhelper/$version"
$files = @{}
foreach ($name in 'tataruhelper.dll','tataruhelper.json','tataruhelper.deps.json','AnoMech.Relay.dll','NAudio.Core.dll',
    'NAudio.WinMM.dll','NVorbis.dll','LICENSE.AnoMech.md','NOTICE.txt') {
    $path = Join-Path $plugin $name
    $text = if ($name -eq 'tataruhelper.json') {
        @{ InternalName='tataruhelper'; AssemblyVersion=$version; Name='塔塔露帮手'; ApplicableVersion='any'
           DalamudApiLevel=15; WorkingPluginId=[guid]::NewGuid().ToString()
           InstalledFromUrl='https://example.invalid/plugins.json' } | ConvertTo-Json -Compress
    } else { "fixture $name" }
    Write-Fixture $path $text
    $files[$name] = Get-FixtureDigest $path
}
$descriptor = @{
    version=$version; revision=10; gameVersion=$contract.GameVersion; gameHash=(Get-FixtureDigest $game)
    keepaliveReferenceHash=(Get-FixtureDigest $game); pluginGameVersion='any'; pluginHash=('A' * 64)
    pluginRepository='https://example.invalid/plugins.json'; files=$files
    frameworkMetadata=$meta; frameworkVersion=$info.AssemblyVersion
    frameworkGameVersion=$info.SupportedGameVer; frameworkArchive=$info.downloadUrl.Split('.')[-2]
    frameworkHashList=(Get-FixtureDigest (Join-Path $blue 'hashes.json'))
    frameworkDll=(Get-FixtureDigest (Join-Path $blue 'Dalamud.dll'))
    structsDll=(Get-FixtureDigest (Join-Path $blue 'FFXIVClientStructs.dll'))
}
$json = $descriptor | ConvertTo-Json -Depth 8
Write-Fixture (Join-Path $profile 'moniqi-release.json') $json
$release = $releaseType.GetMethod('Parse',$static).Invoke($null,@([string]$json))
$matchMeta = $releaseType.GetMethod('FrameworkMatches',$instance)
$launcherMeta = $meta.Replace('"downloadUrl"', '"DownloadUrl"')
Confirm-Result ($matchMeta.Invoke($release,@($launcherMeta))) 'Blue accepts launcher-cased local metadata with the same official digest'
$mixedMeta = $launcherMeta.Insert($launcherMeta.IndexOf('{') + 1, '"downloadUrl":"https://example.invalid/other.7z",')
Confirm-Result (!$matchMeta.Invoke($release,@($mixedMeta))) 'Blue rejects conflicting download URL spellings'
$ctor = $installer.GetConstructors($instance) | Where-Object { $_.GetParameters().Length -eq 5 }
function New-Environment([string]$channel) {
    $ctor.Invoke(@([string]$profile,[string]$cache,[string]$bundle,$release,[Enum]::Parse($kind,$channel)))
}
$b = New-Environment 'Blue'
$s = New-Environment 'Soil'
$progress = [Progress[string]]::new()
$launcherCopy = Join-Path $bundle 'XIVLauncherCN-win-Portable'
[void][IO.Directory]::CreateDirectory((Join-Path $launcherCopy 'current'))
foreach ($file in 'XIVLauncherCN.exe','XIVLauncherCN.dll') {
    Copy-Item -LiteralPath (Join-Path $BlueLauncher "current/$file") -Destination (Join-Path $launcherCopy 'current')
}
$blueExe = Join-Path $launcherCopy 'current/XIVLauncherCN.exe'
Confirm-Result ((Invoke-Component 'FindLauncher' @() $b) -eq $blueExe) 'Blue reuses an existing portable tree'
Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $s)) 'Orange never chooses the Blue launcher'
foreach ($name in 'Update.exe','.portable') { Copy-Item -LiteralPath (Join-Path $SoilLauncher $name) -Destination $bundle }
[void][IO.Directory]::CreateDirectory((Join-Path $bundle 'current'))
foreach ($file in 'sq.version','XIVLauncherCN.deps.json','XIVLauncherCN.runtimeconfig.json','XIVLauncherCN.exe','XIVLauncherCN.dll',
    'XIVLauncher.Accounts.dll','XIVLauncher.Application.dll','XIVLauncher.Core.dll','XIVLauncher.Dalamud.dll',
    'XIVLauncher.Game.dll','XIVLauncher.GamePatch.dll','XIVLauncher.Login.dll','XIVLauncher.Settings.dll') {
    Copy-Item -LiteralPath (Join-Path $SoilLauncher "current/$file") -Destination (Join-Path $bundle 'current')
}
$orangeExe = Join-Path $bundle 'current/XIVLauncherCN.exe'
Confirm-Result ((Invoke-Component 'FindLauncher' @() $s) -eq $orangeExe) 'Orange reuses its own local tree'
Invoke-Component 'EnsureLauncher' @($progress) $s | Out-Null
Invoke-Component 'EnsureLauncher' @($progress) $b | Out-Null
Confirm-Result (!(Test-Path $cache)) 'Neither verified local launcher requests a package'
$list = [IO.File]::ReadAllBytes((Join-Path $soil 'hashes.json'))
$pin = $installer.GetField('SoilFullHash',$static).GetRawConstantValue()
$feed = '{"Assets":[{"Version":"3.1.1","SHA256":"' + $pin + '","Type":"Full"}]}'
$target = Invoke-Component 'ValidateSoilDistribution' @($contract.Soil.Release,$list,$feed)
Confirm-Result ($target.GetType().GetMethod('Ready',$instance).Invoke($target,@($soil))) 'Official Orange release passes every extracted hash'
$newFeed = $feed.Replace(']}', ',{"Version":"3.2.0","Type":"Full","SHA256":"' + ('7' * 64) + '"}]}')
$next = Invoke-Component 'ValidateSoilDistribution' @($contract.Soil.Release,$list,$newFeed)
$nextLauncher = $next.GetType().GetField('Launcher',$instance).GetValue($next)
Confirm-Result ($nextLauncher.GetType().GetField('VersionName',$instance).GetValue($nextLauncher) -eq '3.2.0') 'New official launcher does not block the current framework'
$bad = $false
try { Invoke-Component 'ValidateSoilDistribution' @($contract.Soil.Release,$list,$feed.Replace($pin,'B' * 64)) }
catch { $bad = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Confirm-Result $bad 'Substitution of the known launcher digest is rejected'
$futureList = [Text.Encoding]::UTF8.GetBytes(([Text.Encoding]::UTF8.GetString($list) + ' '))
$futureTarget = Invoke-Component 'ValidateSoilDistribution' @('99-01-01-01',$futureList,$feed)
Confirm-Result (!$futureTarget.GetType().GetProperty('Compatible',$instance).GetValue($futureTarget)) 'A new Orange file list is eligible for publisher verification without granting plugin compatibility'
$blueTarget = $installer.GetNestedType('BlueTarget',[Reflection.BindingFlags]'NonPublic')
$parseBlue = $blueTarget.GetMethod('Parse',$static)
$blueOffer = $parseBlue.Invoke($null,@($meta,$release))
Confirm-Result ($blueTarget.GetField('Archive',$instance).GetValue($blueOffer) -eq $descriptor.frameworkArchive) 'Blue parses the publisher archive digest'
$olderInfo = $meta.Replace($info.AssemblyVersion,'1.0.0.0')
Confirm-Result ($null -eq $parseBlue.Invoke($null,@($olderInfo,$release))) 'A different Blue API cannot replace the selected release'
$otherArchive = $meta.Replace($info.downloadUrl.Split('.')[-2],('a' * 64))
foreach ($number in '15.0.4.1','15.0.5.0') {
    $offered = $parseBlue.Invoke($null,@($otherArchive.Replace($info.AssemblyVersion,$number),$release))
    Confirm-Result ($offered.AssemblyVersion -eq $number) "Blue accepts $number for independent file verification"
}
foreach ($number in '15.0.3.4','16.0.0.0') {
    Confirm-Result ($null -eq $parseBlue.Invoke($null,@($otherArchive.Replace($info.AssemblyVersion,$number),$release))) "Blue rejects unsupported $number"
}
Confirm-Result ($null -eq $parseBlue.Invoke($null,@($otherArchive.Replace($info.SupportedGameVer,'2026.11.03.0000.0000'),$release))) 'A host for another game image remains ineligible'
if ($PreviousBlueFramework) {
    $prior = (Resolve-Path -LiteralPath $PreviousBlueFramework).Path
    $priorMeta = [IO.File]::ReadAllText((Join-Path $prior 'version.json'))
    $priorOffer = $parseBlue.Invoke($null,@($priorMeta,$release))
    $oldFolder = Join-Path $profile ('moniqi-framework/' + $priorOffer.AssemblyVersion)
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($oldFolder))
    Copy-Item -LiteralPath $prior -Destination $oldFolder -Recurse
    $rollback = New-Environment 'Blue'
    $installer.GetField('blueTarget',$instance).SetValue($rollback,$priorOffer)
    Confirm-Result ((Invoke-Component 'BlueReady' @($release) $rollback) -and
        (Invoke-Component 'BluePracticeFolder' @($release) $rollback) -eq $oldFolder) 'Earlier official Blue build can use the existing runner'
    $saved = Invoke-Component 'CachedBlueTarget' @($release) $rollback
    Confirm-Result ($installer.GetField('blueTarget',$instance).FieldType.GetField('Archive',$instance).GetValue($saved) -eq
        $contract.PreviousBlue[0].ArchiveSha256) 'Earlier Blue build works offline without a new receipt'
    $partial = Join-Path $profile 'addon/Hooks/15.0.5.0/version.json'
    Write-Fixture $partial '{"AssemblyVersion":"15.0.5.0"}'
    Confirm-Result ($null -ne (Invoke-Component 'CachedBlueTarget' @($release) $rollback)) 'An interrupted Blue metadata write cannot hide a verified older runner'
    Write-Fixture (Join-Path $oldFolder 'Lumina.dll') 'damaged'
    Confirm-Result (!(Invoke-Component 'BlueReady' @($release) $rollback)) 'An earlier Blue build still requires a complete verified tree'
}
$bad = $false
try { $parseBlue.Invoke($null,@($meta.Replace('aonyx.ffxiv.wang','other.invalid'),$release)) | Out-Null }
catch { $bad = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Confirm-Result $bad 'Blue rejects archive URLs from another host'
$destination = Join-Path $profile ('addon/Hooks/' + $info.AssemblyVersion)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
Copy-Item -LiteralPath $blue -Destination $destination -Recurse
$runtime = Join-Path $profile 'runtime'
Write-Fixture (Join-Path $runtime 'version') $info.RuntimeVersion
foreach ($file in "hashes-$($info.RuntimeVersion).json","host/fxr/$($info.RuntimeVersion)/hostfxr.dll",
    "shared/Microsoft.NETCore.App/$($info.RuntimeVersion)/coreclr.dll","shared/Microsoft.NETCore.App/$($info.RuntimeVersion)/hostpolicy.dll",
    "shared/Microsoft.WindowsDesktop.App/$($info.RuntimeVersion)/PresentationFramework.dll") { Write-Fixture (Join-Path $runtime $file) 'Fixture only' }
foreach ($run in 1,2) {
    $start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $b
    Confirm-Result ($start.FileName -eq $blueExe -and $start.Arguments.Contains($destination) -and
        !$start.EnvironmentVariables['XL_NOAUTOUPDATE']) "Login $run uses the discovered executable and verified local framework"
}
$result = Invoke-Component 'CheckAndUpdate' @($game,'','',$false,$progress,$null) $b
Confirm-Result ($result -and $installer.GetProperty('AlreadyCurrent',$instance).GetValue($b)) 'One-click update needs no ZIP for the verified current install'
$status = Invoke-Component 'CheckAvailable' @($game,'',$false) $b
Confirm-Result ($status -ceq '当前已经更新到了最新版本') 'Current release has the exact requested message'
Confirm-Result (!(Test-Path $cache)) 'Current login and update checks needed no download or installation lock'
$transport = [PracticeMetadataFixture]::new()
$bluePin = $installer.GetField('LauncherFullHash',$static).GetRawConstantValue()
$blueVersion = $installer.GetField('BlueLauncherVersion',$static).GetRawConstantValue()
$transport.BlueLauncher = '{"tag_name":"'+$blueVersion+'","draft":false,"prerelease":false,"assets":[{"name":"XIVLauncherCN-'+$blueVersion+'-full.nupkg","digest":"sha256:'+$bluePin+'"}]}'
function Set-OfflineFixture($fixture) {
    $installer.GetProperty('MetadataHandler',$instance).SetValue($fixture,$transport.Factory)
    $installer.GetProperty('PackageHandler',$instance).SetValue($fixture,$transport.PackageFactory)
}
function Test-DownloadRejected($fixture,[string]$image,[string]$reason,[bool]$updating=$false) {
    try {
        if ($updating) { Invoke-Component 'CheckAndUpdate' @($image,'','',$false,$progress,$null) $fixture | Out-Null }
        else { Invoke-Component 'PreparePracticeLogin' @($image,'','',$progress) $fixture | Out-Null }
    }
    catch {
        $errorObject = $_.Exception.GetBaseException()
        if ($errorObject.GetType().Name -ne 'RouteFailure') { throw }
        return $errorObject.GetType().GetProperty('Problem',$instance).GetValue($errorObject).ToString() -eq $reason
    }
    return $false
}
$interrupted = New-Environment 'Blue'
Set-OfflineFixture $interrupted
$pendingType = $assembly.GetType('Moniqi.Desktop.FrameworkPendingException',$true)
$pending = $pendingType.GetConstructors($instance)[0].Invoke(@('Blue','15.0.5.0'))
Confirm-Result ((Invoke-Component 'CanDeferComponentUpdate' @($pending) $interrupted) -and
    !(Invoke-Component 'CanDeferComponentUpdate' @($pending) $s)) 'Only the channel with a runner override can defer an unreviewed update'
Confirm-Result (!(Invoke-Component 'CanDeferComponentUpdate' @([IO.InvalidDataException]::new()) $interrupted) -and
    !(Invoke-Component 'CanDeferComponentUpdate' @([OperationCanceledException]::new()) $interrupted)) 'Invalid publisher data and cancellation never request an offline login'
$transport.Blue = $otherArchive.Replace($info.AssemblyVersion,'15.0.5.0').Replace($info.RuntimeVersion,'10.0.99')
$transport.PackageFailure = 'timeout'
$start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
$notice = $installer.GetProperty('UpdateNotice',$instance)
Confirm-Result ($transport.PackageCalls -gt 0 -and $start.Arguments.Contains($destination) -and
    $notice.GetValue($interrupted).Contains('沿用') -and
    (Invoke-Component 'RuntimeFor' @($release) $interrupted) -eq $info.RuntimeVersion) 'Blue download timeout restores the verified runner and its runtime requirement'
Confirm-Result (Test-DownloadRejected $interrupted $game 'Timeout' $true) 'Explicit updates still report a download timeout'
$transport.PackageFailure = 'corrupt'
Confirm-Result (Test-DownloadRejected $interrupted $game 'Integrity') 'Blue rejects a wrong archive instead of reporting offline success'
$transport.PackageFailure = 'network'
$interop = Join-Path $destination 'InteropGenerator.Runtime.dll'
[IO.File]::Move($interop,(Join-Path $work 'held.dll'))
try {
    Confirm-Result (Test-DownloadRejected $interrupted $game 'Network') 'An incomplete Blue installation cannot be reused during an outage'
    if ($PreviousBlueFramework) {
        Copy-Item -LiteralPath (Join-Path $prior 'Lumina.dll') -Destination $oldFolder -Force
        $transport.Blue = $meta
        $start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
        Confirm-Result ($start.Arguments.Contains($oldFolder) -and !$start.Arguments.Contains($destination) -and
            $notice.GetValue($interrupted).Contains('沿用')) 'A failed Blue repair can select the older complete repack with the same assembly version'
        Write-Fixture (Join-Path $oldFolder 'Lumina.dll') 'damaged'
    }
}
finally { [IO.File]::Move((Join-Path $work 'held.dll'),$interop) }
$transport.Blue = $meta
$start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
Confirm-Result ($start.Arguments.Contains($destination) -and !$notice.GetValue($interrupted)) 'The next login retries the publisher and clears the old warning'
$blueArchive = Join-Path (Split-Path -Parent $blue) 'blue.7z'
if (Test-Path -LiteralPath $blueArchive) {
    Confirm-Result ((Get-FixtureDigest $blueArchive) -eq $descriptor.frameworkArchive -and
        (Invoke-Component 'ArchiveListDigest' @($blueArchive)) -eq $descriptor.frameworkHashList) 'Blue list comes from the authenticated archive'
    $future = New-Environment 'Blue'
    $installer.GetField('blueTarget',$instance).SetValue($future,$blueOffer)
    $original = $release.frameworkArchive
    $release.frameworkArchive = 'F' * 64
    [void][IO.Directory]::CreateDirectory($cache)
    Copy-Item -LiteralPath $blueArchive -Destination (Join-Path $cache "$original.package")
    Invoke-Component 'StageBlueUpdate' @($progress) $future | Out-Null
    $nextFolder = $installer.GetProperty('BlueUpdateFolder',$instance).GetValue($future)
    Confirm-Result ((Invoke-Component 'BlueReady' @($release) $future) -and
        (Invoke-Component 'BluePracticeFolder' @($release) $future) -eq $destination -and
        !(Test-Path $nextFolder)) 'A repack reuses an existing, fully verified publisher directory'
    $proof = Get-ChildItem -LiteralPath (Join-Path $profile 'moniqi-install') -Filter 'framework-*.dat' | Select-Object -First 1
    $verifiedBytes = [IO.File]::ReadAllBytes($proof.FullName)
    Write-Fixture $proof.FullName 'invalid receipt'
    Confirm-Result (!(Invoke-Component 'BlueReady' @($release) $future)) 'A damaged patch receipt cannot authorize a new Blue host'
    [IO.File]::WriteAllBytes($proof.FullName,$verifiedBytes)
    $damaged = Join-Path $destination 'Lumina.dll'
    Write-Fixture $damaged 'damaged'
    Confirm-Result (!(Invoke-Component 'BlueReady' @($release) $future)) 'A changed dependency invalidates a verified patch'
    Invoke-Component 'StageBlueUpdate' @($progress) $future | Out-Null
    Confirm-Result ((Test-Path (Join-Path $nextFolder 'Dalamud.dll')) -and
        (Test-Path (Join-Path $destination 'Dalamud.dll')) -and
        (Invoke-Component 'BluePracticeFolder' @($release) $future) -eq $nextFolder) 'Blue stages a verified update beside a different local tree'
    Copy-Item -LiteralPath (Join-Path $blue 'Lumina.dll') -Destination $damaged -Force
    [IO.File]::Move((Join-Path $cache "$original.package"),(Join-Path $work 'archived-blue.package'))
    $again = New-Environment 'Blue'
    $installer.GetField('blueTarget',$instance).SetValue($again,$blueOffer)
    Invoke-Component 'StageBlueUpdate' @($progress) $again | Out-Null
    Confirm-Result ((Invoke-Component 'BluePracticeFolder' @($release) $again) -eq $nextFolder -and
        !(Test-Path (Join-Path $cache "$original.package"))) 'Blue can reuse an approved patch without downloading its archive again'
    $offline = Invoke-Component 'CachedBlueTarget' @($release) $again
    Confirm-Result ($offline.AssemblyVersion -eq $info.AssemblyVersion) 'Blue can recover the approved update offline'
    $pluginTime = [IO.File]::GetLastWriteTimeUtc((Join-Path $plugin 'tataruhelper.dll'))
    $oldDescriptor = $descriptor.Clone()
    $oldDescriptor.frameworkArchive = $release.frameworkArchive
    $oldDescriptor.frameworkMetadata = $meta.Replace($original, $release.frameworkArchive)
    $oldDescriptor.frameworkDll = 'B' * 64
    $oldDescriptor.frameworkHashList = 'C' * 64
    $recordPath = Join-Path $profile 'moniqi-release.json'
    Write-Fixture $recordPath ($oldDescriptor | ConvertTo-Json -Depth 8)
    $start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $again
    Confirm-Result ($start.Arguments.Contains($nextFolder) -and
        [IO.File]::GetLastWriteTimeUtc((Join-Path $plugin 'tataruhelper.dll')) -eq $pluginTime) 'A login with older build metadata keeps the plugin and uses the new runner'
    $movedBlue = Join-Path $work 'moved/PracticeClient'
    Invoke-Component 'ImportManagedProfile' @($profile,$movedBlue)
    $newBlueFolder = Join-Path $movedBlue ('addon/Hooks/' + [IO.Path]::GetFileName($nextFolder))
    $readMoved = $assembly.GetType('AnoMech.Cn.CnFrameworkPatch',$true).GetMethod('Read',$static)
    Confirm-Result ($null -ne $readMoved.Invoke($null,@([string]$newBlueFolder,'blue',$original.ToUpperInvariant(),$null))) 'Blue verifies the moved host from the original per-user receipt without downloading'
    Write-Fixture $recordPath $json
    $blueOffer.RuntimeVersion = '10.0.99'
    Confirm-Result ((Invoke-Component 'RuntimeFor' @($release) $again) -eq '10.0.99') 'A newer Blue runtime requirement follows the selected host'
    $blueOffer.RuntimeVersion = $info.RuntimeVersion
    $blueOffer.AssemblyVersion = '15.0.5.0'
    Confirm-Result (!(Invoke-Component 'BlueReady' @($release) $again)) 'Blue metadata must identify the actual host assembly version'
    $blueOffer.AssemblyVersion = $info.AssemblyVersion
    $release.frameworkArchive = $original
}
$record = Join-Path $profile 'moniqi-release.json'
[IO.File]::Move($record,(Join-Path $work 'saved-receipt.json'))
Confirm-Result ((Invoke-Component 'CheckAndUpdate' @($game,'','',$false,$progress,$null) $b) -and
    (Test-Path -LiteralPath $record) -and $installer.GetProperty('AlreadyCurrent',$instance).GetValue($b)) 'Intact launcher-managed plugin can rebuild a lost receipt without a package'
$published = $descriptor.Clone()
$published.revision = 11
$published.version = '9.0.0.0'
$feedPath = Join-Path $work "practice-updates/desktop/$($contract.GameVersion).json"
Write-Fixture $feedPath ($published | ConvertTo-Json -Depth 8)
$status = Invoke-Component 'CheckAvailable' @($game,'',$false) $b
Confirm-Result ($status.Contains('完整包')) 'A genuinely newer unsupported release retains its upgrade guidance'
[IO.File]::Move($feedPath,(Join-Path $work 'future.json'))
$orangeRelease = $releaseType.GetMethod('Parse',$static).Invoke($null,@([string]$json))
$orangeRelease.gameHash = $contract.ExecutableSha256
$orangeRelease.soilRelease = $contract.Soil.Release
$orangeRelease.soilPlugin = [Activator]::CreateInstance($releaseType.GetNestedType('SoilPackage'))
$orangeRelease.soilPlugin.pluginHash = $orangeRelease.pluginHash
$orangeRelease.pluginRepository = 'https://example.invalid/soil.json'
$soilProfile = Join-Path $work 'orange'
$orangeInstaller = $ctor.Invoke(@([string]$soilProfile,[string]$cache,[string]$bundle,$orangeRelease,[Enum]::Parse($kind,'Soil')))
$futureFolder = Join-Path $soilProfile 'addon/Hooks/99-01-01-01'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($futureFolder))
Copy-Item -LiteralPath $soil -Destination $futureFolder -Recurse
[IO.File]::WriteAllBytes((Join-Path $futureFolder 'hashes.json'), $futureList)
$futureDigest = Get-FixtureDigest (Join-Path $futureFolder 'hashes.json')
$verified = $futureTarget.GetType().GetMethod('VerifiedForPractice',$instance)
Confirm-Result (!$verified.Invoke($futureTarget,@([string]$futureFolder))) 'A locally supplied Orange file list has no publisher receipt'
$futureTarget.GetType().GetField('ArchiveDigest',$instance).SetValue($futureTarget,$contract.Soil.ArchiveSha256)
Copy-Item -LiteralPath $runtime -Destination (Join-Path $soilProfile 'runtime') -Recurse
Invoke-Component 'EnsureSoilComponents' @($progress,$futureTarget,$false) $orangeInstaller | Out-Null
Confirm-Result ($verified.Invoke($futureTarget,@([string]$futureFolder))) 'A republished Orange list can keep the current plugin after verification'
$orangeProof = Get-ChildItem -LiteralPath (Join-Path $soilProfile 'moniqi-install') -Filter 'framework-*.dat' | Select-Object -First 1
$proofTime = $orangeProof.LastWriteTimeUtc
Invoke-Component 'EnsureSoilComponents' @($progress,$futureTarget,$false) $orangeInstaller | Out-Null
Confirm-Result ([IO.File]::GetLastWriteTimeUtc($orangeProof.FullName) -eq $proofTime) 'A second Orange login reuses the verified patch'
$offline = Invoke-Component 'CachedSoilTarget' @() $orangeInstaller
Confirm-Result ($offline.GetType().GetField('Release',$instance).GetValue($offline) -eq '99-01-01-01') 'Orange can recover the approved update offline'
$patchType = $assembly.GetType('AnoMech.Cn.CnFrameworkPatch',$true)
$readPatch = $patchType.GetMethod('Read',$static)
Confirm-Result ($null -eq $readPatch.Invoke($null,@([string]$futureFolder,'blue',$null,$null))) 'A receipt never crosses channels'
Confirm-Result ($null -eq $readPatch.Invoke($null,@([string]$futureFolder,'soil',('D'*64),$null))) 'A receipt cannot authorize a different archive'
$recorded = $readPatch.Invoke($null,@([string]$futureFolder,'soil',$null,$null))
$movedOrange = Join-Path $work 'moved/PracticeClient-Soil'
Invoke-Component 'ImportManagedProfile' @($soilProfile,$movedOrange)
$newOrangeFolder = Join-Path $movedOrange 'addon/Hooks/99-01-01-01'
Confirm-Result ($verified.Invoke($futureTarget,@([string]$newOrangeFolder))) 'Orange verifies the moved host using the original receipt independently of Blue'
$review = $recorded | Select-Object Game,Channel,BaselineStructs,Archive,List,Dalamud,Structs,Lumina
function Test-ReviewMatch($item) {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($item | ConvertTo-Json -Compress))
    $parsed = $patchType.GetMethod('Decode',$static).Invoke($null,@(,$bytes))
    return $patchType.GetMethod('Matches',$instance).Invoke($recorded,@($parsed))
}
Confirm-Result (Test-ReviewMatch $review) 'A review covers an exact game, baseline, archive, file list and DLL set'
foreach ($field in 'Game','Channel','BaselineStructs','Archive','List','Dalamud','Structs','Lumina') {
    $copy = $review.PSObject.Copy()
    $copy.$field = '0' * 64
    Confirm-Result (!(Test-ReviewMatch $copy)) "An unrelated review cannot replace $field"
}
Copy-Item -LiteralPath (Join-Path $blue 'FFXIVClientStructs.dll') -Destination $futureFolder -Force
Confirm-Result (!$verified.Invoke($futureTarget,@([string]$futureFolder))) 'Orange rejects a mixed native library even after approval'
Copy-Item -LiteralPath (Join-Path $soil 'FFXIVClientStructs.dll') -Destination $futureFolder -Force
if ($GameExecutable) {
    $realGame = (Resolve-Path -LiteralPath $GameExecutable).Path
    Confirm-Result ((Get-FixtureDigest $realGame) -eq $contract.ExecutableSha256) 'Read-only client matches the Orange installation contract'
    $orangeDescriptor = $descriptor.Clone()
    $orangeDescriptor.gameHash = $orangeDescriptor.keepaliveReferenceHash = $contract.ExecutableSha256
    $orangeDescriptor.soilRelease = $contract.Soil.Release
    $orangeDescriptor.pluginBuildId = [guid]::NewGuid().ToString()
    $orangeDescriptor.pluginRepository = 'https://example.invalid/soil.json'
    $orangeDescriptor.soilPlugin = @{ pluginHash=$orangeDescriptor.pluginHash; files=$files
        pluginRepository=$orangeDescriptor.pluginRepository; pluginBuildId=$orangeDescriptor.pluginBuildId }
    $orangeJson = $orangeDescriptor | ConvertTo-Json -Depth 8
    $orangeLogin = $releaseType.GetMethod('Parse',$static).Invoke($null,@([string]$orangeJson))
    $recovery = $ctor.Invoke(@([string]$soilProfile,[string]$cache,[string]$bundle,$orangeLogin,[Enum]::Parse($kind,'Soil')))
    Set-OfflineFixture $recovery
    Write-Fixture (Join-Path $soilProfile 'moniqi-release.json') $orangeJson
    $orangePlugin = Join-Path $soilProfile "installedPlugins/tataruhelper/$version"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($orangePlugin))
    Copy-Item -LiteralPath $plugin -Destination $orangePlugin -Recurse
    $transport.Orange = $contract.Soil.Release
    $transport.Files = $list
    $transport.OrangeLauncher = $feed
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'network'
    $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
    Confirm-Result ($transport.PackageCalls -gt 1 -and $start.FileName -eq $orangeExe -and
        $start.Arguments -eq ('--roamingPath "' + $soilProfile + '"') -and $notice.GetValue($recovery).Contains('99-01-01-01') -and
        !(Test-Path (Join-Path $soilProfile ('addon/Hooks/' + $transport.Orange)))) 'Orange can prepare login from verified local files without disguising an old release as the new one'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'timeout'
    $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
    Confirm-Result ($transport.PackageCalls -eq 1 -and $start.FileName -eq $orangeExe) 'A complete Orange installation need not wait for successive mirror timeouts'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'mixed'
    Confirm-Result (Test-DownloadRejected $recovery $realGame 'Integrity') 'A bad Orange archive followed by network failures still reports integrity failure'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'timeout'
    [IO.File]::Move($orangeProof.FullName,(Join-Path $work 'held.dat'))
    try { Confirm-Result ((Test-DownloadRejected $recovery $realGame 'Timeout') -and $transport.PackageCalls -gt 1) 'An unreviewed Orange patch cannot recover a failed download or skip mirrors' }
    finally { [IO.File]::Move((Join-Path $work 'held.dat'),$orangeProof.FullName) }
}
[void][IO.Directory]::CreateDirectory((Join-Path $soilProfile "installedPlugins/tataruhelper/$version"))
Copy-Item -LiteralPath (Join-Path $plugin 'tataruhelper.json') -Destination (Join-Path $soilProfile "installedPlugins/tataruhelper/$version") -Force
foreach ($run in 1,2) {
    $start = Invoke-Component 'SoilStartInfo' @($soilProfile,$orangeRelease,$game) $s
    Confirm-Result ($start.FileName -eq $orangeExe -and $start.Arguments -eq ('--roamingPath "' + $soilProfile + '"')) "Orange login $run keeps the local executable and profile"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$source = Join-Path $work 'full-package'
foreach ($file in 'XIVLauncherCN.exe','XIVLauncherCN.dll','Squirrel.exe') {
    Write-Fixture (Join-Path $source "lib/app/$file") "New official fixture $file"
}
$nupkg = Join-Path $bundle 'XIVLauncherCN-3.2.0-full.nupkg'
[IO.Compression.ZipFile]::CreateFromDirectory($source,$nupkg)
$next = Invoke-Component 'ValidateSoilDistribution' @($contract.Soil.Release,$list,$newFeed.Replace(('7' * 64),(Get-FixtureDigest $nupkg)))
$installer.GetField('officialLauncher',$instance).SetValue($s,$next.GetType().GetField('Launcher',$instance).GetValue($next))
Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $s)) 'An older launcher is not mistaken for the offered version'
Invoke-Component 'EnsureLauncher' @($progress) $s | Out-Null
$staged = Invoke-Component 'FindLauncher' @() $s
Confirm-Result ($staged -like '*\soil\3.2.0\current\XIVLauncherCN.exe' -and (Test-Path $orangeExe)) 'New launcher is staged alongside the existing tree'
$lastWrite = [IO.File]::GetLastWriteTimeUtc($staged)
Invoke-Component 'EnsureLauncher' @($progress) $s | Out-Null
Confirm-Result ([IO.File]::GetLastWriteTimeUtc($staged) -eq $lastWrite) 'The verified new launcher is reused on the next login'
Invoke-Component 'RememberVerifiedLauncher' @() $s
$proof = $installer.GetProperty('LauncherReceipt',$instance).GetValue($s)
$offline = New-Environment 'Soil'
$remembered = Invoke-Component 'OfflineLauncher' @() $offline
$installer.GetField('officialLauncher',$instance).SetValue($offline,$remembered)
Confirm-Result ((Invoke-Component 'FindLauncher' @() $offline) -eq $staged) 'A fresh offline desktop identifies the previously verified newer launcher'
$proofStamp = [IO.File]::GetLastWriteTimeUtc($proof)
Invoke-Component 'RememberVerifiedLauncher' @() $offline
Confirm-Result ([IO.File]::GetLastWriteTimeUtc($proof) -eq $proofStamp) 'Reusing an unchanged launcher does not rewrite its publisher receipt'
$blueProof = $installer.GetProperty('LauncherReceipt',$instance).GetValue($b)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($blueProof))
Copy-Item -LiteralPath $proof -Destination $blueProof
Confirm-Result ($null -eq (Invoke-Component 'ReadLauncherReceipt' @() $b)) 'The Blue launcher cannot use the Orange receipt'
$damaged = [IO.File]::ReadAllBytes($proof)
$damaged[-1] = $damaged[-1] -bxor 1
[IO.File]::WriteAllBytes($proof,$damaged)
Confirm-Result ($null -eq (Invoke-Component 'ReadLauncherReceipt' @() $s)) 'A modified publisher receipt never selects a launcher'
$older = New-Environment 'Soil'
$rejected = $false
try { Invoke-Component 'EnsureLauncher' @($progress) $older | Out-Null }
catch { $rejected = $_.Exception.GetBaseException().Message.Contains('更高版本') }
Confirm-Result ($rejected -and [IO.File]::GetLastWriteTimeUtc($staged) -eq $lastWrite) 'A stale publisher feed cannot reinstall an older launcher'
Write-Fixture ([IO.Path]::ChangeExtension($staged,'dll')) 'corrupt'
Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $s)) 'Changed files in an upgraded launcher fail verification'
Write-Fixture (Join-Path $plugin 'NOTICE.txt') 'changed'
$status = Invoke-Component 'CheckAvailable' @($game,'',$false) $b
Confirm-Result ($status.Contains('插件')) 'Damaged local payload still requests repair'
Write-Fixture $blueExe 'damaged'
Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $b)) 'Blue rejects damaged files and the adjacent Orange tree'
$checks
"Passed $($checks.Count) distribution checks."
