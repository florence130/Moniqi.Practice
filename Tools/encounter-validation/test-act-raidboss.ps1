param([Parameter(Mandatory)][string]$ConsolePath)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$directory = $assembly.GetType('Moniqi.Desktop.PracticeOverlayFiles',$true).GetMethod('RaidbossDirectory',[Reflection.BindingFlags]'Static,NonPublic')
$root = Join-Path ([IO.Path]::GetTempPath()) ("Moniqi " + [char]0x5446 + [char]0x840c + ' ' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($root) | Out-Null
try {
    $expected = Join-Path $root 'raidboss'
    $response = [Collections.Generic.Dictionary[string,object]]::new()
    $detail = [Collections.Generic.Dictionary[string,object]]::new()
    $response['userLocation'] = $root.ToString()
    if ($directory.Invoke($null,@($response)) -ne $expected) { throw 'Local directory resolution failed' }
    $response['detail'] = $detail
    $detail['userLocation'] = ([uri]::new($root)).AbsoluteUri
    if ($directory.Invoke($null,@($response)) -ne $expected) { throw 'Escaped file URI resolution failed' }
    foreach ($bad in @('', 'relative', 'https://example.invalid/user', 'file://host/share/user', "$root\missing")) {
        $detail['userLocation'] = $bad
        try { $directory.Invoke($null,@($response)); throw 'Unexpected directory accepted' }
        catch { if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw } }
    }
} finally { [IO.Directory]::Delete($root) }

$type = $assembly.GetType('Moniqi.Desktop.OverlayConnection+Probe',$true)
$probe = [Activator]::CreateInstance($type,$true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$type.GetField('WantAlerts',$flags).SetValue($probe,$true)
$type.GetField('WantTimeline',$flags).SetValue($probe,$true)
$id = $type.GetField('Id',$flags).GetValue($probe)
$accept = $type.GetMethod('Accept',$flags)
$packet = [Collections.Generic.Dictionary[string,object]]::new()
$packet['type'] = 'BroadcastMessage'
$packet['source'] = 'Moniqi.Practice.Receipt.v1'
foreach ($message in @('invalid', '{"id":"stale","kind":"raidboss","version":2,"timeline":true,"alerts":true,"lines":9}',
    ('{"id":"' + $id + '","kind":"raidboss","version":2,"timeline":false,"alerts":true,"muted":true,"lines":4}'))) {
    $packet['msg'] = $message
    $accept.Invoke($probe,@($packet))
}
if (!$type.GetField('Muted',$flags).GetValue($probe) -or $type.GetField('Timeline',$flags).GetValue($probe) -or
    $type.GetField('Lines',$flags).GetValue($probe) -ne 4) { throw 'String receipt or stale message handling failed' }
$msg = [Collections.Generic.Dictionary[string,object]]::new()
$msg['kind']='raidboss'; $msg['id']=$id; $msg['version']=2; $msg['alerts']=$false; $msg['timeline']=$true; $msg['lines']=0
$packet['msg']=$msg
$accept.Invoke($probe,@($packet))
if (!$type.GetProperty('Complete',$flags).GetValue($probe)) { throw 'Split timeline and alert receipt handling failed' }

$status = $assembly.GetType('Moniqi.Desktop.ActOverlays',$true).GetMethod('RaidbossStatus',[Reflection.BindingFlags]'Static,NonPublic')
$check = [Activator]::CreateInstance($type,$true)
$type.GetField('WantRaidboss',$flags).SetValue($check,$true)
if ($type.GetProperty('Complete',$flags).GetValue($check)) { throw 'Idle check accepted without a page' }
$msg['id']=$type.GetField('Id',$flags).GetValue($check)
$msg['alerts']=$true; $msg['timeline']=$false; $msg['lines']=0; $msg['waitingParty']=$true
$accept.Invoke($check,@($packet))
if (!$type.GetProperty('Complete',$flags).GetValue($check) -or !$type.GetField('WaitingParty',$flags).GetValue($check)) {
    throw 'Idle page or pending party receipt lost'
}
$waiting = $status.Invoke($null,@($check,$true))
$msg['waitingParty']=$false; $msg['lines']=5; $msg['casts']=3; $msg['parsed']=4
$accept.Invoke($check,@($packet))
if ($type.GetField('ParserReceipt',$flags).GetValue($check)) { throw 'More matched casts than dispatched accepted' }
$legacy = $status.Invoke($null,@($check,$true))
$msg['parsed']=0
$accept.Invoke($check,@($packet))
$unmatched = $status.Invoke($null,@($check,$true))
$msg['parsed']=2
$accept.Invoke($check,@($packet))
$matched = $status.Invoke($null,@($check,$true))
if ($matched -notmatch '2/3' -or $unmatched -match '2/3' -or (@($waiting,$legacy,$unmatched,$matched) | Sort-Object -Unique).Count -ne 4) {
    throw 'Parser diagnostics do not distinguish pending, old, unmatched and matched pages'
}
$msg['muted']=$true; $msg['id']=$id
$accept.Invoke($probe,@($packet))
$muted = $status.Invoke($null,@($probe,$true))
if (!$muted.StartsWith($matched) -or $muted.Length -le $matched.Length) { throw 'Muted page lost its parser or audio diagnostic' }
Write-Output 'Raidboss directory, URI, split windows, idle probe, parser and audio checks passed'
