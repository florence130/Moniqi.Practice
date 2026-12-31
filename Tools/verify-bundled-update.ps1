param(
    [Parameter(Mandatory)][string]$BuildRoot,
    [Parameter(Mandatory)][string]$PreviousBuildRoot,
    [Parameter(Mandatory)][string]$WorkRoot,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$BlueFramework,
    [Parameter(Mandatory)][string]$SoilFramework,
    [Parameter(Mandatory)][string]$BlueLauncher,
    [Parameter(Mandatory)][string]$SoilLauncher
)
# Windows PowerShell 5.1. Exercise the packaged desktop in disposable profiles. No live
# launcher, game, update server or user configuration participates in the installation.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1.' }
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a new fixture directory.' }
$root = [IO.Directory]::CreateDirectory($WorkRoot).FullName
$gameFile = (Resolve-Path -LiteralPath $Game).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem,System.Net.Http
Add-Type -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll' -Path (Join-Path $PSScriptRoot 'LoaderChecks/PracticeMetadataFixture.cs')
function Assert-BundledCheck([bool]$ok,[string]$name) {
    if (!$ok) { throw $name }
    $script:passed++
    Write-Output "PASS $name"
}
function Read-Hash([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function Test-PreviousPlugin {
    # A revision-only upgrade replaces the DLL in the existing version directory.
    $before = Join-Path $previous 'tataruhelper.dll'
    return ($previous -eq $updated -or ![IO.Directory]::Exists($updated)) -and
        (Test-Path -LiteralPath $before -PathType Leaf) -and (Read-Hash $before) -eq $prior.files.'tataruhelper.dll'
}
function Read-Internal($item,[string]$name) { $item.GetType().GetProperty($name,$instance).GetValue($item) }
function Invoke-UpdateMember($item,[string]$name,[object[]]$arguments) {
    $flags = if ($null -eq $item) { $static } else { $instance }
    for ($i=0; $i -lt $arguments.Length; $i++) {
        if ($null -ne $arguments[$i]) { $arguments[$i] = $arguments[$i].psobject.BaseObject }
    }
    $result = $installer.GetMethod($name,$flags).Invoke($item,$arguments)
    if ($result -is [Threading.Tasks.Task]) { return $result.GetAwaiter().GetResult() }
    return $result
}
function New-UpdateFixture([string]$folder, [string]$source, $descriptor) {
    $fixture = $ctor.Invoke(@([string]$folder,[string]$cache,[string]$source,$descriptor.psobject.BaseObject,$kind))
    $installer.GetProperty('MetadataHandler',$instance).SetValue($fixture,$transport.Factory)
    $installer.GetProperty('PreviousLauncher',$instance).SetValue($fixture,[string]$launcher)
    return $fixture
}
function Read-Offer($fixture,[bool]$full=$true,[string]$source='',[string]$zip='') {
    Invoke-UpdateMember $fixture 'InspectUpdates' @($gameFile,$source,$full,[Threading.CancellationToken]::None,$zip)
}
function Assert-InspectionBlocked($fixture,[string]$label,[string]$source='',[string]$zip='') {
    $blocked = $false
    try { $null = Read-Offer $fixture $false $source $zip }
    catch {
        $cause = $_.Exception.GetBaseException()
        $blocked = $cause -is [OperationCanceledException] -or $cause -is [Net.Http.HttpRequestException]
    }
    Assert-BundledCheck $blocked "$channel refuses offline substitution for $label"
}
function Test-MessageCenter($pending,$complete,$prior,$target) {
    # Render only the dialog. Never fire Window.Loaded, connect a pipe, write preferences,
    # or invoke either installation entry point from the real desktop profile.
    Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
    [Windows.Application]::ResourceAssembly = $a
    $application = [Windows.Application]::new()
    $flags = [Reflection.BindingFlags]'NonPublic,Public,Instance'
    $windowType = $a.GetType('Moniqi.Desktop.ConsoleWindow',$true)
    $window = $windowType.GetConstructors($flags)[0].Invoke(@($false,$false))
    function Get-Field([string]$name) { return ,$windowType.GetField($name,$flags).GetValue($window) }
    function Set-Field([string]$name,$value) {
        if ($null -ne $value) { $value = $value.psobject.BaseObject }
        $windowType.GetField($name,$flags).SetValue($window,$value)
    }
    function Render-Dialog([string]$file) {
        $windowType.GetMethod('RenderNews',$flags).Invoke($window,@())
        $card = (Get-Field 'NewsOverlay').Children[0]
        $card.Measure([Windows.Size]::new(490,512))
        $card.Arrange([Windows.Rect]::new(0,0,490,$card.DesiredSize.Height))
        $card.UpdateLayout()
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(490,[Math]::Ceiling($card.ActualHeight),96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($card)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $stream = [IO.File]::Create((Join-Path $root ($file+'.png')))
        try { $encoder.Save($stream) } finally { $stream.Dispose() }
    }
    Set-Field 'initialized' $false
    (Get-Field 'UpdateChannel').SelectedIndex = 1
    $windowType.GetMethod('ApplyThemePalette',$flags).Invoke($window,@(3))
    (Get-Field 'NewsOverlay').Visibility = 'Visible'
    $client = Get-Field 'client'
    $client.GetType().GetField('state',$flags).SetValue($client,'connected')
    $snapshot = [Activator]::CreateInstance($a.GetType('Moniqi.Control.Protocol.RuntimeSnapshot',$true))
    $snapshot.pluginVersion = $prior.version
    $snapshot.pluginBuildId = $prior.pluginBuildId
    $snapshot.practiceFramework = 'soil'
    $snapshot.state = 'offline'
    $snapshot.loggedIn = $true
    Set-Field 'current' $snapshot
    Set-Field 'installedSoil' $prior
    Set-Field 'officialSource' $true
    Set-Field 'inspection' $pending
    $message = $a.GetType('Moniqi.Desktop.UpdateMessage').GetMethod('From',$static).Invoke($null,@($pending,$null,$target.version,$prior.version))
    Set-Field 'news' $message
    Render-Dialog 'offer'
    $button = Get-Field 'NewsAction'
    Assert-BundledCheck ($button.Content -ceq '立即更新' -and $button.IsEnabled -and
        (Get-Field 'NewsTitle').Text.Contains('橙月插件') -and (Get-Field 'NewsDetail').Text.Contains('随附') -and
        (Get-Field 'NewsReleaseButton').Visibility -eq 'Collapsed') 'The message center offers the bundled upgrade without a misleading release link'
    $snapshot.state = 'running'
    $windowType.GetMethod('SetNewsActions',$flags).Invoke($window,@())
    Assert-BundledCheck (!$button.IsEnabled -and (Get-Field 'NewsHint').Text.Contains('退出练习')) 'Active practice keeps the install action disabled'
    $snapshot.state = 'offline'
    Set-Field 'installedSoil' $target
    Set-Field 'news' $null
    Set-Field 'inspection' $complete
    Render-Dialog 'restart'
    $loaded = Get-Field 'NewsLoaded'
    $priorLabel = $prior.version -replace '^(\d+\.\d+\.\d+)\.0$', '$1'
    Assert-BundledCheck ($button.Content -ceq '知道了' -and (Get-Field 'NewsVersions').Text.Contains('橙月插件已安装') -and
        $loaded.Text.Contains("橙月 v$priorLabel，") -and $loaded.Text.Contains('重启') -and !(Get-Field 'NewsTitle').Text.Contains('新版本')) 'The installed and running versions remain distinct while the game needs a restart'
    $snapshot.pluginVersion = $target.version
    $renderLoaded = $windowType.GetMethod('RenderLoadedPlugin',$flags)
    $renderLoaded.Invoke($window,@($snapshot))
    Assert-BundledCheck ($loaded.Text.Contains('重启')) 'Different builds with the same label still need a restart'
    $snapshot.pluginBuildId = $target.pluginBuildId
    $renderLoaded.Invoke($window,@($snapshot))
    Assert-BundledCheck (!$loaded.Text.Contains('重启')) 'A matching loaded build clears the restart hint'
    $snapshot.practiceFramework = 'blue'
    $snapshot.pluginBuildId = $old.pluginBuildId
    $renderLoaded.Invoke($window,@($snapshot))
    Assert-BundledCheck ($loaded.Text.Contains('蓝月') -and !$loaded.Text.Contains('重启')) 'The other channel cannot trigger a false mismatch'
    $renderLoaded.Invoke($window,@($null))
    Assert-BundledCheck ($loaded.Visibility -eq 'Collapsed' -and !$loaded.Text) 'Disconnect removes the previous runtime label'
}
$passed = 0
$bundle = Join-Path $root 'Windows'
$oldBundle = Join-Path $root 'Previous'
foreach ($pair in @(@($BuildRoot,$bundle),@($PreviousBuildRoot,$oldBundle))) {
    $archive = (Resolve-Path -LiteralPath (Join-Path $pair[0] 'Moniqi-Practice-Windows.zip')).Path
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$pair[1])
}
$a = [Reflection.Assembly]::LoadFrom((Join-Path $bundle 'MoniqiConsole.exe'))
$installer = $a.GetType('Moniqi.Desktop.EnvironmentInstaller',$true)
$releaseType = $a.GetType('Moniqi.Desktop.ReleaseInfo',$true)
$channelType = $a.GetType('Moniqi.Desktop.PracticeChannel',$true)
$static = [Reflection.BindingFlags]'NonPublic,Static'
$instance = [Reflection.BindingFlags]'NonPublic,Instance'
$ctor = $installer.GetConstructors($instance) | Where-Object { $_.GetParameters().Length -eq 5 }
$release = $releaseType.GetMethod('Read',$static).Invoke($null,$null)
$oldText = [IO.File]::ReadAllText((Join-Path $PreviousBuildRoot "practice-updates/desktop/$($release.gameVersion).json"))
$parse = $releaseType.GetMethod('ParseOffer',$static)
$old = $parse.Invoke($null,@($oldText))
$currentText = [IO.File]::ReadAllText((Join-Path $BuildRoot "practice-updates/desktop/$($release.gameVersion).json"))
$published = $parse.Invoke($null,@($currentText))
Assert-BundledCheck ([version]$old.version -le [version]$release.version -and $old.revision -lt $release.revision -and
    $old.pluginBuildId -ne $release.pluginBuildId -and $old.soilPlugin.pluginBuildId -ne $release.soilPlugin.pluginBuildId -and
    $old.gameHash -eq $release.gameHash -and (Read-Hash $gameFile) -eq $release.gameHash) 'Both releases match the read-only game executable'
Assert-BundledCheck ((Read-Hash $a.Location) -eq $published.consoleHash -and
    (Read-Hash (Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip')) -eq $published.consoleZipHash) 'Checks run against the exact Windows ZIP and desktop'
$progress = [Progress[string]]::new()
$transport = [PracticeMetadataFixture]::new()
$transport.Orange = $release.soilRelease
$transport.Files = [IO.File]::ReadAllBytes((Join-Path $SoilFramework 'hashes.json'))
$pin = $installer.GetField('SoilFullHash',$static).GetRawConstantValue()
$orangeVersion = $installer.GetField('SoilLauncherVersion',$static).GetRawConstantValue()
$transport.OrangeLauncher = '{"Assets":[{"Type":"Full","Version":"'+$orangeVersion+'","SHA256":"'+$pin+'"}]}'
$transport.Blue = [IO.File]::ReadAllText((Join-Path $BlueFramework 'version.json'))
$bluePin = $installer.GetField('LauncherFullHash',$static).GetRawConstantValue()
$blueVersion = $installer.GetField('BlueLauncherVersion',$static).GetRawConstantValue()
$transport.BlueLauncher = '{"tag_name":"'+$blueVersion+'","draft":false,"prerelease":false,"assets":[{"name":"XIVLauncherCN-'+$blueVersion+'-full.nupkg","digest":"sha256:'+$bluePin+'"}]}'
foreach ($channel in 'Soil','Blue') {
    $kind = [Enum]::Parse($channelType,$channel)
    $profile = Join-Path $root "profile-$channel"
    $cache = Join-Path $root "cache-$channel"
    $soil = $channel -eq 'Soil'
    $source = if ($soil) { $SoilFramework } else { $BlueFramework }
    $hooks = if ($soil) { "addon/Hooks/$($release.soilRelease)" } else { "moniqi-framework/$($release.frameworkVersion)" }
    $framework = Join-Path $profile $hooks
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($framework))
    Copy-Item -LiteralPath $source -Destination $framework -Recurse
    $application = if ($soil) { $SoilLauncher } else { $BlueLauncher }
    $launcher = (Resolve-Path -LiteralPath (Join-Path $application 'current/XIVLauncherCN.exe')).Path
    $target = $releaseType.GetMethod('ForChannel',$instance).Invoke($release,@($kind))
    $prior = $releaseType.GetMethod('ForChannel',$instance).Invoke($old,@($kind))
    $archiveName = Read-Internal $target 'ArchiveName'
    $zip = Join-Path $bundle $archiveName
    $original = New-UpdateFixture $profile $oldBundle $old
    $probe = New-UpdateFixture $profile $bundle $release
    Assert-BundledCheck ((Invoke-UpdateMember $probe 'FindLauncher' @()) -eq $launcher -and
        (Invoke-UpdateMember $probe 'SelectedRuntimeReady' @($target)) -and (Read-Hash $zip) -eq $target.pluginHash -and
        (Read-Hash (Join-Path $oldBundle $archiveName)) -eq $prior.pluginHash) "$channel has a verified launcher, runtime and both plugin archives"
    $null = Invoke-UpdateMember $original 'InstallPlugin' @('',$progress)
    Invoke-UpdateMember $null 'SaveInstalledRelease' @($profile,$prior)
    $receipt = Join-Path $profile 'moniqi-release.json'
    $oldReceipt = [IO.File]::ReadAllText($receipt)
    $previous = Join-Path $profile "installedPlugins/tataruhelper/$($old.version)"
    $updated = Join-Path $profile "installedPlugins/tataruhelper/$($release.version)"
    $priorId = ([IO.File]::ReadAllText((Join-Path $previous 'tataruhelper.json')) | ConvertFrom-Json).WorkingPluginId
    $transport.Offer = 'timeout'
    $transport.HostTimeout = $false
    $transport.HostCalls = 0
    $alert = Read-Offer $probe $false
    Assert-BundledCheck ((Read-Internal $alert 'BundledPlugin') -and $transport.HostCalls -eq 0 -and
        (Read-Internal $alert 'Notice').Contains('帮手更新源')) "$channel background checks retain the bundle offer without probing the launcher"
    $scan = Read-Offer $probe
    Assert-BundledCheck ((Read-Internal $scan 'BundledPlugin') -and !(Read-Internal $scan 'Console') -and
        (Read-Internal $scan 'Offer').pluginHash -eq $target.pluginHash -and $transport.HostCalls -gt 0 -and
        !(Read-Internal $scan 'Notice').Contains('官方版本')) "$channel a helper feed timeout alone retains the correct plugin"
    $transport.Offer = $oldText
    $transport.HostTimeout = $true
    $scan = Read-Offer $probe
    Assert-BundledCheck ((Read-Internal $scan 'BundledPlugin') -and (Read-Internal $scan 'Notice').Contains('官方版本') -and
        !(Read-Internal $scan 'Notice').Contains('帮手更新源')) "$channel a publisher timeout alone retains the newer local plugin"
    $transport.Offer = 'unreachable'
    $scan = Read-Offer $probe
    $expected = Read-Internal $scan 'Offer'
    Assert-BundledCheck ((Read-Internal $scan 'BundledPlugin') -and (Read-Internal $scan 'Notice').Contains('官方版本') -and
        (Read-Internal $scan 'Notice').Contains('帮手更新源') -and $expected.pluginBuildId -eq $target.pluginBuildId) "$channel both services offline still select the exact packaged build"
    Assert-BundledCheck ((Test-PreviousPlugin) -and ![IO.Directory]::Exists($cache) -and
        [IO.File]::ReadAllText($receipt) -ceq $oldReceipt) "$channel inspection performs no installation or migration"
    Assert-InspectionBlocked $probe 'custom feeds' 'https://example.invalid/updates'
    Assert-InspectionBlocked $probe 'an explicit plugin URL' '' 'https://example.invalid/plugin.zip'
    $swap = if ($soil) { 'tataruhelper.zip' } else { 'tataruhelper-soil.zip' }
    $backup = Join-Path $root $archiveName
    Copy-Item -LiteralPath $zip -Destination $backup
    try {
        Copy-Item -LiteralPath (Join-Path $bundle $swap) -Destination $zip -Force
        Assert-InspectionBlocked $probe 'an archive for the other channel'
        [IO.File]::WriteAllText($zip,'damaged')
        Assert-InspectionBlocked $probe 'a damaged archive'
    } finally { Copy-Item -LiteralPath $backup -Destination $zip -Force }
    try {
        $conflict = $oldReceipt | ConvertFrom-Json
        $conflict.revision = $release.revision
        [IO.File]::WriteAllText($receipt,($conflict | ConvertTo-Json -Depth 10))
        Assert-InspectionBlocked $probe 'conflicting package identities at the same revision'
        $conflict.revision++
        [IO.File]::WriteAllText($receipt,($conflict | ConvertTo-Json -Depth 10))
        Assert-InspectionBlocked $probe 'a newer installed revision'
    } finally { [IO.File]::WriteAllText($receipt,$oldReceipt) }
    $transport.Offer = '{invalid'
    $blocked = $false
    try { $null = Read-Offer $probe $false }
    catch { $blocked = $_.Exception.GetBaseException() -is [ArgumentException] -or $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert-BundledCheck $blocked "$channel invalid received metadata cannot trigger an offline installation"
    $transport.Offer = 'wait'
    $cancel = [Threading.CancellationTokenSource]::new()
    $cancelled = $false
    try {
        $task = $installer.GetMethod('InspectUpdates',$instance).Invoke($probe,@([string]$gameFile,'',$false,$cancel.Token,''))
        $cancel.Cancel()
        $null = $task.GetAwaiter().GetResult()
    } catch { $cancelled = $_.Exception.GetBaseException() -is [OperationCanceledException] }
    finally { $cancel.Dispose() }
    Assert-BundledCheck $cancelled "$channel a cancelled check stays cancelled"
    if ($soil) {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $timed = Read-Offer $probe $false
        Assert-BundledCheck ((Read-Internal $timed 'BundledPlugin') -and $timer.Elapsed.TotalSeconds -lt 15) 'A stalled feed uses one bounded wait across all mirrors'
        $transport.Offer = 'timeout'
        $transport.HostTimeout = $false
        $good = $transport.OrangeLauncher
        try {
            $transport.OrangeLauncher = $good.Replace($pin,('4'*64))
            $republished = Read-Offer $probe
            Assert-BundledCheck ((Read-Internal $republished 'BundledPlugin') -and
                (Read-Internal $republished 'Offer').pluginBuildId -eq $target.pluginBuildId -and
                (Test-PreviousPlugin) -and [IO.File]::ReadAllText($receipt) -ceq $oldReceipt) 'A valid same-version launcher republication preserves the pending plugin and installed receipt'
            $transport.OrangeLauncher = $good.Replace($pin,('Z'*64))
            $rejected = Read-Offer $probe
            Assert-BundledCheck (!(Read-Internal $rejected 'Offer') -and (Read-Internal $rejected 'Status').Contains('官方清单无效') -and
                (Test-PreviousPlugin) -and [IO.File]::ReadAllText($receipt) -ceq $oldReceipt) 'Invalid publisher digests are never treated as network failures'
        } finally { $transport.OrangeLauncher = $good }
        $transport.HostTimeout = $true
        $hostDll = Join-Path $framework 'Dalamud.dll'
        try {
            [IO.File]::WriteAllText($hostDll,'damaged')
            $badHost = Read-Offer $probe
            Assert-BundledCheck (!(Read-Internal $badHost 'Offer') -and (Read-Internal $badHost 'Status').Contains('没有通过校验的橙月卫月')) 'An offline check identifies a missing verified host instead of promising an install'
            $blocked = $false
            try { $null = Invoke-UpdateMember $probe 'CheckAndUpdate' @($gameFile,'','',$false,$progress,$expected) }
            catch { $blocked = $_.Exception.GetBaseException() -is [OperationCanceledException] }
            Assert-BundledCheck ($blocked -and (Test-PreviousPlugin) -and [IO.File]::ReadAllText($receipt) -ceq $oldReceipt) 'An unverified Orange host blocks offline installation and preserves the old plugin'
        } finally { Copy-Item -LiteralPath (Join-Path $source 'Dalamud.dll') -Destination $hostDll -Force }
    }
    $transport.Offer = 'timeout'
    $transport.HostTimeout = $true
    $installed = Invoke-UpdateMember $probe 'CheckAndUpdate' @($gameFile,'','',$false,$progress,$expected)
    $actual = Invoke-UpdateMember $null 'ReadChannelRelease' @($profile,$kind)
    $updatedDll = Join-Path $updated 'tataruhelper.dll'
    $manifest = [IO.File]::ReadAllText((Join-Path $updated 'tataruhelper.json')) | ConvertFrom-Json
    Assert-BundledCheck ($installed -and $actual.pluginBuildId -eq $target.pluginBuildId -and $manifest.WorkingPluginId -eq $priorId -and
        (Read-Hash $updatedDll) -eq $target.files.'tataruhelper.dll' -and !$installer.GetProperty('ConsoleUpdatedPendingRestart',$instance).GetValue($probe)) "$channel confirmed update installs the right DLL and preserves identity without replacing the desktop"
    $stamp = [IO.File]::GetLastWriteTimeUtc($updatedDll)
    $again = Invoke-UpdateMember $probe 'CheckAndUpdate' @($gameFile,'','',$false,$progress,$null)
    $done = Read-Offer $probe
    Assert-BundledCheck ($again -and (Read-Internal $probe 'AlreadyCurrent') -and !(Read-Internal $done 'Offer') -and
        (Read-Internal $done 'Status').Contains('随包版本一致') -and !(Read-Internal $done 'Status').Contains('最新') -and
        [IO.File]::GetLastWriteTimeUtc($updatedDll) -eq $stamp) "$channel repeat offline check reports a local match without reinstalling"
    if ($soil) { Test-MessageCenter $scan $done $prior $target }
    $login = Invoke-UpdateMember $probe 'PreparePracticeLogin' @($gameFile,'','',$progress)
    Assert-BundledCheck ($login.FileName -eq $launcher -and [IO.File]::GetLastWriteTimeUtc($updatedDll) -eq $stamp) "$channel verified login preparation works offline without launching a process"
    $transport.HostTimeout = $false
    $transport.Offer = $currentText
    $online = Read-Offer $probe
    Assert-BundledCheck ((Read-Internal $online 'Notice') -eq '' -and (Read-Internal $online 'Status') -ceq '当前已经更新到了最新版本') "$channel recovered metadata clears previous warnings"
}
Write-Output "Passed $passed bundled update checks."
