# Offline checks for the 2026-12-19 research notes. No client or runtime writes.
# Run from the repository root with pwsh -NoProfile -File Tools/verify-top-fixtures.ps1
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$notes = Join-Path $root 'Sources/Top'
$fixture = Get-Content -LiteralPath "$notes/marker-fixtures.json" -Raw -Encoding utf8 | ConvertFrom-Json

function Assert-TopExample([bool]$Pass, [string]$Reason) {
    if (!$Pass) { throw "TOP research fixture mismatch - $Reason" }
}
function Assert-TopOrder($Actual, $Expected, [string]$Reason) {
    Assert-TopExample (@($Actual).Count -eq @($Expected).Count -and
        (@($Actual) -join '|') -ceq (@($Expected) -join '|')) $Reason
}
function Assert-TopParty($Members, [string]$Reason) {
    Assert-TopOrder @($Members | Sort-Object) @($seats | Sort-Object) $Reason
}
function Get-TopRanked($Members) {
    $priority | Where-Object { $_ -cin $Members }
}
function Assert-TopSigns($Map, $Keys, $Actors, [string]$Reason) {
    $names = @($Map.psobject.Properties.Name)
    Assert-TopOrder @($names | Sort-Object) @($Keys | Sort-Object) "$Reason icons"
    Assert-TopExample ($Keys.Count -eq $Actors.Count -and @($Actors | Sort-Object -Unique).Count -eq $Actors.Count) "$Reason size"
    for ($i = 0; $i -lt $Keys.Count; $i++) {
        $key = $Keys[$i]
        Assert-TopExample ($key -cin $signs -and $Actors[$i] -cin $seats -and $Map.$key -ceq $Actors[$i]) "$Reason $key"
    }
}

$seats = $fixture.slotOrder
Assert-TopOrder $seats @('MT','ST','H1','H2','D1','D2','D3','D4') 'seat indices'
$priority = $seats[$fixture.mglPrioritySlots]
Assert-TopOrder $priority @('H1','MT','ST','D1','D2','D3','D4','H2') 'MGL priority'
Assert-TopOrder $fixture.mglSpreadClockwiseFromNorth @('MT','D4','ST','D2','H2','D1','H1','D3') 'arena directions'
$signSource = Get-Content -LiteralPath "$root/Native/Runtime/AnoMech/Core/Native/Interfaces/Contracts/Sign.cs" -Raw
$signs = @([regex]::Matches($signSource, '(?m)^\s*(\w+)\s*=\s*(\d+),') | ForEach-Object {
    [pscustomobject]@{name=$_.Groups[1].Value; index=[int]$_.Groups[2].Value}
} | Sort-Object index)
Assert-TopOrder $signs.index (0..16) 'sign indices'
$signs = $signs.name
Assert-TopOrder $signs @('Attack1','Attack2','Attack3','Attack4','Attack5','Bind1','Bind2','Bind3','Ignore1','Ignore2',
    'Square','Circle','Cross','Triangle','Attack6','Attack7','Attack8') 'CN Marker row order'

$choices = $fixture.practiceChoices
Assert-TopOrder $choices.pantokratorRoutes @('分摊追火','火追分摊') 'P1 routes'
Assert-TopExample ($null -eq $choices.pantokratorDefault -and $choices.automatedMonitorFormation -ceq 'fixed') 'owner choices'
Assert-TopOrder $choices.p5Presets.psobject.Properties.Name @('Standard','Mlm') 'P5 choices'
Assert-TopExample ($choices.p5Default -ceq 'Standard') 'P5 default'
foreach ($preset in 'Standard','Mlm') {
    foreach ($pass in 'delta','later') {
        $mapping = $choices.p5Presets.$preset.$pass
        $assigned = @($mapping.near,$mapping.distant) + $mapping.nearJumps + $mapping.farJumps + $mapping.others
        $expected = if ($preset -eq 'Mlm') {
            'Bind2','Bind1','Attack3','Attack4','Attack1','Attack2'
            if ($pass -eq 'later') { 'Ignore1','Ignore2' }
        } elseif ($pass -eq 'delta') {
            'Ignore1','Ignore2','Attack1','Attack2','Attack3','Attack4','Bind1','Bind2'
        } else {
            'Triangle','Cross','Attack2','Attack3','Attack1','Attack4','Bind1','Bind2'
        }
        Assert-TopOrder $assigned $expected "$preset $pass order"
        Assert-TopExample (@($assigned | Where-Object { $_ -cnotin $signs }).Count -eq 0) "$preset $pass signs"
    }
}
$mlm = $choices.p5Presets.Mlm
Assert-TopOrder $mlm.sigmaSpreadClockwiseFromNne @('Attack4','Attack3','Attack2','Attack1','Bind1','Bind2','Bind3','Circle') 'Sigma spread'
Assert-TopOrder $mlm.sigmaTowersBySpreadSlot.mid @(3,0,4,0,1,5,1,2) 'Sigma mid towers'
Assert-TopOrder $mlm.sigmaTowersBySpreadSlot.far @(0,3,1,1,2,2,4,0) 'Sigma far towers'
Assert-TopExample ($choices.deltaConfirmedSignsOnly.Count -eq 2) 'reversed world examples'
foreach ($case in $choices.deltaConfirmedSignsOnly) {
    Assert-TopSigns $case.signs @('Ignore1','Ignore2') @($case.near,$case.distant) 'Delta'
}
Assert-TopOrder $choices.deltaConfirmedSignsOnly.near @('D4','MT') 'Delta with both priority orders'

