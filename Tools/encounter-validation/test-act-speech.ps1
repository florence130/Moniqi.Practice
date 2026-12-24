param([Parameter(Mandatory)][string]$ConsolePath, [switch]$Loopback, [string]$ProfileDirectory)
$ErrorActionPreference = 'Stop'
# Windows PowerShell, .NET Framework. No game, ACT, installed profiles or fixed ports.
$a = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$static = [Reflection.BindingFlags]'Static,NonPublic'
function New-ProtocolObject([string]$name) {
    [Activator]::CreateInstance($a.GetType("Moniqi.Control.Protocol.$name", $true))
}
function Assert-Speech($ok, [string]$what) { if (!$ok) { throw "Speech test failed: $what" } }
$owner = $a.GetType('Moniqi.Desktop.ActSpeech', $true)
$prefs = [Activator]::CreateInstance($a.GetType('Moniqi.Desktop.Preferences', $true))
$restore = $owner.GetMethod('Restore', $static)
Assert-Speech ($restore.Invoke($null, @($prefs)).ToString() -ceq 'Off') 'default opt-out'
$prefs.cactbotVoice = $true
Assert-Speech ($restore.Invoke($null, @($prefs)).ToString() -ceq 'Raidboss') 'legacy opt-in'
foreach ($mode in 'Off','DieMoe','Cafe','Triggernometry','Raidboss','Local') {
    $prefs.actCalloutMode = $mode.ToLowerInvariant()
    Assert-Speech ($restore.Invoke($null, @($prefs)).ToString() -ceq $mode) "restore $mode"
}
$prefs.actCalloutMode = 'unknown'
Assert-Speech ($restore.Invoke($null, @($prefs)).ToString() -ceq 'Off') 'unknown route'

