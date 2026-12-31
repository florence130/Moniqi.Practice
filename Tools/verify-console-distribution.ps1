param(
    [Parameter(Mandatory)][string]$Desktop,
    [Parameter(Mandatory)][string]$WorkRoot,
    [string]$GameExecutable,
    [Parameter(Mandatory)][string]$BlueFramework,
    [string]$PreviousBlueFramework,
    [Parameter(Mandatory)][string]$SoilFramework,
    [Parameter(Mandatory)][string]$BlueLauncher,
    [string]$BlueSelfUpdatePackage,
    [string]$BlueSelfUpdatePortable,
    [Parameter(Mandatory)][string]$SoilLauncher,
    [string]$BluePlugin,
    [string]$SoilPlugin
)
# Windows PowerShell 5.1. Read only the two application trees. Construct start info, never launch it.
$ErrorActionPreference = 'Stop'
if (($BluePlugin -or $SoilPlugin) -and !$GameExecutable) { throw 'Plugin login checks require -GameExecutable.' }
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
$pipeProbe = $assembly.GetType('Moniqi.Desktop.GameConnection',$true).GetMethod('HasPipe',$static)
$pipeName = 'Moniqi.Distribution.Test.' + [guid]::NewGuid().ToString('N')
Confirm-Result (!$pipeProbe.Invoke($null,@($pipeName))) 'A missing plugin endpoint waits for publication without starting an exchange'
$listener = [IO.Pipes.NamedPipeServerStream]::new($pipeName,[IO.Pipes.PipeDirection]::InOut,1)
$client = [IO.Pipes.NamedPipeClientStream]::new('.', $pipeName,[IO.Pipes.PipeDirection]::InOut)
try {
    Confirm-Result ($pipeProbe.Invoke($null,@($pipeName))) 'The newly published endpoint is discovered'
    $client.Connect(1000)
    $listener.WaitForConnection()
    Confirm-Result ($pipeProbe.Invoke($null,@($pipeName))) 'A busy endpoint is still present'
}
finally { $client.Dispose(); $listener.Dispose() }
Confirm-Result (!$pipeProbe.Invoke($null,@($pipeName))) 'Endpoint disappearance is detected after plugin shutdown'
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
$republished = Invoke-Component 'ValidateSoilDistribution' @($contract.Soil.Release,$list,$feed.Replace($pin,'B' * 64))
$candidate = $republished.GetType().GetField('Launcher',$instance).GetValue($republished)
Confirm-Result (!$candidate.GetType().GetField('Pinned',$instance).GetValue($candidate)) 'A republished Orange launcher requires independent file verification'
$futureList = [Text.Encoding]::UTF8.GetBytes(([Text.Encoding]::UTF8.GetString($list) + ' '))
$futureTarget = Invoke-Component 'ValidateSoilDistribution' @('99-01-01-01',$futureList,$feed)
Confirm-Result (!$futureTarget.GetType().GetProperty('Compatible',$instance).GetValue($futureTarget)) 'A new Orange file list is eligible for publisher verification without granting plugin compatibility'
$blueTarget = $installer.GetNestedType('BlueTarget',[Reflection.BindingFlags]'NonPublic')
$parseBlue = $blueTarget.GetMethod('Parse',$static)
$blueOffer = $parseBlue.Invoke($null,@($meta,$release))
Confirm-Result ($blueTarget.GetField('Archive',$instance).GetValue($blueOffer) -eq $descriptor.frameworkArchive) 'Blue parses the publisher archive digest'
$olderInfo = $meta.Replace($info.AssemblyVersion,'1.0.0.0')
Confirm-Result ($null -ne $parseBlue.Invoke($null,@($olderInfo,$release)) -and $matchMeta.Invoke($release,@($olderInfo))) 'Relabelling the same Blue archive does not block verification'
$changedDescriptor = $json | ConvertFrom-Json
$changedDescriptor.frameworkVersion = '16.0.0.0'
$bad = $false
try { $releaseType.GetMethod('Parse',$static).Invoke($null,@([string]($changedDescriptor | ConvertTo-Json -Depth 8))) | Out-Null }
catch { $bad = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
Confirm-Result $bad 'The desktop release must still describe its own bundled metadata consistently'
$otherArchive = $meta.Replace($info.downloadUrl.Split('.')[-2],('a' * 64))
foreach ($number in '15.0.3.4','15.0.4.1','15.0.5.0','16.0.0.0') {
    $offered = $parseBlue.Invoke($null,@($otherArchive.Replace($info.AssemblyVersion,$number),$release))
    Confirm-Result ($offered.AssemblyVersion -eq $number) "Blue accepts $number for independent file verification"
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
& {
    $profile = Join-Path $work 'blue-alias'
    $alternate = Join-Path $profile 'addon/Hooks/publisher-current'
    [void][IO.Directory]::CreateDirectory((Split-Path $alternate))
    Copy-Item -LiteralPath $blue -Destination $alternate -Recurse
    Copy-Item -LiteralPath $runtime -Destination $profile -Recurse
    Copy-Item -LiteralPath (Join-Path $work 'profile/installedPlugins') -Destination $profile -Recurse
    Write-Fixture (Join-Path $profile 'moniqi-release.json') $json
    Write-Fixture (Join-Path $alternate 'version.json') $olderInfo
    $probe = New-Environment 'Blue'
    $start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
    Confirm-Result ($start.FileName -eq $blueExe -and $start.Arguments.Contains($alternate) -and
        (Invoke-Component 'LocalLoginReady' @($release,$true,$progress) $probe)) 'Blue can reuse a verified runner under a different directory and publication label'
    $patched = Join-Path $work 'runtime-patch'
    Write-Fixture (Join-Path $patched 'runtime/version') '10.0.99'
    foreach ($file in 'hashes-10.0.99.json','host/fxr/10.0.99/hostfxr.dll',
        'shared/Microsoft.NETCore.App/10.0.99/coreclr.dll','shared/Microsoft.NETCore.App/10.0.99/hostpolicy.dll') {
        Write-Fixture (Join-Path $patched "runtime/$file") 'Fixture only'
    }
    Confirm-Result (!(Invoke-Component 'PortableRuntimeReady' @($patched,'10.0.1'))) 'An incomplete runtime patch is not ready'
    Write-Fixture (Join-Path $patched 'runtime/shared/Microsoft.WindowsDesktop.App/10.0.99/PresentationFramework.dll') 'Fixture only'
    Confirm-Result ((Invoke-Component 'PortableRuntimeReady' @($patched,'10.0.1')) -and
        !(Invoke-Component 'PortableRuntimeReady' @($patched,'10.0.100')) -and
        !(Invoke-Component 'PortableRuntimeReady' @($patched,'9.0.1')) -and
        !(Invoke-Component 'PortableRuntimeReady' @($patched,'10.1.1'))) 'Both channels accept a later complete runtime patch in the requested series only'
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
function Get-RequestCount {
    return $transport.HostCalls + $transport.FeedCalls + $transport.PackageCalls
}
function Test-LauncherReissue([string]$tag, [bool]$keepPackage) {
    # The selected tree has updated in place, independently of the desktop and Hooks.
    $transport = [PracticeMetadataFixture]::new()
    $fixtureDir = Join-Path $work "reissue-$channel-$tag"
    $source = Join-Path $fixtureDir 'release'
    $current = Join-Path $fixtureDir 'selected'
    $cache = Join-Path $fixtureDir 'cache'
    $name = "XIVLauncherCN-$tag-full.nupkg"
    $archive = Join-Path $fixtureDir $name
    foreach ($file in 'XIVLauncherCN.exe','XIVLauncherCN.dll','Squirrel.exe','extra.dat') {
        Write-Fixture (Join-Path $source "lib/app/$file") "$tag reissued $file"
    }
    Write-Fixture (Join-Path $source 'lib/app/sq.version') ('<package><metadata><id>XIVLauncherCN</id><version>' +
        $tag + '</version><mainExe>XIVLauncherCN.exe</mainExe></metadata></package>')
    [IO.Compression.ZipFile]::CreateFromDirectory($source,$archive)
    Invoke-Component 'ExtractLauncherFullPackage' @($archive,$current)
    $exe = Join-Path $current 'current/XIVLauncherCN.exe'
    $original = [IO.File]::GetLastWriteTimeUtc($exe)
    $digest = Get-FixtureDigest $archive
    $adjacent = Join-Path $current "packages/$name"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($adjacent))
    if ($keepPackage) { Copy-Item -LiteralPath $archive -Destination $adjacent }
    $transport.PackageBytes = [IO.File]::ReadAllBytes($archive)
    $offer = @{Assets=@(@{Type='Full';PackageId='XIVLauncherCN';Version=$tag;FileName=$name;SHA256=$digest})} | ConvertTo-Json -Depth 5
    if ($isSoil) { $transport.OrangeLauncher = $offer }
    else {
        $transport.BluePortableFeed = $offer
        $transport.BlueLauncher = @{tag_name=$tag;draft=$false;prerelease=$false;assets=@(@{name=$name;digest="sha256:$digest"})} | ConvertTo-Json -Depth 5
    }
    function New-SelectedProbe {
        $owner = $ctor.Invoke(@([string]$root,[string]$cache,[string]$bundle,$baseline,[Enum]::Parse($kind,$channel)))
        $installer.GetProperty('PreferredLauncher',$instance).SetValue($owner,[string]$exe)
        Set-OfflineFixture $owner
        return $owner
    }
    $owner = New-SelectedProbe
    Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $owner)) "$channel $tag cannot authorize a new payload by label"
    $login = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $owner
    Confirm-Result ($login.FileName -eq $exe -and !$installer.GetProperty('LauncherOnly',$instance).GetValue($owner) -and
        $login.Arguments -eq ('--roamingPath "' + $root + '"') -and !$transport.FeedCalls -and
        $transport.HostCalls -eq $(if ($tag -eq '6.8.0-2') { 2 } else { 1 }) -and
        $transport.PackageCalls -eq [int](!$keepPackage) -and [IO.File]::GetLastWriteTimeUtc($exe) -eq $original) "$channel $tag verifies a republished launcher separately from a concurrent Hooks update"
    if ($keepPackage) { [IO.File]::Move($adjacent,"$adjacent.saved") }
    else { [IO.File]::Move((Join-Path $cache "$digest.package"),"$archive.saved") }
    $transport.HostTimeout = $true
    $calls = Get-RequestCount
    $login = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) (New-SelectedProbe)
    Confirm-Result ($login.FileName -eq $exe -and (Get-RequestCount) -eq $calls) "$channel $tag rechecks the verified files offline after package cleanup"
    Write-Fixture $adjacent 'wrong archive'
    Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() (New-SelectedProbe))) "$channel $tag refuses a corrupt adjacent package despite the saved receipt"
    [IO.File]::Move($adjacent,"$adjacent.corrupt")
    Write-Fixture (Join-Path $current 'current/extra.dat') 'modified'
    Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() (New-SelectedProbe))) "$channel $tag rejects modified files without switching away from the selected launcher"
}
& {
    # Each update changes current/ in the same directory. Leave the old packages
    # there too, as the portable updater does. These fixtures are never executed.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stable = $transport.BlueLauncher
    $transport = [PracticeMetadataFixture]::new()
    $transport.BlueLauncher = $stable
    $transport.Blue = $meta
    $transport.PackageFailure = 'timeout'
    $isolated = Join-Path $work 'portable-updates'
    Copy-Item -LiteralPath $profile -Destination $isolated -Recurse
    $profile = $isolated
    $cache = Join-Path $work 'portable-cache'
    $bundle = [IO.Directory]::CreateDirectory((Join-Path $work 'portable-bundle')).FullName
    $pinned = Join-Path $profile 'moniqi-launcher/pinned'
    $managed = Join-Path $pinned $blueVersion
    $packages = [IO.Directory]::CreateDirectory((Join-Path $managed 'packages')).FullName
    $exe = Join-Path $managed 'current/XIVLauncherCN.exe'
    $receipt = Join-Path $pinned 'portable-update.dat'
    function New-BlueProbe {
        $probe = New-Environment 'Blue'
        Set-OfflineFixture $probe
        return $probe
    }
    function Set-PortableUpdate([string]$tag) {
        $source = Join-Path $work "source-$tag"
        $app = Join-Path $source 'lib/app'
        foreach ($file in 'XIVLauncherCN.exe','XIVLauncherCN.dll','Squirrel.exe','extra.dat') {
            Write-Fixture (Join-Path $app $file) "$tag $file"
        }
        Write-Fixture (Join-Path $app 'sq.version') ('<package xmlns="urn:test"><metadata><id>XIVLauncherCN</id><version>' +
            $tag + '</version><mainExe>XIVLauncherCN.exe</mainExe></metadata></package>')
        $name = "XIVLauncherCN-$tag-full.nupkg"
        $archive = Join-Path $packages $name
        [IO.Compression.ZipFile]::CreateFromDirectory($source,$archive)
        $stage = Join-Path $work "stage-$tag"
        Invoke-Component 'ExtractLauncherFullPackage' @($archive,$stage)
        Copy-Item -Path "$stage/*" -Destination $managed -Recurse -Force
        $digest = Get-FixtureDigest $archive
        $transport.BluePortableFeed = @{Assets=@(@{Type='Full';PackageId='XIVLauncherCN';Version=$tag;FileName=$name;SHA256=$digest})} | ConvertTo-Json -Depth 5
        $transport.BlueLauncherTag = @{tag_name=$tag;draft=$false;prerelease=$true;assets=@(@{name=$name;digest="sha256:$digest"})} | ConvertTo-Json -Depth 5
    }
    function Test-PortablePreserved {
        $before = Get-FixtureDigest $exe
        $probe = New-BlueProbe
        try { Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe | Out-Null }
        catch {
            if (!$_.Exception.GetBaseException().Message.Contains('已保留原目录')) { throw }
            return (Get-FixtureDigest $exe) -eq $before -and $transport.PackageCalls -eq 0
        }
        return $false
    }
    $probe = New-BlueProbe
    Invoke-Component 'CheckBlueDistribution' @($release,$progress,[Threading.CancellationToken]::None) $probe | Out-Null
    Confirm-Result ($transport.PortableCalls -eq 1 -and $transport.TagCalls -eq 0) 'A fresh Blue install checks the Windows stable feed without querying an arbitrary tag'
    Set-PortableUpdate '6.8.2-1'
    & {
        # The first download and the next restart use independent installer objects.
        $bundle = [IO.Directory]::CreateDirectory((Join-Path $work 'fresh-bundle')).FullName
        $local = Join-Path $work 'fresh-prefs'
        $parent = [IO.Directory]::CreateDirectory((Join-Path $work 'chosen-path')).FullName
        $root = Invoke-Component 'ChooseStorage' @($parent,$local)
        $profile = Join-Path $root 'PracticeClient'
        $cache = Join-Path $root 'Cache/downloads'
        $publisherFeed = $transport.BluePortableFeed
        $transport = [PracticeMetadataFixture]::new()
        $transport.BlueLauncher = $stable
        $transport.Blue = $meta
        $transport.BluePortableFeed = $publisherFeed
        $transport.PackageBytes = [IO.File]::ReadAllBytes((Join-Path $packages 'XIVLauncherCN-6.8.2-1-full.nupkg'))
        $targetExe = Join-Path $profile 'moniqi-launcher/pinned/6.8.2-1/current/XIVLauncherCN.exe'
        $probe = New-BlueProbe
        Invoke-Component 'CheckBlueDistribution' @($release,$progress,[Threading.CancellationToken]::None) $probe | Out-Null
        Confirm-Result ($transport.PackageCalls -eq 0 -and !(Test-Path $profile)) 'Fresh inspection only reads metadata'
        $install = Invoke-Component 'ForSelection' @($release) $probe
        Invoke-Component 'EnsureLauncher' @($progress) $install | Out-Null
        Confirm-Result ($transport.PackageCalls -eq 1 -and $transport.PackageUrl -ceq 'https://s3.ffxiv.wang/xivlauncher-cn/XIVLauncherCN-6.8.2-1-full.nupkg' -and
            (Test-Path $targetExe) -and !(Test-Path "$bundle\MoniqiData") -and
            @(Get-ChildItem -LiteralPath $cache -Filter '*.package').Count -eq 1) 'A missing Blue installation downloads the latest stable Windows package once into the selected root'
        $probe = New-BlueProbe
        Invoke-Component 'CheckBlueDistribution' @($release,$progress,[Threading.CancellationToken]::None) $probe | Out-Null
        Invoke-Component 'EnsureLauncher' @($progress) $probe | Out-Null
        Confirm-Result ($transport.PackageCalls -eq 1 -and (Invoke-Component 'FindLauncher' @() $probe) -eq $targetExe) 'A later desktop can reuse the newer managed build when GitHub still advertises the old version'
    }
    $transport.HostTimeout = $true
    Confirm-Result ((Test-PortablePreserved) -and !(Test-Path $receipt)) 'A first-seen offline upgrade is preserved without a downgrade or receipt'
    $transport.HostTimeout = $false
    $validFeed = $transport.BluePortableFeed
    $transport.BluePortableFeed = $validFeed.Replace((Get-FixtureDigest (Join-Path $packages 'XIVLauncherCN-6.8.2-1-full.nupkg')),('A' * 64))
    Confirm-Result ((Test-PortablePreserved) -and !(Test-Path $receipt)) 'An incorrect publisher digest does not authorize or overwrite the local upgrade'
    $transport.BluePortableFeed = $validFeed
    $probe = New-BlueProbe
    $calls = $transport.PortableCalls
    $held = [IO.File]::Open($exe,'Open','Read','Read')
    try {
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
        Confirm-Result ($login.FileName -eq $exe -and $transport.PortableCalls -eq ($calls + 1) -and $transport.TagCalls -eq 0 -and
            (Test-Path $receipt) -and !(Test-Path (Join-Path $pinned 'publisher.dat'))) 'The official Windows feed verifies an unknown locked Blue build without changing the stable target'
    } finally { $held.Dispose() }
    $firstReceipt = Get-FixtureDigest $receipt
    $selectedProbe = Invoke-Component 'ForSelection' @($release) $probe
    [IO.File]::Move($receipt,"$receipt.held")
    try { Confirm-Result ((Invoke-Component 'FindLauncher' @() $selectedProbe) -eq $exe) 'Component repair retains the verified in-place launcher selection' }
    finally { [IO.File]::Move("$receipt.held",$receipt) }
    $transport.HostTimeout = $true
    $probe = New-BlueProbe
    $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
    Confirm-Result ($login.FileName -eq $exe -and $null -eq (Invoke-Component 'OfflineLauncher' @() $probe)) 'Offline reuse survives a desktop restart without promoting the portable build to a download'
    $archive = Join-Path $packages 'XIVLauncherCN-6.8.2-1-full.nupkg'
    [IO.File]::Move($archive,"$archive.held")
    try {
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) (New-BlueProbe)
        Confirm-Result ($login.FileName -eq $exe -and (Get-FixtureDigest $receipt) -eq $firstReceipt -and $transport.PackageCalls -eq 0) 'After package cleanup the verified payload still prepares offline login without rewriting its receipt'
        $extra = Join-Path $managed 'current/extra.dat'
        Write-Fixture $extra 'changed'
        Confirm-Result (Test-PortablePreserved) 'A changed dependency cannot pass offline payload verification after package cleanup'
        Copy-Item -LiteralPath (Join-Path $work 'stage-6.8.2-1/current/extra.dat') -Destination $extra -Force
        [IO.File]::Move($receipt,"$receipt.held")
        try {
            Confirm-Result (Test-PortablePreserved) 'A missing package and missing receipt cannot authorize an unknown self-update'
            $transport.HostTimeout = $false
            $cached = Join-Path $cache ((Get-FixtureDigest "$archive.held") + '.package')
            [void][IO.Directory]::CreateDirectory($cache)
            Copy-Item -LiteralPath "$archive.held" -Destination $cached
            $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) (New-BlueProbe)
            Confirm-Result ($login.FileName -eq $exe -and $transport.PackageCalls -eq 0 -and (Test-Path $receipt)) 'An authenticated cached full package can rebuild the portable receipt without a download'
            [IO.File]::Move($cached,"$cached.used")
        } finally { Copy-Item -LiteralPath "$receipt.held" -Destination $receipt -Force }
    }
    finally { [IO.File]::Move("$archive.held",$archive) }
    $manifest = Join-Path $managed 'current/sq.version'
    [IO.File]::Move($manifest,"$manifest.held")
    try {
        Write-Fixture $manifest '<package><metadata>'
        Confirm-Result (Test-PortablePreserved) 'A partially written portable manifest leaves the update in place'
        [IO.File]::Move($archive,"$archive.held")
        try { Confirm-Result (Test-PortablePreserved) 'A broken manifest after package cleanup still cannot trigger a downgrade' }
        finally { [IO.File]::Move("$archive.held",$archive) }
    } finally { Copy-Item -LiteralPath "$manifest.held" -Destination $manifest -Force }
    $transport.BlueLauncher = $stable.Replace($blueVersion,'6.8.2-1').Replace($bluePin,(Get-FixtureDigest $archive))
    $calls = $transport.PortableCalls
    $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) (New-BlueProbe)
    Confirm-Result ($login.FileName -eq $exe -and $transport.PortableCalls -eq $calls -and $transport.TagCalls -eq 0) 'An authenticated self-update needs no stable feed or tag query on later logins'
    $transport.BlueLauncher = $stable
    Set-PortableUpdate '6.9.0-0-preview.13'
    $transport.BluePortableFeed = $validFeed
    $validTag = $transport.BlueLauncherTag
    $draft = $validTag | ConvertFrom-Json
    $draft.draft = $true
    $transport.BlueLauncherTag = $draft | ConvertTo-Json -Depth 5
    Confirm-Result (Test-PortablePreserved) 'An unpublished draft never authorizes the installed preview'
    $transport.BlueLauncherTag = $validTag.Replace('6.9.0-0-preview.13','6.9.0-0-preview.12')
    Confirm-Result ((Test-PortablePreserved) -and (Get-FixtureDigest $receipt) -eq $firstReceipt) 'A different tag and stale receipt cannot approve a second update'
    $transport.BlueLauncherTag = $validTag
    $probe = New-BlueProbe
    $status = Invoke-Component 'CheckAvailable' @($game,'',$false) $probe
    Confirm-Result (!$status.Contains('蓝月启动器') -and $transport.BlueTagPath -ceq '/repos/ottercorp/FFXIVQuickLauncher/releases/tags/6.9.0-0-preview.13' -and
        (Get-FixtureDigest $receipt) -eq $firstReceipt) 'Inspection resolves the exact published tag without writing a receipt'
    $ready = Invoke-Component 'CheckAndUpdate' @($game,'','',$false,$progress,$null) $probe
    Confirm-Result ($ready -and (Invoke-Component 'FindLauncher' @() $probe) -eq $exe -and
        (Get-FixtureDigest $receipt) -ne $firstReceipt -and $transport.PackageCalls -eq 0) 'Two successive Blue updates reuse the same old directory without a package download'
    $transport.HostTimeout = $true
    $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) (New-BlueProbe)
    Confirm-Result ($login.FileName -eq $exe) 'The second verified update can prepare login offline'
    Write-Fixture (Join-Path $managed 'current/extra.dat') 'corrupt'
    Confirm-Result (Test-PortablePreserved) 'Offline verification covers the entire payload even with a valid receipt'
    Copy-Item -LiteralPath (Join-Path $work 'stage-6.9.0-0-preview.13/current/extra.dat') -Destination (Join-Path $managed 'current') -Force
    Write-Fixture $receipt 'broken'
    Confirm-Result (Test-PortablePreserved) 'A damaged portable receipt cannot authorize offline execution'
    $transport.HostTimeout = $false
    $transport.BlueLauncher = $stable.Replace($blueVersion,'6.8.2-1').Replace($bluePin,(Get-FixtureDigest (Join-Path $packages 'XIVLauncherCN-6.8.2-1-full.nupkg')))
    $newRoot = Join-Path $pinned '6.8.2-1'
    [IO.Directory]::Move($managed,$newRoot)
    $probe = New-BlueProbe
    $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
    Confirm-Result ($login.FileName -eq (Join-Path $newRoot 'current/XIVLauncherCN.exe') -and $transport.PackageCalls -eq 0) 'Self-updates are recognized under later managed stable directories too'
    $transport.BlueLauncher = $stable
    $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) (New-BlueProbe)
    Confirm-Result ($login.FileName -eq (Join-Path $newRoot 'current/XIVLauncherCN.exe')) 'A stale stable listing cannot block a verified update in a later directory'
}
if ($BlueSelfUpdatePackage) {
    # Exercise a portable self-update with an older directory label, without starting any process.
    $digest = 'AE1B8E4E7D46874758170C42E9BAA37F30FD6E6C7756D3033ABD53A6C376409B'
    Confirm-Result ((Get-FixtureDigest $BlueSelfUpdatePackage) -eq $digest) 'The Blue self-update fixture is the official 6.8.1-4 full package'
    $updatedProfile = Join-Path $work 'self-updated-blue'
    Copy-Item -LiteralPath $profile -Destination $updatedProfile -Recurse
    $isolated = [IO.Directory]::CreateDirectory((Join-Path $work 'self-update-bundle')).FullName
    $managed = Join-Path $updatedProfile "moniqi-launcher/pinned/$blueVersion"
    $packages = [IO.Directory]::CreateDirectory((Join-Path $managed 'packages')).FullName
    $archive = Join-Path $packages 'XIVLauncherCN-6.8.1-4-full.nupkg'
    Copy-Item -LiteralPath $BlueSelfUpdatePackage -Destination $archive
    Invoke-Component 'ExtractLauncherFullPackage' @($archive,$managed)
    $exe = Join-Path $managed 'current/XIVLauncherCN.exe'
    $updated = $ctor.Invoke(@([string]$updatedProfile,[string](Join-Path $work 'self-update-cache'),[string]$isolated,$release,[Enum]::Parse($kind,'Blue')))
    Set-OfflineFixture $updated
    $transport.Blue = $meta
    $beforeCalls = $transport.PackageCalls
    & {
        $preferred = $installer.GetProperty('PreferredLauncher',$instance)
        $manual = Join-Path $work 'my-blue'
        Copy-Item -LiteralPath $launcherCopy -Destination $manual -Recurse
        $manualExe = Join-Path $manual 'current/XIVLauncherCN.exe'
        $stub = Join-Path $manual 'XIVLauncherCN.exe'
        Write-Fixture $stub 'Never start the execution stub'
        Confirm-Result ((Invoke-Component 'ResolvePreferredFile' @($stub)) -eq $manualExe -and
            (Invoke-Component 'ResolvePreferredFile' @($manualExe)) -eq $manualExe -and
            $null -eq (Invoke-Component 'ResolvePreferredFile' @($game))) 'Both user-facing launcher paths normalize to the verified current executable'
        $probe = Invoke-Component 'ForSelection' @($release) $updated
        $transport = [PracticeMetadataFixture]::new()
        $transport.BlueLauncher = '{"tag_name":"6.8.1-4","draft":false,"prerelease":false,"assets":[{"name":"XIVLauncherCN-6.8.1-4-full.nupkg","digest":"sha256:'+$digest+'"}]}'
        $transport.Blue = $meta
        Set-OfflineFixture $probe
        $automatic = $ctor.Invoke(@([string]$profile,[string]$cache,[string]$bundle,$release,[Enum]::Parse($kind,'Blue')))
        Set-OfflineFixture $automatic
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $automatic
        Confirm-Result ($login.FileName -eq $blueExe -and $transport.PackageCalls -eq 0 -and
            !(Test-Path "$profile\moniqi-launcher\pinned\publisher.dat")) 'Automatic detection keeps a verified older Blue when both publishers advance'
        $preferred.SetValue($probe,[string]$manualExe)
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
        Confirm-Result ($login.FileName -eq $manualExe -and $transport.PackageCalls -eq 0 -and
            !$login.EnvironmentVariables.ContainsKey('XL_NOAUTOUPDATE') -and
            !(Test-Path "$updatedProfile\moniqi-launcher\pinned\publisher.dat")) 'A manually chosen older Blue wins over a newer adjacent installation and keeps its own updater'
        $preferred.SetValue($probe,[string]$exe)
        [IO.File]::Move("$managed\.portable","$managed\.portable.held")
        try { Confirm-Result ((Invoke-Component 'FindLauncher' @() $probe) -eq $exe) 'Installed Blue can verify its complete payload without a portable marker' }
        finally { [IO.File]::Move("$managed\.portable.held","$managed\.portable") }
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
        Confirm-Result ($login.FileName -eq $exe -and $transport.PackageCalls -eq 0) 'The chosen self-updated Blue path remains usable without another download'
        foreach ($wrong in $orangeExe, (Join-Path $work 'missing/current/XIVLauncherCN.exe')) {
            $preferred.SetValue($probe,[string]$wrong)
            $refused = $false
            try { Invoke-Component 'EnsureLauncher' @($progress) $probe | Out-Null }
            catch { $refused = $_.Exception.GetBaseException().Message.Contains('恢复自动') }
            Confirm-Result ($refused -and $transport.PackageCalls -eq 0) 'A missing or wrong-channel manual selection never silently switches or downloads'
        }
        $preferred.SetValue($probe,'')
        Confirm-Result ((Invoke-Component 'FindLauncher' @() $probe) -eq $exe) 'Restoring automatic detection selects the verified managed copy'
    }
    $stamp = [IO.File]::GetLastWriteTimeUtc($exe)
    $held = [IO.File]::Open($exe,'Open','Read','Read')
    try {
        Confirm-Result ((Invoke-Component 'FindLauncher' @() $updated) -eq $exe) 'The verified in-place Blue upgrade is usable under the original pin'
        $ready = Invoke-Component 'CheckAndUpdate' @($game,'','',$false,$progress,$null) $updated
        Confirm-Result ($ready -and $installer.GetProperty('AlreadyCurrent',$instance).GetValue($updated)) 'The stable feed does not replace a running verified Blue self-update'
        $transport.HostTimeout = $true
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $updated
        Confirm-Result ($login.FileName -eq $exe -and $login.Arguments.Contains($updatedProfile) -and
            $transport.PackageCalls -eq $beforeCalls -and [IO.File]::GetLastWriteTimeUtc($exe) -eq $stamp) 'Offline Blue login reuses the same locked executable and profile without a download'
    } finally { $held.Dispose(); $transport.HostTimeout = $false }
    [IO.File]::Move($archive, "$archive.saved")
    try {
        foreach ($failure in '404','tls') {
            $transport.BlueFailure = $failure
            $probe = $ctor.Invoke(@([string]$updatedProfile,[string](Join-Path $work 'self-update-cache'),[string]$isolated,$release,[Enum]::Parse($kind,'Blue')))
            Set-OfflineFixture $probe
            $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
            Confirm-Result ($login.FileName -eq $exe -and [IO.File]::GetLastWriteTimeUtc($exe) -eq $stamp -and
                $transport.PackageCalls -eq $beforeCalls) "The complete 6.8.1-4 tree survives package cleanup and a publisher $failure failure without downgrade"
        }
        $transport.BlueFailure = $null
        $dependency = Join-Path $managed 'current/AdysTech.CredentialManager.dll'
        [IO.File]::Move($dependency,"$dependency.held")
        try { Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $updated)) 'A renamed dependency fails the embedded full payload check even with the same bytes' }
        finally { [IO.File]::Move("$dependency.held",$dependency) }
        Write-Fixture $archive 'changed archive'
        Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $updated)) 'The Blue updater cannot substitute a different full package'
    } finally { Copy-Item -LiteralPath "$archive.saved" -Destination $archive -Force }
    Write-Fixture (Join-Path $managed 'current/XIVLauncherCN.dll') 'changed library'
    Confirm-Result ($null -eq (Invoke-Component 'FindLauncher' @() $updated)) 'The official package cannot authorize a modified installed library'
    & {
        # A previous desktop has already replaced 6.8.1-4 with its cached baseline.
        # Only its rollback archive contains the original full package.
        $cache = Join-Path $work 'recovery-cache'
        $bundle = [IO.Directory]::CreateDirectory((Join-Path $work 'recovery-bundle')).FullName
        $recoveryProfile = Join-Path $work 'recovery-profile'
        Copy-Item -LiteralPath $profile -Destination $recoveryProfile -Recurse
        $profile = $recoveryProfile
        $pinned = Join-Path $profile 'moniqi-launcher/pinned'
        $old = Join-Path $pinned $blueVersion
        [void][IO.Directory]::CreateDirectory($pinned)
        Copy-Item -LiteralPath $launcherCopy -Destination $old -Recurse
        $oldExe = Join-Path $old 'current/XIVLauncherCN.exe'
        $oldStamp = [IO.File]::GetLastWriteTimeUtc($oldExe)
        $rollback = [IO.Directory]::CreateDirectory((Join-Path $cache 'rollback')).FullName
        $transport = [PracticeMetadataFixture]::new()
        $transport.HostTimeout = $true
        $transport.PackageFailure = 'timeout'
        $backup = Join-Path $rollback ('blue-launcher-' + [guid]::NewGuid().ToString('N') + '.zip')
        $copy = Join-Path $work 'rollback-copy'
        $name = Join-Path $copy 'packages/XIVLauncherCN-6.8.1-4-full.nupkg'
        Write-Fixture (Join-Path $copy 'current/untrusted.dll') 'Never unpack a local backup verbatim'
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($name))
        Copy-Item -LiteralPath $BlueSelfUpdatePackage -Destination $name
        $stream = [IO.File]::OpenWrite($name)
        try { $stream.WriteByte(0) } finally { $stream.Dispose() }
        [IO.Compression.ZipFile]::CreateFromDirectory($copy,$backup)
        $probe = New-Environment 'Blue'
        Set-OfflineFixture $probe
        $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
        Confirm-Result ($login.FileName -eq $oldExe -and $transport.PackageCalls -eq 0) 'A changed rollback package cannot displace a functioning Blue baseline'
        Copy-Item -LiteralPath $BlueSelfUpdatePackage -Destination $name -Force
        $valid = Join-Path $rollback ('blue-launcher-' + [guid]::NewGuid().ToString('N') + '.zip')
        [IO.Compression.ZipFile]::CreateFromDirectory($copy,$valid)
        $recovered = Join-Path $pinned 'recovered-6.8.1-4/current/XIVLauncherCN.exe'
        $status = Invoke-Component 'CheckAvailable' @($game,'',$false) $probe
        Confirm-Result ($status.Contains('从本机备份恢复蓝月') -and !(Test-Path $recovered)) 'Inspection detects a recoverable Blue downgrade without changing files'
        $held = [IO.File]::Open($oldExe,'Open','Read','Read')
        try {
            foreach ($run in 1,2) {
                $probe = New-Environment 'Blue'
                Set-OfflineFixture $probe
                $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
                Confirm-Result ($login.FileName -eq $recovered -and $transport.PackageCalls -eq 0 -and
                    [IO.File]::GetLastWriteTimeUtc($oldExe) -eq $oldStamp -and (Test-Path $valid) -and
                    !(Test-Path (Join-Path (Split-Path $recovered) 'untrusted.dll'))) "Offline login $run recovers only the authenticated Blue package and preserves the locked baseline and backup"
                if ($run -eq 1) { $stamp = [IO.File]::GetLastWriteTimeUtc($recovered) }
            }
            Confirm-Result ([IO.File]::GetLastWriteTimeUtc($recovered) -eq $stamp) 'The next login does not repeat rollback recovery'
        } finally { $held.Dispose() }
    }
}
if ($BlueSelfUpdatePortable) {
    $portableHash = '766F8DE7059CBE9EB58FB299D4489332A01E8E6D3874ACCFDDDB37CD81CD7FA0'
    Confirm-Result ((Get-FixtureDigest $BlueSelfUpdatePortable) -eq $portableHash) 'The Blue portable fixture is the official 6.8.1-4 7z'
    $adjacent = [IO.Directory]::CreateDirectory((Join-Path $work 'portable-7z-bundle')).FullName
    $folder = Join-Path $adjacent 'XIVLauncherCN-win-Portable'
    Invoke-Component 'ExtractVerifiedArchive' @([string](Resolve-Path -LiteralPath $BlueSelfUpdatePortable).Path,$folder)
    $application = Join-Path $folder 'current/XIVLauncherCN.exe'
    $transport.HostTimeout = $true
    $beforeCalls = $transport.PackageCalls
    $older = Join-Path $profile "moniqi-launcher/pinned/$blueVersion"
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($older))
    Copy-Item -LiteralPath $launcherCopy -Destination $older -Recurse
    try {
        foreach ($run in 1,2) {
            $probe = $ctor.Invoke(@([string]$profile,[string]$cache,[string]$adjacent,$release,[Enum]::Parse($kind,'Blue')))
            Set-OfflineFixture $probe
            $login = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $probe
            Confirm-Result ($login.FileName -eq $application -and $login.Arguments.Contains($profile) -and $transport.PackageCalls -eq $beforeCalls -and
                !(Test-Path (Join-Path $folder 'packages'))) "Offline login $run prefers the unpacked official Blue 7z over an older managed launcher"
        }
        $remembered = Join-Path $work 'previous-blue-portable'
        [IO.Directory]::Move($folder,$remembered)
        $rememberedExe = Join-Path $remembered 'current/XIVLauncherCN.exe'
        $installer.GetProperty('PreviousLauncher',$instance).SetValue($probe,[string]$rememberedExe)
        Confirm-Result ((Invoke-Component 'FindLauncher' @() $probe) -eq $rememberedExe) 'The previous portable location uses the same verification even after relocation'
        Confirm-Result ((Invoke-Component 'FindLauncher' @() $s) -eq $orangeExe) 'Blue portable discovery leaves the Orange choice unchanged'
    } finally {
        $transport.HostTimeout = $false
        [IO.Directory]::Move($older,(Join-Path $work 'saved-old-blue'))
    }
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
$calls = Get-RequestCount
$start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
$notice = $installer.GetProperty('UpdateNotice',$instance)
Confirm-Result ((Get-RequestCount) -eq $calls -and $start.Arguments.Contains($destination) -and
    !$notice.GetValue($interrupted) -and
    (Invoke-Component 'RuntimeFor' @($release) $interrupted) -eq $info.RuntimeVersion) 'Ready Blue login keeps its verified runner and runtime without checking feeds or downloading'
