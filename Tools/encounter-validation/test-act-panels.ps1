param([Parameter(Mandatory)][string]$ConsolePath, [string]$PreviewDirectory)
# Windows PowerShell -STA. No ACT connection, game client, or user settings needed.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$instance=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
function Read-PanelField($obj,[string]$name) {
    return ,$obj.GetType().GetField($name,$instance).GetValue($obj)
}
function Set-PanelField($obj,[string]$name,$value) {
    $obj.GetType().GetField($name,$instance).SetValue($obj,$value)
}
function Assert-Panel($condition,[string]$label) {
    if (!$condition) { throw "Panel test failed: $label" }
}
function Save-PanelPreview($element,[string]$file) {
    if (!$PreviewDirectory) { return }
    [void][IO.Directory]::CreateDirectory($PreviewDirectory)
    $image=[Windows.Media.Imaging.RenderTargetBitmap]::new([Math]::Ceiling($element.ActualWidth),[Math]::Ceiling($element.ActualHeight),96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($element)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
    $stream=[IO.File]::Create([IO.Path]::Combine($PreviewDirectory,$file))
    try { $png.Save($stream) } finally { $stream.Dispose() }
}
$type=$assembly.GetType('Moniqi.Desktop.ActOverlays',$true)
$owner=[Activator]::CreateInstance($type,$true)
$type.GetProperty('DesktopOnly',$instance).SetValue($owner,$true)
$queueType=[Collections.Generic.Queue[object]]
$queue=[Activator]::CreateInstance($queueType)
$event=$type.GetEvent('Display',$instance)
$record=[Delegate]::CreateDelegate($event.EventHandlerType,$queue,$queueType.GetMethod('Enqueue'))
$event.GetAddMethod($true).Invoke($owner,@($record))
$settings=[Activator]::CreateInstance($assembly.GetType('Moniqi.Desktop.Preferences',$true))
$panel=$assembly.GetType('Moniqi.Desktop.PracticePanel',$true).GetConstructors($instance)[0].Invoke(@($settings))
$panel.Left=[Windows.SystemParameters]::VirtualScreenLeft-800
$panel.Top=[Windows.SystemParameters]::VirtualScreenTop
function Read-PanelFrame($snapshot,$timeline,$meter) {
    [void]$type.GetMethod('Observe',$instance).Invoke($owner,@($snapshot,'invalid',$timeline,$meter,$false,'bars',$null,$null))
    Assert-Panel ($queue.Count -eq 1) 'no immediate local delivery'
    $frame=$queue.Dequeue()
    [void]$panel.GetType().GetMethod('Present',$instance).Invoke($panel,@($frame))
    $panel.UpdateLayout()
    return $frame
}
try {
    $type.GetMethod('CheckPanels',$instance).Invoke($owner,@())
    $preview=Read-PanelFrame $null $true $true
    Assert-Panel ($panel.IsVisible -and $panel.Topmost -and !$panel.ShowActivated -and (Read-PanelField $preview Preview) -and
        (Read-PanelField $panel used) -eq 12) 'combined idle preview'
    Save-PanelPreview $panel.Content 'practice-panel.png'
    $snapshot=[Activator]::CreateInstance($assembly.GetType('Moniqi.Control.Protocol.RuntimeSnapshot',$true))
    $snapshot.state='running'; $snapshot.elapsed=12
    $actor=[Activator]::CreateInstance($snapshot.actors.GetType().GetElementType())
    $actor.role=0; $actor.kind='player'; $actor.classJob=21; $snapshot.actors=@($actor)
    $live=Read-PanelFrame $snapshot $true $true
    Assert-Panel (!(Read-PanelField $live Preview) -and (Read-PanelField $panel used) -eq 3) 'live run retires the sample'
    Set-PanelField $live ActMeter $true
    $panel.GetType().GetMethod('Present',$instance).Invoke($panel,@($live))
    Assert-Panel ((Read-PanelField $panel used) -eq 1) 'keep only missing timeline'
    Set-PanelField $live ActTimeline $true
    $panel.GetType().GetMethod('Present',$instance).Invoke($panel,@($live))
    Assert-Panel (!$panel.IsVisible) 'do not duplicate ACT pages'
    $snapshot.state='paused'
    $paused=Read-PanelFrame $snapshot $true $false
    Assert-Panel ($panel.IsVisible -and (Read-PanelField $paused Timeline).paused) 'paused clock'
    $snapshot.dutyComplete=$true
    $ended=Read-PanelFrame $snapshot $true $true
    Assert-Panel (!$panel.IsVisible -and !(Read-PanelField $ended Preview)) 'finished runs close both panels'
    $snapshot.dutyComplete=$false; $snapshot.state='running'
    $null=Read-PanelFrame $snapshot $false $true
    Assert-Panel ($panel.IsVisible -and (Read-PanelField $panel used) -eq 2) 'meter-only retry'
    $null=Read-PanelFrame $null $true $true
    Assert-Panel (!$panel.IsVisible) 'disconnect clears panels'
    # Hold the sender busy so the real receipt and display path runs without any ACT I/O.
    Set-PanelField $owner sending $true
    $type.GetProperty('DesktopOnly',$instance).SetValue($owner,$false)
    $type.GetMethod('CheckPanels',$instance).Invoke($owner,@())
    $scope='preview/'+(Read-PanelField $owner previewRevision)+'/idle/True/True/invalid/bars'
    Set-PanelField $owner probeScope $scope
    $probeType=$assembly.GetType('Moniqi.Desktop.OverlayConnection+Probe',$true)
    $probe=[Activator]::CreateInstance($probeType,$true)
    Set-PanelField $owner sampling $probe
    $packet=[Collections.Generic.Dictionary[string,object]]::new()
    $packet['type']='BroadcastMessage'; $packet['source']='Moniqi.Practice.Receipt.v1'
    $id=Read-PanelField $probe Id
    function Add-PanelReceipt([string]$fields) {
        $packet['msg']='{"id":"'+$id+'","version":2,'+$fields+'}'
        $probeType.GetMethod('Accept',$instance).Invoke($probe,@($packet))
    }
    Add-PanelReceipt '"kind":"raidboss","lines":0,"alerts":true,"timeline":true'
    $null=Read-PanelFrame $null $true $true
    Assert-Panel ($panel.IsVisible -and (Read-PanelField $panel used) -eq 3) 'old page acknowledgement is not a drawing'
    Add-PanelReceipt '"kind":"raidboss","lines":0,"alerts":true,"timeline":true,"timelineDrawn":true,"inlineRows":8'
    $clock=Read-PanelFrame $null $true $true
    Assert-Panel (!$panel.IsVisible -and !(Read-PanelField $clock ActMeter) -and !(Read-PanelField $clock LocalMeter)) 'old inline receipts cannot claim a DPS window'
    $type.GetProperty('KeepPreviewVisible',$instance).SetValue($owner,$true)
    $null=Read-PanelFrame $null $true $true
    Assert-Panel ($panel.IsVisible -and (Read-PanelField $panel used) -eq 3) 'keep only the timeline preview visible when ACT hides its native window'
    $type.GetProperty('KeepPreviewVisible',$instance).SetValue($owner,$false)
    Add-PanelReceipt '"kind":"meter","style":"bars","rows":8,"rendered":true,"visible":false'
    $hidden=Read-PanelFrame $null $true $true
    Assert-Panel (!(Read-PanelField $hidden ActMeter) -and !$panel.IsVisible) 'a hidden meter cannot trigger a substitute table'
    Add-PanelReceipt '"kind":"meter","style":"bars","rows":8,"rendered":true'
    $dedicated=Read-PanelFrame $null $true $true
    Assert-Panel (!$panel.IsVisible -and (Read-PanelField $dedicated ActMeter)) 'visible dedicated meter takes precedence'
    Set-PanelField $owner probeScope 'older'
    $null=Read-PanelFrame $null $true $true
    Assert-Panel ($panel.IsVisible) 'stale receipt cannot hide a new preview'
    Write-Output 'WPF preview, switches, live data, visible ACT receipts, hidden host, stale page, pause, retry and disconnect passed.'
} finally { $panel.Close() }
