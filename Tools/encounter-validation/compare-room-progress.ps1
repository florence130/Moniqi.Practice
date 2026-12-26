# Compare a completed pair capture. Emit counts and relative times only.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'

$stats = [ordered]@{}
foreach ($field in 'onlyOneRunning','duty','phase','countdown','roster','jobs','maximumHp','currentHp','alive','enemyCount','fairies') {
    $stats[$field] = [ordered]@{ pairs = 0; longestStreak = 0; firstMs = $null; lastMs = $null }
}
$streak = @{}
$elapsed = [Collections.Generic.List[double]]::new()
$readSpans = [Collections.Generic.List[double]]::new()
$rows = $unavailable = $running = $full = 0
$lastMs = -1
$origin = $null

function Measure-RoomDifference([string]$Field, [bool]$Different, [long]$At) {
    if (!$Different) { $streak[$Field] = 0; return }
    $entry = $stats[$Field]
    $entry.pairs++
    $entry.firstMs ??= $At
    $entry.lastMs = $At
    $streak[$Field] = 1 + [int]$streak[$Field]
    $entry.longestStreak = [Math]::Max($entry.longestStreak, $streak[$Field])
}

function Measure-RoomTimes($Values) {
    if (!$Values.Count) { return $null }
    $Values.Sort()
    [ordered]@{
        pairs = $Values.Count
        p50 = $Values[[Math]::Ceiling($Values.Count * .50) - 1]
        p95 = $Values[[Math]::Ceiling($Values.Count * .95) - 1]
        maximum = $Values[-1]
    }
}

foreach ($line in [IO.File]::ReadLines((Get-Item -LiteralPath $Path).FullName)) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    ++$rows
    try { $row = ConvertFrom-Json -InputObject $line -Depth 24 }
    catch { throw "Invalid JSON in observation $rows." }
    if ($null -eq $row.ms -or $row.ms -lt $lastMs) { throw "Missing or unordered sample time at observation $rows." }
    $lastMs = $row.ms
    $h = $row.host
    $g = $row.guest
    if (!$h.state -or !$g.state) { ++$unavailable; $streak.Clear(); continue }
    $hostRunning = $h.state -eq 'running'
    $guestRunning = $g.state -eq 'running'
    if (!$hostRunning -and !$guestRunning) { $streak.Clear(); continue }
    $origin ??= $row.ms
    $at = $row.ms - $origin
    Measure-RoomDifference onlyOneRunning ($hostRunning -xor $guestRunning) $at
    if (!$hostRunning -or !$guestRunning) {
        foreach ($field in $stats.Keys) { if ($field -ne 'onlyOneRunning') { $streak[$field] = 0 } }
        continue
    }
    ++$running
    foreach ($field in 'scenario','phase','counting','seconds','enemies','fairies') {
        if ($null -eq $h.$field -or $null -eq $g.$field) { throw "Missing $field at running observation $rows." }
    }
    Measure-RoomDifference duty ($h.scenario -cne $g.scenario) $at
    Measure-RoomDifference phase ($h.phase -cne $g.phase) $at
    Measure-RoomDifference countdown ($h.counting -ne $g.counting) $at
    Measure-RoomDifference enemyCount ($h.enemies -ne $g.enemies) $at
    Measure-RoomDifference fairies ($h.fairies -ne $g.fairies) $at
    $elapsed.Add([Math]::Round([Math]::Abs(1000.0 * ($g.seconds - $h.seconds)), 2))
    if ($null -ne $row.readSpan) { $readSpans.Add($row.readSpan) }
    $a = @($h.party | Sort-Object role)
    $b = @($g.party | Sort-Object role)
    $complete = ($a.role -join ',') -ceq '0,1,2,3,4,5,6,7' -and ($b.role -join ',') -ceq '0,1,2,3,4,5,6,7'
    Measure-RoomDifference roster (!$complete) $at
    if ($complete) { ++$full }
    foreach ($key in 'job','max','hp','alive') {
        $name = @{job='jobs'; max='maximumHp'; hp='currentHp'; alive='alive'}[$key]
        if ($complete -and ($a.$key -contains $null -or $b.$key -contains $null)) {
            throw "Missing party $key at running observation $rows."
        }
        Measure-RoomDifference $name ($complete -and ($a.$key -join ',') -cne ($b.$key -join ',')) $at
    }
}
if (!$running) { throw 'No paired running samples in this capture.' }
[ordered]@{
    records = $rows
    missingClientState = $unavailable
    bothRunning = $running
    completeParties = $full
    absoluteElapsedDifferenceMs = Measure-RoomTimes $elapsed
    readSpanMs = Measure-RoomTimes $readSpans
    differences = $stats
} | ConvertTo-Json -Depth 4