$loop = $fixture.programLoop
Assert-TopExample ($loop.waves.Count -eq 4 -and $loop.ordinals.Count -eq 4) 'P1 wave count'
Assert-TopParty @($loop.ordinals | ForEach-Object { $_ }) 'P1 membership'
for ($i = 0; $i -lt 4; $i++) {
    Assert-TopExample ($loop.ordinals[$i].Count -eq 2) "P1 pair $i"
    Assert-TopOrder $loop.waves[$i].tower @(Get-TopRanked $loop.ordinals[$i]) "P1 towers $i"
    Assert-TopOrder $loop.waves[$i].tether @(Get-TopRanked $loop.ordinals[(($i + 2) % 4)]) "P1 tethers $i"
}
Assert-TopExample ($loop.cardinalTowerExamples.Count -eq 2) 'P1 boundary examples'
foreach ($case in $loop.cardinalTowerExamples) {
    $letters = @($case.candidates | Sort-Object)
    Assert-TopOrder @($letters | ForEach-Object { $case.byWaymark.$_ }) $loop.waves[$case.wave - 1].tower 'cardinal order'
}

$synergy = $fixture.partySynergy
Assert-TopOrder $synergy.pairOrder @('Cross','Square','Circle','Triangle') 'P2 symbol order'
Assert-TopParty @($synergy.pairs | ForEach-Object { $_ }) 'P2 membership'
$partners = @{}
$high = @()
$low = @()
foreach ($pair in $synergy.pairs) {
    Assert-TopExample ($pair.Count -eq 2) 'P2 pair size'
    $ranked = @(Get-TopRanked $pair)
    $high += $ranked[0]
    $low += $ranked[1]
    $partners[$ranked[0]] = $ranked[1]
    $partners[$ranked[1]] = $ranked[0]
}
$rows = $synergy.rowsFromEye
Assert-TopOrder $rows.left $high[2,0,3,1] 'P2 left'
Assert-TopOrder $rows.midRight $low[2,0,3,1] 'P2 mid'
Assert-TopOrder $rows.remoteRight $low[1,3,0,2] 'P2 remote'
Assert-TopExample ($synergy.stackCases.Count -eq 6) 'P2 exchange examples'
foreach ($case in $synergy.stackCases) {
    Assert-TopExample ($case.glitch -cin 'mid','remote' -and $case.stacks.Count -eq 2 -and
        $case.stacks[0] -cne $case.stacks[1] -and $case.stacks[0] -cin $seats -and $case.stacks[1] -cin $seats) 'P2 stacks'
    $right = $rows.($case.glitch + 'Right')
    $exchange = @()
    foreach ($rowName in 'left','right') {
        $row = if ($rowName -eq 'left') { $rows.left } else { $right }
        $sameSide = @($row | Where-Object { $_ -cin $case.stacks })
        if ($sameSide.Count -eq 2) { $exchange = @($sameSide[1], $partners[$sameSide[1]]) }
    }
    Assert-TopOrder $case.exchange $exchange "P2 $($case.glitch) $($case.stacks)"
}