$t = $a.GetType('Moniqi.Desktop.PracticeCallouts', $true)
$selector = [Activator]::CreateInstance($t, $true)
$take = $t.GetMethod('Take',$instance)
$s = New-ProtocolObject RuntimeSnapshot
$s.state = 'running'; $s.dutyId = 'fru'; $s.runtimeId = 'runtime'
$s.cues = New-ProtocolObject PracticeCueSheet
$s.cues.runId = 'pull-1'; $s.cues.seconds = 5
$stamp = [DateTimeOffset]::Now
$iso = $stamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", [Globalization.CultureInfo]::InvariantCulture)
function Read-Alert([bool]$busy = $false) { $take.Invoke($selector, @($s, $stamp, $busy)) }
function Read-AlertField($alert,[string]$key = 'Speech') {
    if ($null -eq $alert) { throw "Expected $key in missing alert" }
    $alert.GetType().GetField($key, $instance).GetValue($alert)
}
function New-TestCue([int]$id,[string]$text,[single]$from = 5) {
    $cue = New-ProtocolObject PracticeCue
    $cue.id = $id; $cue.from = $from; $cue.until = $from + 4; $cue.instruction = $text
    $cue
}
$cast = New-TestCue 1 'cast'; $cast.cast = $true
$mine = New-TestCue 2 'move east'; $mine.personal = $true
$s.cues.items = @($cast, (New-TestCue 3 'lesson'), $mine, (New-TestCue 4 'future' 7), (New-TestCue 5 'old' 2))
$first = Read-Alert
Assert-Speech ((Read-AlertField $first) -ceq 'move east' -and (Read-AlertField $first Group) -ceq 'U7a') 'personal priority'
Assert-Speech ($null -eq (Read-Alert)) 'duplicate'
$s.state = 'paused'; $s.cues.seconds = 7
Assert-Speech ($null -eq (Read-Alert)) 'pause'
$s.state = 'running'
Assert-Speech ((Read-AlertField (Read-Alert)) -ceq 'future') 'future becomes active'
$s.cues.runId = 'pull-2'
Assert-Speech ((Read-AlertField (Read-Alert)) -ceq 'future') 'same id on next pull'
$s.cues.items = @((New-TestCue 6 'old' 1), (New-TestCue 7 'busy' 7))
Assert-Speech ($null -eq (Read-Alert $true)) 'busy'
$s.cues.seconds = 9
Assert-Speech ($null -eq (Read-Alert)) 'pending expires'
$s.cues.items = @((New-TestCue 8 'ok|${danger}<speak>' 9))
Assert-Speech ((Read-AlertField (Read-Alert)) -notmatch '[|${}<>]') 'inert text'
$s.cues.items = @()
$s.raidboss = New-ProtocolObject RaidbossEvents
$feed = $s.raidboss; $feed.run = 'pull-2/1'; $feed.zone = 1238
function Set-TestEvent([string]$line) { $feed.last++; $feed.lines = @($line) }
foreach ($id in '9CD6','9CD7','9CDA','9CDB','9CF3','9CF4','9D1C','9D1D','9D4A','9D30','9D72','9D7F') {
    Set-TestEvent "20|$iso|4000FE01|NativeBoss|$id|Ability|10000001|NativeName|3.0000|100|100|0|0|"
    if ($id -in '9CD6','9CD7') {
        Assert-Speech ($null -eq (Read-Alert)) 'halo early'
        $s.cues.seconds += 4.4
        Assert-Speech ($null -eq (Read-Alert)) 'halo not due'
        $s.state = 'paused'
        Assert-Speech ($null -eq (Read-Alert)) 'pause during halo'
        $s.cues.seconds += 0.2
        $s.state = 'running'
    }
    $alert = Read-Alert
    Assert-Speech ($null -ne $alert -and (Read-AlertField $alert) -notmatch 'Native|10000001|4000FE01') "Eden $id"
    Assert-Speech ($null -eq (Read-Alert)) "cursor $id"
}
$s.dutyId = 'dragonsong'; $feed.zone = 968
$s.room = New-ProtocolObject RoomSnapshot
$s.room.state = 'running'; $s.room.mySeat = 2
$s.room.selectedScenario = 'dragonsong.p2'
$s.dutyId = ''
$actor = New-ProtocolObject ActorSnapshot
$actor.kind = 'peer'; $actor.role = 2; $actor.id = 'actor:10000002'; $actor.alive = $true; $actor.name = 'PrivateName'
$s.actors = @($actor)
Set-TestEvent "27|$iso|10000001|OtherName|||00EA|0|"
Assert-Speech ($null -eq (Read-Alert)) 'ignore other seat'
Set-TestEvent "27|$iso|10000002|PrivateName|||00EA|0|"
$alert = Read-Alert
Assert-Speech ((Read-AlertField $alert Group) -ceq 'U6a' -and (Read-AlertField $alert) -notmatch 'PrivateName|10000002') 'own marker'
Set-TestEvent "26|$iso|AD7|Status|9999.0000|E0000000||10000002|PrivateName|01|999|0|"
Assert-Speech ($null -ne (Read-Alert)) 'own status'
Set-TestEvent "263|$iso|4000FE01|63C0|1|2|3|4|"
$right = Read-AlertField (Read-Alert)
Set-TestEvent "263|$iso|4000FE01|63C1|1|2|3|4|"
Assert-Speech ((Read-AlertField (Read-Alert)) -cne $right) 'opposite swings'
Set-TestEvent "20|$iso|4000FE01|Boss|63C8|Ability|4000FE01|Boss|3|100|100|0|0|"
Assert-Speech ($null -ne (Read-Alert)) 'mercy'
$actor.alive = $false
Set-TestEvent "263|$iso|4000FE01|63C1|1|2|3|4|"
Assert-Speech ($null -eq (Read-Alert)) 'dead seat'
$actor.alive = $true
Assert-Speech ($null -eq (Read-Alert)) 'no replay on raise'
$stamp = $stamp.AddSeconds(5)
Set-TestEvent "263|$iso|4000FE01|63C0|1|2|3|4|"
Assert-Speech ($null -eq (Read-Alert)) 'stale log'

