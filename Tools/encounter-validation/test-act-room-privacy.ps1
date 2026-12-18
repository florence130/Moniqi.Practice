param([Parameter(Mandatory)][string]$ConsolePath)
$ErrorActionPreference = 'Stop'
# Exercise the actual broadcast DTO without launching ACT, the console UI or a game client.
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$overlay = $assembly.GetType('Moniqi.Desktop.ActOverlays', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$payload = $overlay.GetMethod('RaidbossPayload', $flags)
$meter = $overlay.GetMethod('Meter', $flags)
$snapshot = [Activator]::CreateInstance($payload.GetParameters()[0].ParameterType)
$feed = [Activator]::CreateInstance($payload.GetParameters()[1].ParameterType)
$room = [Activator]::CreateInstance($snapshot.GetType().GetField('room').FieldType)
$room.state = 'running'
$snapshot.room = $room
$snapshot.state = 'running'
$feed.run = 'sample'
$feed.zone = 968
function New-OverlayActor([string]$kind, [int]$role, [string]$id) {
    $actor = [Activator]::CreateInstance($snapshot.actors.GetType().GetElementType())
    $actor.kind = $kind; $actor.role = $role; $actor.id = "actor:$id"; $actor.classJob = 19
    $actor.name = 'NativeLabel'
    return $actor
}
function New-OverlayMember([int]$seat, [string]$alias) {
    $member = [Activator]::CreateInstance($room.roster.GetType().GetElementType())
    $member.seat = $seat; $member.alias = $alias; $member.host = $seat -eq 0
    $member.self = $seat -eq $room.mySeat
    return $member
}
$feed.lines = @(
    '27|time|1000AB01|NativeLabel|||FFAB|0|'
    '20|time|40001234|Boss|ABCD|Cast|1000AB02|NativeLabel|3|0|0|0|0|'
    '35|time|1000AB01|NativeLabel|1000AB02|NativeLabel|||0003|'
    '26|time|ABC|Status|5|1000AB02|NativeLabel|1000AB01|NativeLabel|00|10|20|'
    '25|time|1000AB03|NativeLabel|E0000000||'
    '263|time|4000FE09|ABC|1|2|3|4|'
    '99|time|1000AB01|NativeLabel|'
    '27|time|1000AB01|NativeLabel|'
)
$feed.last = $feed.lines.Length
foreach ($seat in 0,4) {
    $room.host = $seat -eq 0; $room.mySeat = $seat
    $room.roster = @(New-OverlayMember 0 'Same'; New-OverlayMember 4 'Same')
    $snapshot.actors = @(
        New-OverlayActor $(if ($room.host) {'player'} else {'peer'}) 0 '1000AB01'
        New-OverlayActor $(if ($room.host) {'peer'} else {'player'}) 4 '1000AB02'
        New-OverlayActor enemy -1 '40001234'
    )
    $msg = $payload.Invoke($null, @($snapshot, $feed))
    $mt = $msg.party | Where-Object { $_.seat -eq 'MT' }
    $d1 = $msg.party | Where-Object { $_.seat -eq 'D1' }
    if (!$msg.room -or $msg.party.Count -ne 2 -or $mt.player -ne $room.host -or $d1.player -eq $room.host -or
        $mt.name -eq $d1.name -or $mt.id -eq $d1.id -or $mt.id -ne '10FFFF01' -or $d1.id -ne '10FFFF05') { throw 'Duplicate aliases changed seat identity' }
    if (($msg | ConvertTo-Json -Depth 6) -match '1000AB0|NativeLabel') { throw 'A native identity reached ACT' }
    if ($msg.lines.Length -ne $feed.last -or $msg.last -ne $feed.last -or $msg.lines[6] -ne '' -or $msg.lines[7] -ne '') { throw 'Event cursor changed' }
    if ($msg.lines[0] -ne '27|time|10FFFF01||||FFAB|0|' -or $msg.lines[1] -ne '20|time|40001234|Boss|ABCD|Cast|10FFFF05||3|0|0|0|0|' -or
        $msg.lines[2] -ne '35|time|10FFFF01||10FFFF05||||0003|' -or $msg.lines[3] -ne '26|time|ABC|Status|5|10FFFF05||10FFFF01||00|10|20|' -or
        $msg.lines[4] -ne '25|time|E0000000||E0000000||' -or $msg.lines[5] -ne $feed.lines[5]) { throw 'Event remap failed' }
    $room.state = 'reconnecting'
    $room.roster = @(New-OverlayMember 0 'YOU'; New-OverlayMember 4 'YOU')
    $renamed = $payload.Invoke($null, @($snapshot, $feed))
    if ($renamed.party[0].name -ne 'YOU' -or $renamed.party[0].id -ne $msg.party[0].id) { throw 'Rename changed identity' }
    $rows = $meter.Invoke($null, @($snapshot))['Combatant']
    $other = if ($room.host) {'D1'} else {'MT'}
    if ($rows.Count -ne 2 -or !$rows.ContainsKey('YOU') -or !$rows.ContainsKey("YOU $([char]0xB7) $other")) { throw 'Nickname displaced self in ACT meter' }
    $room.roster = @()
    $missing = $payload.Invoke($null, @($snapshot, $feed))
    if ($missing.party[0].name -ne $missing.party[0].seat -or ($missing | ConvertTo-Json -Depth 6) -match '1000AB0|NativeLabel') { throw 'Missing roster used actor data' }
    $room.state = 'running'
}
$room.state = 'idle'
$local = $payload.Invoke($null, @($snapshot, $feed))
if ($local.room -or $local.party[0].id -ne '1000AB02' -or $local.lines[0] -ne '27|time|1000AB01|NativeLabel|||FFAB|0|') { throw 'Local feed or input mutated' }
Write-Output 'ACT room privacy checks passed'
