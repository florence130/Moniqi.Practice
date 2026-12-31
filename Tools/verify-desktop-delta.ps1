param(
    [Parameter(Mandatory)][string]$BuildRoot,
    [Parameter(Mandatory)][string]$PreviousBuildRoot,
    [Parameter(Mandatory)][string]$WorkRoot,
    [switch]$PreviousReader
)
# Run with Windows PowerShell. The desktop and transport operate on isolated fixtures only.
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $WorkRoot) { throw 'Use a new fixture directory.' }
$work = [IO.Directory]::CreateDirectory($WorkRoot).FullName
$previous = (Resolve-Path -LiteralPath (Join-Path $PreviousBuildRoot 'PracticeConsole')).Path
$current = (Resolve-Path -LiteralPath (Join-Path $BuildRoot 'PracticeConsole')).Path
$reader = if ($PreviousReader) { $previous } else { $current }
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $reader 'MoniqiConsole.exe'))
$static = [Reflection.BindingFlags]'Static,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$type = $assembly.GetType('Moniqi.Desktop.EnvironmentInstaller', $true)
$release = $assembly.GetType('Moniqi.Desktop.ReleaseInfo', $true)
$channels = $assembly.GetType('Moniqi.Desktop.PracticeChannel', $true)
$parse = $release.GetMethod('ParseOffer', $static)
$constructor = $type.GetConstructors($instance) | Where-Object { $_.GetParameters().Length -eq 5 }
$apply = $type.GetMethod('ApplyConsoleUpdateToDirectory', $instance)
$feed = (Resolve-Path -LiteralPath (Join-Path $BuildRoot 'practice-updates')).Path
$text = [IO.File]::ReadAllText((Get-ChildItem -Path "$feed/desktop/*.json" -File | Select-Object -First 1).FullName)
$offer = $parse.Invoke($null, @($text))
$index = ($text | ConvertFrom-Json).consoleFiles.PSObject.Properties
$zip = (Resolve-Path -LiteralPath (Join-Path $BuildRoot 'Moniqi-Practice-Windows.zip')).Path
$priorZip = (Resolve-Path -LiteralPath (Join-Path $PreviousBuildRoot 'Moniqi-Practice-Windows.zip')).Path
$progress = [Progress[string]]::new()
$script:checks = 0
function Assert-Delta([bool]$condition, [string]$label) {
    if (!$condition) { throw $label }
    $script:checks++
}
function Get-DesktopDigest([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function New-UpdateFixture([string]$name, [string]$kind = 'Blue') {
    $target = [IO.Directory]::CreateDirectory((Join-Path $work "$name/桌面 控制台")).FullName
    $cache = [IO.Directory]::CreateDirectory((Join-Path $work "$name/cache")).FullName
    $settings = [IO.Directory]::CreateDirectory((Join-Path $target 'MoniqiData/player')).FullName
    [IO.File]::WriteAllText("$settings/settings.json", 'keep')
    [IO.File]::WriteAllText("$target/player.old.bak", 'keep')
    foreach ($entry in $index) { [IO.File]::Copy("$previous/$($entry.Name)", "$target/$($entry.Name)") }
    $channel = [Enum]::Parse($channels, $kind)
    $selected = $release.GetMethod('ForChannel', $instance).Invoke($offer, @($channel))
    $installer = $constructor.Invoke(@([string]"$work/$name/profile", $cache, $target, $selected, $channel))
    $fixture = [pscustomobject]@{ Target=$target; Cache=$cache; Installer=$installer; Offer=$selected; Transport=$null }
    if (!$PreviousReader) {
        $fixture.Transport = [PracticeMetadataFixture]::new()
        $type.GetProperty('PackageHandler', $instance).SetValue($installer, $fixture.Transport.PackageFactory, $null)
    }
    return $fixture
}
function Invoke-DesktopUpdate($item, $local = $null) {
    $task = $apply.Invoke($item.Installer, @($item.Target, $item.Offer, $local, $progress))
    $task.GetAwaiter().GetResult() | Out-Null
}
function Confirm-Desktop($item, [string]$expected) {
    foreach ($entry in $index) {
        $dest = Join-Path $item.Target $entry.Name
        Assert-Delta ((Get-DesktopDigest $dest) -ceq (Get-DesktopDigest "$expected/$($entry.Name)")) "Unexpected $dest"
    }
    Assert-Delta ([IO.File]::ReadAllText("$($item.Target)/MoniqiData/player/settings.json") -ceq 'keep' -and
        [IO.File]::ReadAllText("$($item.Target)/player.old.bak") -ceq 'keep') 'Personal files changed'
    Assert-Delta (@(Get-ChildItem -LiteralPath $item.Target -Force -Filter '.moniqi-update*').Count -eq 0) 'A transaction directory or lock survived'
}
Assert-Delta ($index.Count -eq 14 -or @($index | ForEach-Object { $_.Name }).Count -eq 14) 'Expected a complete Windows manifest'
if ($PreviousReader) {
    foreach ($kind in 'Blue','Soil') {
        $item = New-UpdateFixture "first-hop-$kind" $kind
        Assert-Delta ($type.GetMethod('ConsoleUpdateAvailable', $static).Invoke($null, @([string]"$previous/MoniqiConsole.exe", $item.Offer))) "$kind older reader rejected the new desktop"
        Invoke-DesktopUpdate $item $feed
        Confirm-Desktop $item $current
    }
    "$script:checks checks passed using $($assembly.GetName().Version) to update in place to $($offer.version)"
    return
}
Add-Type -ReferencedAssemblies 'System.Net.Http.dll','System.dll','System.Core.dll' -Path (Join-Path $PSScriptRoot 'LoaderChecks/PracticeMetadataFixture.cs')
$changed = @($index | Where-Object { $_.Value -cne (Get-DesktopDigest "$previous/$($_.Name)") })
Assert-Delta ($changed.Count -gt 0 -and $changed.Count -lt 14) 'Use two distinct builds with shared files'
$bytes = 0L
foreach ($entry in $index) {
    $asset = if ($entry.Name -in 'tataruhelper.zip','tataruhelper-soil.zip') { $entry.Name } else { 'Moniqi-Desktop-File.bin' }
    $path = "packages/$($entry.Value.ToLowerInvariant())/$asset"
    Assert-Delta ((Get-DesktopDigest "$feed/$path") -ceq $entry.Value) "Incorrect feed asset $path"
}
foreach ($kind in 'Blue','Soil') {
    $item = New-UpdateFixture "index-$kind" $kind
    $bytes = 0L
    foreach ($entry in $changed) {
        $asset = if ($entry.Name -in 'tataruhelper.zip','tataruhelper-soil.zip') { $entry.Name } else { 'Moniqi-Desktop-File.bin' }
        $path = "packages/$($entry.Value.ToLowerInvariant())/$asset"
        $payload = [IO.File]::ReadAllBytes("$feed/$path")
        $item.Transport.Assets["/gh/florence130/Moniqi.Practice@updates/$path"] = $payload
        $bytes += $payload.LongLength
    }
    $oldBundle = "$($item.Cache)/$(Get-DesktopDigest $priorZip).package"
    $oldBinary = "$($item.Cache)/$(Get-DesktopDigest "$previous/MoniqiConsole.exe").package"
    [IO.File]::Copy($priorZip, $oldBundle)
    [IO.File]::Copy("$previous/MoniqiConsole.exe", $oldBinary)
    [IO.File]::WriteAllText("$($item.Cache)/user.package", 'keep')
    Invoke-DesktopUpdate $item
    Confirm-Desktop $item $current
    Assert-Delta ($item.Transport.PackageCalls -eq $changed.Count -and $item.Transport.BytesServed -eq $bytes) 'Redundant requests or transferred bytes'
    Assert-Delta (@($item.Transport.Requests | Where-Object { $_.Host -ne 'cdn.jsdmirror.com' }).Count -eq 0) 'Public content was not tried on the mainland route first'
    Assert-Delta (!(Test-Path $oldBundle) -and !(Test-Path $oldBinary) -and (Test-Path "$($item.Cache)/user.package")) 'Cache retirement did not respect ownership'
    Invoke-DesktopUpdate $item
    Assert-Delta ($item.Transport.PackageCalls -eq $changed.Count) 'An identical installation downloaded additional bytes'
    Assert-Delta ($type.GetMethod('HasConsoleDownload',$instance).Invoke($item.Installer, @($offer, $item.Offer))) 'Indexed installation cannot resume after restart'
    "$kind updated $($changed.Count)/14 files, $bytes bytes vs $((Get-Item $zip).Length) bundled, 0 bytes on repeat"
}
$item = New-UpdateFixture 'fallback'
$item.Transport.Assets[([Uri]$offer.consoleZipUrl).AbsolutePath] = [IO.File]::ReadAllBytes($zip)
Invoke-DesktopUpdate $item
Confirm-Desktop $item $current
Assert-Delta ($item.Transport.BytesServed -eq (Get-Item $zip).Length -and $item.Transport.PackageCalls -gt 1) 'Unavailable files did not fall back to a verified full bundle'
$item = New-UpdateFixture 'corrupt' 'Soil'
$item.Transport.PackageFailure = 'corrupt'
$blocked = $false
try { Invoke-DesktopUpdate $item } catch { $blocked = $_.Exception.GetBaseException().GetType().Name -eq 'RouteFailure' }
Assert-Delta ($blocked -and $item.Transport.PackageCalls -gt 0 -and @($item.Transport.Requests | Where-Object { $_.AbsolutePath.EndsWith('Moniqi-Practice-Windows.zip') }).Count -eq 0) 'Integrity failure used a full bundle or wrote the target'
Confirm-Desktop $item $previous
foreach ($name in 'MoniqiConsole.exe','tataruhelper.zip','tataruhelper-soil.zip','System.Memory.dll') {
    $bad = $text | ConvertFrom-Json
    if ($name -eq 'System.Memory.dll') { $bad.consoleFiles.PSObject.Properties.Remove($name) }
    else { $bad.consoleFiles.$name = 'a' * 64 }
    $blocked = $false
    try { $null = $parse.Invoke($null, @([string]($bad | ConvertTo-Json -Depth 10))) }
    catch { $blocked = $_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert-Delta $blocked "Malformed index accepted for $name"
}
"$script:checks checks passed for both channels, fallback, reuse, retention and integrity"
