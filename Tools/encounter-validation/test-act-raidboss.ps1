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
Write-Output 'Raidboss directory, URI, rejection and split receipt checks passed'