$reader = [IO.StreamReader]::new($a.GetManifestResourceStream('Moniqi-Practice.xml'))
try { $raw = $reader.ReadToEnd() } finally { $reader.Dispose() }
Assert-Speech ($raw -ceq [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../PracticeConsole/Moniqi-Practice.xml'))) 'embedded XML'
[xml]$xml = $raw
$trigger = $xml.TriggernometryExport.ExportedFolder.Triggers.Trigger
$pattern = [regex]$trigger.RegularExpression
Assert-Speech ($trigger.Source -ceq 'Endpoint' -and $trigger.PrevActions -ceq 'Interrupt') 'endpoint trigger'
Assert-Speech ($trigger.Actions.ActionPlaySpeech.AudioTarget -ceq 'ACT' -and $trigger.Actions.ActionPlaySpeech.Message -ceq '${speech}') 'ACT audio'
Assert-Speech ($trigger.Actions.ActionOverlayText[0].Text -ceq '${caption}' -and $trigger.Actions.ActionOverlayText[1].Operation -ceq 'Deactivate' -and $trigger.Actions.ActionOverlayText[1].ExecDelay -eq '3500') 'caption expiration'
foreach ($group in 'U6a','U7a','Test') {
    Assert-Speech ($pattern.IsMatch("Moniqi.Practice.v1|$group|$right|$right")) "valid group $group"
}
foreach ($bad in 'Moniqi.Practice.v1|U7a|${danger}|caption','Moniqi.Practice.v1|U7a|one|two|three','Moniqi.Practice.v1|Unknown|one|two','14:4000FE00:Boss:9CD6:') {
    Assert-Speech (!$pattern.IsMatch($bad)) 'unsafe or unrelated endpoint message'
}
Write-Output 'Speech routing, seat selection, freshness, rolling logs, new pulls and embedded Triggernometry XML passed.'

$import = $a.GetType('Moniqi.Desktop.BabyChairVoice',$true).GetMethod('Read',$static)
function Read-ProfileText([string]$text) {
    $stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($text))
    try { $import.Invoke($null,@($stream)) } finally { $stream.Dispose() }
}
$sample = '<TriggernometryExport><ExportedFolder Enabled="true"><Triggers><Trigger Enabled="true" Id="6b53196b-9fb0-48fe-9e1c-a56bc9c1de6f"><Actions><ActionPlaySpeech Message="example" /><ActionScript Code="ignored" /></Actions></Trigger></Triggers></ExportedFolder></TriggernometryExport>'
Assert-Speech ((Read-ProfileText $sample)['63C8'] -ceq 'example') 'known phrase'
Assert-Speech ((Read-ProfileText ($sample.Replace('example','${script}'))).Count -eq 0) 'reject expressions'
Assert-Speech ((Read-ProfileText ($sample.Replace('Folder Enabled="true"','Folder Enabled="false"'))).Count -eq 0) 'disabled folder'
Assert-Speech ((Read-ProfileText ($sample.Replace('6b53196b','11111111'))).Count -eq 0) 'unknown rule'
try { Read-ProfileText ('<!DOCTYPE a [<!ENTITY e "unused">]>' + $sample); throw 'DTD accepted' }
catch { if ($_.Exception.GetBaseException() -isnot [Xml.XmlException]) { throw } }
$shortcut = $a.GetType('Moniqi.Desktop.BabyChairVoice',$true).GetMethod('ApplyShortcut',$static)
$launchPrefs = [Activator]::CreateInstance($a.GetType('Moniqi.Desktop.Preferences',$true))
$launchPrefs.cactbotVoice = $true
$launchPrefs.actTriggerPort = 54123
$presetPath = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'chair-' + [guid]::NewGuid().ToString('N'))
$presetFolder = [IO.Directory]::CreateDirectory((Join-Path $presetPath 'BabyChair')).FullName
try {
    [IO.File]::WriteAllText((Join-Path $presetFolder 'U6a.xml'),$sample)
    [IO.File]::WriteAllText((Join-Path $presetFolder 'U7a.xml'),'<invalid')
    $shortcut.Invoke($null,@($launchPrefs,[string[]]@('--game-hall'),$presetPath))
    Assert-Speech ($launchPrefs.cactbotVoice -and !$launchPrefs.actCalloutMode -and !$launchPrefs.actChairVoices) 'other launch modes intact'
    $shortcut.Invoke($null,@($launchPrefs,[string[]]@('--baby-chair'),$presetPath))
    Assert-Speech ($launchPrefs.actCalloutMode -ceq 'triggernometry' -and !$launchPrefs.cactbotVoice -and $launchPrefs.actTriggerPort -eq 54123) 'explicit shortcut routing'
    Assert-Speech ($launchPrefs.actChairVoices['63C8'] -ceq 'example' -and $launchPrefs.actChairVoices.Count -eq 1) 'legacy recovery independent per duty'
    $launchPrefs.actChairVoices = $null
    $shortcut.Invoke($null,@($launchPrefs,[string[]]@('--baby-chair'),$presetPath))
    Assert-Speech ($null -eq $launchPrefs.actChairVoices) 'do not undo a deliberate phrase reset'
    $launchPrefs.actCalloutMode = 'local'
    $shortcut.Invoke($null,@($launchPrefs,[string[]]@('--baby-chair'),$presetPath))
    Assert-Speech ($launchPrefs.actCalloutMode -ceq 'local') 'legacy shortcut preserves the offline-only preference'
    $shortcut.Invoke($null,@($launchPrefs,[string[]]@('--diemoe'),$presetPath))
    Assert-Speech ($launchPrefs.actCalloutMode -ceq 'diemoe' -and $launchPrefs.actProvider -ceq 'diemoe') 'named ACT shortcut selects DieMoe for both voice and meter'
} finally {
    foreach ($file in 'U6a.xml','U7a.xml') { [IO.File]::Delete((Join-Path $presetFolder $file)) }
    [IO.Directory]::Delete($presetFolder)
    [IO.Directory]::Delete($presetPath)
}
Write-Output 'Baby chair shortcut and legacy settings recovery passed.'
if ($ProfileDirectory) {
    foreach ($file in 'U6a','U7a') {
        $stream = [IO.File]::OpenRead((Join-Path $ProfileDirectory "$file.xml"))
        try { $profile = $import.Invoke($null,@($stream)) } finally { $stream.Dispose() }
        $expected = if ($file -eq 'U6a') { '63C0','63C1','63C8' } else { '9CD6','9CD7','9CDA','9CDB','9CF3','9D4A','9D30','9D72','9D7F' }
        foreach ($id in $expected) {
            Assert-Speech ($profile.ContainsKey($id) -and $pattern.IsMatch("Moniqi.Practice.v1|$file|$($profile[$id])|test")) "$file import $id"
        }
        Assert-Speech ($profile[$expected[0]] -cne $profile[$expected[1]]) "$file alternatives"
        Write-Output "$file import passed for $($profile.Count) action variants."
    }
}

