param([Parameter(Mandatory)][string]$ConsolePath)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$method = $assembly.GetType('Moniqi.Desktop.ActOverlays',$true).GetMethod('Party',[Reflection.BindingFlags]'Static,NonPublic')
$snapshot = [Activator]::CreateInstance($method.GetParameters()[0].ParameterType)
$actorType = $snapshot.actors.GetType().GetElementType()
function New-PartyActor([string]$kind,[int]$role,[string]$actorId,[string]$name) {
    $actor = [Activator]::CreateInstance($actorType)
    $actor.kind=$kind; $actor.role=$role; $actor.id=$actorId; $actor.name=$name; $actor.classJob=21
    return $actor
}
$snapshot.practiceJob.effectiveJob=19
$snapshot.actors = @(
    New-PartyActor bot 1 10000005 Bot
    New-PartyActor peer 1 actor:10000002 real
    New-PartyActor player 0 10000001 Real
    New-PartyActor player 2 10000003 Extra
    New-PartyActor peer 3 10000002 Duplicate
    New-PartyActor peer 4 E0000000 Invalid
    New-PartyActor peer -1 10000006 Invalid
    New-PartyActor peer 8 10000007 Invalid
    New-PartyActor bot 7 10000008 ''
)
$party = $method.Invoke($null,@($snapshot))
if ($party.Count -ne 3 -or !$party[0].player -or $party[0].job -ne 19 -or $party[1].player -or $party[1].id -ne '10000002' -or $party[1].name -eq 'Real' -or $party[2].name -ne 'D4') { throw 'Party selection failed' }
$url = $assembly.GetType('Moniqi.Desktop.PracticeOverlayFiles',$true).GetMethod('MeterUrlFor',[Reflection.BindingFlags]'Static,NonPublic')
foreach ($style in 'bars','compact') {
    if (!$url.Invoke($null,@($style)).EndsWith("?style=moniqi-$style-v1")) { throw "Invalid style $style" }
}
Write-Output 'ACT party and local presets passed'