$transition = $fixture.transition
$spread = @('Attack1','Attack2','Attack3','Attack4')
Assert-TopSigns $transition.signs ($spread + @('Bind1','Bind2','Ignore1','Ignore2')) `
    ($transition.spread + $transition.stack + $transition.free) 'transition'
$monitors = $fixture.monitors
Assert-TopOrder $monitors.holderRanks @(Get-TopRanked $monitors.holders) 'monitor holders'
Assert-TopOrder $monitors.otherRanks @($priority | Where-Object { $_ -cnotin $monitors.holders }) 'monitor non-holders'
Assert-TopExample (@($monitors.mglRequiredSigns.psobject.Properties | ForEach-Object Name).Count -eq 0) 'MGL monitor labels'
Assert-TopSigns $monitors.exampleHelperSigns (@('Bind1','Bind2','Bind3') + $spread + 'Attack5') `
    ($monitors.holderRanks + $monitors.otherRanks) 'monitor helper example'

$dynamis = $fixture.dynamis
$stacks = $dynamis.afterDelta
Assert-TopOrder @($stacks | Sort-Object) @(0,0,1,1,1,1,1,1) 'Delta transfer'
foreach ($part in 'sigma','omegaFirst','omegaSecond') {
    $entry = $dynamis.$part
    $excluded = switch ($part) {
        'sigma' { $entry.hands }
        'omegaFirst' { $entry.monitors }
        'omegaSecond' { $entry.tetherRecipients }
    }
    $worlds = @($entry.near,$entry.distant)
    Assert-TopParty ($worlds + $excluded + $entry.jumps) "$part assignments"
    Assert-TopSigns $entry.standardSigns (@('Triangle','Cross','Bind1','Bind2') + $spread) `
        ($worlds + $excluded + $entry.jumps) "$part Standard"
    $sample = $entry.mglSampleSigns
    $assigned = @($sample.psobject.Properties | ForEach-Object Value)
    Assert-TopParty ($worlds + $assigned) "$part MGL sample"
    foreach ($mark in $sample.psobject.Properties) {
        $seat = $mark.Value
        $count = $stacks[[array]::IndexOf($seats,$seat)]
        $icon = switch ($part) {
            'sigma' { if ($count -eq 1) { 'Attack' } else { 'Ignore' } }
            'omegaFirst' {
                if ($count -eq 1) { 'Attack' }
                elseif ($seat -cin $dynamis.omegaSecond.near,$dynamis.omegaSecond.distant) { 'Ignore' }
                else { 'Bind' }
            }
            'omegaSecond' { if ($count -eq 3) { 'Ignore' } else { 'Attack' } }
        }
        Assert-TopExample ($mark.Name -cin $signs -and $mark.Name.StartsWith($icon)) "$part MGL sign on $seat"
    }
    $after = @(for ($i = 0; $i -lt 8; $i++) { $stacks[$i] + [int]($seats[$i] -cnotin $excluded) })
    Assert-TopOrder $entry.after $after "$part transferred stacks"
    $stacks = $after
}
Assert-TopOrder $stacks @(3,3,3,3,3,3,3,3) 'final transfer'

# Enumerate membership only. This is independent of a particular RNG distribution.
$pairs = @(for ($i = 0; $i -lt 8; $i++) {
    for ($j = $i + 1; $j -lt 8; $j++) { ,@($i,$j) }
})
$sigma = @(0,0,0)
$omega = @(0,0,0)
$overflow = 0
foreach ($first in $pairs) {
    $empty = @($dynamis.afterDelta[$first] | Where-Object { $_ -eq 0 }).Count
    $sigma[$empty]++
    foreach ($second in $pairs) {
        if ($first[0] -in $second -or $first[1] -in $second) { continue }
        $required = @($dynamis.sigma.after[$second] | Where-Object { $_ -eq 2 }).Count
        $eligible = @(0..7 | Where-Object { $_ -notin $first -and $dynamis.sigma.after[$_] -eq 2 }).Count
        Assert-TopExample ($eligible -ge 2) 'monitor eligibility'
        $omega[$required]++
        if ($eligible - $required -eq 4) { $overflow++ }
    }
}
Assert-TopOrder $sigma @(15,12,1) 'Sigma world pairs'
Assert-TopOrder $omega @(90,240,90) 'Omega world pairs'
Assert-TopExample ($overflow -eq 6) 'four Bind candidates'
$four = $fixture.proposedChecks | Where-Object case -ceq 'fourBindCandidates'
Assert-TopOrder $four.afterSigma $dynamis.sigma.after 'four Bind input'
Assert-TopParty ($four.firstWorlds + $four.secondWorlds + $four.bindCandidates) 'four Bind membership'
foreach ($actor in $four.bindCandidates) {
    Assert-TopExample ($four.afterSigma[[array]::IndexOf($seats, $actor)] -eq 2) 'four Bind eligibility'
}

# The archive is committed separately from the CN client. Verify its input
# classifications here. Only the sheet review can establish row eligibility.
$archive = "$root/Sources/Combat/Research/numerical-20261031/repositories/bis-registry"
$gearFiles = @(Get-ChildItem -Path "$archive/*/ultimate/top.json" -File)
$sets = @(foreach ($file in $gearFiles) {
    $gear = Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    Assert-TopExample ($gear.level -eq 90 -and $gear.ilvlSync -eq 635 -and $gear.job -eq $file.Directory.Parent.Name) 'gear contract'
    $synthetic = @($gear['customItems'] | Where-Object { $_ } | ForEach-Object { $_.fakeId })
    $position = 0
    foreach ($set in $gear.sets) {
        $position++
        if ($set['isSeparator']) { continue }
        $items = @($set.items.Values)
        $expectedCount = if ($gear.job -eq 'PLD') { 12 } else { 11 }
        Assert-TopExample ($items.Count -eq $expectedCount) "$($gear.job) set $position slots"
        [pscustomobject]@{
            job=$gear.job
            index=$position
            synthetic=@($items | Where-Object { $_.id -in $synthetic }).Count
            relic=@($items | Where-Object { $_['relicStats'] }).Count
            data=$set
        }
    }
})
$plain = @($sets | Where-Object { !$_.synthetic -and !$_.relic })
Assert-TopExample ($gearFiles.Count -eq 16 -and $sets.Count -eq 65 -and $plain.Count -eq 19) 'gear inventory'
Assert-TopExample (@($sets | Where-Object synthetic).Count -eq 10 -and ($sets.synthetic | Measure-Object -Sum).Sum -eq 37) 'synthetic gear'
Assert-TopOrder @($plain.job | Sort-Object -Unique) @('GNB','NIN','PCT','SAM','SGE','VPR') 'gear shortlist'
$nin = @($plain | Where-Object { $_.job -eq 'NIN' -and $_.index -in 3,4 } | Sort-Object index)
Assert-TopExample ($nin.Count -eq 2 -and $nin[0].data.food -eq 49240 -and $nin[1].data.food -eq 49240) 'NIN food'
Assert-TopOrder @($nin | ForEach-Object { $_.data.items.Weapon.id }) @(39169,46639) 'NIN weapons'
foreach ($slot in $nin[0].data.items.Keys | Where-Object { $_ -ne 'Weapon' }) {
    $pair = @($nin | ForEach-Object { $_.data.items[$slot] | ConvertTo-Json -Depth 8 -Compress })
    Assert-TopExample ($pair[0] -ceq $pair[1]) "NIN comparison $slot"
}

$links = 0
foreach ($doc in Get-ChildItem -LiteralPath $notes -File -Filter '*.md') {
    $text = Get-Content -LiteralPath $doc.FullName -Raw -Encoding utf8
    foreach ($link in [regex]::Matches($text,'\]\(([^)]+)\)')) {
        $path = $link.Groups[1].Value.Split('#')[0]
        if (!$path -or $path -match '^https?://') { continue }
        Assert-TopExample (Test-Path -LiteralPath (Join-Path $notes $path)) "$($doc.Name) link $path"
        $links++
    }
}
[pscustomobject]@{
    programLoopWaves=$loop.waves.Count
    synergyExchanges=$synergy.stackCases.Count
    signSlots=$signs.Count
    deltaExamples=$choices.deltaConfirmedSignsOnly.Count
    sigmaPairs=($sigma | Measure-Object -Sum).Sum
    omegaPairs=($omega | Measure-Object -Sum).Sum
    fourBindCases=$overflow
    archivedSets=$sets.Count
    setsWithoutCustomGearOrRelicOverrides=$plain.Count
    localLinks=$links
}
