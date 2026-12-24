param([Parameter(Mandatory)][string]$ConsolePath)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ConsolePath).Path)
$callouts = $assembly.GetType('Moniqi.Desktop.PracticeCallouts', $true)
$type = $assembly.GetType('Moniqi.Control.Protocol.RuntimeSnapshot', $true)
$sheet = $assembly.GetType('Moniqi.Control.Protocol.PracticeCueSheet', $true)
$cue = $assembly.GetType('Moniqi.Control.Protocol.PracticeCue', $true)
$actor = $assembly.GetType('Moniqi.Control.Protocol.ActorSnapshot', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$take = $callouts.GetMethod('Take', $flags)
$reader = [Activator]::CreateInstance($callouts, $true)
$s = [Activator]::CreateInstance($type)
$s.state = 'running'
$s.dutyId = 'top'
$s.runtimeId = 'isolated'
$s.cues = [Activator]::CreateInstance($sheet)
$s.cues.runId = 'one-pull'
$player = [Activator]::CreateInstance($actor)
$player.kind = 'player'
$player.role = 4
$player.alive = $true
$s.actors = @($player)
function Read-TopPracticeAlert([bool]$Busy = $false) {
    $take.Invoke($reader, @($s, [DateTimeOffset]::UtcNow, $Busy))
}
for ($phase = 1; $phase -le 6; $phase++) {
    $s.cues.seconds = 10 * $phase
    $bars = foreach ($index in 1..8) {
        $bar = [Activator]::CreateInstance($cue)
        $bar.id = 100 * $phase + $index
        $bar.from = $s.cues.seconds
        $bar.until = $bar.from + 3
        $bar.cast = $true
        $bar.title = 'helper'
        $bar
    }
    $s.cues.items = $bars
    if ($null -ne (Read-TopPracticeAlert)) { throw "P$phase repeated a helper bar." }
    $personal = [Activator]::CreateInstance($cue)
    $personal.id = 100 * $phase + 9
    $personal.from = $s.cues.seconds
    $personal.until = $personal.from + 3
    $personal.instruction = "P$phase " + [char]0x5206 + [char]0x644A
    $personal.personal = $true
    $s.cues.items = @($personal) + $bars
    if ($null -ne (Read-TopPracticeAlert $true)) { throw "P$phase spoke while busy." }
    $alert = Read-TopPracticeAlert
    if (!$alert -or $alert.GetType().GetField('Speech', $flags).GetValue($alert) -ne $personal.instruction -or
        $null -ne (Read-TopPracticeAlert)) { throw "P$phase did not retain one personal prompt." }
    Write-Output "PASS P$phase personal prompt, helper filtering and duplicate suppression."
}
$player.alive = $false
$personal.id = 701
if ($null -ne (Read-TopPracticeAlert)) { throw 'A dead seat received a prompt.' }
$player.alive = $true
$s.state = 'paused'
$personal.id = 702
if ($null -ne (Read-TopPracticeAlert)) { throw 'A paused pull received a prompt.' }
Write-Output 'PASS death and pause silence.'