if (!$Loopback) { return }
# Only the in-process mock receives these requests. Do not use a user's ACT or Triggernometry.
$probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try { $probe.Start(); $port = $probe.LocalEndpoint.Port } finally { $probe.Stop() }
$listener = [Net.HttpListener]::new()
$listener.Prefixes.Add("http://localhost:$port/")
$sender = [Activator]::CreateInstance($owner, $true)
$configure = $owner.GetMethod('Configure', $instance)
$test = $owner.GetMethod('Test', $instance)
$receipts = [Collections.Concurrent.ConcurrentQueue[string]]::new()
$record = [Delegate]::CreateDelegate([Action[string]],$receipts,$receipts.GetType().GetMethod('Enqueue'))
$owner.GetEvent('Status',$instance).GetAddMethod($true).Invoke($sender,@($record))
$ws = "ws://localhost:$port/ws"
$none = [Threading.CancellationToken]::None
function Set-TestRoute([string]$route) {
    $value = [Enum]::Parse($configure.GetParameters()[0].ParameterType, $route)
    $configure.Invoke($sender,@($value,$ws,$port))
}
function Get-TestRequest {
    $wait = $listener.GetContextAsync()
    Assert-Speech ($wait.Wait(4000)) 'mock did not receive request'
    $wait.Result
}
try {
    $listener.Start()
    Set-TestRoute DieMoe
    $job = $test.Invoke($sender,@())
    $ctx = Get-TestRequest
    Assert-Speech ($ctx.Request.IsWebSocketRequest -and $ctx.Request.RawUrl -ceq '/ws') 'WS endpoint'
    $socket = $ctx.AcceptWebSocketAsync([NullString]::Value).GetAwaiter().GetResult().WebSocket
    try {
        $buffer = [byte[]]::new(2048)
        $read = $socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), $none)
        Assert-Speech ($read.Wait(3000) -and $read.Result.EndOfMessage) 'WS packet'
        $data = [Text.Encoding]::UTF8.GetString($buffer,0,$read.Result.Count) | ConvertFrom-Json
        Assert-Speech ($data.call -ceq 'say' -and $data.text -match '\p{IsCJKUnifiedIdeographs}' -and $data.rseq -gt 0) 'direct ACT TTS payload'
        foreach ($seq in -1,$data.rseq) {
            $reply = [Text.Encoding]::UTF8.GetBytes(('{"$isNull":true,"rseq":' + $seq + '}'))
            $socket.SendAsync([ArraySegment[byte]]::new($reply),[Net.WebSockets.WebSocketMessageType]::Text,$true,$none).Wait()
            if ($seq -eq -1) { Assert-Speech (!$job.Wait(60)) 'unrelated WS ack accepted' }
        }
        Assert-Speech ($job.Wait(3000) -and $receipts.ToArray()[-1].Contains($data.text)) 'matching null ack'
    } finally { $socket.Dispose() }
    Set-TestRoute Triggernometry
    foreach ($status in 200,307) {
        $job = $test.Invoke($sender,@())
        $ctx = Get-TestRequest
        $req = $ctx.Request
        Assert-Speech ($req.HttpMethod -ceq 'POST' -and $req.RawUrl -ceq '/' -and $req.ContentType -match '^text/plain; charset=utf-8$') 'HTTP endpoint'
        $bodyReader = [IO.StreamReader]::new($req.InputStream,$req.ContentEncoding)
        try { $body = $bodyReader.ReadToEnd() } finally { $bodyReader.Dispose() }
        $match = $pattern.Match($body)
        Assert-Speech ($match.Success -and $match.Groups['duty'].Value -ceq 'Test' -and $match.Groups['caption'].Value -ceq $match.Groups['speech'].Value) 'delivered XML input'
        if ($status -eq 307) { $ctx.Response.RedirectLocation = "http://localhost:$port/unexpected" }
        $ctx.Response.StatusCode = $status
        $ctx.Response.Close()
        Assert-Speech ($job.Wait(1500)) 'HTTP request completed without following redirects'
        Assert-Speech ($receipts.ToArray()[-1].Contains($match.Groups['caption'].Value) -eq ($status -eq 200)) 'HTTP receipt status'
    }
    # Exercise the real automatic path including the running-seat gate and transport.
    Set-TestRoute Off
    Set-TestRoute Triggernometry
    $s.cues.runId = 'pull-3'
    $s.cues.items = @((New-TestCue 1 'your seat' $s.cues.seconds))
    $s.raidboss = $null
    $observe = $owner.GetMethod('Observe',$instance)
    $observe.Invoke($sender,@($s))
    $ctx = Get-TestRequest
    $bodyReader = [IO.StreamReader]::new($ctx.Request.InputStream,$ctx.Request.ContentEncoding)
    try { $body = $bodyReader.ReadToEnd() } finally { $bodyReader.Dispose() }
    $ctx.Response.Close()
    Assert-Speech ($body -ceq 'Moniqi.Practice.v1|U6a|your seat|your seat') 'live room body'
    $observe.Invoke($sender,@($s))
    Set-TestRoute Off
    $observe.Invoke($sender,@($s))
    $owner.GetProperty('ChairVoices',$instance).SetValue($sender,(Read-ProfileText $sample))
    $s.cues.runId = 'pull-4'; $s.cues.items = @()
    $s.raidboss = $feed
    $iso = [DateTimeOffset]::Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", [Globalization.CultureInfo]::InvariantCulture)
    Set-TestEvent "20|$iso|4000FE01|Boss|63C8|Ability|4000FE01|Boss|3|100|100|0|0|"
    Set-TestRoute Triggernometry
    $observe.Invoke($sender,@($s))
    $ctx = Get-TestRequest
    $bodyReader = [IO.StreamReader]::new($ctx.Request.InputStream,$ctx.Request.ContentEncoding)
    try { $body = $bodyReader.ReadToEnd() } finally { $bodyReader.Dispose() }
    $ctx.Response.Close()
    Assert-Speech ($body.StartsWith('Moniqi.Practice.v1|U6a|example|') -and $pattern.IsMatch($body)) 'imported speech on wire'
    Set-TestRoute Off
    Assert-Speech (!$listener.GetContextAsync().Wait(150)) 'duplicate or disabled POST'
    Write-Output 'Isolated WebSocket say and HTTP speech, redirect rejection, room routing and receipts passed.'
} finally {
    $owner.GetMethod('Stop',$instance).Invoke($sender,@())
    $listener.Close()
}