Confirm-Result (Test-DownloadRejected $interrupted $game 'Timeout' $true) 'Explicit updates still report a download timeout'
$transport.PackageFailure = 'corrupt'
Confirm-Result (Test-DownloadRejected $interrupted $game 'Integrity' $true) 'An explicit Blue update rejects a wrong archive'
$transport.PackageFailure = 'network'
$interop = Join-Path $destination 'InteropGenerator.Runtime.dll'
[IO.File]::Move($interop,(Join-Path $work 'held.dll'))
try {
    Confirm-Result (Test-DownloadRejected $interrupted $game 'Network') 'An incomplete Blue installation cannot be reused during an outage'
    if ($PreviousBlueFramework) {
        Copy-Item -LiteralPath (Join-Path $prior 'Lumina.dll') -Destination $oldFolder -Force
        $transport.Blue = $meta
        $calls = Get-RequestCount
        $start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
        Confirm-Result ($start.Arguments.Contains($oldFolder) -and !$start.Arguments.Contains($destination) -and
            (Get-RequestCount) -eq $calls -and !$notice.GetValue($interrupted)) 'Blue can select a complete earlier repack locally when its baseline is damaged'
        Write-Fixture (Join-Path $oldFolder 'Lumina.dll') 'damaged'
    }
}
finally { [IO.File]::Move((Join-Path $work 'held.dll'),$interop) }
$transport.Blue = $meta
$start = Invoke-Component 'PreparePracticeLogin' @($game,'','',$progress) $interrupted
Confirm-Result ($start.Arguments.Contains($destination) -and !$notice.GetValue($interrupted)) 'The next login prefers the restored baseline without a stale warning'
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
    Confirm-Result ($null -ne $readMoved.Invoke($null,@([string]$newBlueFolder,'blue',$original.ToUpperInvariant()))) 'Blue verifies the moved host from the original per-user receipt without downloading'
    Write-Fixture $recordPath $json
    # Login resolves a fresh publisher or cached target. Exercise the active selection.
    $blueOffer = $installer.GetField('blueTarget',$instance).GetValue($again)
    Confirm-Result ($null -ne $blueOffer -and $blueTarget.GetField('Archive',$instance).GetValue($blueOffer) -eq $original) 'Login kept the verified Blue archive selected'
    $blueOffer.RuntimeVersion = '10.0.99'
    Confirm-Result ((Invoke-Component 'RuntimeFor' @($release) $again) -eq '10.0.99') 'A newer Blue runtime requirement follows the selected host'
    $blueOffer.RuntimeVersion = $info.RuntimeVersion
    $blueOffer.AssemblyVersion = '15.0.5.0'
    Confirm-Result (Invoke-Component 'BlueReady' @($release) $again) 'A verified Blue repack remains usable after a change of the advertised assembly version'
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
$verified = $installer.GetMethod('SoilVerifiedForPlugin',$instance)
Confirm-Result (!$verified.Invoke($orangeInstaller,@($futureTarget,$orangeRelease))) 'A locally supplied Orange file list has no publisher receipt'
$futureTarget.GetType().GetField('ArchiveDigest',$instance).SetValue($futureTarget,$contract.Soil.ArchiveSha256)
Copy-Item -LiteralPath $runtime -Destination (Join-Path $soilProfile 'runtime') -Recurse
Invoke-Component 'EnsureSoilComponents' @($progress,$futureTarget,$false) $orangeInstaller | Out-Null
Confirm-Result ($verified.Invoke($orangeInstaller,@($futureTarget,$orangeRelease))) 'A republished Orange list can keep the current plugin after verification'
$orangeProof = Get-ChildItem -LiteralPath (Join-Path $soilProfile 'moniqi-install') -Filter 'framework-*.dat' | Select-Object -First 1
$proofTime = $orangeProof.LastWriteTimeUtc
Invoke-Component 'EnsureSoilComponents' @($progress,$futureTarget,$false) $orangeInstaller | Out-Null
Confirm-Result ([IO.File]::GetLastWriteTimeUtc($orangeProof.FullName) -eq $proofTime) 'A second Orange login reuses the verified patch'
$offline = Invoke-Component 'CachedSoilTarget' @() $orangeInstaller
Confirm-Result ($offline.GetType().GetField('Release',$instance).GetValue($offline) -eq '99-01-01-01') 'Orange can recover the approved update offline'
& {
    $aliasRoot = Join-Path $work 'orange-alias'
    $alternate = Join-Path $aliasRoot 'addon/Hooks/publisher-current'
    [void][IO.Directory]::CreateDirectory((Split-Path $alternate))
    Copy-Item -LiteralPath $futureFolder -Destination $alternate -Recurse
    Copy-Item -LiteralPath (Join-Path $soilProfile 'moniqi-install') -Destination $aliasRoot -Recurse
    $probe = $ctor.Invoke(@([string]$aliasRoot,[string]$cache,[string]$bundle,$orangeRelease,[Enum]::Parse($kind,'Soil')))
    $renamedTarget = Invoke-Component 'CachedSoilTarget' @() $probe
    Confirm-Result ($null -ne $renamedTarget -and $verified.Invoke($probe,@($renamedTarget,$orangeRelease))) 'Orange can verify a renamed Hooks folder from its files and receipt'
    Write-Fixture (Join-Path $aliasRoot 'dalamudConfig.json') '{}'
    Confirm-Result ((Invoke-Component 'SelectSoilProfile' @($aliasRoot,$profile)) -eq $aliasRoot) 'Orange discovery uses a publisher file set without a dated folder or launcher configuration'
    Write-Fixture (Join-Path $aliasRoot 'launcherConfigV3.json') '{}'
    Confirm-Result ((Invoke-Component 'SelectSoilProfile' @($aliasRoot,$profile)) -eq $profile) 'A Blue configuration prevents adopting a shared profile by accident'
}
$patchType = $assembly.GetType('AnoMech.Cn.CnFrameworkPatch',$true)
$readPatch = $patchType.GetMethod('Read',$static)
Confirm-Result ($null -eq $readPatch.Invoke($null,@([string]$futureFolder,'blue',$null))) 'A receipt never crosses channels'
Confirm-Result ($null -eq $readPatch.Invoke($null,@([string]$futureFolder,'soil',('D'*64)))) 'A receipt cannot authorize a different archive'
$recorded = $readPatch.Invoke($null,@([string]$futureFolder,'soil',$null))
$movedOrange = Join-Path $work 'moved/PracticeClient-Soil'
Invoke-Component 'ImportManagedProfile' @($soilProfile,$movedOrange)
$newOrangeFolder = Join-Path $movedOrange 'addon/Hooks/99-01-01-01'
Confirm-Result ($null -ne $readPatch.Invoke($null,@([string]$newOrangeFolder,'soil',$contract.Soil.ArchiveSha256))) 'Orange verifies the moved host using the original receipt independently of Blue'
$review = $recorded | Select-Object Game,Channel,BaselineStructs,Archive,List,Dalamud,Structs,Lumina
$reviewTransport = [PracticeMetadataFixture]::new()
$installer.GetProperty('MetadataHandler',$instance).SetValue($orangeInstaller,$reviewTransport.Factory)
$reviewTransport.Offer = 'timeout'
Confirm-Result (!(Invoke-Component 'HasStructsReview' @($recorded) $orangeInstaller) -and $reviewTransport.FeedCalls -gt 0) 'A review timeout remains pending without turning into a login download exception'
$reviewTransport.Offer = 'missing'
Confirm-Result (!(Invoke-Component 'HasStructsReview' @($recorded) $orangeInstaller)) 'A missing review cannot authorize practice'
$reviewTransport.Offer = $review | ConvertTo-Json -Compress
Confirm-Result (Invoke-Component 'HasStructsReview' @($recorded) $orangeInstaller) 'An exact official review permits the verified distribution'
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
Confirm-Result (!$verified.Invoke($orangeInstaller,@($futureTarget,$orangeRelease))) 'Orange rejects a mixed native library even after approval'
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
    $calls = Get-RequestCount
    $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
    Confirm-Result ((Get-RequestCount) -eq $calls -and $start.FileName -eq $orangeExe -and
        $start.Arguments -eq ('--roamingPath "' + $soilProfile + '"') -and !$notice.GetValue($recovery) -and
        !(Test-Path (Join-Path $soilProfile ('addon/Hooks/' + $transport.Orange)))) 'Ready Orange login skips all metadata and package requests without renaming its framework'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'timeout'
    $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
    Confirm-Result ((Get-RequestCount) -eq $calls -and $start.FileName -eq $orangeExe) 'Repeated Orange login never waits for a publisher or mirror timeout'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'mixed'
    Confirm-Result (Test-DownloadRejected $recovery $realGame 'Integrity' $true) 'An explicit Orange update still reports a bad archive followed by network failures'
    $transport.PackageCalls = 0
    $transport.PackageFailure = 'timeout'
    [IO.File]::Move($orangeProof.FullName,(Join-Path $work 'held.dat'))
    try {
        Confirm-Result ((Test-DownloadRejected $recovery $realGame 'Timeout') -and $transport.PackageCalls -gt 1) 'An unreviewed Orange patch cannot recover a failed download or skip mirrors'
        $dllPath = Join-Path $orangePlugin 'tataruhelper.dll'
        $before = [IO.File]::GetLastWriteTimeUtc($dllPath)
        $transport.Orange = '99-01-01-01'
        $transport.Files = $futureList
        $transport.OrangePublication = @{tag_name=$transport.Orange;draft=$false;prerelease=$false;assets=@(
            @{name='hashes.json';digest=('sha256:' + ('C' * 64))},
            @{name='latest.7z';digest=('sha256:' + ('D' * 64))})} | ConvertTo-Json -Depth 4
        $packageCalls = $transport.PackageCalls
        $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
        Confirm-Result ($installer.GetProperty('LauncherOnly',$instance).GetValue($recovery) -and
            $start.FileName -eq $orangeExe -and $transport.PackageCalls -eq $packageCalls -and
            [IO.File]::GetLastWriteTimeUtc($dllPath) -eq $before -and !(Test-Path -LiteralPath $orangeProof.FullName)) 'Unsynchronized official Orange manifests allow ordinary login without approving or replacing a runner'
        $transport.OrangePublication = $transport.OrangePublication.Replace('99-01-01-01','99-01-01-02')
        $bad = $false
        try { Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery | Out-Null }
        catch { $bad = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
        Confirm-Result ($bad -and $transport.PackageCalls -eq $packageCalls) 'An unrelated Orange publisher tag is still rejected'
        $transport.OrangePublication = $null
        $transport.Orange = $contract.Soil.Release
        $transport.Files = $list
        $transport.HostTimeout = $true
        $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $recovery
        Confirm-Result ($installer.GetProperty('LauncherOnly',$instance).GetValue($recovery) -and
            $start.FileName -eq $orangeExe -and $start.Arguments -eq ('--roamingPath "' + $soilProfile + '"') -and
            [IO.File]::GetLastWriteTimeUtc($dllPath) -eq $before -and !(Test-Path -LiteralPath $orangeProof.FullName)) 'Missing verification permits ordinary Orange login without approving a runner or replacing the plugin'
    }
    finally { $transport.HostTimeout = $false; [IO.File]::Move((Join-Path $work 'held.dat'),$orangeProof.FullName) }

    # Exercise the installed DLL's capability independently of the desktop's older
    # descriptor. No framework receipt, package, version.json or online service.
    foreach ($channel in 'Blue','Soil') {
        $isSoil = $channel -eq 'Soil'
        $candidate = if ($isSoil) { $SoilPlugin } else { $BluePlugin }
        if (!$candidate) { continue }
        $sourceHost = if ($isSoil) { $soil } else { $blue }
        $label = if ($isSoil) { '99-01-01-02' } else { '15.0.99.0' }
        $launcher = if ($isSoil) { $orangeExe } else { $blueExe }
        $root = Join-Path $work "standalone-$channel"
        $hooks = [IO.Directory]::CreateDirectory((Join-Path $root "addon/Hooks/$label")).FullName
        $payload = Join-Path $root "installedPlugins/tataruhelper/$version"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($payload))
        Copy-Item -LiteralPath $plugin -Destination $payload -Recurse
        Copy-Item -LiteralPath $runtime -Destination (Join-Path $root 'runtime') -Recurse
        foreach ($item in 'hashes.json','Dalamud.dll','Dalamud.Injector.exe','FFXIVClientStructs.dll',
            'Lumina.dll','Lumina.Excel.dll','InteropGenerator.Runtime.dll','Dalamud.Bindings.ImGui.dll') {
            Copy-Item -LiteralPath (Join-Path $sourceHost $item) -Destination $hooks
        }
        $path = Join-Path $payload 'tataruhelper.dll'
        Copy-Item -LiteralPath $candidate -Destination $path -Force
        $stamp = [IO.File]::GetLastWriteTimeUtc($path)
        $installed = if ($isSoil) { $orangeJson | ConvertFrom-Json } else { $json | ConvertFrom-Json }
        $installed.gameHash = $installed.keepaliveReferenceHash = $contract.ExecutableSha256
        $installed.revision++
        $installed.files.'tataruhelper.dll' = Get-FixtureDigest $path
        if ($isSoil) {
            $installed.soilRelease = $label
            $installed.soilPlugin.files.'tataruhelper.dll' = $installed.files.'tataruhelper.dll'
        }
        Write-Fixture (Join-Path $root 'moniqi-release.json') ($installed | ConvertTo-Json -Depth 8)
        $baseline = if ($isSoil) { $orangeLogin } else { $release }
        $probe = $ctor.Invoke(@([string]$root,[string]$cache,[string]$bundle,$baseline,[Enum]::Parse($kind,$channel)))
        Set-OfflineFixture $probe
        $calls = Get-RequestCount
        foreach ($pass in 1,2) {
            $start = Invoke-Component 'PreparePracticeLogin' @($realGame,'','',$progress) $probe
            Confirm-Result ($start.FileName -eq $launcher -and $start.Arguments -eq ('--roamingPath "' + $root + '"') -and
                !$installer.GetProperty('LauncherOnly',$instance).GetValue($probe) -and !$start.EnvironmentVariables['DALAMUD_RUNTIME'] -and
                $start.EnvironmentVariables['DOTNET_ROOT'] -eq (Join-Path $root 'runtime')) "$channel login $pass delegates host selection to the launcher with the local desktop runtime"
            Confirm-Result ((Get-RequestCount) -eq $calls -and [IO.File]::GetLastWriteTimeUtc($path) -eq $stamp -and
                !(Test-Path (Join-Path $root 'moniqi-install/framework-*.dat'))) "$channel login $pass preserves the installed DLL without a network request or host receipt"
        }
        $renamed = Join-Path (Split-Path $hooks) 'publisher-current'
        [IO.Directory]::Move($hooks,$renamed)
        $hooks = $renamed
        if ($isSoil) {
            $settings = Join-Path $root 'launcherConfig.json'
            Write-Fixture $settings '{"SchemaVersion":7,"Game":{},"Dalamud":{"Enabled":false},"Future":{"Keep":true}}'
            Test-LauncherReissue '3.1.1' $false
            $updated = [IO.File]::ReadAllText($settings) | ConvertFrom-Json
            Confirm-Result ($updated.SchemaVersion -eq 7 -and $updated.Dalamud.Enabled -and $updated.Future.Keep -and
                (Invoke-Component 'GameFromLauncherConfig' @($settings)) -eq $realGame) 'Orange preserves compatible future settings and their schema number'
        } else {
            Confirm-Result (!(Invoke-Component 'LocalLoginReady' @((Invoke-Component 'InstalledRelease' @() $probe),$true,$progress) $probe)) 'Blue requires a verified runner for a direct start'
            Test-LauncherReissue '6.8.0-2' $true
            Test-LauncherReissue '6.8.1-4' $false
        }
        [IO.File]::Move((Join-Path $hooks 'Lumina.Excel.dll'),(Join-Path $root 'held.dll'))
        Confirm-Result (!(Invoke-Component 'HasLauncherFramework' @() $probe)) "$channel detects an incomplete local framework"
    }
}
[void][IO.Directory]::CreateDirectory((Join-Path $soilProfile "installedPlugins/tataruhelper/$version"))
$unpacked = [IO.File]::ReadAllText((Join-Path $plugin 'tataruhelper.json')) | ConvertFrom-Json
$unpacked.PSObject.Properties.Remove('WorkingPluginId')
$unpacked.PSObject.Properties.Remove('InstalledFromUrl')
$adopted = Join-Path $soilProfile "installedPlugins/tataruhelper/$version/tataruhelper.json"
Write-Fixture $adopted ($unpacked | ConvertTo-Json -Compress)
foreach ($run in 1,2) {
    $start = Invoke-Component 'SoilStartInfo' @($soilProfile,$orangeRelease,$game) $s
    Confirm-Result ($start.FileName -eq $orangeExe -and $start.Arguments -eq ('--roamingPath "' + $soilProfile + '"')) "Orange login $run keeps the local executable and profile"
    $identity = ([IO.File]::ReadAllText($adopted) | ConvertFrom-Json).WorkingPluginId
    if ($run -eq 1) { $adoptedId = $identity }
    Confirm-Result ($identity -and [guid]$identity -ne [guid]::Empty -and $identity -eq $adoptedId) "Orange login $run maintains one installation ID after repository adoption"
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
& {
    $profile = Join-Path $work 'residual-folders'
    foreach ($channel in 'Blue','Soil') {
        $folder = if ($channel -eq 'Blue') { 'pinned' } else { 'soil' }
        $exe = if ($channel -eq 'Blue') { $blueExe } else { $orangeExe }
        Write-Fixture (Join-Path $profile "moniqi-launcher/$folder/99.0.0/current/XIVLauncherCN.exe") 'abandoned update'
        $probe = New-Environment $channel
        Set-OfflineFixture $probe
        $before = Get-RequestCount
        Invoke-Component 'EnsureLauncher' @($progress) $probe | Out-Null
        Confirm-Result ((Invoke-Component 'FindLauncher' @() $probe) -eq $exe -and (Get-RequestCount) -eq $before) "$channel uses a verified launcher despite a higher leftover directory"
    }
}
Confirm-Result ((Invoke-Component 'FindLauncher' @() $s) -eq $orangeExe) 'An older verified Orange installation takes precedence over a new download'
Invoke-Component 'EnsureLauncher' @($progress) $s | Out-Null
Invoke-Component 'RememberVerifiedLauncher' @() $s
Confirm-Result (!(Test-Path (Join-Path $profile 'moniqi-launcher/soil/3.2.0')) -and
    !(Test-Path ($installer.GetProperty('LauncherReceipt',$instance).GetValue($s)))) 'Reusing Orange neither stages nor records the newer offer'
[IO.Directory]::Move((Split-Path $orangeExe),(Join-Path $work 'old-orange-current'))
Invoke-Component 'EnsureLauncher' @($progress) $s | Out-Null
$staged = Invoke-Component 'FindLauncher' @() $s
Confirm-Result ($staged -like '*\soil\3.2.0\current\XIVLauncherCN.exe') 'Missing Orange installs the verified new release'
Invoke-Component 'RememberVerifiedLauncher' @() $s
[IO.File]::Move($nupkg,(Join-Path $work 'installed-launcher.saved'))
Confirm-Result ((Invoke-Component 'FindLauncher' @() (New-Environment 'Soil')) -eq $staged) 'First installation preserves a complete launcher receipt even after immediate package cleanup'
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
