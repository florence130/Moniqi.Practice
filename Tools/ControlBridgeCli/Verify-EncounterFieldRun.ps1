[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Duty,
    [Parameter(Mandatory)][string]$RunName,
    [int]$Job = 23,
    [ValidateRange(1, 7200)][int]$Seconds = 3600,
    [string]$Phase,
    [int]$Seed = 1079,
    [Parameter(Mandatory)][string]$Stage
)

$ErrorActionPreference = 'Stop'
$specs = Get-Content -LiteralPath 'Tools/encounter-validation/continuous-duties.json' -Raw | ConvertFrom-Json -AsHashtable
$spec = $specs[$Duty]
if (!$spec) { throw "Unknown continuous duty $Duty" }
if ($spec.fieldHold) { throw $spec.fieldHold }
if (!$Phase) { $Phase = $spec.entry }
$binding = Get-Content -LiteralPath (Join-Path $Stage 'field-binding.json') -Raw | ConvertFrom-Json
$client = Get-Process -Id $binding.processId
if ($client.MainWindowHandle -ne $binding.window -or ([guid]$binding.runtime) -eq [guid]::Empty) {
    throw 'The recorded client binding is unavailable.'
}
$cli = (Resolve-Path Tools/ControlBridgeCli/bin/Release/net10.0-windows/ControlBridgeCli.exe).Path
function Invoke-Control([string[]]$Arguments) {
    $lines = @(& $cli --pipe $binding.pipe --expect-runtime $binding.runtime @Arguments)
    if ($LASTEXITCODE) { throw "Control request failed: $Arguments" }
    ($lines[-1] | ConvertFrom-Json).snapshot
}

function Restore-FieldControls($Original) {
    $state = Invoke-Control @('status')
    $state | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $out 'before-runner-exit.json')
    if ($state.dutyId -eq $Duty) {
        $null = Invoke-Control @('--leave')
        $state = Invoke-Control @('status')
    }
    for ($i = 0; $i -lt 24 -and ($state.state -eq 'stopping' -or $state.practiceJob.restorationPending); $i++) {
        Start-Sleep -Milliseconds 450
        $state = Invoke-Control @('status')
    }
    if ($state.dutyId -or $state.state -ne 'offline') { throw 'The client has not returned to the inn.' }
    if ($state.playerAiEnabled -ne $Original.playerAiEnabled) {
        $null = Invoke-Control @('--set-player-ai', $Original.playerAiEnabled.ToString().ToLowerInvariant())
        $state = Invoke-Control @('status')
    }
    if ($state.speed -ne $Original.speed) {
        $null = Invoke-Control @('--set-speed', ([double]$Original.speed).ToString([cultureinfo]::InvariantCulture))
        $state = Invoke-Control @('status')
    }
    if ($state.invincible -ne $Original.invincible) {
        $null = Invoke-Control @('--set-invincible', $Original.invincible.ToString().ToLowerInvariant())
        $state = Invoke-Control @('status')
    }
    $state | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $out 'return.json')
    if ($state.runtimeId -ne $Original.runtimeId -or !$state.loggedIn -or $state.dutyId -or $state.state -ne 'offline' -or
        $state.invincible -ne $Original.invincible -or $state.playerAiEnabled -ne $Original.playerAiEnabled -or $state.speed -ne $Original.speed -or
        $state.practiceJob.effectiveLevel -ne $Original.practiceJob.effectiveLevel -or $state.practiceJob.effectiveJob -ne $Original.practiceJob.effectiveJob -or
        $state.practiceJob.restorationPending) {
        throw 'Client settings differ from the recorded entry state.'
    }
}

$original = Invoke-Control @('status')
if ($original.state -ne 'offline' -or !$original.loggedIn -or $original.dutyId -or $original.busy -or
    $null -eq $original.speed -or $original.speed -lt 0.1 -or $original.speed -gt 3 -or
    $original.invincible -isnot [bool] -or $original.playerAiEnabled -ne $false -or
    $original.practiceJob.effectiveJob -ne $Job) { throw 'Unexpected entry state.' }
