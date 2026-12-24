param(
    [Parameter(Mandatory)][string]$ActDirectory,
    [Parameter(Mandatory)][string]$ConsolePath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$CafeActDirectory,
    [string]$RuleCache
)
# Run in Windows PowerShell -STA. No game connection, ordinary ACT process or user settings writes.
$ErrorActionPreference = 'Stop'
$out = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $out) { throw 'Use a new test directory.' }
$root = Join-Path $out 'ACT.DieMoe'
$null = New-Item -ItemType Directory -Path "$root\Config","$root\DLibs","$root\Plugins","$out\Desktop"
Copy-Item -LiteralPath "$ActDirectory\DLibs\Advanced Combat Tracker.dll" -Destination "$root\DLibs"
[IO.File]::WriteAllText("$root\Advanced Combat Tracker.exe", 'inert test marker')
[IO.File]::WriteAllText("$root\ACT.DieMoe.version", 'isolated test')
$config = "$root\Config\Advanced Combat Tracker.config.xml"
$dll = "$root\Plugins\Moniqi.Practice\Moniqi.Practice.ACT.dll"
$original = '<Config><ActPlugins><Plugin Enabled="True" Path="Plugins\FFXIV_ACT_Plugin.dll" /><Plugin Enabled="False" Path="Other.dll" /></ActPlugins></Config>'
[IO.File]::WriteAllText($config, $original)
if ($CafeActDirectory) {
    $cafeRoot = Join-Path $out 'Cafe & ACT'
    $cafeConfig = "$cafeRoot\AppData\Advanced Combat Tracker\Config\CafeACT.config.xml"
    $cafeParser = "$cafeRoot\Plugins\FFXIV_ACT_Plugin\FFXIV_ACT_Plugin.dll"
    $cafeDll = "$cafeRoot\Plugins\Moniqi.Practice\Moniqi.Practice.ACT.dll"
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($cafeConfig))
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($cafeParser))
    [IO.File]::WriteAllText($cafeParser, 'inert parser marker')
    [IO.File]::WriteAllText("$cafeRoot\CafeACT.exe", 'inert test marker')
    Copy-Item -LiteralPath "$CafeActDirectory\Advanced Combat Tracker.dll" -Destination $cafeRoot
    $cafeOriginal = $original.Replace('Plugins\FFXIV_ACT_Plugin.dll',[Security.SecurityElement]::Escape($cafeParser))
    [IO.File]::WriteAllText($cafeConfig,$cafeOriginal)
}
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
Add-Type -TypeDefinition @'
using System;
public static class ReaderProfile {
    public static string[] Roots;
    public static bool Busy;
    public static string[] CafeRoots = new string[0];
    public static Func<string, string[]> LocateCafe = remembered => CafeRoots;
    public static Func<string, bool> RejectNetwork = address => false;
    public static Func<string, string[]> Locate = remembered => Roots;
    public static Func<bool> Running = () => Busy;
}
'@
[ReaderProfile]::Roots = @($root)
[ReaderProfile]::Busy = $true
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
[Windows.Application]::ResourceAssembly = $assembly
$app = [Windows.Application]::new()
$instance = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$static = [Reflection.BindingFlags]'Static,Public,NonPublic'
$type = $assembly.GetType('Moniqi.Desktop.ConsoleWindow',$true)
$window = $type.GetConstructors($instance)[0].Invoke(@($false,$false))
function Read-WindowField($name) { return ,$type.GetField($name,$instance).GetValue($window) }
function Set-WindowField($name,$value) { $type.GetField($name,$instance).SetValue($window,$value) }
function Assert-Reader($value,$message) {
    if (!$value) { throw "FAIL $message" }
    Write-Output "PASS $message"
}
function Wait-WindowReady {
    $until = [DateTime]::UtcNow.AddSeconds(8)
    do {
        $window.Dispatcher.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
        [Threading.Thread]::Sleep(15)
        if ([DateTime]::UtcNow -gt $until) { throw 'UI did not finish' }
    } while ((Read-WindowField checkingReader) -or !(Read-WindowField CheckActButton).IsEnabled)
    $window.UpdateLayout()
}
function Invoke-ReaderButton($name) {
    $button = Read-WindowField $name
    if (!$button.IsEnabled -or $button.Visibility -ne 'Visible') { throw "Unavailable button $name" }
    $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
    Wait-WindowReady
}
function Invoke-ReaderPoll {
    Set-WindowField nextReaderCheck ([datetime]::MinValue)
    $type.GetMethod('ObserveAct',$instance).Invoke($window,(,[object]$null))
    Wait-WindowReady
}
function Save-ReaderView($name) {
    $card = Read-WindowField ActCard
    $card.BringIntoView()
    Wait-WindowReady
    $image = [Windows.Media.Imaging.RenderTargetBitmap]::new([Math]::Ceiling($card.ActualWidth),[Math]::Ceiling($card.ActualHeight),96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $visual = [Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    $context.DrawRectangle([Windows.Media.VisualBrush]::new($card),$null,[Windows.Rect]::new(0,0,$card.ActualWidth,$card.ActualHeight))
    $context.Close()
    $image.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
    $stream = [IO.File]::Create("$out\$name.png")
    try { $png.Save($stream) } finally { $stream.Dispose() }
}
try {
    Set-WindowField initialized $false
    Set-WindowField settingsPath "$out\settings.json"
    Set-WindowField runHistoryLoaded $true
    Set-WindowField findActRoots ([ReaderProfile]::Locate)
    Set-WindowField readerInUse ([ReaderProfile]::Running)
    Set-WindowField findCafeRoots ([ReaderProfile]::LocateCafe)
    Set-WindowField cafeInUse ([ReaderProfile]::Running)
    if ($CafeActDirectory) { [ReaderProfile]::CafeRoots = @($cafeRoot) }
    foreach ($field in 'overlays','speech') {
        $owner = Read-WindowField $field
        $owner.GetType().GetProperty('AcceptEndpoint',$instance).SetValue($owner,[ReaderProfile]::RejectNetwork)
    }
    $store = [Windows.UIElement].GetProperty('EventHandlersStore',$instance).GetValue($window)
    $handlers = $store.GetType().GetMethod('GetRoutedEventHandlers',$instance).Invoke($store,@([Windows.FrameworkElement]::LoadedEvent))
    if ($handlers.Count -lt 3) { throw 'Expected startup handlers' }
    foreach ($h in $handlers) { $window.RemoveHandler([Windows.FrameworkElement]::LoadedEvent,$h.Handler) }
    $settings = [Activator]::CreateInstance($assembly.GetType('Moniqi.Desktop.Preferences',$true))
    Set-WindowField settings $settings
    foreach ($field in 'Alias','GamePath','PluginUrl','UpdateSource') { (Read-WindowField $field).Text = '' }
    $settings.cactbotAddress = 'invalid'
    $settings.actStyle = 'MopiMopi2'
    (Read-WindowField CalloutsEnabled).IsChecked = $false
    $settings.detectedActAddress = 'invalid'
    (Read-WindowField CalloutChoice).SelectedIndex = 0
    foreach ($field in 'ActMeter','ChairRules') { (Read-WindowField $field).IsChecked = $true }
    $overlays = Read-WindowField overlays
    (Read-WindowField ActTimeline).IsChecked = $false
    (Read-WindowField DesktopPanels).IsChecked = $false
    $overlays.GetType().GetProperty('DesktopOnly',$instance).SetValue($overlays,$false)
    if ($RuleCache) {
        $files = $assembly.GetType('Moniqi.Desktop.ChairFiles',$true)
        $profiles = $files.GetMethod('Restore',$static).Invoke($null,@($null,$RuleCache,$out))
        foreach ($pair in $profiles.GetEnumerator()) { (Read-WindowField chairProfiles)[$pair.Key] = $pair.Value }
        Assert-Reader ($profiles.Count -gt 0) 'loaded isolated rule fixture'
    }
    $type.GetMethod('SelectPage',$instance).Invoke($window,@(2))
    $type.GetMethod('ConfigureCallouts',$instance).Invoke($window,@())
    $type.GetMethod('ApplyChair',$instance).Invoke($window,@())
    $window.ShowActivated = $false
    $window.ShowInTaskbar = $false
    $window.WindowStartupLocation = 'Manual'
    $window.Left = [Windows.SystemParameters]::VirtualScreenLeft-2000
    $window.Top = [Windows.SystemParameters]::VirtualScreenTop
    $window.Width = 840
    $view = $assembly.GetType('Moniqi.Desktop.PracticePanel',$true).GetConstructors($instance)[0].Invoke(@($settings))
    $view.Left = $window.Left
    $view.Top = $window.Top
    Set-WindowField practicePanel $view
    (Read-WindowField CheckActButton).IsEnabled = $true
    $window.Show()
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new($window.Dispatcher))
    Wait-WindowReady
    Assert-Reader ($window.IsLoaded -and !(Read-WindowField timer).IsEnabled -and !(Read-WindowField chairReady)) 'no application startup or real discovery'
    Set-WindowField initialized $true
    Save-ReaderView 'act-setup'
    Assert-Reader ((Read-WindowField CheckActButton).Content -eq '接入呆萌并测试') 'one opt-in button for the default route'
    $selector = Read-WindowField CalloutChoice
    Assert-Reader ($selector.Items.Count -eq 2 -and $selector.Items[0].Content -ceq '呆萌 ACT' -and $selector.Items[1].Content -ceq '咖啡 ACT') 'only DieMoe and Cafe ACT are selectable'
    $selector.SelectedIndex = 1
    Assert-Reader ((Read-WindowField CheckActButton).Content -eq '接入咖啡并测试' -and !$settings.cafeAct.actReaderState -and !$settings.actReaderState) 'switching to Cafe never enrolls either installation'
    $settings.cafeAct.actStyle = 'Ember'
    $selector.SelectedIndex = 0
    Assert-Reader ((Read-WindowField ActStyle).Text -ceq 'MopiMopi2') 'switching back restores the existing DieMoe skin'
    $selector.SelectedIndex = 1
    Assert-Reader ((Read-WindowField ActStyle).Text -ceq 'Ember') 'Cafe remembers its own skin'
    $settings.cafeAct.actStyle = 'MopiMopi2'
    $selector.SelectedIndex = 0
    (Read-WindowField CalloutsEnabled).IsChecked = $true
    Invoke-ReaderButton CalloutsEnabled
    Save-ReaderView 'act-diemoe'
    $selector.SelectedIndex = 1
    Invoke-ReaderPoll
    Save-ReaderView 'act-cafe'
    Assert-Reader (!(Read-WindowField DesktopPanels).IsChecked -and !(Read-WindowField practicePanel).IsVisible -and
        (Read-WindowField CopyMeterLink).Visibility -eq 'Collapsed') 'ACT presets require neither a desktop meter nor a copied URL'
    if ($CafeActDirectory) {
        (Read-WindowField CalloutsEnabled).IsChecked = $false
        Invoke-ReaderButton CalloutsEnabled
        Invoke-ReaderButton CheckActButton
        Assert-Reader (!(Read-WindowField CalloutsEnabled).IsChecked -and !(Read-WindowField TestSpeechButton).IsEnabled -and
            $settings.actCalloutMode -eq 'off' -and !(Read-WindowField practicePanel).IsVisible) 'DPS-only enrollment respects disabled TTS and does not open a local meter'
        Assert-Reader ($settings.cafeAct.actReaderState -eq 'enable' -and $settings.cafeAct.actReaderRoot -eq $cafeRoot -and
            !(Test-Path -LiteralPath $cafeDll) -and !(Read-WindowField practicePanel).IsVisible) 'Cafe waits without substituting a DPS panel'
        [ReaderProfile]::Busy = $false
        Invoke-ReaderPoll
        Assert-Reader ($settings.cafeAct.actReaderState -eq 'ready' -and (Test-Path -LiteralPath $cafeDll) -and
            [IO.File]::ReadAllText($cafeConfig).Contains([Security.SecurityElement]::Escape($cafeDll)) -and
            [IO.File]::ReadAllText($config) -ceq $original -and !(Test-Path -LiteralPath $dll)) 'Cafe registers its own absolute path and leaves DieMoe untouched'
        $selector.SelectedIndex = 0
        Invoke-ReaderPoll
        Assert-Reader (!$settings.actReaderState -and $settings.cafeAct.actReaderState -eq 'ready' -and
            (Read-WindowField CheckActButton).Content -eq '接入呆萌并测试') 'switching providers leaves the enrolled Cafe reader in place'
        $selector.SelectedIndex = 1
        Wait-WindowReady
        Invoke-ReaderButton RemoveActReader
        Assert-Reader (!$settings.cafeAct.actReaderState -and !(Test-Path -LiteralPath $cafeDll) -and
            [IO.File]::ReadAllText($cafeConfig) -ceq $cafeOriginal) 'Cafe removal restores the original config'
        [ReaderProfile]::Busy = $true
    }
    $selector.SelectedIndex = 0
    (Read-WindowField ActTimeline).IsChecked = $true
    (Read-WindowField CalloutsEnabled).IsChecked = $true
    Invoke-ReaderButton CalloutsEnabled
    Invoke-ReaderPoll
    Assert-Reader (!$settings.actReaderState -and !(Test-Path -LiteralPath $dll)) 'legacy voice selection never registers a plugin'
    (Read-WindowField CalloutChoice).SelectedIndex = 0
    Invoke-ReaderButton CheckActButton
    Assert-Reader ($settings.actReaderState -eq 'enable' -and $settings.actReaderRoot -eq $root -and
        [IO.File]::ReadAllText($config) -ceq $original -and !(Test-Path -LiteralPath $dll)) 'first click waits for ACT to exit without changing files'
    Assert-Reader (!(Read-WindowField SpeechReceipt).Text.Contains('/ws')) 'automatic voice fallback does not ask for a port'
    Assert-Reader ((Read-WindowField CalloutChoice).SelectedIndex -eq 0 -and (Read-WindowField CalloutsEnabled).IsChecked -and (Read-WindowField practicePanel).IsVisible -and
        !$assembly.GetType('Moniqi.Desktop.ChairOverlay') -and !$window.FindName('ChairWaymarks')) 'the connection test preserves enabled voice and previews the timeline without a map or practice marker write'
    $panel = Read-WindowField practicePanel
    Assert-Reader ($panel.GetType().GetField('used',$instance).GetValue($panel) -le 3) 'no DPS rows painted beside the timeline'
    Save-ReaderView 'act-wait'
    Invoke-ReaderButton RemoveActReader
    Assert-Reader (!$settings.actReaderState -and !$settings.actReaderRoot -and !(Test-Path -LiteralPath $dll)) 'cancel clears the pending directory'
    [ReaderProfile]::Roots = @($root,"$out\second")
    Invoke-ReaderButton CheckActButton
    Assert-Reader (!$settings.actReaderRoot -and !(Test-Path -LiteralPath $dll)) 'ambiguous installations are left untouched'
    [ReaderProfile]::Roots = @($root)
    Invoke-ReaderPoll
    [ReaderProfile]::Busy = $false
    Invoke-ReaderPoll
    $saved = [IO.File]::ReadAllText("$out\settings.json") | ConvertFrom-Json
    Assert-Reader ($saved.actReaderState -eq 'ready' -and $saved.actReaderHash.Length -eq 64 -and
        (Test-Path -LiteralPath $dll) -and [IO.File]::ReadAllText($config).Contains('Moniqi.Practice.ACT.dll')) 'normal exit completes registration without a second click'
    Save-ReaderView 'act-ready'
    $registered = [IO.File]::ReadAllText($config)
    $disabled = $registered.Replace('Enabled="True" Path="Plugins\Moniqi','Enabled="False" Path="Plugins\Moniqi')
    [IO.File]::WriteAllText($config,$disabled)
    Invoke-ReaderPoll
    Assert-Reader ([IO.File]::ReadAllText($config) -ceq $disabled -and (Read-WindowField ActNativeStatus).Text.Contains('禁用')) 'manual disable is reported and preserved'
    [IO.File]::WriteAllText($config,$registered)
    [ReaderProfile]::Busy = $true
    Invoke-ReaderButton RemoveActReader
    Assert-Reader ($settings.actReaderState -eq 'remove' -and (Test-Path -LiteralPath $dll)) 'deferred removal while running'
    Invoke-ReaderButton RemoveActReader
    Assert-Reader ($settings.actReaderState -eq 'ready') 'removal can be canceled'
    Invoke-ReaderButton RemoveActReader
    [ReaderProfile]::Busy = $false
    Invoke-ReaderPoll
    Assert-Reader (!$settings.actReaderState -and !$settings.actReaderRoot -and !(Test-Path -LiteralPath $dll) -and
        [IO.File]::ReadAllText($config) -ceq $original) 'automatic removal preserves every prior setting'
    Invoke-ReaderButton CheckActButton
    Assert-Reader ($settings.actReaderState -eq 'ready' -and (Test-Path -LiteralPath $dll)) 'helper-first setup succeeds immediately with a known location'
    Invoke-ReaderButton RemoveActReader
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut("$out\Desktop\呆萌 ACT.lnk")
    $link.TargetPath = "$root\Advanced Combat Tracker.exe"
    $link.Save()
    $source = $assembly.GetType('Moniqi.Desktop.ActInstallation',$true)
    $paths = $source.GetMethod('FromShortcuts',$static).Invoke($null,(,[string[]]@("$out\Desktop")))
    Assert-Reader ($paths.Count -eq 1 -and $paths[0] -eq $root) 'reads the selected portable location from an isolated shortcut without launching it'
    $overlays.GetType().GetMethod('StopPreview',$instance).Invoke($overlays,@())
    Invoke-ReaderPoll
    Assert-Reader (!(Read-WindowField practicePanel).IsVisible) 'preview expiry closes the report and never writes field markers'
} finally {
    if ($window.IsLoaded) { $window.Close() }
    $app.Shutdown()
}