$out = (New-Item -ItemType Directory -Path (Join-Path $Stage $RunName)).FullName
$original | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $out 'entry.json')
[ordered]@{ duty = $Duty; start = $Phase; seed = $Seed; job = $Job; level = $spec.level; runtimeId = $original.runtimeId } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'selection.json')
$start = Get-Date
try {
    $null = Invoke-Control @('--enter',$Duty)
    for ($i = 0; $i -lt 24; $i++) {
        $s = Invoke-Control @('status')
        if ($s.state -eq 'ready') { break }
        Start-Sleep -Milliseconds 450
    }
    if ($s.state -ne 'ready' -or $s.dutyId -ne $Duty) { throw 'The selected arena is not ready.' }
    if (!($s.practiceJob.supportedJobs | Where-Object { $_.jobId -eq $Job -and $_.level -eq $spec.level -and $_.available })) {
        throw 'Missing equipped job at the duty level.'
    }
    if ($s.practiceJob.effectiveLevel -ne $spec.level) {
        $null = Invoke-Control @('--practice-job', [string]$Job, '--practice-level', [string]$spec.level)
        $s = Invoke-Control @('status')
    }
    if ($s.practiceJob.effectiveLevel -ne $spec.level -or $s.practiceJob.effectiveJob -ne $Job) { throw 'The selected practice job or level differs from the duty.' }
    $s | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $out 'ready.json')
    if ($s.speed -ne 1) { $null = Invoke-Control @('--set-speed','1') }
    if ($s.invincible) { $null = Invoke-Control @('--set-invincible','false') }
    $null = Invoke-Control @('--set-player-ai','true')
    $s = Invoke-Control @('status')
    if ($s.speed -ne 1 -or $s.invincible -ne $false -or !$s.playerAiEnabled) { throw 'Ordinary combat settings did not take effect.' }
    if ($Duty -eq 'fru' -and $RunName -eq 'pld-audio') {
        $clock = Get-Date
        $recorder = (Resolve-Path 'Builds/EdenCombatPresentation20261204/process-audio/x64/Release/ApplicationLoopback.exe').Path
        Start-Process $recorder -ArgumentList @($binding.processId, 'includetree', "`"$out/hits.wav`"") -WindowStyle Hidden
        $clock.ToString('o') | Set-Content -LiteralPath (Join-Path $out 'audio-start.txt')
    }
    $null = Invoke-Control @('--duty',$Duty,'--start',$Phase,'--seed',$Seed.ToString())
    for ($i = 0; $i -lt ([Math]::Ceiling($Seconds / 2) + 24); $i++) {
        Start-Sleep -Seconds 2
        $s = Invoke-Control @('status')
        [pscustomobject]@{
            time = (Get-Date).ToString('o'); state = $s.state; elapsed = $s.elapsed; invincible = $s.invincible
            runtimeId = $s.runtimeId; duty = $s.dutyId
            playerAiEnabled = $s.playerAiEnabled; speed = $s.speed; ai = $s.playerAiStatus; player = $s.actors | Where-Object kind -eq player
            meter = $s.damageMeter; issues = $s.issues; lb = $s.limitBreak; phase = $s.phaseId; complete = $s.dutyComplete
            boss = @($s.actors | Where-Object kind -eq enemy | Select-Object id,name,hp,maxHp,x,z,alive)
            party = @($s.actors | Where-Object kind -eq bot | Select-Object role,hp,maxHp,x,z,castActionId,alive)
        } | ConvertTo-Json -Compress -Depth 8 | Add-Content -LiteralPath (Join-Path $out 'run.jsonl')
        if ($s.state -in 'running','paused' -and ($s.speed -ne 1 -or $s.invincible -ne $false -or !$s.playerAiEnabled)) {
            throw 'Ordinary combat controls changed during the pull.'
        }
        if ($s.elapsed -ge $Seconds -or $s.state -in 'paused','ready','completed','error','offline' -or $s.dutyComplete) { break }
    }
    if ($s.dutyComplete) {
        $s | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $out 'completed.json')
        $ending = Get-Date
        do {
            Start-Sleep -Seconds 3
            $s = Invoke-Control @('status')
            $elapsed = ((Get-Date) - $ending).TotalSeconds
            [pscustomobject]@{ time = (Get-Date).ToString('o'); seconds = $elapsed; state = $s.state; duty = $s.dutyId; complete = $s.dutyComplete } |
                ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $out 'ending.jsonl')
        } while ($s.dutyId -eq $Duty -and $elapsed -lt 90)
    }
} finally {
    try { Restore-FieldControls $original } finally {
        $logs = Join-Path $env:LOCALAPPDATA 'Moniqi/Console/PracticeClient/pluginConfigs/Moniqi.Practice/anomech-logs'
        if (Test-Path -LiteralPath $logs) {
            Get-ChildItem -LiteralPath $logs -Filter '*.log.gz' | Where-Object LastWriteTime -ge $start | Copy-Item -Destination $out
        }
        if ($Phase -eq $spec.entry -and (Test-Path -LiteralPath (Join-Path $out 'run.jsonl'))) {
            try {
                $report = Join-Path $out 'acceptance.json'
                & py -3 Tools/encounter-validation/audit-continuous-pull.py $out --duty $Duty --output $report
                switch ($LASTEXITCODE) {
                    0 { Write-Output "Field acceptance passed: $report" }
                    1 { Write-Output "Field capture evaluated. Open requirements: $report" }
                    default { Write-Warning "Invalid field capture. Audit returned $LASTEXITCODE." }
                }
            } catch { Write-Warning "Field audit could not run: $_" }
        }
    }
}
